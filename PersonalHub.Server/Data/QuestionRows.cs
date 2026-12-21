using SQLite;

namespace personalHub.Server.Data
{
    /// <summary>问题本母表行（R41），对应 proto Question。一个问题挂多条回答。</summary>
    [Table("questions")]
    public class QuestionRow
    {
        [PrimaryKey, Column("id")]
        public string Id { get; set; } = string.Empty;

        [Column("title")]
        public string? Title { get; set; }

        [Column("created_at")]
        public long CreatedAt { get; set; }

        [Column("updated_at")]
        public long UpdatedAt { get; set; }

        [Column("deleted")]
        public int Deleted { get; set; }
    }

    /// <summary>问题本回答行（R41），对应 proto Answer。图片本体直接 BLOB 存在行里。</summary>
    [Table("answers")]
    public class AnswerRow
    {
        [PrimaryKey, Column("id")]
        public string Id { get; set; } = string.Empty;

        [Column("question_id")]
        public string? QuestionId { get; set; }

        [Column("text")]
        public string? Text { get; set; }

        [Column("artifact_kind")]
        public int ArtifactKind { get; set; }

        [Column("artifact_text")]
        public string? ArtifactText { get; set; }

        [Column("artifact_image")]
        public byte[]? ArtifactImage { get; set; }

        // R48：回答语音。本体直接 BLOB 存在行里（服务端不拆附属表，和 image 同口径）。
        [Column("voice_mark")]
        public int VoiceMark { get; set; }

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
