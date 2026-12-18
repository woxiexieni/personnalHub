using SQLite;

namespace PersonalHub.Client.Data
{
    /// <summary>
    /// 回答图片（R41）：照 ArtifactImage 的模子，压缩 JPEG 单独一张表，用 answer_id 一对一。
    /// 单开表的原因同成果图：sqlite-net 读整行会把 BLOB 头拖进内存，而回答列表是高频查询。
    /// 回答列表只读"有没有图"（靠 ArtifactKind），点开大图才读这张表。
    /// </summary>
    [Table("answer_images")]
    public sealed class AnswerImage
    {
        [PrimaryKey, Column("answer_id")]
        public string AnswerId { get; set; } = string.Empty;

        [Column("jpeg")]
        public byte[] Jpeg { get; set; } = Array.Empty<byte>();

        [Column("width")]
        public int Width { get; set; }

        [Column("height")]
        public int Height { get; set; }

        [Column("updated_at")]
        public long UpdatedAt { get; set; }
    }

    /// <summary>回答图的读写，与 ArtifactImageStore 对称。</summary>
    public sealed class AnswerImageStore
    {
        private readonly SQLiteAsyncConnection _db;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private bool _ready;

        public AnswerImageStore(string dbPath)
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
                    await _db.CreateTableAsync<AnswerImage>();
                    _ready = true;
                }
            }
            finally { _gate.Release(); }
        }

        public async Task<AnswerImage?> GetAsync(string answerId)
        {
            if (string.IsNullOrEmpty(answerId)) return null;
            await EnsureReadyAsync();
            return await _db.FindAsync<AnswerImage>(answerId);
        }

        public async Task SaveAsync(AnswerImage image)
        {
            if (string.IsNullOrEmpty(image.AnswerId)) return;
            await EnsureReadyAsync();
            await _db.InsertOrReplaceAsync(image);
        }

        public async Task DeleteAsync(string answerId)
        {
            if (string.IsNullOrEmpty(answerId)) return;
            await EnsureReadyAsync();
            await _db.DeleteAsync<AnswerImage>(answerId);
        }
    }
}
