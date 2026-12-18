using SQLite;

namespace PersonalHub.Client.Data
{
    /// <summary>
    /// 问题本（R41）的母表：一个问题，可以在很长一段时间里反复回答。
    ///
    /// 跟"问题卡"(LocalProblem) 不是一回事：
    ///   问题卡 = 控制环里向前看的债，判据必填、一题一招、换招覆盖旧试法，目标是改掉一个行为；
    ///   问题本 = 往回看、往深想的累积本，一题多答、每条回答都留着，目标是看想法怎么随时间变。
    ///
    /// 刻意很瘦：只有标题 + 时间 + 同步字段。"回答数 / 最近回答"全是查出来的（见 QuestionService），
    /// 存下来在删回答之后会永久错掉，而且错得看不出来 —— 同 LocalGoal 的立场。
    /// </summary>
    [Table("questions")]
    public class LocalQuestion : LocalRecordBase, IVersioned
    {
        [PrimaryKey]
        public override string Id { get; set; } = string.Empty;

        /// <summary>问题标题（正文）。问题不该拆标题/正文两段。</summary>
        public string Title { get; set; } = string.Empty;

        public long CreatedAt { get; set; }

        public long UpdatedAt { get; set; }

        public override bool Deleted { get; set; }

        public override bool Synced { get; set; }

        public override long SyncedAt { get; set; }

        public override long Timestamp => CreatedAt;

        [Ignore]
        public override long DayTimestamp => CreatedAt;
    }
}
