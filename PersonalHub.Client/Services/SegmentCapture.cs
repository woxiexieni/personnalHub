using PersonalHub.Client.Data;

namespace PersonalHub.Client.Services
{
    /// <summary>
    /// 自动时间片的采集桥 + 规则切片引擎（R13 v0 → R14.5 v0.5）。
    ///
    /// 为什么是静态类：Android 的前台服务在 MAUI 的 DI 容器外面（系统直接拉起），
    /// MauiProgram 启动时把 store 塞进来（见 Initialize），服务进程内直接调
    /// <see cref="HandleSignal"/> —— 同一个进程，没有跨进程通信。与 R12 的
    /// <see cref="PaymentCapture"/> 同一个模子。
    ///
    /// v0.5 相比 v0 的升级（拍板记录见 memory 2026-11-24/25）：
    ///   1. 信号从三件套扩到六件：+ 运动方差（加速度 2Hz 降频采样）/ Wi-Fi 身份（SSID，
    ///      「在家/在公司」的主要证据）/ 被动定位（只在 Wi-Fi 断开时有意义，辅助）；
    ///   2. 边界回溯：段起点不再从亮屏掐（那可能只是瞄一眼锁屏），回溯到段内第一次
    ///      「解锁或前台应用」信号 —— 真正开始用的时刻；
    ///   3. 相邻合并：候选标签相同、间隔 ≤ MergeGapMinutes 的两段合成一段（切太碎的解药）；
    ///   4. 候选升级：app 映射表 → 同 Wi-Fi 先验 → 同时段先验 → 大幅移动+断网≈通勤。
    ///      先验全部来自**已确认段**（status=1），这就是人工标注在教规则 —— v1 模型的地基。
    ///   5. 番茄钟暂停：PomodoroState 调 Pause()/Resume()，钟走的时候不重复切段。
    ///
    /// 调参常数全在下面一组 const 里，用两天不对味就改数字，别翻逻辑。
    ///
    /// 铁律：信号只进内存环形缓冲和本地 pending_segments 表，绝不上传、绝不打日志。
    /// 服务线程会调用本类，**公开方法都不能抛异常** —— 采集挂了宁可漏段，不可杀服务。
    /// </summary>
    public static class SegmentCapture
    {
        /// <summary>落了一条新的待确认段后触发（后台线程）。UI 层订阅它刷新卡片。</summary>
        public static event Action? SegmentsChanged;

        /// <summary>前台服务是否活着（服务 OnCreate/OnDestroy 维护；进程重启后自动归 false）。</summary>
        public static volatile bool ServiceRunning;

        /// <summary>
        /// 番茄钟运行期间为 true（<see cref="Pause"/>/<see cref="Resume"/> 维护）。
        /// 暂停时信号照收但不切段，避免番茄钟入库的块和自动段双重记录同一分钟。
        /// </summary>
        public static volatile bool Paused;

        // ---- 信号类型常量（服务层用；数据源新增就是在这里加一个）----
        public const string SigScreenOn = "screen_on";
        public const string SigScreenOff = "screen_off";
        public const string SigUnlock = "unlock";
        public const string SigNetChange = "net_change";
        public const string SigApp = "app";
        public const string SigMotion = "motion";      // 载荷：still / move / big
        public const string SigWifi = "wifi";          // 载荷：SSID 原文（仅机内）
        public const string SigLocation = "location";  // 载荷：moved / static

        private static LocalRecordStore<Data.LocalPendingSegment>? _store;

        public static void Initialize(LocalRecordStore<Data.LocalPendingSegment> store) => _store = store;

        // ============================================================
        // 信号缓冲与当前段（多线程：服务线程写，UI 线程读 → 全部过锁）
        // ============================================================

        /// <summary>App 字段当通用载荷用（app 包名 / 运动状态 / SSID / 位置状态）。</summary>
        private sealed record SignalEvent(string Type, long At, string App);

        private static readonly object _lock = new();
        private static readonly List<SignalEvent> _signals = new();

        /// <summary>当前开着的段（null = 没有段开着）。</summary>
        private static (long Start, string FirstSignal)? _current;

        /// <summary>当前段已经确认的粗粒度目的；空 = 还没有足够 App 证据。</summary>
        private static string _currentPurpose = string.Empty;

        /// <summary>
        /// App 目的变化先做候选，不立即切。候选持续够久才承认；
        /// 中途切回原目的则丢弃，避免通知、系统桌面和短暂切 App 把时间切碎。
        /// </summary>
        private static string _appCandidatePurpose = string.Empty;
        private static long _appCandidateSince;

        /// <summary>
        /// R27 待判状态：熄屏 + 家 Wi-Fi 时暂不收口，先记下来等判定。
        /// 满一个"睡觉阈值"还没被打断 → 定成整块睡觉；中途解锁/大运动/换网 → 打断按普通段收口。
        /// 这样半夜翻身亮个屏不会把睡眠切成好几段。
        /// </summary>
        private static (long Start, string Wifi)? _idlePending;
        private static System.Threading.Timer? _idleTimer;
        private static long _idleTimerGen;   // 代次：旧 timer 回调到了也作废，防竞态

        // ---- 调参区（v0.5 全部集中在这里）----
        private const int MaxSignals = 900;                 // 缓冲上限：运动信号 1/分钟也能撑 15 小时
        private const int MinSegmentMinutes = 5;            // 短段丢弃阈值，v0 是 3，切太碎的用户反馈后提到 5
        private const int MaxSegmentMinutes = 90;           // 超过强制收口
        private const int MergeGapMinutes = 10;             // 相邻同标签段的合并窗口
        private const long RetainMs = 7 * 86_400_000L;      // 待确认段保留 7 天
        private const long DebounceMs = 60_000;             // 同类信号去抖
        private const long UnlockDebounceMs = 5_000;
        private const long MotionDebounceMs = 30_000;       // 运动信号 1/分钟，去抖给短的一半防漂移丢样
        private const int AppBoundaryConfirmMinutes = 3;    // 跨目的 App 切换持续这么久才确认边界

        // 先验阈值（v0.5 的"模型"就是这两条统计 + app 映射表）
        private const int PriorDays = 14;                   // 只看最近两周的确认段
        private const int PriorWifiMinCount = 5;            // 同 Wi-Fi 确认段至少这么多条才敢引
        private const double PriorWifiMinRatio = 0.60;      // 且最多片占比 ≥ 这个
        private const int PriorHourMinCount = 8;            // 同时段先验门槛更高（时段证据更弱）
        private const double PriorHourMinRatio = 0.50;

        /// <summary>
        /// Android 服务的主入口：一种信号 + 时刻（+ 载荷）。
        /// 任意线程调用；绝不能抛异常。
        /// </summary>
        public static void HandleSignal(string type, long atMs, string payload = "")
        {
            try
            {
                if (Paused) return;   // 番茄钟在跑：信号收了也不切段（Pause 时已把当前段收口）

                if (atMs <= 0) atMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

                long pendingEnd = -1;   // >=0 表示锁内决定要收口一个段
                long pendingStart = 0;
                string pendingSignal = string.Empty;
                // R27 待判打断：锁内判定、锁外收口，这几个标记要声明在锁外
                bool breakIdle = false;
                string breakReason = string.Empty;
                long idlePendingStart = 0;

                lock (_lock)
                {
                    // 1) 去抖：同类型信号在窗口内的重复直接丢（亮灭抖动 / 网络抖动）。
                    long debounce = type switch
                    {
                        SigUnlock => UnlockDebounceMs,
                        SigMotion => MotionDebounceMs,
                        _ => DebounceMs,
                    };
                    if (type != SigApp)
                    {
                        bool recent = _signals.Count > 0
                            && _signals[^1].Type == type
                            && atMs - _signals[^1].At < debounce;
                        if (recent) return;
                    }

                    // 2) 进缓冲（app/运动/Wi-Fi/位置是段内特征，亮灭解锁是边界依据，都留痕）
                    _signals.Add(new SignalEvent(type, atMs, payload ?? string.Empty));
                    if (_signals.Count > MaxSignals)
                    {
                        _signals.RemoveRange(0, _signals.Count - MaxSignals);
                    }

                    // 2.5) R27：待判打断检测 —— 这些信号出现说明人醒了/动了，不是睡觉。
                    // 必须在锁内判断 _idlePending（它归锁保护），但 CloseSegmentAsync 不能持锁调，
                    // 所以先记一个"要打断"的标记，锁外再执行。
                    if (TimelineSettings.UseNewRules && _idlePending is not null)
                    {
                        if (type == SigUnlock || type == SigScreenOn || type == SigApp)
                        {
                            breakIdle = true; breakReason = type;
                        }
                        else if (type == SigMotion && payload == "big")
                        {
                            breakIdle = true; breakReason = "motion";
                        }
                        else if (type == SigLocation && payload == "moved")
                        {
                            breakIdle = true; breakReason = "location";
                        }
                        else if (type == SigWifi && !string.IsNullOrEmpty(payload)
                                 && !string.Equals(payload, _idlePending.Value.Wifi, StringComparison.Ordinal))
                        {
                            breakIdle = true; breakReason = "wifi";
                        }
                    }
                    if (breakIdle)
                    {
                        // 锁内清待判，但先把起点留下给锁外收口用；清完状态机不再走，避免瞬间开新段。
                        idlePendingStart = _idlePending!.Value.Start;
                        _idlePending = null;
                        ++_idleTimerGen;
                        _idleTimer?.Dispose();
                        _idleTimer = null;
                    }

                    // 3) 状态机：决定是否收口 / 开新段（特征信号不参与，见 switch 尾注）
                    long duration = _current is { } cur ? atMs - cur.Start : 0;

                    switch (type)
                    {
                        case SigScreenOn:
                            if (_current is null)
                            {
                                _current = (atMs, SigScreenOn);
                                _currentPurpose = string.Empty;
                                ClearAppCandidateLocked();
                            }
                            else if (duration >= MaxSegmentMinutes * 60_000L)
                            {
                                // 超时强切：上一段收口，同一刻继续开新段
                                pendingEnd = atMs;
                                pendingStart = _current.Value.Start;
                                pendingSignal = "timeout";
                                _current = (atMs, SigScreenOn);
                                _currentPurpose = string.Empty;
                                ClearAppCandidateLocked();
                            }
                            break;

                        case SigUnlock:
                            if (_current is null)
                            {
                                _current = (atMs, SigUnlock);
                                _currentPurpose = string.Empty;
                                ClearAppCandidateLocked();
                            }
                            else if (duration >= MaxSegmentMinutes * 60_000L)
                            {
                                pendingEnd = atMs;
                                pendingStart = _current.Value.Start;
                                pendingSignal = "timeout";
                                _current = (atMs, SigUnlock);
                                _currentPurpose = string.Empty;
                                ClearAppCandidateLocked();
                            }
                            break;

                        case SigScreenOff:
                            if (_current is { } c)
                            {
                                pendingEnd = atMs;
                                pendingStart = c.Start;
                                pendingSignal = SigScreenOff;
                                _current = null;
                                _currentPurpose = string.Empty;
                                ClearAppCandidateLocked();
                            }
                            else
                            {
                                ClearAppCandidateLocked();
                            }
                            break;

                        case SigApp:
                            if (_current is not { } a)
                            {
                                // 服务可能在用户已经开着某个 App 时启动。第一针就开段。
                                _current = (atMs, SigApp);
                                _currentPurpose = PurposeOfApp(payload);
                                ClearAppCandidateLocked();
                                break;
                            }

                            // UsageEvents 可能补到早于当前段起点的历史事件，不能倒着切。
                            if (atMs < a.Start) break;

                            string incoming = PurposeOfApp(payload);
                            if (incoming.Length > 0)
                            {
                                if (_currentPurpose.Length == 0)
                                {
                                    // 段已经跑了一段时间却还没有目的，第一条明确证据
                                    // 先做候选；够长则把边界回填到它第一次出现的位置。
                                    if (atMs - a.Start >= TimelineSettings.MinSegmentMinutes * 60_000L)
                                        SetAppCandidateLocked(incoming, atMs);
                                    else
                                    {
                                        _currentPurpose = incoming;
                                        ClearAppCandidateLocked();
                                    }
                                }
                                else if (string.Equals(_currentPurpose, incoming, StringComparison.Ordinal))
                                {
                                    ClearAppCandidateLocked();
                                }
                                else
                                {
                                    SetAppCandidateLocked(incoming, atMs);
                                }

                                if (_appCandidatePurpose.Length > 0
                                    && atMs - _appCandidateSince >= AppBoundaryConfirmMinutes * 60_000L)
                                {
                                    long boundary = Math.Max(a.Start, _appCandidateSince);
                                    if (boundary > a.Start)
                                    {
                                        pendingEnd = boundary;
                                        pendingStart = a.Start;
                                        pendingSignal = "app_boundary";
                                        _current = (boundary, SigApp);
                                        _currentPurpose = _appCandidatePurpose;
                                    }
                                    ClearAppCandidateLocked();
                                }
                            }
                            else
                            {
                                // 未知 App / 本 App / 系统桌面不延续上一个候选。
                                // 否则中间夹几分钟说不清的活动，仍会把旧候选误确认成边界。
                                ClearAppCandidateLocked();
                            }

                            // 没有跨目的边界时仍然保留 90 分钟硬上限，防止异常长段。
                            if (pendingEnd < 0
                                && _current is { } tight
                                && atMs - tight.Start >= MaxSegmentMinutes * 60_000L)
                            {
                                pendingEnd = atMs;
                                pendingStart = tight.Start;
                                pendingSignal = "timeout";
                                _current = (atMs, SigApp);
                                _currentPurpose = incoming;
                                ClearAppCandidateLocked();
                            }
                            break;

                        // motion / wifi / location / net_change 只是段内特征，不参与状态机
                    }
                }

                // R27：待判被打断 —— 补一个普通段收口（锁外做，避免持锁调异步方法）
                if (breakIdle)
                {
                    if (atMs - idlePendingStart >= TimelineSettings.MinSegmentMinutes * 60_000L)
                        _ = CloseSegmentAsync(idlePendingStart, atMs, "idle_broken_" + breakReason);
                    return;
                }

                if (pendingEnd >= 0)
                {
                    // R27：新规则下，灭屏收口若发生在"家 Wi-Fi"，不立即落段 —— 转待判，
                    // 等满睡觉阈值再定成整块睡觉。这样半夜翻身亮屏不会把睡眠切碎。
                    // 其它场景（公司/外出/无 Wi-Fi）照旧立即收口，行为与旧规则一致。
                    if (TimelineSettings.UseNewRules && pendingSignal == SigScreenOff)
                    {
                        string wifiNow = LastWifiLocked();
                        if (TimelineSettings.IsHome(wifiNow))
                        {
                            EnterIdlePending(pendingStart, wifiNow);
                            return;
                        }
                    }
                    _ = CloseSegmentAsync(pendingStart, pendingEnd, pendingSignal);
                }
            }
            catch
            {
                // 吞掉：采集服务里抛异常可能被系统杀掉，宁可漏一段。
            }
        }

        /// <summary>App 包名 → 六卡粗粒度目的。未知 App 返回空，不猜“折腾”。</summary>
        private static string PurposeOfApp(string? package)
        {
            string piece = PieceForApp(package ?? string.Empty);
            return string.IsNullOrEmpty(piece) ? string.Empty : Pieces.Canonical(piece);
        }

        private static void SetAppCandidateLocked(string purpose, long atMs)
        {
            if (string.Equals(_appCandidatePurpose, purpose, StringComparison.Ordinal)) return;
            _appCandidatePurpose = purpose;
            _appCandidateSince = atMs;
        }

        private static void ClearAppCandidateLocked()
        {
            _appCandidatePurpose = string.Empty;
            _appCandidateSince = 0;
        }

        // ============================================================
        // R27 熄屏待判（睡觉整块判定）
        // ============================================================

        /// <summary>锁内取最后一条 Wi-Fi SSID（信号缓冲里最新的那条）。</summary>
        private static string LastWifiLocked()
        {
            for (int i = _signals.Count - 1; i >= 0; i--)
            {
                if (_signals[i].Type == SigWifi && !string.IsNullOrEmpty(_signals[i].App))
                    return _signals[i].App;
            }
            return string.Empty;
        }

        /// <summary>进入待判：记下起点，挂一个定时器到"睡觉阈值"后定段。</summary>
        private static void EnterIdlePending(long start, string wifi)
        {
            lock (_lock)
            {
                _idlePending = (start, wifi);
                long gen = ++_idleTimerGen;
                int delayMs = (int)Math.Max(1, TimelineSettings.SleepMinutes) * 60_000;

                _idleTimer?.Dispose();
                _idleTimer = new System.Threading.Timer(_ =>
                {
                    try { ResolveIdlePending(gen); } catch { }
                }, null, delayMs, System.Threading.Timeout.Infinite);
            }
        }

        /// <summary>定时器到点：待判还在 = 一直没被打断 = 睡觉，定成整块。</summary>
        private static void ResolveIdlePending(long gen)
        {
            (long Start, string Wifi)? pending;
            lock (_lock)
            {
                if (_idlePending is null || gen != _idleTimerGen) return;
                pending = _idlePending;
                _idlePending = null;
                _idleTimer = null;
            }
            long end = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (end - pending!.Value.Start >= TimelineSettings.MinSegmentMinutes * 60_000L)
                _ = CloseSegmentAsync(pending.Value.Start, end, "sleep_idle");
        }

        // ============================================================
        // 番茄钟暂停 / 恢复（PomodoroState 调；任意线程；不抛）
        // ============================================================

        /// <summary>收口当前段并暂停切段。番茄钟开始前调。</summary>
        public static void Pause()
        {
            long closedStart = -1, closedEnd = 0;

            lock (_lock)
            {
                if (_current is { } c)
                {
                    closedStart = c.Start;
                    closedEnd = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    _current = null;
                }
                _currentPurpose = string.Empty;
                ClearAppCandidateLocked();
                // R27：清掉待判睡觉 —— 番茄钟要开始了，这段不能再判成睡觉
                if (_idlePending is not null)
                {
                    if (closedStart < 0) closedStart = _idlePending.Value.Start;
                    closedEnd = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    _idlePending = null;
                    ++_idleTimerGen;
                    _idleTimer?.Dispose();
                    _idleTimer = null;
                }
                Paused = true;
            }

            if (closedStart >= 0)
            {
                _ = CloseSegmentAsync(closedStart, closedEnd, "pomodoro_pause");
            }
        }

        /// <summary>恢复切段。番茄钟结束后调（自然完成 / 手动停都算）。</summary>
        public static void Resume() => Paused = false;

        // ============================================================
        // 收口 → 特征提取 → 候选 → 合并/落库
        // ============================================================

        private static async Task CloseSegmentAsync(long start, long end, string boundarySignal)
        {
            var store = _store;
            if (store is null) return;

            try
            {
                int minSeg = TimelineSettings.MinSegmentMinutes;
                int minutes = (int)((end - start) / 60_000);
                if (minutes < minSeg) return;   // 太碎的段不值得一条记录

                // ---- 特征提取（锁内一次读完缓冲）----
                string app, motion, wifi;
                long firstActivity = -1;

                lock (_lock)
                {
                    app = _signals
                        .Where(s => s.Type == SigApp && s.At >= start && s.At <= end && !string.IsNullOrEmpty(s.App))
                        .GroupBy(s => s.App)
                        .OrderByDescending(g => g.Count())
                        .FirstOrDefault()?.Key ?? string.Empty;

                    // 运动众数：段内多数分钟处在哪种状态
                    motion = _signals
                        .Where(s => s.Type == SigMotion && s.At >= start && s.At <= end && !string.IsNullOrEmpty(s.App))
                        .GroupBy(s => s.App)
                        .OrderByDescending(g => g.Count())
                        .FirstOrDefault()?.Key ?? string.Empty;

                    // Wi-Fi 取段内最后一次上报（结束时连着哪个网络，比开始时有代表性）
                    wifi = _signals
                        .LastOrDefault(s => s.Type == SigWifi && s.At >= start && s.At <= end
                                            && !string.IsNullOrEmpty(s.App))?.App ?? string.Empty;

                    // 边界回溯：亮屏可能只是瞄一眼锁屏。段内第一次「解锁 / 前台应用」
                    // 才是真正开始用的证据 —— 起点（只对灭屏收口的段做，超时强切不回溯）。
                    if (boundarySignal == SigScreenOff)
                    {
                        long backtrackDeadline = end - minSeg * 60_000L;
                        var evidence = _signals
                            .Where(s => (s.Type == SigUnlock || s.Type == SigApp)
                                        && s.At > start && s.At <= backtrackDeadline)
                            .OrderBy(s => s.At)
                            .FirstOrDefault();
                        if (evidence is not null) firstActivity = evidence.At;
                    }
                }

                if (firstActivity > start)
                {
                    start = firstActivity;
                    minutes = (int)((end - start) / 60_000);
                    if (minutes < minSeg) return;   // 回溯后不足最短段，丢
                }

                // ---- 候选标签 ----
                string piece;
                if (TimelineSettings.UseNewRules)
                {
                    // R27 新规则：信号组合直接判大块，不再走 app 映射四级猜。
                    piece = PieceBySignals(start, end, boundarySignal, wifi, motion, app);
                }
                else
                {
                    // 旧规则：app 映射 → 先验 → 通勤兜底（回退开关）
                    piece = PieceForApp(app);
                    if (string.IsNullOrEmpty(piece))
                        piece = await PieceByPriorAsync(store, start, end, wifi, motion).ConfigureAwait(false);
                }

                // ---- 相邻合并：同候选标签 + 间隔 ≤ MergeGapMinutes → 扩老段而不是开新段 ----
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                await store.EnsureReadyAsync().ConfigureAwait(false);

                if (!string.IsNullOrEmpty(piece))
                {
                    int mergeGap = TimelineSettings.MergeGapMinutes;
                    var recent = await store
                        .GetByRangeAsync(end - (mergeGap + MaxSegmentMinutes) * 60_000L, end)
                        .ConfigureAwait(false);

                    var prior = recent
                        .Where(s => s.Status == 0
                                    && s.PieceCode == piece
                                    && start - s.EndedAt >= 0
                                    && start - s.EndedAt <= mergeGap * 60_000L)
                        .OrderByDescending(s => s.EndedAt)
                        .FirstOrDefault();

                    if (prior is not null)
                    {
                        prior.EndedAt = end;                     // 扩到本段结束
                        if (string.IsNullOrEmpty(prior.Motion)) prior.Motion = motion;
                        if (string.IsNullOrEmpty(prior.Wifi)) prior.Wifi = wifi;
                        if (string.IsNullOrEmpty(prior.SourceApp)) prior.SourceApp = app;
                        await store.UpdateAsync(prior).ConfigureAwait(false);
                        SegmentsChanged?.Invoke();
                        return;
                    }
                }

                await store.InsertAsync(new Data.LocalPendingSegment
                {
                    Id = Guid.NewGuid().ToString("N"),
                    StartedAt = start,
                    EndedAt = end,
                    PieceCode = piece,
                    SourceApp = app,
                    Motion = motion,
                    Wifi = wifi,
                    BoundarySignal = boundarySignal,
                    Status = 0,
                    CreatedAt = now,
                }).ConfigureAwait(false);

                // 过期清理：7 天前的待确认段没人理就物理删
                long cutoff = now - RetainMs;
                await store.ExecuteAsync(
                    "DELETE FROM pending_segments WHERE StartedAt < ? AND Status != 1", cutoff)
                    .ConfigureAwait(false);

                SegmentsChanged?.Invoke();
            }
            catch
            {
                // 吞掉，理由同上。
            }
        }

        /// <summary>
        /// R27 新规则：用信号组合直接判大块，不走 app 映射四级猜。
        ///
        /// 优先级：
        ///   1. 睡觉 —— 待判定时器定段（boundarySignal=sleep_idle），或段内家 Wi-Fi + 静止 + 够长
        ///   2. 通勤 —— 段内经历"断网 + 大幅移动"（过程判定，收口时连没连已知网都算）
        ///   3. 娱乐 —— app 映射命中的娱乐类（app 是娱乐的**证据**，不再是唯一依据）
        ///   4. 折腾 —— 排除法：其余够长的段（你在电脑前搞东西，手机静止落灰）
        /// </summary>
        private static string PieceBySignals(long start, long end, string boundary,
            string wifi, string motion, string app)
        {
            int minutes = (int)((end - start) / 60_000);

            // 1) 睡觉：待判定时器定下来的，或家 Wi-Fi + 静止 + 够长
            if (boundary == "sleep_idle") return "sleep";
            if (TimelineSettings.IsHome(wifi) && motion == "still"
                && minutes >= TimelineSettings.SleepMinutes) return "sleep";

            // 2) 通勤：过程判定 —— 段内有定位 moved 或大幅移动信号
            bool moved = false;
            lock (_lock)
            {
                moved = _signals.Any(s => s.At >= start && s.At <= end
                    && ((s.Type == SigLocation && s.App == "moved")
                        || (s.Type == SigMotion && s.App == "big")));
            }
            if (moved && minutes >= TimelineSettings.MinSegmentMinutes) return "commute";

            // 3) App 明确证据：娱乐、日常、赚钱都直接采用；未知才留空。
            string byApp = PieceForApp(app);
            if (!string.IsNullOrEmpty(byApp)) return byApp;

            // 4) 手机证据不足时不猜。人在电脑前、纸上学习等场景，
            //    手机根本看不见，强行兜底成「折腾」会污染统计。
            return string.Empty;
        }

        /// <summary>
        /// v0.5 先验候选：app 表认不出时的三级递补。
        /// 数据全部来自**人工确认过的段**（Status == 1）—— 每晚的确认在教它。
        /// </summary>
        private static async Task<string> PieceByPriorAsync(
            LocalRecordStore<Data.LocalPendingSegment> store,
            long start, long end, string wifi, string motion)
        {
            try
            {
                long since = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - PriorDays * 86_400_000L;
                var confirmed = (await store.GetByRangeAsync(since, long.MaxValue).ConfigureAwait(false))
                    .Where(s => s.Status == 1 && !string.IsNullOrEmpty(s.PieceCode))
                    .ToList();
                if (confirmed.Count == 0) return string.Empty;

                // ① 同 Wi-Fi 先验：「这个 Wi-Fi 下你常干什么」—— 在家/在公司的主要推理
                if (!string.IsNullOrEmpty(wifi))
                {
                    var sameWifi = confirmed.Where(s => s.Wifi == wifi).ToList();
                    if (sameWifi.Count >= PriorWifiMinCount)
                    {
                        var top = sameWifi.GroupBy(s => s.PieceCode)
                            .OrderByDescending(g => g.Count()).First();
                        if (top.Count() >= sameWifi.Count * PriorWifiMinRatio)
                        {
                            return top.Key;
                        }
                    }
                }

                // ② 同时段先验：「这个钟点你常干什么」（±1 小时桶）
                var hour = DateTimeOffset.FromUnixTimeMilliseconds(start).ToLocalTime().Hour;
                var sameHours = confirmed
                    .Where(s =>
                    {
                        int h = DateTimeOffset.FromUnixTimeMilliseconds(s.StartedAt).ToLocalTime().Hour;
                        int d = Math.Abs(h - hour);
                        d = d > 12 ? 24 - d : d;           // 时钟环绕：23 点和 0 点差 1 不是 23
                        return d <= 1;
                    })
                    .ToList();
                if (sameHours.Count >= PriorHourMinCount)
                {
                    var top = sameHours.GroupBy(s => s.PieceCode)
                        .OrderByDescending(g => g.Count()).First();
                    if (top.Count() >= sameHours.Count * PriorHourMinRatio)
                    {
                        return top.Key;
                    }
                }

                // ③ 通勤兜底：大幅移动 + 没连 Wi-Fi —— 手机在口袋里移动的场景
                if (motion == "big" && string.IsNullOrEmpty(wifi))
                {
                    return "commute";
                }

                return string.Empty;
            }
            catch
            {
                return string.Empty;   // 先验失败不致命：大不了留空等人挑
            }
        }

        // ============================================================
        // 应用 → 片 映射（高置信才收录，认不出就留给先验/人挑）
        // ============================================================

        /// <summary>
        /// 包名 → 片代号。刻意只收录**高置信**的映射：
        /// 短视频/游戏/音乐/视频 ≈ 娱乐，聊天/电商/支付/生活服务 ≈ 日常（陪人+家务的细证据），
        /// 办公套件 ≈ 赚钱。浏览器、系统应用、工具类一概不猜。
        ///
        /// 2026-11-30 六卡目的模型：这里存的是**细分证据 code**（people/chore），
        /// 显示层走 Pieces.Alias 归并成「日常」——库里存细、显示归大，
        /// 时间总览页钻取「日常」时还能按细 code 分出陪人/家务。
        /// 浏览器、系统应用、工具类一概不猜 —— 一个错的候选标签比一个空的更伤
        /// （空的自然被人挑，错的会被顺手点过去，污染 blocks 的统计口径）。
        /// </summary>
        private static readonly IReadOnlyDictionary<string, string> AppPieceMap =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                // 消耗：娱乐
                ["com.ss.android.ugc.aweme"]   = "entertain",   // 抖音
                ["com.smile.gifmaker"]         = "entertain",   // 快手
                ["tv.danmaku.bili"]            = "entertain",   // 哔哩哔哩
                ["com.tencent.qqlive"]         = "entertain",   // 腾讯视频
                ["com.qiyi.video"]             = "entertain",   // 爱奇艺
                ["com.netease.cloudmusic"]     = "entertain",   // 网易云音乐
                ["com.kuaishou.nebula"]        = "entertain",   // 快手极速版

                // 日常：聊天（细证据 code，显示归「日常」）
                ["com.tencent.mm"]             = "people",      // 微信
                ["com.tencent.mobileqq"]       = "people",      // QQ
                ["com.tencent.tim"]            = "people",      // TIM

                // 日常：电商 / 支付 / 生活服务（细证据 code，显示归「日常」）
                ["com.eg.android.AlipayGphone"] = "chore",      // 支付宝
                ["com.taobao.taobao"]           = "chore",      // 淘宝
                ["com.jingdong.app.mall"]       = "chore",      // 京东
                ["com.xunmeng.pinduoduo"]       = "chore",      // 拼多多

                // 赚钱：办公套件（手机上真用它干活的时候远多于刷它的时候）
                ["com.ss.android.lark"]         = "work",       // 飞书
            };

        /// <summary>包名 → 候选片代号。没收录的返回空串（留给先验/人挑）。</summary>
        public static string PieceForApp(string packageName)
        {
            if (string.IsNullOrEmpty(packageName)) return string.Empty;
            return AppPieceMap.TryGetValue(packageName, out var code) ? code : string.Empty;
        }
    }
}
