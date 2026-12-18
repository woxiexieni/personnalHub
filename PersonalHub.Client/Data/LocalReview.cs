using SQLite;

namespace PersonalHub.Client.Data
{
    /// <summary>
    /// 一次复盘（R43）：设计稿的"复盘小项"。一个问题下聊完，生成一条带四段的复盘。
    ///
    /// 四段（目标/事实/差距/下一步）不是本表的字段 —— 是 review_items 表里 Section=0~3 的记录。
    /// 为什么不落成四个字段：设计稿里每段下面能挂多条"标题+文字"（事实下面分做的事/情绪/态度），
    /// 而且每条都能单独改、单独同步。字段装不下这个结构。
    /// </summary>
    [Table("reviews")]
    public class LocalReview : LocalRecordBase, IVersioned
    {
        [PrimaryKey]
        public override string Id { get; set; } = string.Empty;

        /// <summary>复盘小项标题（对话页可输入）。</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>0 进行中（对话还没聊完）/ 1 已完成（四段已生成）。</summary>
        public int Status { get; set; }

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
