using SQLite;

namespace PersonalHub.Client.Data
{
    /// <summary>
    /// 复盘对话里发的语音（R45）：音频本体单独一张表，用 turn_id 一对一。
    /// 照 ChatImage 的模子——音频 BLOB 不进 chat_turns 主表，避免列表查询把大对象拖进来。
    /// 转写文字不在这里：它直接放进 ChatTurn.Text（AI 读的就是转写文字）。
    /// </summary>
    [Table("chat_voices")]
    public sealed class ChatVoice
    {
        [PrimaryKey, Column("turn_id")]
        public string TurnId { get; set; } = string.Empty;

        /// <summary>音频本体（m4a/aac）。[Column] 但走 BLOB。</summary>
        [Column("audio")]
        public byte[] Audio { get; set; } = Array.Empty<byte>();

        /// <summary>时长毫秒。</summary>
        [Column("duration_ms")]
        public long DurationMs { get; set; }

        [Column("updated_at")]
        public long UpdatedAt { get; set; }
    }

    /// <summary>对话音频的读写，与 ReviewChatImageStore / ArtifactImageStore 对称。</summary>
    public sealed class ReviewChatVoiceStore
    {
        private readonly SQLiteAsyncConnection _db;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private bool _ready;

        public ReviewChatVoiceStore(string dbPath)
        {
            _db = LocalRecordStore<LocalChatTurn>.Shared(dbPath);
        }

        private async Task EnsureReadyAsync()
        {
            if (_ready) return;
            await _gate.WaitAsync();
            try
            {
                if (!_ready)
                {
                    await _db.CreateTableAsync<ChatVoice>();
                    _ready = true;
                }
            }
            finally { _gate.Release(); }
        }

        public async Task<ChatVoice?> GetAsync(string turnId)
        {
            if (string.IsNullOrEmpty(turnId)) return null;
            await EnsureReadyAsync();
            return await _db.FindAsync<ChatVoice>(turnId);
        }

        public async Task SaveAsync(ChatVoice voice)
        {
            if (string.IsNullOrEmpty(voice.TurnId)) return;
            await EnsureReadyAsync();
            await _db.InsertOrReplaceAsync(voice);
        }
    }
}
