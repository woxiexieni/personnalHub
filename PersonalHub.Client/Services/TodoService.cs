using System.Globalization;
using PersonalHub.Client.Data;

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

        /// <summary>一次性待办是否已落实（= idea.Done）。重复待办这个恒 false，看 Achieved。</summary>
        public bool Done => Idea.Done;

        /// <summary>今天是否已打卡（重复待办用）。打卡永远是"今天"这个动作，与选中的日历日期无关。</summary>
        public bool CheckedToday { get; init; }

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

        public string DayTime => Rule?.DayTime ?? string.Empty;
        public string Reward => Rule?.Reward ?? string.Empty;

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
                if (!IsRepeat) return Done ? "已落实" : "待办";
                if (Achieved) return $"{ProgressDone}/{ProgressTarget} · 已达标";
                if (Overdue) return $"{ProgressDone}/{ProgressTarget} · 已逾期";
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

        public TodoService(
            LocalRecordStore<LocalIdea> ideas,
            LocalRecordStore<LocalTodoRule> rules,
            LocalRecordStore<LocalTodoCheckin> checkins)
        {
            _ideas = ideas;
            _rules = rules;
            _checkins = checkins;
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

        /// <summary>本轮打卡数。不限制在窗口内 —— 逾期"立刻做"补的卡也算数。</summary>
        public async Task<int> ProgressAsync(string ruleId, int round)
        {
            var list = await GetCheckinsAsync(ruleId, round).ConfigureAwait(false);
            return list.Count;
        }

        /// <summary>本轮窗口最后一天（闭区间）。</summary>
        public static string WindowEnd(LocalTodoRule rule)
            => TodoDays.AddDays(rule.RoundStart, Math.Max(0, rule.WindowDays - 1));

        /// <summary>这条规则某天该不该铺卡。</summary>
        public static bool IsDueOn(LocalTodoRule rule, string dayKey)
        {
            if (rule.Retired) return false;
            if (rule.RepeatMode == 0)
            {
                // 一次性：有截止日就铺在截止日，否则铺在创建日（今天记的今天就该干）
                string anchor = rule.Deadline > 0 ? TodoDays.ToKey(rule.Deadline) : rule.RoundStart;
                return dayKey == anchor;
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

        /// <summary>5 步法④改期：把本轮窗口起始日挪到新日期，进度保留（打过的卡还算）。</summary>
        public async Task RescheduleAsync(string ideaId, string newStartDay)
        {
            var rule = await GetRuleAsync(ideaId).ConfigureAwait(false);
            if (rule is null) return;
            rule.RoundStart = newStartDay;
            rule.Retired = false;
            await SaveRuleAsync(rule).ConfigureAwait(false);
        }

        /// <summary>5 步法①立刻做 / 一次性待办落实：唯一写回 LocalIdea.Done 的出口，两个视图都读它。</summary>
        public async Task MarkIdeaDoneAsync(string ideaId, bool done)
        {
            var idea = await _ideas.FindAsync(ideaId).ConfigureAwait(false);
            if (idea is null) return;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            idea.Done = done;
            idea.DoneAt = done ? now : 0;
            idea.TouchedAt = now;
            idea.UpdatedAt = now;
            await _ideas.UpdateAsync(idea).ConfigureAwait(false);
        }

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
                rules.TryGetValue(idea.Id, out var rule);
                var r = rule ?? DefaultRule(idea.Id, idea.CreatedAt);
                if (!IsDueOn(r, dayKey)) continue;
                result.Add(BuildCard(idea, r, checkins, dayKey));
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
                rules.TryGetValue(idea.Id, out var rule);
                var r = rule ?? DefaultRule(idea.Id, idea.CreatedAt);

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

        /// <summary>全部待办（录入页库列表 / "已落实"用）。</summary>
        public async Task<List<TodoCard>> GetAllCardsAsync(bool includeDone = false)
        {
            var (ideas, rules, checkins) = await LoadAllAsync().ConfigureAwait(false);
            string today = TodoDays.Today();
            var result = new List<TodoCard>();

            foreach (var idea in ideas.Values)
            {
                if (!includeDone && idea.Done && (ruleIsRepeat(rules, idea.Id))) continue;
                rules.TryGetValue(idea.Id, out var rule);
                var r = rule ?? DefaultRule(idea.Id, idea.CreatedAt);
                result.Add(BuildCard(idea, r, checkins, today));
            }

            return result.OrderByDescending(c => c.Idea.CreatedAt).ToList();
        }

        private static bool ruleIsRepeat(Dictionary<string, LocalTodoRule> rules, string ideaId)
            => rules.TryGetValue(ideaId, out var r) && r.RepeatMode == 1;

        private static TodoCard BuildCard(
            LocalIdea idea,
            LocalTodoRule rule,
            Dictionary<(string, int), List<LocalTodoCheckin>> checkins,
            string dayKey)
        {
            var list = checkins.TryGetValue((idea.Id, rule.Round), out var c) ? c : new List<LocalTodoCheckin>();
            int done = list.Count;
            string today = TodoDays.Today();
            bool checkedToday = list.Any(x => x.CheckDay == today);
            bool achieved = rule.RepeatMode == 1 && rule.TargetDays > 0 && done >= rule.TargetDays;
            bool overdue = rule.RepeatMode == 1 && !rule.Retired && !achieved &&
                           string.CompareOrdinal(WindowEnd(rule), dayKey) < 0;

            // "16✓ 17✓ 18✓"：哪几天打了卡，一眼可见 —— 进度条背后的证据
            string checksText = rule.RepeatMode == 1 && list.Count > 0
                ? string.Join("  ", list.Select(x =>
                    $"{TodoDays.Parse(x.CheckDay).Month}/{TodoDays.Parse(x.CheckDay).Day}✓"))
                : string.Empty;

            return new TodoCard
            {
                Idea = idea,
                Rule = rule,
                CheckedToday = checkedToday,
                ProgressDone = done,
                ProgressTarget = rule.RepeatMode == 1 ? rule.TargetDays : 0,
                Overdue = overdue,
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
