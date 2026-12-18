using SQLite;

namespace PersonalHub.Client.Data
{
    /// <summary>
    /// 复盘对话里发的图（R43）：压缩 JPEG 单独表，用 turn_id 一对一。
    /// 能发、能存、能显示；AI 暂不读图内容（占位，见设计稿批注 L30 同类处理）。
    /// </summary>
    [Table("chat_images")]
    public sealed class ChatImage
    {
        [PrimaryKey, Column("turn_id")]
        public string TurnId { get; set; } = string.Empty;

        [Column("jpeg")]
        public byte[] Jpeg { get; set; } = Array.Empty<byte>();

        [Column("updated_at")]
        public long UpdatedAt { get; set; }
    }

    /// <summary>对话图片的读写，与 ArtifactImageStore / AnswerImageStore 对称。</summary>
    public sealed class ReviewChatImageStore
    {
        private readonly SQLiteAsyncConnection _db;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private bool _ready;

        public ReviewChatImageStore(string dbPath)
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
                    await _db.CreateTableAsync<ChatImage>();
                    _ready = true;
                }
            }
            finally { _gate.Release(); }
        }

        public async Task<ChatImage?> GetAsync(string turnId)
        {
            if (string.IsNullOrEmpty(turnId)) return null;
            await EnsureReadyAsync();
            return await _db.FindAsync<ChatImage>(turnId);
        }

        public async Task SaveAsync(ChatImage image)
        {
            if (string.IsNullOrEmpty(image.TurnId)) return;
            await EnsureReadyAsync();
            await _db.InsertOrReplaceAsync(image);
        }
    }
}
