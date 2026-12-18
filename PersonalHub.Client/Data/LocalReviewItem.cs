using SQLite;

namespace PersonalHub.Client.Data
{
    /// <summary>
    /// 四段下的"具体文字信息"（R43）：设计稿里的 `# | 标题 | 具体文字信息`。
    /// 一条 = 一行，可点开就地编辑、改完单独同步。
    /// </summary>
    [Table("review_items")]
    public class LocalReviewItem : LocalRecordBase, IVersioned
    {
        [PrimaryKey]
        public override string Id { get; set; } = string.Empty;

        public string ReviewId { get; set; } = string.Empty;

        /// <summary>0 目标 / 1 事实 / 2 差距 / 3 下一步。</summary>
        public int Section { get; set; }

        /// <summary>段内序号（设计稿的 # 1/2/3）。</summary>
        public int SortOrder { get; set; }

        /// <summary>这条的标题（如"做的事"/"情绪"/"态度"）。</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>具体文字信息（正文，可编辑）。</summary>
        public string Text { get; set; } = string.Empty;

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
