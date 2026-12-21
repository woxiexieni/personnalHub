using SQLite;

namespace personalHub.Server.Data
{
    /// <summary>复盘母表行（R43）。</summary>
    [Table("reviews")]
    public class ReviewRow
    {
        [PrimaryKey, Column("id")]
        public string Id { get; set; } = string.Empty;

        [Column("title")]
        public string? Title { get; set; }

        [Column("status")]
        public int Status { get; set; }

        [Column("created_at")]
        public long CreatedAt { get; set; }

        [Column("updated_at")]
        public long UpdatedAt { get; set; }

        [Column("deleted")]
        public int Deleted { get; set; }
    }

    /// <summary>四段条目行（R43）。</summary>
    [Table("review_items")]
    public class ReviewItemRow
    {
        [PrimaryKey, Column("id")]
        public string Id { get; set; } = string.Empty;

        [Column("review_id")]
        public string? ReviewId { get; set; }

        [Column("section")]
        public int Section { get; set; }

        [Column("sort_order")]
        public int SortOrder { get; set; }

        [Column("title")]
        public string? Title { get; set; }

        [Column("text")]
        public string? Text { get; set; }

        [Column("created_at")]
        public long CreatedAt { get; set; }

        [Column("updated_at")]
        public long UpdatedAt { get; set; }

        [Column("deleted")]
        public int Deleted { get; set; }
    }

    /// <summary>AI 对话轮次行（R43）。图片占位存 bytes。</summary>
    [Table("chat_turns")]
    public class ChatTurnRow
    {
        [PrimaryKey, Column("id")]
        public string Id { get; set; } = string.Empty;

        [Column("review_id")]
        public string? ReviewId { get; set; }

        [Column("role")]
        public int Role { get; set; }

        [Column("text")]
        public string? Text { get; set; }

        [Column("has_image")]
        public int HasImage { get; set; }

        [Column("image")]
        public byte[]? Image { get; set; }

        // R45：语音消息。文字在 Text 里，audio 是本体。
        [Column("has_voice")]
        public int HasVoice { get; set; }

        [Column("audio")]
        public byte[]? Audio { get; set; }

        [Column("voice_duration_ms")]
        public long VoiceDurationMs { get; set; }

        [Column("created_at")]
        public long CreatedAt { get; set; }

        [Column("updated_at")]
        public long UpdatedAt { get; set; }

        [Column("deleted")]
        public int Deleted { get; set; }
    }
}
