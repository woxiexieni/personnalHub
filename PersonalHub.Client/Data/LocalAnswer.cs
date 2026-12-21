using SQLite;

namespace PersonalHub.Client.Data
{
    /// <summary>
    /// 问题本的回答（R41）：一条问题下挂多条回答，按时间排，每条都不覆盖旧的。
    ///
    /// 照 LocalGoalStep 的父子模子：QuestionId 外键（软引用，不建真外键约束 ——
    /// 删问题不该连带删回答，服务端 restore 时两端谁先到都不影响）。
    ///
    /// 回答 = 文字 + 可选图片（ArtifactKind=1）或语音（ArtifactKind=2）。
    /// 图片本体单独存 answer_images 表、语音单独存 answer_voices 表；
    /// 这里只放两个 [Ignore] 瞬态字段供上传/恢复映射，主表查询不拖 BLOB。
    /// </summary>
    [Table("answers")]
    public class LocalAnswer : LocalRecordBase, IVersioned
    {
        [PrimaryKey]
        public override string Id { get; set; } = string.Empty;

        /// <summary>所属问题 id（软引用）。</summary>
        public string QuestionId { get; set; } = string.Empty;

        /// <summary>回答正文（必填）。</summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>0 纯文字 / 1 图片（Text 为说明）/ 2 语音（Text 为转写，可空）。</summary>
        public int ArtifactKind { get; set; }

        /// <summary>图片说明 / 语音转写；纯文字时就是回答正文的补充，可空。</summary>
        public string ArtifactText { get; set; } = string.Empty;

        /// <summary>图片本体：[Ignore]，上传时从附属表装载，恢复时写回附属表。</summary>
        [Ignore]
        public byte[] ArtifactImageBytes { get; set; } = Array.Empty<byte>();

        /// <summary>语音本体：[Ignore]，上传时从 answer_voices 装载，恢复时写回。</summary>
        [Ignore]
        public byte[] ArtifactAudioBytes { get; set; } = Array.Empty<byte>();

        /// <summary>语音时长毫秒。0 = 非语音或老数据。</summary>
        public long VoiceDurationMs { get; set; }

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
