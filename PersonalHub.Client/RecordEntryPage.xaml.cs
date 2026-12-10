using PersonalHub.Client.Data;
using PersonalHub.Client.Services;

namespace PersonalHub.Client
{
    /// <summary>
    /// 账单录入页（离线优先）。
    ///
    /// 数据流（三条，别混）：
    ///   1. 保存 → 只写本地 SQLite（Synced=false）→ 界面立刻刷新，不等网络；
    ///   2. 今日总额 → 先本地 SQL 算（0ms、含未同步），再用服务端 GetTodaySummary 覆盖校正；
    ///   3. 同步 → 上传待同步（含删除墓碑）→ 拉 30 天镜像 → 清理超窗口副本。
    ///
    /// 编辑窗口的规则（需求 v1.0 第 4.4 节）：
    ///   **今天（含已同步）可以改/删；昨天及更早只读，去电脑端改。**
    ///   判定"今天"用固定 UTC+8，不用设备时区。
    /// </summary>
    public partial class RecordEntryPage : ContentPage
    {
        /// <summary>支付方式仍是固定列表（不在本轮改造范围）。</summary>
        private static readonly string[] PayMethods = { "微信", "支付宝", "现金", "银行卡" };

        private static readonly Color PendingColor = Color.FromArgb("#D97706");
        private static readonly Color SyncedColor = Color.FromArgb("#8A8A8E");
        private static readonly Color ChipBg = Color.FromArgb("#F1EFE8");
        private static readonly Color ChipText = Color.FromArgb("#2C2C2A");
        private static readonly Color ChipActiveBg = Color.FromArgb("#185FA5");

        private readonly LocalRecordStore<LocalRecord> _store;
        private readonly RecordSyncService<LocalRecord> _sync;
        private readonly LocalCacheService _cache;
        private readonly LocalRecordStore<LocalPendingPay> _pending;   // R12 自动记账待确认
        private readonly LocalRecordStore<LocalWalletProbe> _probes;   // R15 钱包通知排查

        private IReadOnlyList<CategoryDto> _categories = Array.Empty<CategoryDto>();
        private bool _categoriesLoaded;

        private int _direction;          // 0 支出 / 1 收入
        private int _selectedCategoryId;
        private string? _editingId;      // 非空 = 正在修改这条今日记录

        public RecordEntryPage(
            LocalRecordStore<LocalRecord> store,
            RecordSyncService<LocalRecord> sync,
            LocalCacheService cache,
            LocalRecordStore<LocalPendingPay> pending,
            LocalRecordStore<LocalWalletProbe> probes)
        {
            InitializeComponent();
            _store = store;
            _sync = sync;
            _cache = cache;
            _pending = pending;
            _probes = probes;

            PayPicker.ItemsSource = PayMethods.ToList();
            PayPicker.SelectedIndex = 0;

            ResetTimeToNow();
            ApplyDirectionStyle();
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();

            // R12：监听服务落了新流水会发事件（后台线程），要在主线程刷新卡片
            PaymentCapture.CandidateCaptured += OnCandidateCaptured;

            // 1) 分类：先用兜底渲染（离线也能记），拿到服务端的再重建
            if (!_categoriesLoaded)
            {
                _categories = LocalCacheService.FallbackCategories;
                BuildCategoryChips();
            }

            // 2) 今日总额：本地即时值（不等网络）
            await RefreshTodayAsync();

            // 3) 拿服务端分类 + 今日校正值（失败就保持本地值）
            await LoadCategoriesAsync();
            await RefreshTodayFromServerAsync();
            await RefreshTodayListAsync();

            // 4) 待确认流水卡（仅 Android）
            await RefreshPendingPanelAsync();

            // 5) 后台把待同步传上去，再对齐 30 天镜像
            _ = SyncInBackgroundAsync();
        }

        protected override void OnDisappearing()
        {
            base.OnDisappearing();
            PaymentCapture.CandidateCaptured -= OnCandidateCaptured;
        }

        // ============================================================
        // R12 自动记账：待确认流水卡（仅 Android）
        // ============================================================

        private void OnCandidateCaptured()
        {
            // 事件从监听服务的后台线程发出，UI 操作必须回主线程
            MainThread.BeginInvokeOnMainThread(() => _ = RefreshPendingPanelAsync());
        }

        /// <summary>
        /// 刷新顶部区域：未授权给"去开启"引导卡；已授权给待确认流水卡（最多 3 张）。
        /// Windows 目标整块编译为空 —— 监听服务和权限都是 Android 独有的。
        /// </summary>
        private async Task RefreshPendingPanelAsync()
        {
            await Task.CompletedTask;   // Windows 目标下整段为空（监听与权限都是 Android 独有的）
#if ANDROID
            PendingPanel.Children.Clear();

            if (!PaymentListenerHelper.IsListening())
            {
                PendingPanel.Children.Add(BuildGrantCard());
                return;
            }

            PaymentListenerHelper.EnsureConnected();
            PendingPanel.Children.Add(BuildListenerStatusCard());

            long minAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 48 * 3_600_000L;
            var pending = (await _pending.GetAllAsync())
                .Where(p => p.Status == 0 && p.NotifiedAt >= minAt)
                .OrderByDescending(p => p.NotifiedAt)
                .Take(3)
                .ToList();

            foreach (var p in pending)
            {
                PendingPanel.Children.Add(BuildPendingCard(p));
            }

            // 没有待确认流水时，把最近收到的钱包通知原文摆出来（最多 3 条）：
            // 自动记账抓不到时，人第一句话总是"是不是我的问题" ——
            // 这几行就是答案：通知根本没来 / 来了但没认出来 / 认出来了但还没确认。
            if (pending.Count == 0)
            {
                var probes = (await _probes.GetAllAsync())
                    .OrderByDescending(x => x.NotifiedAt)
                    .Take(3)
                    .ToList();

                PendingPanel.Children.Add(BuildProbeCard(probes));
            }
#endif
        }

#if ANDROID
        private View BuildGrantCard()
        {
            var label = new Label
            {
                Text = "自动记账未开启。开启后，支付宝/微信的支付通知会自动抓成待确认流水，金额不用再手输。",
                FontSize = 12,
                LineBreakMode = LineBreakMode.WordWrap,
                TextColor = Color.FromArgb("#78766E"),
            };

            var btn = new Button
            {
                Text = "去开启",
                FontSize = 12,
                HeightRequest = 32,
                Padding = new Thickness(12, 0),
                HorizontalOptions = LayoutOptions.Start,
            };
            btn.Clicked += (_, _) => PaymentListenerHelper.OpenListenerSettings();

            var stack = new VerticalStackLayout { Spacing = 8 };
            stack.Children.Add(label);
            stack.Children.Add(btn);

            return new Border
            {
                Stroke = Color.FromArgb("#E3E0D8"),
                StrokeThickness = 1,
                Padding = new Thickness(12, 10),
                Content = stack,
            };
        }

        /// <summary>
        /// 始终显示的监听健康状态：权限、真实连接、最近通知。
        /// 权限开着但服务没连上时，不再等到“6 小时没有钱包通知”才提示。
        /// </summary>
        private View BuildListenerStatusCard()
        {
            bool connected = PaymentListenerHelper.ServiceConnected;
            long lastAny = PaymentCapture.LastNotificationAt;
            long lastWallet = PaymentCapture.LastWalletNotificationAt;

            string lastAnyText = lastAny > 0
                ? Period.ToLocalTime(lastAny).ToString("MM-dd HH:mm")
                : "进程启动后还没观测到";
            string lastWalletText = lastWallet > 0
                ? Period.ToLocalTime(lastWallet).ToString("MM-dd HH:mm")
                : "还没有";

            var stack = new VerticalStackLayout { Spacing = 4 };
            stack.Children.Add(new Label
            {
                Text = connected ? "自动记账监听：已连接" : "自动记账监听：未连接，正在自动重连",
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb(connected ? "#3B6D11" : "#A32D2D"),
            });
            stack.Children.Add(new Label
            {
                Text = $"最近任意通知：{lastAnyText} · 最近钱包通知：{lastWalletText}",
                FontSize = 11,
                TextColor = Color.FromArgb("#78766E"),
                LineBreakMode = LineBreakMode.WordWrap,
            });

            if (!connected)
            {
                stack.Children.Add(new Label
                {
                    Text = "通知使用权开着但监听服务未连接时，前台服务每 5 分钟检查，JobScheduler 每 15 分钟兜底重绑。",
                    FontSize = 11,
                    TextColor = Color.FromArgb("#78766E"),
                    LineBreakMode = LineBreakMode.WordWrap,
                });
            }

            var rebind = new Button
            {
                Text = connected ? "重新检查连接" : "立即重新连接",
                FontSize = 11,
                HeightRequest = 30,
                Padding = new Thickness(10, 0),
                BackgroundColor = Color.FromArgb("#F1EFE8"),
                TextColor = Color.FromArgb("#5F5E5A"),
                HorizontalOptions = LayoutOptions.Start,
            };
            rebind.Clicked += async (_, _) =>
            {
                PaymentListenerHelper.EnsureConnected(force: true);
                await DisplayAlert("已请求重绑",
                    "等 2~3 秒后回来看看。没有恢复的话，检查通知使用权和电池优化。", "好");
                await RefreshPendingPanelAsync();
            };
            stack.Children.Add(rebind);

            return new Border
            {
                Stroke = Color.FromArgb("#E3E0D8"),
                StrokeThickness = 1,
                Padding = new Thickness(12, 10),
                Content = stack,
            };
        }

        /// <summary>
        /// 排查卡：最近收到的钱包通知（原文）。没有待确认流水时才出现。
        ///
        /// 它回答的是"到底卡在哪一步"，而不是再给一个要处理的列表：
        ///   空列表  → 通知根本没来（碰一碰这类支付本来就可能不发通知，谁也抓不到）
        ///   没认出来 → 通知来了但文案没见过，点「认这条」当场教一次，下次自动认
        ///   已识别但还没确认 → 上面那张卡应该已经出现了，这里只是兜底
        ///
        /// R28：探针表里只剩「疑似支付」的通知（PaymentCapture.ShouldProbe 已把
        /// 聊天消息挡在外面），所以红色「没认出来」是真的漏认，不再是假警报。
        /// 标题也一起显示 —— 以前标题/正文二选一，金额只写在标题时完全看不出来。
        /// </summary>
        private View BuildProbeCard(List<LocalWalletProbe> probes)
        {
            var stack = new VerticalStackLayout { Spacing = 4 };

            stack.Children.Add(new Label
            {
                Text = "自动记账 · 最近收到的钱包通知",
                FontSize = 12,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#5F5E5A"),
            });

            if (probes.Count == 0)
            {
                stack.Children.Add(new Label
                {
                    Text = "没收到过支付宝/微信的通知。有些支付（比如支付宝「碰一碰」）"
                         + "支付成功只弹页面、不发通知 —— 这种谁也抓不到，只能手记。",
                    FontSize = 11,
                    LineBreakMode = LineBreakMode.WordWrap,
                    TextColor = Color.FromArgb("#78766E"),
                });

                return WrapProbeCard(stack);
            }

            foreach (var p in probes)
            {
                string src = p.Source == "alipay" ? "支付宝" : "微信";
                string time = Period.ToLocalTime(p.NotifiedAt).ToString("MM-dd HH:mm");

                stack.Children.Add(new Label
                {
                    Text = $"{time} · {src} · " + (p.Parsed ? "已识别" : "没认出来"),
                    FontSize = 11,
                    TextColor = p.Parsed
                        ? Color.FromArgb("#3B6D11")
                        : Color.FromArgb("#A32D2D"),
                });

                string raw = string.IsNullOrWhiteSpace(p.Title)
                    ? p.Text
                    : string.IsNullOrWhiteSpace(p.Text) ? p.Title : $"{p.Title}｜{p.Text}";
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    stack.Children.Add(new Label
                    {
                        Text = raw,
                        FontSize = 10,
                        MaxLines = 2,
                        LineBreakMode = LineBreakMode.TailTruncation,
                        TextColor = Color.FromArgb("#9A9891"),
                    });
                }

                if (!p.Parsed)
                {
                    var admit = new Button
                    {
                        Text = "认这条 ›",
                        FontSize = 11,
                        HeightRequest = 28,
                        Padding = new Thickness(10, 0),
                        CornerRadius = 8,
                        BackgroundColor = Color.FromArgb("#F1EFE8"),
                        TextColor = Color.FromArgb("#5F5E5A"),
                        HorizontalOptions = LayoutOptions.Start,
                        Margin = new Thickness(0, 2, 0, 6),
                    };
                    var probe = p;   // 闭包捕获：不赌手势 sender / CommandParameter 的版本差异
                    admit.Clicked += async (_, _) => await OnProbeAdmitAsync(probe);
                    stack.Children.Add(admit);
                }
            }

            return WrapProbeCard(stack);
        }

        /// <summary>
        /// R28「认这条」：金额挖出来 → 补一条待确认流水 → 从原文学规则。
        /// 不新造确认表单：金额/方向/分类本来就在「记一笔」预填后由本人核对。
        /// 只有原文里出现两个以上金额时才多问一句（"领6元话费券"这种营销尾巴）。
        /// </summary>
        private async Task OnProbeAdmitAsync(LocalWalletProbe p)
        {
            string full = PaymentRules.Join(p.Title, p.Text);
            var amounts = PaymentRules.ExtractAmounts(full);
            if (amounts.Count == 0)
            {
                await DisplayAlert("这条没有金额",
                    "规则只学带金额的通知，这笔先手记吧。", "好");
                return;
            }

            int idx = 0;
            if (amounts.Count > 1)
            {
                var choices = amounts.Select((a, i) => $"{i + 1}｜{a:F2} 元").ToArray();
                string picked = await DisplayActionSheet(
                    "这笔是哪个金额？", "取消", null, choices);
                if (picked == "取消") return;

                int sep = picked.IndexOf('｜');
                if (sep <= 0 || !int.TryParse(picked.Substring(0, sep), out idx)) return;
                idx -= 1;
                if (idx < 0 || idx >= amounts.Count) return;
            }

            int direction = PaymentRules.GuessDirection(full);
            bool ok = await PaymentCapture.AdmitAsync(
                p.Package, p.Title, p.Text, amounts[idx], direction, idx);
            if (!ok)
            {
                await DisplayAlert("没记上", "本地账本暂时写不进去，稍后再点一次。", "好");
                return;
            }

            StatusLabel.Text = $"已认这条（¥{amounts[idx]:F2}），下次同种通知会自动认";
            await RefreshPendingPanelAsync();
        }

        private static View WrapProbeCard(View content) => new Border
        {
            Stroke = Color.FromArgb("#E3E0D8"),
            StrokeThickness = 1,
            Padding = new Thickness(12, 10),
            Content = content,
        };

        private View BuildPendingCard(LocalPendingPay p)
        {
            string srcName = p.Source == "alipay" ? "支付宝" : "微信";
            string dirText = p.Direction == 1 ? "收入" : "支出";
            string timeText = Period.ToLocalTime(p.NotifiedAt).ToString("MM-dd HH:mm");

            var info = new VerticalStackLayout { Spacing = 2 };
            info.Children.Add(new Label
            {
                Text = $"{dirText} ¥{p.Amount:F2} · {srcName}",
                FontSize = 14,
                FontAttributes = FontAttributes.Bold,
            });
            info.Children.Add(new Label
            {
                Text = $"{timeText} · 来自支付通知",
                FontSize = 11,
                TextColor = Color.FromArgb("#78766E"),
            });

            var confirm = new Button
            {
                Text = "记一笔",
                FontSize = 12,
                HeightRequest = 32,
                Padding = new Thickness(10, 0),
                CornerRadius = 8,
                CommandParameter = p.Id,
            };
            confirm.Clicked += OnPendingConfirmClicked;

            var ignore = new Button
            {
                Text = "忽略",
                FontSize = 12,
                HeightRequest = 32,
                Padding = new Thickness(10, 0),
                CornerRadius = 8,
                BackgroundColor = Colors.Transparent,
                TextColor = Color.FromArgb("#78766E"),
                CommandParameter = p.Id,
            };
            ignore.Clicked += OnPendingIgnoreClicked;

            var btns = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
            btns.Children.Add(confirm);
            btns.Children.Add(ignore);

            var grid = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                },
                ColumnSpacing = 8,
            };
            grid.Add(info, 0);
            grid.Add(btns, 1);

            return new Border
            {
                Stroke = Color.FromArgb("#E3E0D8"),
                StrokeThickness = 1,
                Padding = new Thickness(12, 8),
                Content = grid,
            };
        }

        /// <summary>「记一笔」：消耗这条待确认 + 把金额/方向/时间/支付方式预填进表单，用户核对分类后点保存。</summary>
        private async void OnPendingConfirmClicked(object? sender, EventArgs e)
        {
            if (sender is not Button b || b.CommandParameter is not string id) return;

            var p = await _pending.FindAsync(id);
            if (p is null || p.Status != 0)
            {
                await RefreshPendingPanelAsync();
                return;
            }

            p.Status = 1;   // 已用：消耗掉，不再出现在卡片里
            await _pending.UpdateAsync(p);

            // 预填表单（方向、金额、时间、支付方式；分类留给用户核对 —— 分类是账本的骨架，机器猜错代价大）
            _direction = p.Direction;
            _selectedCategoryId = 0;
            ApplyDirectionStyle();
            BuildCategoryChips();

            AmountEntry.Text = p.Amount.ToString("F2");
            PayPicker.SelectedItem = p.Source == "alipay" ? "支付宝" : "微信";

            var local = Period.ToLocalTime(p.NotifiedAt);
            DatePicker.Date = local.Date;
            TimePicker.Time = local.TimeOfDay;

            StatusLabel.Text = "已按通知填好金额，核对分类后点保存";
            await RefreshPendingPanelAsync();
        }

        private async void OnPendingIgnoreClicked(object? sender, EventArgs e)
        {
            if (sender is not Button b || b.CommandParameter is not string id) return;

            var p = await _pending.FindAsync(id);
            if (p is null) return;

            p.Status = 2;   // 已忽略
            await _pending.UpdateAsync(p);

            StatusLabel.Text = "已忽略这条流水";
            await RefreshPendingPanelAsync();
        }
#endif
        // ↑ #if ANDROID 结束：待确认卡的渲染与两个处理器都是 Android 独有的（Windows 上没有监听服务）

        // ============================================================
        // 分类
        // ============================================================

        private async Task LoadCategoriesAsync()
        {
            var list = await _cache.GetCategoriesAsync();
            if (list.Count == 0) return;

            // 内容没变就不重建（重建会让已选中的高亮闪一下）
            bool changed = list.Count != _categories.Count ||
                           list.Where(c => c.Enabled).Select(c => c.Id)
                               .Except(_categories.Where(c => c.Enabled).Select(c => c.Id)).Any();

            _categories = list;
            _categoriesLoaded = true;

            if (changed || CategoryChips.Children.Count == 0)
            {
                BuildCategoryChips();
            }
        }

        private void BuildCategoryChips()
        {
            CategoryChips.Children.Clear();

            var items = _categories
                .Where(c => c.Enabled && c.Direction == _direction)
                .OrderBy(c => c.SortOrder)
                .ThenBy(c => c.Id)
                .ToList();

            // 当前选中的分类不在这个方向里了（比如刚从支出切到收入）→ 默认选第一个
            if (items.Count > 0 && items.All(c => c.Id != _selectedCategoryId))
            {
                _selectedCategoryId = items[0].Id;
            }

            foreach (var c in items)
            {
                var btn = new Button
                {
                    Text = c.Name,
                    FontSize = 13,
                    HeightRequest = 36,
                    Padding = new Thickness(14, 0),
                    CornerRadius = 18,
                    Margin = new Thickness(0, 0, 8, 8),
                    CommandParameter = c.Id,
                    BackgroundColor = c.Id == _selectedCategoryId ? ChipActiveBg : ChipBg,
                    TextColor = c.Id == _selectedCategoryId ? Colors.White : ChipText,
                };
                btn.Clicked += OnCategoryChipClicked;
                CategoryChips.Children.Add(btn);
            }
        }

        private void OnCategoryChipClicked(object? sender, EventArgs e)
        {
            if (sender is Button b && b.CommandParameter is int id)
            {
                _selectedCategoryId = id;
                StyleChips();
            }
        }

        private void StyleChips()
        {
            foreach (var child in CategoryChips.Children)
            {
                if (child is not Button b || b.CommandParameter is not int id) continue;

                bool active = id == _selectedCategoryId;
                b.BackgroundColor = active ? ChipActiveBg : ChipBg;
                b.TextColor = active ? Colors.White : ChipText;
            }
        }

        // ============================================================
        // 支出 / 收入
        // ============================================================

        private void OnExpenseTabClicked(object sender, EventArgs e) => SwitchDirection(0);

        private void OnIncomeTabClicked(object sender, EventArgs e) => SwitchDirection(1);

        private void SwitchDirection(int direction)
        {
            if (_direction == direction) return;

            _direction = direction;
            _selectedCategoryId = 0;      // 强制回落到该方向的第一个分类
            ApplyDirectionStyle();
            BuildCategoryChips();
        }

        private void ApplyDirectionStyle()
        {
            bool expense = _direction == 0;

            ExpenseTabBtn.BackgroundColor = expense ? ChipActiveBg : ChipBg;
            ExpenseTabBtn.TextColor = expense ? Colors.White : ChipText;
            IncomeTabBtn.BackgroundColor = expense ? ChipBg : ChipActiveBg;
            IncomeTabBtn.TextColor = expense ? ChipText : Colors.White;
        }

        // ============================================================
        // 今日总额
        // ============================================================

        /// <summary>
        /// 本地即时值。**这一步不等网络** —— 记完一笔要立刻看到数字变了，
        /// 否则"记了没反应"会让人再记一次（然后账就重了）。
        /// </summary>
        private async Task RefreshTodayAsync()
        {
            var (from, to) = Period.Today();

            long expense = await _store.SumExpenseCentsAsync(from, to);
            long income = await _store.SumIncomeCentsAsync(from, to);
            int count = await _store.CountExpenseAsync(from, to);
            int pending = await _store.CountPendingAsync(from, to);

            RenderToday(expense, income, count, pending);
        }

        /// <summary>服务端校正值：补上电脑端补录 / 另一台设备刚记的，直接覆盖，不弹窗。</summary>
        private async Task RefreshTodayFromServerAsync()
        {
            var server = await _cache.GetTodaySummaryAsync();
            if (server is null) return;

            var (_, to) = Period.Today();
            int pending = await _store.CountPendingAsync(Period.Today().From, to);

            RenderToday(server.ExpenseCents, server.IncomeCents, server.ExpenseCount, pending);
        }

        private void RenderToday(long expenseCents, long incomeCents, int count, int pending)
        {
            TodayTotalLabel.Text = Money(expenseCents);
            TodaySubLabel.Text = pending > 0
                ? $"{count} 笔 · {pending} 笔待同步"
                : $"{count} 笔 · 已全部同步";

            TodayIncomeLabel.Text = "收入 " + Money(incomeCents);
            SyncStateLabel.Text = "今天 " + DateTimeOffset.UtcNow.ToOffset(Period.Cst).ToString("MM-dd");
        }

        private static string Money(long cents) => "¥ " + (cents / 100.0).ToString("F2");

        // ============================================================
        // 今日列表
        // ============================================================

        private async Task RefreshTodayListAsync()
        {
            var (from, to) = Period.Today();
            var records = await _store.GetByRangeAsync(from, to);

            var rows = records.Select(r => new RecordRow
            {
                Id = r.Id,
                Title = BuildTitle(r),
                Time = Period.ToLocalTime(r.SpentAt).ToString("HH:mm"),
                Amount = (r.Direction == 1 ? "+ " : "") + Money((long)Math.Round(r.Amount * 100)),
                SyncText = r.Synced ? "已同步" : "待同步",
                SyncColor = r.Synced ? SyncedColor : PendingColor,
                // 只有"今天"能改；判定用固定 UTC+8，与服务端一致
                CanEdit = Period.IsToday(r.SpentAt),
            }).ToList();

            TodayList.ItemsSource = rows;
        }

        private string BuildTitle(LocalRecord r)
        {
            var cat = _categories.FirstOrDefault(c => c.Id == r.CategoryId);
            string catName = cat is null ? $"分类{r.CategoryId}" : cat.Name;

            var parts = new List<string> { catName };
            if (!string.IsNullOrWhiteSpace(r.PayMethod)) parts.Add(r.PayMethod);
            if (!string.IsNullOrWhiteSpace(r.Note)) parts.Add(r.Note);

            return string.Join(" · ", parts);
        }

        // ============================================================
        // 保存 / 修改
        // ============================================================

        private async void OnSaveClicked(object sender, EventArgs e)
        {
            if (!TryParseAmount(out double amount))
            {
                StatusLabel.Text = "金额需大于 0，且最多两位小数";
                return;
            }

            if (_selectedCategoryId <= 0)
            {
                StatusLabel.Text = "请先选择一个分类";
                return;
            }

            SaveBtn.IsEnabled = false;
            try
            {
                long spentAtMs = BuildSpentAtMs();
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

                if (_editingId is not null)
                {
                    var existing = await _store.FindAsync(_editingId);
                    if (existing is null)
                    {
                        ExitEditMode();
                        StatusLabel.Text = "这条记录已经不在了，请刷新后重试";
                        return;
                    }

                    existing.Amount = amount;
                    existing.CategoryId = _selectedCategoryId;
                    existing.Direction = _direction;
                    existing.Note = NoteEntry.Text ?? string.Empty;
                    existing.SpentAt = spentAtMs;
                    existing.PayMethod = PayPicker.SelectedItem as string ?? string.Empty;
                    existing.UpdatedAt = now;
                    existing.Synced = false;      // 改了就要重新上传

                    await _store.UpdateAsync(existing);
                    StatusLabel.Text = "已修改，正在上传……";
                }
                else
                {
                    var record = new LocalRecord
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Amount = amount,
                        CategoryId = _selectedCategoryId,
                        Direction = _direction,
                        Note = NoteEntry.Text ?? string.Empty,
                        SpentAt = spentAtMs,
                        PayMethod = PayPicker.SelectedItem as string ?? string.Empty,
                        CreatedAt = now,
                        UpdatedAt = now,
                        Deleted = false,
                        Synced = false,
                        SyncedAt = 0,
                    };

                    await _store.InsertAsync(record);
                    StatusLabel.Text = "已保存到本地，正在上传……";
                }

                ExitEditMode();
                ResetForm();

                await RefreshTodayAsync();
                await RefreshTodayListAsync();

                _ = SyncInBackgroundAsync();
            }
            catch (Exception ex)
            {
                StatusLabel.Text = "保存失败：" + ex.Message;
            }
            finally
            {
                SaveBtn.IsEnabled = true;
            }
        }

        private bool TryParseAmount(out double amount)
        {
            amount = 0;
            var text = (AmountEntry.Text ?? string.Empty).Trim();
            if (!double.TryParse(text, out amount)) return false;
            if (amount <= 0) return false;

            // 与本地库的取整规则对齐：多于两位小数会被静默改数，不如在这里拦住
            double scaled = amount * 100;
            return Math.Abs(scaled - Math.Round(scaled)) < 1e-6;
        }

        /// <summary>日期 + 时间 → Unix 毫秒。这里按设备本地时区换算"这一刻"，归属天由服务端/Period 决定。</summary>
        private long BuildSpentAtMs()
        {
            var local = DateTime.SpecifyKind(DatePicker.Date.Date + TimePicker.Time, DateTimeKind.Unspecified);
            return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)).ToUnixTimeMilliseconds();
        }

        private async void OnEditRowClicked(object? sender, EventArgs e)
        {
            if (sender is not Button b || b.CommandParameter is not string id) return;

            var row = await _store.FindAsync(id);
            if (row is null) return;

            if (!Period.IsToday(row.SpentAt))
            {
                StatusLabel.Text = "只有今天的记录可以在手机上修改，更早的记录请到电脑端改";
                return;
            }

            _editingId = row.Id;
            _direction = row.Direction;
            _selectedCategoryId = row.CategoryId;

            ApplyDirectionStyle();
            BuildCategoryChips();

            AmountEntry.Text = row.Amount.ToString("F2");
            NoteEntry.Text = row.Note;
            PayPicker.SelectedItem = PayMethods.Contains(row.PayMethod) ? row.PayMethod : PayMethods[0];

            var local = Period.ToLocalTime(row.SpentAt);
            DatePicker.Date = local.Date;
            TimePicker.Time = local.TimeOfDay;

            SaveBtn.Text = "保存修改";
            CancelEditBtn.IsVisible = true;
            StatusLabel.Text = "正在修改这条记录";
        }

        private void OnCancelEditClicked(object sender, EventArgs e)
        {
            ExitEditMode();
            ResetForm();
            StatusLabel.Text = "已取消修改";
        }

        private void ExitEditMode()
        {
            _editingId = null;
            SaveBtn.Text = "保存";
            CancelEditBtn.IsVisible = false;
        }

        private void ResetForm()
        {
            AmountEntry.Text = string.Empty;
            NoteEntry.Text = string.Empty;
            ResetTimeToNow();
        }

        private void ResetTimeToNow()
        {
            var now = DateTime.Now;
            DatePicker.Date = now.Date;
            TimePicker.Time = now.TimeOfDay;
        }

        // ============================================================
        // 删除
        // ============================================================

        private async void OnDeleteRowClicked(object? sender, EventArgs e)
        {
            if (sender is not Button b || b.CommandParameter is not string id) return;

            var row = await _store.FindAsync(id);
            if (row is null) return;

            if (!Period.IsToday(row.SpentAt))
            {
                StatusLabel.Text = "只有今天的记录可以在手机上删除，更早的记录请到电脑端删";
                return;
            }

            bool ok = await DisplayAlert("删除这条记录？",
                $"{BuildTitle(row)}　{Money((long)Math.Round(row.Amount * 100))}",
                "删除", "取消");
            if (!ok) return;

            if (row.Synced)
            {
                // 已同步：留一个墓碑，让服务端也删掉。直接本地删会被下次镜像同步拉回来。
                row.Deleted = true;
                row.Synced = false;
                row.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                await _store.UpdateAsync(row);
                StatusLabel.Text = "已删除，正在同步到服务端……";
            }
            else
            {
                // 从没同步过：服务端根本没有它，本地物理删掉最干净
                await _store.DeleteAsync(row.Id);
                StatusLabel.Text = "已删除（这条尚未上传，本地直接移除）";
            }

            await RefreshTodayAsync();
            await RefreshTodayListAsync();

            _ = SyncInBackgroundAsync();
        }

        // ============================================================
        // 同步
        // ============================================================

        private async void OnSyncClicked(object sender, EventArgs e)
        {
            SyncBtn.IsEnabled = false;
            StatusLabel.Text = "正在同步……";
            try
            {
                var result = await _sync.SyncAsync();
                var mirror = await _cache.MirrorAsync();

                StatusLabel.Text = result.Message + "；" + mirror.Message;

                await RefreshTodayAsync();
                await RefreshTodayFromServerAsync();
                await RefreshTodayListAsync();
            }
            catch (Exception ex)
            {
                StatusLabel.Text = "同步失败：" + ex.Message;
            }
            finally
            {
                SyncBtn.IsEnabled = true;
            }
        }

        /// <summary>
        /// 后台静默：先上传待同步，再对齐 30 天镜像。
        ///
        /// 顺序不能反 —— 先镜像会把"本地刚改、还没上传"的行当成过期数据吗？
        /// 不会（Synced=false 的行永远保留），但先上传能让镜像立刻看到刚传上去的记录，
        /// 少一次"本地有、服务端没有"的中间状态。
        /// </summary>
        private async Task SyncInBackgroundAsync()
        {
            try
            {
                await _sync.SyncAsync();
                await _cache.MirrorAsync();

                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    await RefreshTodayAsync();
                    await RefreshTodayListAsync();
                });
            }
            catch
            {
                // 后台失败不弹错：保持"待同步"状态，等下次进页面 / 网络恢复再试。
            }
        }
    }

    /// <summary>今日账单列表的展示行（只用于界面绑定）。</summary>
    public class RecordRow
    {
        public string Id { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Time { get; set; } = string.Empty;
        public string Amount { get; set; } = string.Empty;
        public string SyncText { get; set; } = string.Empty;
        public Color SyncColor { get; set; } = Colors.Transparent;
        public bool CanEdit { get; set; }
    }
}
