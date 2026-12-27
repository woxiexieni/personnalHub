using System.Globalization;
using PersonalHub.Client.Data;
using PersonalHub.Client.common.SysSet;

namespace PersonalHub.Client.Services
{
    /// <summary>
    /// 东八区自然日的工具（yyyy-MM-dd）。口径跟 Period 一致，不用本地时区 ——
    /// 否则改时区 / 出差会让"哪天打的卡"和日历对不上，而且两边都能自圆其说，极难排查。
    /// </summary>
    public static class TodoDays
    {
        public const string Fmt = "yyyy-MM-dd";

        public static string ToKey(DateTimeOffset instant)
            => Period.StartOfDay(instant).ToString(Fmt, CultureInfo.InvariantCulture);

        public static string ToKey(long unixMs)
            => ToKey(DateTimeOffset.FromUnixTimeMilliseconds(unixMs));

        public static string Today() => ToKey(DateTimeOffset.UtcNow);

        public static DateTimeOffset Parse(string key)
            => DateTimeOffset.ParseExact(key, Fmt, CultureInfo.InvariantCulture).ToOffset(Period.Cst);

        public static string AddDays(string key, int n) => Parse(key).AddDays(n).ToString(Fmt, CultureInfo.InvariantCulture);

        /// <summary>dayKey 是否落在 [start, end] 闭区间（字典序即可，格式固定 yyyy-MM-dd）。</summary>
        public static bool InRange(string dayKey, string start, string end)
            => string.CompareOrdinal(dayKey, start) >= 0 && string.CompareOrdinal(dayKey, end) <= 0;

        /// <summary>b - a 的天数。b 早于 a 时为负。</summary>
        public static int Diff(string a, string b)
            => (int)(Parse(b).Date - Parse(a).Date).TotalDays;

        /// <summary>UI 显示用："12月16日 周二"。</summary>
        public static string ToLabel(string key)
        {
            var d = Parse(key);
            return $"{d.Month}月{d.Day}日 周{"日一二三四五六"[((int)d.DayOfWeek) % 7]}";
        }
    }

    /// <summary>
    /// 截止紧急度四档（用户 2026-12-17 拍板）：全从 due_date 现算，不落库、不用手填。
    /// 逾期走日历的延期流程，不进一象限；今日截止才进一象限。
    /// </summary>
    public enum DueUrgency
    {
        Later,    // 🟢 3 天以后
        Soon,     // 🟡 1~3 天内
        Today,    // 🟠 今日截止
        Overdue,  // 🔴 逾期
    }

    /// <summary>一条"设了截止日期的待办"及其算出来的紧急度。渲染用组合，不落库。</summary>
    public sealed record DueReminder(
        LocalIdea Idea,
        string DueKey,        // 到期日 yyyy-MM-dd
        DueUrgency Urgency,
        int DaysLeft,         // 距到期天数：0=今天，-N=逾期N天，正数=还有N天
        string StatusText);   // "已逾期 3 天"/"今天截止"/"还有 2 天"/"还有 8 天"

    /// <summary>
    /// 日历待办页显示的一张卡：想法本体 + 规则 + 算出来的进度 / 状态。
    /// 不是数据库表，是渲染用的组合。
    /// </summary>
    public sealed class TodoCard
    {
        public LocalIdea Idea { get; init; } = new();
        public LocalTodoRule? Rule { get; init; }
        public string Text => Idea.Text;

        /// <summary>true=自定义重复（打卡）/ false=一次性待办。</summary>
        public bool IsRepeat => Rule is not null && Rule.RepeatMode == 1;

        /// <summary>true=目标小项（红束）/ false=普通待办（蓝束）。</summary>
        public bool IsGoalStep => Rule?.IsGoalStep ?? false;

        /// <summary>true=从四象限拖进Ⅰ带来的「今天做」（不是截止日 / 打卡规则）。</summary>
        public bool IsTodayPick { get; init; }

        /// <summary>一次性待办是否已落实（= idea.Done）。重复待办这个恒 false，看 Achieved。</summary>
        public bool Done => Idea.Done;

        /// <summary>
        /// 正在渲染的这一天是否已打卡（重复待办用）。
        /// 关键：按 build 时传入的 dayKey 判断，而不是系统今天 —— 否则打完今天的卡，
        /// 日历上点未来任意一天，那天的卡也会错误地显示"✓已打卡"。
        /// </summary>
        public bool CheckedOnDay { get; init; }

        /// <summary>这张卡渲染的是哪天（yyyy-MM-dd）。逾期天数按它算。</summary>
        public string CardDay { get; init; } = string.Empty;

        /// <summary>本轮是否已收口（达标结束 / 放弃）。收口后不再铺卡。</summary>
        public bool RetiredCard => Rule?.Retired ?? false;

        public int ProgressDone { get; init; }
        public int ProgressTarget { get; init; }

        /// <summary>本轮打卡明细文字，如 "16✓ 17✓ 18✓ 20✓ 21✓"。</summary>
        public string TodayChecksText { get; init; } = string.Empty;

        /// <summary>本轮已达标（打卡数 &gt;= 目标数），等待用户选"再来一轮/结束"。</summary>
        public bool Achieved => IsRepeat && ProgressTarget > 0 && ProgressDone >= ProgressTarget;

        /// <summary>窗口已过、本轮没达标、又没收口 → 逾期，停在"未处理"等 5 步法。</summary>
        public bool Overdue { get; init; }

        /// <summary>
        /// 逾期/延期天数：渲染日 减 到期日。一次性待办按 Deadline，重复待办按窗口末日。
        /// 0 = 没逾期。UI 上显示"延期 N 天"。
        /// </summary>
        public int OverdueDays { get; init; }

        /// <summary>到期日的短标签，如"12-13"。没设到期日则空。</summary>
        public string DueLabel { get; init; } = string.Empty;

        public string DayTime => Rule?.DayTime ?? string.Empty;
        public string Reward => Rule?.Reward ?? string.Empty;

        /// <summary>5 步法②缩小后的最小版正文（空=没缩过）。原意仍留在 Idea.Text。</summary>
        public string ShrunkText => Rule?.ShrunkText ?? string.Empty;
        public bool HasShrunk => !string.IsNullOrEmpty(ShrunkText);

        /// <summary>达标且设了奖励、但本轮还没点「领奖」——卡片上才出现领奖按钮。</summary>
        public bool RewardClaimable => Achieved
            && !string.IsNullOrEmpty(Reward)
            && Rule is not null && Rule.RewardClaimedRound < Rule.Round;

        /// <summary>本轮的奖已经领过了——显示"已领"，不再弹按钮。</summary>
        public bool RewardClaimed => IsRepeat
            && !string.IsNullOrEmpty(Reward)
            && Rule is not null && Rule.RewardClaimedRound >= Rule.Round;

        /// <summary>卡片副标题：一次性显示"已完成/待办"，重复显示"3/5 · 7天内"。</summary>
        public string StatusText
        {
            get
            {
                if (!IsRepeat)
                {
                    if (Done) return "已落实";
                    // 一次性待办过了截止日还没落实 → 明确报出"延期 N 天 · 原定 MM-dd"
                    if (OverdueDays > 0)
                        return $"延期 {OverdueDays} 天 · 原定 {DueLabel}";
                    return "待办";
                }
                if (Achieved) return $"{ProgressDone}/{ProgressTarget} · 已达标";
                if (Overdue) return $"{ProgressDone}/{ProgressTarget} · 逾期 {OverdueDays} 天";
                return $"{ProgressDone}/{ProgressTarget} · {Rule!.WindowDays}天内";
            }
        }
    }

    /// <summary>
    /// 日历/待办的核心逻辑（R32）。B 模板引擎就在这里：
    /// 数据库里一条重复规则 + 若干逐日打卡记录，日历渲染时临时算出"今天该铺哪些卡"。
    /// 不物化未来的卡 —— 改规则全局立即生效，"达标后接续"只改规则一行。
    /// </summary>
    public sealed class TodoService
    {
        private readonly LocalRecordStore<LocalIdea> _ideas;
        private readonly LocalRecordStore<LocalTodoRule> _rules;
        private readonly LocalRecordStore<LocalTodoCheckin> _checkins;
        private readonly RecordSyncService<LocalIdea> _ideaSync;

        public TodoService(
            LocalRecordStore<LocalIdea> ideas,
            LocalRecordStore<LocalTodoRule> rules,
            LocalRecordStore<LocalTodoCheckin> checkins,
            RecordSyncService<LocalIdea> ideaSync)
        {
            _ideas = ideas;
            _rules = rules;
            _checkins = checkins;
            _ideaSync = ideaSync;
        }

        // ============================================================
        // 规则读写（Rule.Id == IdeaId，一对一）
        // ============================================================

        public Task<LocalTodoRule?> GetRuleAsync(string ideaId) => _rules.FindAsync(ideaId);

        public async Task<List<LocalTodoRule>> GetAllRulesAsync()
        {
            var all = await _rules.GetAllAsync().ConfigureAwait(false);
            return all.Where(r => !r.Deleted).ToList();
        }

        /// <summary>新建或覆盖一条规则（Id == IdeaId）。本来就是一条，直接 Upsert。</summary>
        public async Task SaveRuleAsync(LocalTodoRule rule)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (rule.CreatedAt == 0) rule.CreatedAt = now;
            rule.UpdatedAt = now;
            await _rules.UpsertAsync(rule).ConfigureAwait(false);
        }

        public Task DeleteRuleAsync(string ideaId) => _rules.DeleteAsync(ideaId);

        /// <summary>一次性待办没有规则行也算合法（ Idea 自己就是待办），这里给个默认规则视图。</summary>
        public static LocalTodoRule DefaultRule(string ideaId, long createdAt) => new()
        {
            Id = ideaId,
            IdeaId = ideaId,
            RepeatMode = 0,
            Round = 1,
            RoundStart = TodoDays.ToKey(createdAt == 0 ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : createdAt),
            CreatedAt = createdAt,
        };

        // ============================================================
        // 打卡
        // ============================================================

        public async Task<List<LocalTodoCheckin>> GetCheckinsAsync(string ruleId, int round)
        {
            var all = await _checkins.GetAllAsync().ConfigureAwait(false);
            return all
                .Where(c => !c.Deleted && c.RuleId == ruleId && c.Round == round)
                .OrderBy(c => c.CheckDay)
                .ToList();
        }

        /// <summary>打卡一天。同一天重复点 = 取消（切换语义，跟四象限勾完成一致）。返回打卡后是否已勾。</summary>
        public async Task<bool> ToggleCheckInAsync(string ruleId, int round, string dayKey)
        {
            var all = await _checkins.GetAllAsync().ConfigureAwait(false);
            var existing = all.FirstOrDefault(c =>
                !c.Deleted && c.RuleId == ruleId && c.Round == round && c.CheckDay == dayKey);

            if (existing is not null)
            {
                await _checkins.DeleteAsync(existing.Id).ConfigureAwait(false);
                return false;
            }

            await _checkins.InsertAsync(new LocalTodoCheckin
            {
                Id = Guid.NewGuid().ToString("N"),
                RuleId = ruleId,
                Round = round,
                CheckDay = dayKey,
                CheckedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            }).ConfigureAwait(false);
            return true;
        }

        /// <summary>
        /// 今天已打卡的想法 id（只看 RepeatMode=1 的自定义重复待办）。
        /// 四象限用它显示"今日已打卡"，但**不改 idea.Done** —— 打卡是当天的事，不是永久落实。
        /// </summary>
        public async Task<HashSet<string>> GetCheckedTodayIdeaIdsAsync()
        {
            string today = TodoDays.Today();
            var rules = (await GetAllRulesAsync().ConfigureAwait(false))
                .Where(r => r.RepeatMode == 1).ToList();
            if (rules.Count == 0) return new HashSet<string>();

            var all = await _checkins.GetAllAsync().ConfigureAwait(false);
            var hits = all.Where(c => !c.Deleted && c.CheckDay == today)
                .Select(c => c.RuleId).ToHashSet();

            return rules.Where(r => hits.Contains(r.Id))
                .Select(r => r.IdeaId).ToHashSet();
        }

        /// <summary>本轮打卡数。不限制在窗口内 —— 逾期"立刻做"补的卡也算数。</summary>
        public async Task<int> ProgressAsync(string ruleId, int round)
        {
            var list = await GetCheckinsAsync(ruleId, round).ConfigureAwait(false);
            return list.Count;
        }

        /// <summary>本轮窗口最后一天（闭区间）。</summary>
        public static string WindowEnd(LocalTodoRule rule)
            => TodoDays.AddDays(rule.RoundStart, Math.Max(0, rule.WindowDays - 1));

        /// <summary>
        /// 这条规则某天该不该铺卡。
        /// R36（用户 2026-12-17 拍板"逾期项只显示今天 / 不再骚扰"）：删掉了旧版
        /// "一次性待办过了锚点就天天铺到今天"的逻辑 —— 那正是"一堆延期 N 天红卡"的根因。
        /// 现在：一次性待办只在它自己的那一天铺一次；设了截止日用截止日，没设就用录入日(RoundStart)。
        /// 逾期项从"今日待办"消失，改由"截止提醒"区集中呈现（走 5 步法），不再混进当天清单。
        /// 没设截止日的，连"截止提醒"也不进（DueKeyOf 返回空），只在四象限/库里找得到。
        /// </summary>
        public static bool IsDueOn(LocalTodoRule rule, string dayKey, bool done = false)
        {
            if (rule.Retired) return false;
            if (rule.RepeatMode == 0)
            {
                string anchor = rule.Deadline > 0 ? TodoDays.ToKey(rule.Deadline) : rule.RoundStart;
                return dayKey == anchor;   // 只在锚点当天铺一次，不再"延期铺到今天"
            }
            return TodoDays.InRange(dayKey, rule.RoundStart, WindowEnd(rule));
        }

        /// <summary>逐日打卡明细，供"哪几天完成"显示。</summary>
        public async Task<List<string>> CheckedDayKeysAsync(string ruleId, int round)
        {
            var list = await GetCheckinsAsync(ruleId, round).ConfigureAwait(false);
            return list.Select(c => c.CheckDay).ToList();
        }

        /// <summary>
        /// 四象限挪格：改想法的 Urgent/Important（跟独立四象限页同一套真值）。
        /// 日历页内嵌四象限与想法库四象限读的是同一批 LocalIdea，这里改完那边立刻同步。
        /// </summary>
        public async Task MoveToQuadrantAsync(string ideaId, bool urgent, bool important)
        {
            var idea = await _ideas.FindAsync(ideaId).ConfigureAwait(false);
            if (idea is null || (idea.Urgent == urgent && idea.Important == important)) return;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            idea.Urgent = urgent;
            idea.Important = important;
            idea.TodayPick = urgent && important ? TodoDays.Today() : string.Empty;
            idea.TouchedAt = now;
            idea.UpdatedAt = now;
            idea.Synced = false;
            await _ideas.UpdateAsync(idea).ConfigureAwait(false);
        }

        // ============================================================
        // 达标后的接续 / 5 步法
        // ============================================================

        /// <summary>
        /// 达标后"再来一轮"：Round+1、起始日挪到今天、清 Retired。
        /// 历史打卡按旧 Round 留着，进度从 0 重走 —— 这就是用户要的"改数据接续"，只改规则一行。
        /// </summary>
        public async Task ContinueRoundAsync(string ideaId)
        {
            var rule = await GetRuleAsync(ideaId).ConfigureAwait(false);
            if (rule is null) return;

            rule.Round += 1;
            rule.RoundStart = TodoDays.Today();
            rule.Retired = false;
            await SaveRuleAsync(rule).ConfigureAwait(false);
        }

        /// <summary>
        /// 达标后点「领奖」：把本轮记为已领。一轮最多一次，重复点不叠加。
        /// 这是代币经济里"兑换"那一步 —— 没点就一直停在可领状态，下次进来还在。
        /// </summary>
        public async Task<bool> ClaimRewardAsync(string ideaId)
        {
            var rule = await GetRuleAsync(ideaId).ConfigureAwait(false);
            if (rule is null || rule.RepeatMode != 1 || string.IsNullOrEmpty(rule.Reward)) return false;
            if (rule.RewardClaimedRound >= rule.Round) return false;
            rule.RewardClaimedRound = rule.Round;
            await SaveRuleAsync(rule).ConfigureAwait(false);
            return true;
        }

        /// <summary>达标后"结束这次"：收口 + 把想法标成已落实（四象限那边同步消失）。</summary>
        public async Task RetireAsDoneAsync(string ideaId)
        {
            await RetireAsync(ideaId).ConfigureAwait(false);
            await MarkIdeaDoneAsync(ideaId, true).ConfigureAwait(false);
        }

        /// <summary>5 步法⑤放弃：收口 + 作废想法（不删，留痕），四象限也不再显示。</summary>
        public async Task RetireAsVoidAsync(string ideaId)
        {
            await RetireAsync(ideaId).ConfigureAwait(false);
            var idea = await _ideas.FindAsync(ideaId).ConfigureAwait(false);
            if (idea is not null)
            {
                idea.IsVoided = true;
                idea.VoidedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                idea.UpdatedAt = idea.VoidedAt;
                await _ideas.UpdateAsync(idea).ConfigureAwait(false);
            }
        }

        private async Task RetireAsync(string ideaId)
        {
            var rule = await GetRuleAsync(ideaId).ConfigureAwait(false);
            if (rule is null) return;
            rule.Retired = true;
            await SaveRuleAsync(rule).ConfigureAwait(false);
        }

        /// <summary>
        /// 逾期 5 步法②「缩小」：存一个 60 分最小版正文，原 Idea.Text 不动。
        /// 下次这张卡显示最小版（更低的执行门槛），点落实仍是同一条想法 —— 不另起一条、不丢原意。
        /// </summary>
        public async Task ShrinkAsync(string ideaId, string minimalText)
        {
            var rule = await GetRuleAsync(ideaId).ConfigureAwait(false);
            if (rule is null)
            {
                var idea0 = await _ideas.FindAsync(ideaId).ConfigureAwait(false);
                if (idea0 is null) return;
                rule = DefaultRule(ideaId, idea0.CreatedAt);
            }
            rule.ShrunkText = minimalText.Trim();
            await SaveRuleAsync(rule).ConfigureAwait(false);
        }

        /// <summary>
        /// 逾期 5 步法③「拆分」：把"今天能做的第一小步"落成一条新的独立待办（一次性、落今天、进Ⅱ）。
        /// 轻量版不建父子关系 —— 项目现无父子任务模型，硬加会动 idea_links 同步链路。
        /// 原待办保留；小步做成后，用户自己回头处理原待办（缩小 / 落实 / 放弃）。
        /// </summary>
        public async Task<string> SplitOffStepAsync(string sourceIdeaId, string stepText)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string id = Guid.NewGuid().ToString("N");
            var step = new LocalIdea
            {
                Id = id,
                Text = stepText.Trim(),
                Kind = 3,
                PlanKind = 0,
                GoalId = string.Empty,
                Done = false,
                Urgent = false,
                Important = true,     // 拆出来的小步先落Ⅱ，跟普通新待办一致
                TouchedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
                Synced = false,
            };
            await _ideas.InsertAsync(step).ConfigureAwait(false);
            await SaveRuleAsync(new LocalTodoRule
            {
                Id = id,
                IdeaId = id,
                RepeatMode = 0,
                Round = 1,
                RoundStart = TodoDays.Today(),   // 落今天，且没设 Deadline → 只在今天显示一次
                CreatedAt = now,
                UpdatedAt = now,
            }).ConfigureAwait(false);
            _ = sourceIdeaId;   // 轻量版不建父子关系，参数留着以便日后升级
            return id;
        }

        /// <summary>
        /// 5 步法④「再给一次机会」（用户 2026-12-24 重新拍板，覆盖旧版"改期"口径）：
        /// · 一次性待办：直接把截止日改到 newDayKey。
        /// · 打卡类重复待办：不动 RoundStart / Round / 历史打卡（进度全保留），
        ///   只按「还差几次没完成」把截止日（窗口末日）往后延长，给足补齐的天数；
        ///   且只延不缩 —— 原截止日更晚就保持原样，绝不出现"一改反而提前"的怪事。
        /// </summary>
        public async Task RescheduleAsync(string ideaId, string newDayKey)
        {
            var rule = await GetRuleAsync(ideaId).ConfigureAwait(false);
            if (rule is null) return;
            if (rule.RepeatMode == 0)
            {
                var dayOffset = TodoDays.Parse(newDayKey);
                rule.Deadline = new DateTimeOffset(dayOffset.Year, dayOffset.Month, dayOffset.Day,
                    0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
            }
            else
            {
                int done = await ProgressAsync(rule.Id, rule.Round).ConfigureAwait(false);
                int left = Math.Max(1, rule.TargetDays - done);   // 还差几次，至少给 1 天
                // 从 newDayKey（"今天/明天/自选"）起留 left 天（含起点那天）
                string newEnd = TodoDays.AddDays(newDayKey, left - 1);
                string oldEnd = WindowEnd(rule);
                // 只延不缩：原窗口末日更晚就保留，绝不把截止日往回拽
                if (string.CompareOrdinal(oldEnd, newEnd) > 0) newEnd = oldEnd;
                // 只拉长窗口天数，RoundStart 不动 → 历史打卡日期、证据链全部原样
                rule.WindowDays = Math.Max(1, TodoDays.Diff(rule.RoundStart, newEnd) + 1);
            }
            rule.Retired = false;
            await SaveRuleAsync(rule).ConfigureAwait(false);
        }

        /// <summary>
        /// 5 步法①立刻做 / 一次性待办落实：唯一写回 LocalIdea.Done 的出口，两个视图都读它。
        ///
        /// R46：以前这里忘了标脏，日历勾完本地 Done=1 但 Synced 还是 true ——
        /// 服务端/另一台设备收不到，甚至恢复时会被服务端旧版本盖回去（四象限就不勾了）。
        /// 与 QuadrantPage / IdeaListPage 的落实动作对齐：标脏 + 触发一次同步。
        /// </summary>
        public async Task MarkIdeaDoneAsync(string ideaId, bool done)
        {
            var idea = await _ideas.FindAsync(ideaId).ConfigureAwait(false);
            if (idea is null) return;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            idea.Done = done;
            idea.DoneAt = done ? now : 0;
            idea.TouchedAt = now;
            idea.UpdatedAt = now;
            idea.Synced = false;
            await _ideas.UpdateAsync(idea).ConfigureAwait(false);
            _ = _ideaSync.SyncAsync();
        }

        /// <summary>
        /// 升级后一次性把"当前Ⅰ象限"补上「今天做」标记（用户 2026-12-18 拍板）。
        /// 只跑一次：否则以后新拖进Ⅰ的项会被误当成"上次升级时的存量"。
        /// 空库时不落标记位，等 StartupRestore 把服务端数据拉回来后再补。
        /// </summary>
        public async Task MigrateQuadrantTodayPickOnceAsync()
        {
            const string key = SysConfigParam.Keys.QuadrantTodayPickSeeded;
            if (SysConfigParam.Get<bool>(key, false)) return;

            try
            {
                string today = TodoDays.Today();
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var targets = (await _ideas.GetAllAsync().ConfigureAwait(false))
                    .Where(i => !i.Deleted && !i.IsVoided && i.Kind == 3 && i.PlanKind == 0
                                && i.Urgent && i.Important && i.TodayPick != today)
                    .ToList();

                foreach (var idea in targets)
                {
                    idea.TodayPick = today;
                    idea.UpdatedAt = now;
                    idea.Synced = false;
                    await _ideas.UpdateAsync(idea).ConfigureAwait(false);
                }
                SysConfigParam.Set(key, true);
            }
            catch
            {
                // 升级迁移失败不挡启动；下次启动还会重试（标记位没落）。
            }
        }

        /// <summary>「今天做」只在当天、且仍留在Ⅰ象限才算数。</summary>
        private static bool TodayPickOn(LocalIdea idea, string dayKey)
            => idea.Kind == 3 && idea.PlanKind == 0 && idea.Urgent && idea.Important
               && idea.TodayPick.Length > 0
               && idea.TodayPick.Length == dayKey.Length
               && string.Equals(idea.TodayPick, dayKey, StringComparison.Ordinal);

        // ============================================================
        // 渲染：按天 / 按状态组装 TodoCard
        // ============================================================

        /// <summary>某自然日该显示的所有待办卡（日历下滑列表用它）。</summary>
        public async Task<List<TodoCard>> GetCardsForDayAsync(string dayKey)
        {
            var (ideas, rules, checkins) = await LoadAllAsync().ConfigureAwait(false);
            var result = new List<TodoCard>();

            foreach (var idea in ideas.Values)
            {
                bool picked = TodayPickOn(idea, dayKey);

                // R45：拖进Ⅰ = 明确说"今天做"。这是独立的显式入口，不走 todo_rules；
                // 没有规则行的想法仍不自动成为待办，只有这条标记例外。
                if (!rules.TryGetValue(idea.Id, out var rule))
                {
                    if (picked) result.Add(BuildTodayPickCard(idea, dayKey));
                    continue;
                }
                if (!IsDueOn(rule, dayKey, idea.Done))
                {
                    if (picked) result.Add(BuildTodayPickCard(idea, dayKey));
                    continue;
                }
                result.Add(BuildCard(idea, rule, checkins, dayKey, picked));
            }

            return result
                .OrderBy(c => c.IsRepeat ? 1 : 0)          // 普通待办在前，打卡在后
                .ThenBy(c => string.IsNullOrEmpty(c.DayTime) ? "99:99" : c.DayTime, StringComparer.Ordinal)
                .ThenByDescending(c => c.Idea.CreatedAt)
                .ToList();
        }

        /// <summary>"未处理"：逾期没达标、又没收口的重复待办（5 步法入口）。</summary>
        public async Task<List<TodoCard>> GetOverdueCardsAsync()
        {
            var (ideas, rules, checkins) = await LoadAllAsync().ConfigureAwait(false);
            string today = TodoDays.Today();
            var result = new List<TodoCard>();

            foreach (var idea in ideas.Values)
            {
                if (!rules.TryGetValue(idea.Id, out var rule) || rule.RepeatMode != 1) continue;
                var list = checkins.TryGetValue((idea.Id, rule.Round), out var c) ? c : new List<LocalTodoCheckin>();
                int done = list.Count;
                bool achieved = rule.TargetDays > 0 && done >= rule.TargetDays;
                bool overdue = !rule.Retired && !achieved &&
                               string.CompareOrdinal(WindowEnd(rule), today) < 0;
                if (!overdue) continue;
                result.Add(BuildCard(idea, rule, checkins, today));
            }

            return result.OrderBy(c => WindowEnd(c.Rule!)).ToList();
        }

        /// <summary>日历打点：某天有没有"还没落实"的待办（有就画小点）。</summary>
        public async Task<HashSet<string>> GetPendingDaysAsync(string fromKey, string toKey)
        {
            var (ideas, rules, checkins) = await LoadAllAsync().ConfigureAwait(false);
            var days = new HashSet<string>();

            foreach (var idea in ideas.Values)
            {
                // R45：「今天做」也打点，否则拖进Ⅰ后日历上看不出哪天多了这事。
                if (!idea.Done && TodayPickOn(idea, idea.TodayPick)
                    && TodoDays.InRange(idea.TodayPick, fromKey, toKey))
                    days.Add(idea.TodayPick);

                // 同上：没规则行的只是想法，不是待办 —— 不在日历上打点。
                if (!rules.TryGetValue(idea.Id, out var r)) continue;

                if (!r.Retired && r.RepeatMode == 0 && !idea.Done)
                {
                    string anchor = r.Deadline > 0 ? TodoDays.ToKey(r.Deadline) : r.RoundStart;
                    if (TodoDays.InRange(anchor, fromKey, toKey)) days.Add(anchor);
                    continue;
                }

                if (r.RepeatMode == 1 && !r.Retired)
                {
                    var list = checkins.TryGetValue((idea.Id, r.Round), out var c) ? c : new List<LocalTodoCheckin>();
                    bool achieved = r.TargetDays > 0 && list.Count >= r.TargetDays;
                    if (achieved) continue;
                    string start = string.CompareOrdinal(r.RoundStart, fromKey) > 0 ? r.RoundStart : fromKey;
                    string end = string.CompareOrdinal(WindowEnd(r), toKey) < 0 ? WindowEnd(r) : toKey;
                    for (string d = start; string.CompareOrdinal(d, end) <= 0; d = TodoDays.AddDays(d, 1))
                        days.Add(d);
                }
            }

            return days;
        }

        // ============================================================
        // 截止紧急度（R34，用户 2026-12-17 拍板）
        // 全从 due_date 现算，不落库。四象限「今日截止自动进一象限」和日历「截止提醒区」
        // 共用这一套口径，避免两处各算一遍又对不上。
        // ============================================================

        /// <summary>
        /// 一条规则/想法的到期日（yyyy-MM-dd）。口径跟 IsDueOn / BuildCard 完全一致：
        /// 一次性 = Deadline&gt;0 用它，否则退回 RoundStart 锚点（"选今天"时 Deadline 存的是 0）；
        /// 重复 = 窗口末日。没设到期日（锚点也空）返回空串。
        /// </summary>
        public static string DueKeyOf(LocalTodoRule rule, LocalIdea idea)
        {
            if (rule.RepeatMode == 0)
            {
                // 只认用户显式设的截止日。录入日(RoundStart)/创建日不是截止日——
                // 否则没设日期的待办会全被当成"逾期"塞进截止提醒区（用户 2026-12-17 报的堆积）。
                if (rule.Deadline > 0) return TodoDays.ToKey(rule.Deadline);
                return string.Empty;
            }
            return WindowEnd(rule);
        }

        /// <summary>按到期日算四档 + 文案。daysLeft = dueKey - 今天（负数=逾期）。</summary>
        public static (DueUrgency Urgency, int DaysLeft, string StatusText) EvaluateDue(string dueKey, string today)
        {
            int daysLeft = TodoDays.Diff(today, dueKey);
            var urgency = daysLeft < 0 ? DueUrgency.Overdue
                : daysLeft == 0 ? DueUrgency.Today
                : daysLeft <= 3 ? DueUrgency.Soon
                : DueUrgency.Later;
            string status = daysLeft < 0 ? $"已逾期 {-daysLeft} 天"
                : daysLeft == 0 ? "今天截止"
                : $"还有 {daysLeft} 天";
            return (urgency, daysLeft, status);
        }

        /// <summary>
        /// 所有"设了截止日期、还没收口、还没落实"的待办，按紧急度从高到低。
        /// 供日历页「截止提醒」区用。逾期也返回（红色，走延期流程），今日截止也返回。
        /// 注意：一次性待办即使没显式设 Deadline，也有 RoundStart 锚点 —— 那本来就是它的到期日。
        /// </summary>
        public async Task<List<DueReminder>> GetDueRemindersAsync()
        {
            var (ideas, rules, checkins) = await LoadAllAsync().ConfigureAwait(false);
            string today = TodoDays.Today();
            var result = new List<DueReminder>();

            foreach (var idea in ideas.Values)
            {
                if (idea.Done) continue;
                // 没规则行的不是待办（想法库里的计划行动），不该出现在"截止提醒"里。
                if (!rules.TryGetValue(idea.Id, out var r)) continue;
                if (r.Retired) continue;

                // 打卡类本轮已达标 → 从截止提醒消失（用户 2026-12-24：完成了就不该再倒计时）
                // 达标后卡片仍留在当日待办区，走"再来一轮 / 结束这次 / 放弃"，与截止提醒分工明确。
                if (r.RepeatMode == 1 && r.TargetDays > 0)
                {
                    int done = checkins.TryGetValue((r.Id, r.Round), out var list) ? list.Count : 0;
                    if (done >= r.TargetDays) continue;
                }

                string due = DueKeyOf(r, idea);
                if (string.IsNullOrEmpty(due)) continue;

                var (urgency, daysLeft, status) = EvaluateDue(due, today);
                result.Add(new DueReminder(idea, due, urgency, daysLeft, status));
            }

            // 逾期→今日→临近→远期；同档内到期日近的在前
            return result
                .OrderByDescending(x => (int)x.Urgency)
                .ThenBy(x => x.DueKey, StringComparer.Ordinal)
                .ThenByDescending(x => x.Idea.CreatedAt)
                .ToList();
        }

        /// <summary>
        /// 今日截止的待办 id（仅 Urgency=Today）—— 四象限页据此把它们强制归到第一象限。
        /// 逾期的不在这里（走它自己的延期/5 步法流程）。
        /// </summary>
        public async Task<HashSet<string>> GetTodayDueIdsAsync()
        {
            var reminders = await GetDueRemindersAsync().ConfigureAwait(false);
            return reminders
                .Where(x => x.Urgency == DueUrgency.Today)
                .Select(x => x.Idea.Id)
                .ToHashSet();
        }

        /// <summary>全部待办（录入页库列表 / "已落实"用）。</summary>
        public async Task<List<TodoCard>> GetAllCardsAsync(bool includeDone = false)
        {
            var (ideas, rules, checkins) = await LoadAllAsync().ConfigureAwait(false);
            string today = TodoDays.Today();
            var result = new List<TodoCard>();

            foreach (var idea in ideas.Values)
            {
                bool picked = TodayPickOn(idea, today);
                if (!rules.TryGetValue(idea.Id, out var rule))
                {
                    if (picked) result.Add(BuildTodayPickCard(idea, today));
                    continue;
                }
                if (!includeDone && idea.Done && rule.RepeatMode == 1) continue;
                result.Add(BuildCard(idea, rule, checkins, today, picked));
            }

            return result.OrderByDescending(c => c.Idea.CreatedAt).ToList();
        }

        /// <summary>按想法 id 取一张卡（详情页用；按今天算进度/逾期）。找不到返回 null。</summary>
        public async Task<TodoCard?> GetCardAsync(string ideaId)
        {
            var (ideas, rules, checkins) = await LoadAllAsync().ConfigureAwait(false);
            if (!ideas.TryGetValue(ideaId, out var idea)) return null;
            string today = TodoDays.Today();
            rules.TryGetValue(ideaId, out var rule);
            var r = rule ?? DefaultRule(idea.Id, idea.CreatedAt);
            return BuildCard(idea, r, checkins, today, TodayPickOn(idea, today));
        }

        /// <summary>
        /// 象限拖进Ⅰ的「今天做」卡：没有规则行、不是打卡，按一次性待办渲染。
        /// Rule 留空，UI 的重复分支走不进去；落实仍走 MarkIdeaDoneAsync。
        /// </summary>
        private static TodoCard BuildTodayPickCard(LocalIdea idea, string dayKey) => new()
        {
            Idea = idea,
            Rule = null,
            IsTodayPick = true,
            CardDay = dayKey,
        };

        private static TodoCard BuildCard(
            LocalIdea idea,
            LocalTodoRule rule,
            Dictionary<(string, int), List<LocalTodoCheckin>> checkins,
            string dayKey,
            bool todayPick = false)
        {
            var list = checkins.TryGetValue((idea.Id, rule.Round), out var c) ? c : new List<LocalTodoCheckin>();
            int done = list.Count;
            bool achieved = rule.RepeatMode == 1 && rule.TargetDays > 0 && done >= rule.TargetDays;

            // 修复"打完今天，未来每一天都显示已打卡"：打卡状态按正在渲染的这一天算，
            // 不是拿系统今天去套所有日期。
            bool checkedOnDay = list.Any(x => x.CheckDay == dayKey);

            // 逾期 / 延期天数：一次性按截止锚点，重复按窗口末日；都按 dayKey 算。
            bool overdue = false;
            int overdueDays = 0;
            string dueLabel = string.Empty;
            if (rule.RepeatMode == 0)
            {
                // 没设截止日（Deadline=0）的，一律不算逾期、不显示"延期 N 天·原定"——
                // 录入日(RoundStart)只是"那天铺一次卡"的锚点，不是用户给的承诺，不该拿来计逾期。
                if (rule.Deadline > 0)
                {
                    string anchor = TodoDays.ToKey(rule.Deadline);
                    dueLabel = TodoDays.Parse(anchor).ToString("MM-dd");
                    if (!idea.Done && string.CompareOrdinal(anchor, dayKey) < 0)
                    {
                        overdue = true;
                        overdueDays = TodoDays.Diff(anchor, dayKey);
                    }
                }
            }
            else
            {
                string windowEnd = WindowEnd(rule);
                dueLabel = TodoDays.Parse(windowEnd).ToString("MM-dd");
                if (!rule.Retired && !achieved && string.CompareOrdinal(windowEnd, dayKey) < 0)
                {
                    overdue = true;
                    overdueDays = TodoDays.Diff(windowEnd, dayKey);
                }
            }

            // "16✓ 17✓ 18✓"：哪几天打了卡，一眼可见 —— 进度条背后的证据
            string checksText = rule.RepeatMode == 1 && list.Count > 0
                ? string.Join("  ", list.Select(x =>
                    $"{TodoDays.Parse(x.CheckDay).Month}/{TodoDays.Parse(x.CheckDay).Day}✓"))
                : string.Empty;

            return new TodoCard
            {
                Idea = idea,
                Rule = rule,
                IsTodayPick = todayPick,
                CheckedOnDay = checkedOnDay,
                CardDay = dayKey,
                Overdue = overdue,
                OverdueDays = overdueDays,
                DueLabel = dueLabel,
                ProgressDone = done,
                ProgressTarget = rule.RepeatMode == 1 ? rule.TargetDays : 0,
                TodayChecksText = checksText,
            };
        }

        private async Task<(Dictionary<string, LocalIdea> Ideas,
                            Dictionary<string, LocalTodoRule> Rules,
                            Dictionary<(string, int), List<LocalTodoCheckin>> Checkins)> LoadAllAsync()
        {
            var ideaList = await _ideas.GetAllAsync().ConfigureAwait(false);
            var ruleList = await GetAllRulesAsync().ConfigureAwait(false);
            var checkinList = (await _checkins.GetAllAsync().ConfigureAwait(false)).Where(c => !c.Deleted);

            var ideas = ideaList
                .Where(i => !i.Deleted && !i.IsVoided && i.Kind == 3 && i.PlanKind == 0)
                .ToDictionary(i => i.Id);

            var rules = ruleList.ToDictionary(r => r.IdeaId);

            var checkins = checkinList
                .GroupBy(c => (c.RuleId, c.Round))
                .ToDictionary(g => g.Key, g => g.ToList());

            return (ideas, rules, checkins);
        }
    }
}
