using SQLite;

namespace PersonalHub.Client.Data
{
    /// <summary>
    /// 问题本回答里发的语音：音频本体单独一张表，用 answer_id 一对一。
    /// 照 ChatVoice / AnswerImage 的模子 —— BLOB 不进 answers 主表，避免回答列表把音频拖进内存。
    /// 转写文字放在 LocalAnswer.Text（用户自己用输入法转的），这里只存声音和时长。
    /// </summary>
    [Table("answer_voices")]
    public sealed class AnswerVoice
    {
        [PrimaryKey, Column("answer_id")]
        public string AnswerId { get; set; } = string.Empty;

        [Column("audio")]
        public byte[] Audio { get; set; } = Array.Empty<byte>();

        [Column("duration_ms")]
        public long DurationMs { get; set; }

        [Column("updated_at")]
        public long UpdatedAt { get; set; }
    }

    /// <summary>回答音频的读写，与 AnswerImageStore / ReviewChatVoiceStore 对称。</summary>
    public sealed class AnswerVoiceStore
    {
        private readonly SQLiteAsyncConnection _db;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private bool _ready;

        public AnswerVoiceStore(string dbPath)
        {
            _db = LocalRecordStore<LocalAnswer>.Shared(dbPath);
        }

        private async Task EnsureReadyAsync()
        {
            if (_ready) return;
            await _gate.WaitAsync();
            try
            {
                if (!_ready)
                {
                    await _db.CreateTableAsync<AnswerVoice>();
                    _ready = true;
                }
            }
            finally { _gate.Release(); }
        }

        public async Task<AnswerVoice?> GetAsync(string answerId)
        {
            if (string.IsNullOrEmpty(answerId)) return null;
            await EnsureReadyAsync();
            return await _db.FindAsync<AnswerVoice>(answerId);
        }

        public async Task SaveAsync(AnswerVoice voice)
        {
            if (string.IsNullOrEmpty(voice.AnswerId)) return;
            await EnsureReadyAsync();
            await _db.InsertOrReplaceAsync(voice);
        }

        public async Task DeleteAsync(string answerId)
        {
            if (string.IsNullOrEmpty(answerId)) return;
            await EnsureReadyAsync();
            await _db.DeleteAsync<AnswerVoice>(answerId);
        }
    }
}
