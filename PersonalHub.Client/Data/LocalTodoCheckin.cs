using SQLite;

namespace PersonalHub.Client.Data
{
    /// <summary>
    /// 一次打卡完成记录（纯本地，不入同步四件套）。
    ///
    /// 为什么单独一张表而不是在 LocalTodoRule 上放个计数：
    ///   进度条要显示"哪几天完成了"（16✓17✓18✓20✓21✓），不只一个数字；
    ///   而且"达标后接续"要保留上一轮的完成历史。一轮一行太挤，逐天一行才撑得起这两件事。
    ///
    /// 一天只能打卡一次：插入前按 (RuleId, Round, DayKey) 查重（见 TodoService.CheckInAsync）。
    /// 不用联合唯一索引是因为 sqlite-net 的特性{[Unique] 只支持单列}，而且本表数据量极小
    /// （一条打卡规则一个月撑死 30 行），代码去重比维护索引省事。
    ///
    /// DayKey 用东八区自然日 yyyy-MM-dd，口径和 Period 一致 —— 不用本地时区，
    /// 否则出差 / 改时区会让"哪天打的卡"和日历对不上。
    /// </summary>
    [Table("todo_checkins")]
    public class LocalTodoCheckin : LocalRecordBase
    {
        [PrimaryKey]
        public override string Id { get; set; } = string.Empty;

        /// <summary>对应 LocalTodoRule.Id（= IdeaId）。</summary>
        public string RuleId { get; set; } = string.Empty;

        /// <summary>第几轮的打卡。接续后新一轮从 1 重新攒。</summary>
        public int Round { get; set; } = 1;

        /// <summary>
        /// 东八区自然日 yyyy-MM-dd。
        /// 不叫 DayKey 是因为基类 LocalRecordBase 有个 [Ignore] 的 virtual DayKey（按天分组用），
        /// 同名会被隐藏、sqlite-net 映射也会混乱。
        /// </summary>
        public string CheckDay { get; set; } = string.Empty;

        /// <summary>打卡时刻（Unix 毫秒）。</summary>
        public long CheckedAt { get; set; }

        // ---- 纯本地表，不走同步 ----
        public override bool Synced { get; set; }
        public override long SyncedAt { get; set; }
        public override bool Deleted { get; set; }

        public override long Timestamp => CheckedAt;

        [Ignore]
        public override long DayTimestamp => CheckedAt;
    }
}
