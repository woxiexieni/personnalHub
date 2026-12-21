using SQLite;

namespace PersonalHub.Client.Data
{
    /// <summary>
    /// 复盘对话的一轮（R43）：设计稿"聊天框（我和 ai 的对话）"。
    /// 每一轮单独存、跟着复盘同步 —— 你要求"聊天记录也保存"。
    /// </summary>
    [Table("chat_turns")]
    public class LocalChatTurn : LocalRecordBase, IVersioned
    {
        [PrimaryKey]
        public override string Id { get; set; } = string.Empty;

        public string ReviewId { get; set; } = string.Empty;

        /// <summary>0 我 / 1 AI。</summary>
        public int Role { get; set; }

        /// <summary>这轮的文字。</summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>这轮发的图片标记：0 无图 / 1 有图（本体在 chat_images 表）。AI 暂不看图内容。</summary>
        public int HasImage { get; set; }

        /// <summary>图片本体：[Ignore]，上传时从附属表装载，恢复时写回附属表。</summary>
        [Ignore]
        public byte[] ImageBytes { get; set; } = Array.Empty<byte>();

        /// <summary>这轮是否是语音：0 文字 / 1 语音（本体在 chat_voices 表）。转写文字放在 Text。</summary>
        public int HasVoice { get; set; }

        /// <summary>语音时长毫秒（0 表示未知）。</summary>
        public long VoiceDurationMs { get; set; }

        /// <summary>语音本体：[Ignore]，上传时从附属表装载，恢复时写回附属表。</summary>
        [Ignore]
        public byte[] VoiceBytes { get; set; } = Array.Empty<byte>();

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
