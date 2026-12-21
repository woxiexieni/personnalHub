using System.Globalization;
using Plugin.LocalNotification;
using PersonalHub.Client.Data;

namespace PersonalHub.Client.Services
{
    /// <summary>
    /// 待办提醒（R46）：把每条待办的提醒时刻排成系统级本地通知。
    /// 系统级 = Android AlarmManager / iOS 本地通知 —— App 退了、被杀了照样到点弹通知 + 振动。
    ///
    /// 时刻口径：
    ///   一次性待办：锚点日（有截止日用截止日，否则录入日）+ DayTime（没填默认 09:00）。
    ///   重复待办：从 RoundStart 到窗口末日，每天同一个 DayTime，只排未来 30 天。
    ///   提醒偏移来自 rule.ReminderMinutes（"0,15,60" = 发生时 / 15分钟前 / 1小时前）。
    /// 只排未来时刻；过去的直接跳过（不会补发一堆过期通知）。
    /// </summary>
    public sealed class TodoReminderService
    {
        public const string ChannelId = "todo_reminder";
        private const string DefaultDayTime = "09:00";
        private const int MaxDaysAhead = 30;

        private readonly INotificationService _notify;
        private readonly TodoService _todos;

        public TodoReminderService(INotificationService notify, TodoService todos)
        {
            _notify = notify;
            _todos = todos;
        }

        /// <summary>解析提醒偏移分钟列表（去重、排序、只留 0~40320 即 28 天内）。</summary>
        public static List<int> ParseMinutes(string? raw)
        {
            var result = new List<int>();
            if (string.IsNullOrWhiteSpace(raw)) return result;
            foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(part.Trim(), out int m) && m >= 0 && m <= 40320 && !result.Contains(m))
                    result.Add(m);
            }
            result.Sort();
            return result;
        }

        public static string FormatMinutes(int m) => m switch
        {
            0 => "待办发生时",
            < 60 => $"{m} 分钟前",
            < 1440 => $"{m / 60} 小时前",
            _ => $"{m / 1440} 天前",
        };

        /// <summary>重排一条待办的所有提醒：先取消旧的，再按当前规则排未来时刻。</summary>
        public async Task RescheduleAsync(string ideaId, CancellationToken ct = default)
        {
            var rule = await _todos.GetRuleAsync(ideaId).ConfigureAwait(false);
            if (rule is null || rule.Deleted || rule.Retired)
            {
                await CancelAsync(ideaId).ConfigureAwait(false);
                return;
            }
            var offsets = ParseMinutes(rule.ReminderMinutes);
            if (offsets.Count == 0)
            {
                await CancelAsync(ideaId).ConfigureAwait(false);
                return;
            }

            // 先取消这条待办的旧通知（ID 段固定，重排 = 幂等）
            CancelByIdSegment(NumericId(ideaId));

            string time = string.IsNullOrWhiteSpace(rule.DayTime) ? DefaultDayTime : rule.DayTime;
            if (!TryParseTime(time, out int hh, out int mm)) { hh = 9; mm = 0; }

            var card = await _todos.GetCardAsync(ideaId).ConfigureAwait(false);
            string title = card?.Text ?? "待办提醒";
            if (title.Length > 24) title = title.Substring(0, 24) + "…";

            int dayCount = rule.RepeatMode == 1
                ? Math.Min(MaxDaysAhead, Math.Max(0, TodoDays.Diff(rule.RoundStart, TodoService.WindowEnd(rule)) + 1))
                : 1;

            DateTime nowLocal = DateTime.Now;
            int baseId = NumericId(ideaId);
            for (int d = 0; d < dayCount; d++)
            {
                string day = TodoDays.AddDays(rule.RoundStart, d);
                // 一次性待办：只锚点那天（有截止日按截止日）
                if (rule.RepeatMode == 0)
                {
                    day = rule.Deadline > 0 ? TodoDays.ToKey(rule.Deadline) : rule.RoundStart;
                }
                DateTime dayDate = TodoDays.Parse(day).DateTime.Date;
                DateTime occur = dayDate.AddHours(hh).AddMinutes(mm);
                for (int o = 0; o < offsets.Count; o++)
                {
                    DateTime fire = occur.AddMinutes(-offsets[o]);
                    if (fire <= nowLocal) continue; // 只排未来
                    var request = new NotificationRequest
                    {
                        NotificationId = baseId + d * 64 + o,
                        Title = title,
                        Description = $"{FormatMinutes(offsets[o])} · 别忘了这件事",
                        ReturningData = ideaId,
                        Schedule = new NotificationRequestSchedule { NotifyTime = fire },
                    };
#if ANDROID
                    request.Android.ChannelId = ChannelId;
                    request.Android.LaunchAppWhenTapped = true;
#endif
                    await _notify.Show(request).ConfigureAwait(false);
                }
                if (rule.RepeatMode == 0) break; // 一次性只排一天
            }
        }

        /// <summary>取消一条待办的全部通知（重排前 / 完成 / 删除时）。</summary>
        public async Task CancelAsync(string ideaId, CancellationToken ct = default)
        {
            CancelByIdSegment(NumericId(ideaId));
            await Task.CompletedTask;
        }

        private void CancelByIdSegment(int baseId)
        {
            // ID 段：baseId .. baseId+511（30天*16偏移 足够覆盖）。取消不存在的 ID 是安全的 no-op。
            var ids = new int[512];
            for (int i = 0; i < ids.Length; i++) ids[i] = baseId + i;
            _notify.Cancel(ids);
        }

        /// <summary>稳定 hash（.NET 字符串 GetHashCode 每次进程随机，不能用于通知 ID）。</summary>
        private static int NumericId(string s)
        {
            const uint FNV = 16777619;
            uint h = 2166136261;
            foreach (char c in s)
            {
                h ^= c;
                h *= FNV;
            }
            // 收敛到 1_000_000 ~ 9_999_999，留足 +511 段空间且为正
            return 1_000_000 + (int)(h % 8_000_000);
        }

        private static bool TryParseTime(string s, out int hh, out int mm)
        {
            hh = mm = 0;
            var p = s.Split(':');
            return p.Length == 2 && int.TryParse(p[0], out hh) && int.TryParse(p[1], out mm)
                   && hh >= 0 && hh < 24 && mm >= 0 && mm < 60;
        }

        /// <summary>全量重排（App 启动时调用一次：用户可能改过系统时间 / 通知被系统清过）。</summary>
        public async Task RescheduleAllAsync(CancellationToken ct = default)
        {
            var rules = await _todos.GetAllRulesAsync().ConfigureAwait(false);
            foreach (var r in rules)
            {
                if (ct.IsCancellationRequested) break;
                var offsets = ParseMinutes(r.ReminderMinutes);
                if (offsets.Count > 0 && !r.Deleted && !r.Retired)
                    await RescheduleAsync(r.IdeaId, ct).ConfigureAwait(false);
            }
        }
    }
}
