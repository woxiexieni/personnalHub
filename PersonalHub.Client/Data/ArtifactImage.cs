using SQLite;

namespace PersonalHub.Client.Data
{
    /// <summary>
    /// 成果图片（R39）：压缩后的 JPEG 单独一张表，用 idea_id 跟想法一对一。
    ///
    /// 为什么不塞进 ideas 主表：sqlite-net 读整行时，哪怕只 SELECT 文字列，
    /// BLOB 的头部也会进内存。想法库是高频列表 + 搜索页，一次翻几十条，
    /// 图片跟正文同表会让每次查询都拖着图片数据。单开表后只有点「看成果」才读。
    ///
    /// 图片随想法同步：上传时读出来塞进 LocalIdea.ArtifactImageBytes（瞬态），
    /// 映射成 proto 的 bytes 字段；恢复时反过来写回这张表。
    /// </summary>
    [Table("artifact_images")]
    public sealed class ArtifactImage
    {
        [PrimaryKey, Column("idea_id")]
        public string IdeaId { get; set; } = string.Empty;

        [Column("jpeg")]
        public byte[] Jpeg { get; set; } = Array.Empty<byte>();

        [Column("width")]
        public int Width { get; set; }

        [Column("height")]
        public int Height { get; set; }

        [Column("updated_at")]
        public long UpdatedAt { get; set; }
    }

    /// <summary>成果图的读写。跟其它 Store 共用同一个 SQLite 连接，不额外开连接。</summary>
    public sealed class ArtifactImageStore
    {
        private readonly SQLiteAsyncConnection _db;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private bool _ready;

        public ArtifactImageStore(string dbPath)
        {
            _db = LocalRecordStore<LocalIdea>.Shared(dbPath);
        }

        private async Task EnsureReadyAsync()
        {
            if (_ready) return;
            await _gate.WaitAsync();
            try
            {
                if (!_ready)
                {
                    await _db.CreateTableAsync<ArtifactImage>();
                    _ready = true;
                }
            }
            finally { _gate.Release(); }
        }

        public async Task<ArtifactImage?> GetAsync(string ideaId)
        {
            if (string.IsNullOrEmpty(ideaId)) return null;
            await EnsureReadyAsync();
            return await _db.FindAsync<ArtifactImage>(ideaId);
        }

        public async Task SaveAsync(ArtifactImage image)
        {
            if (string.IsNullOrEmpty(image.IdeaId)) return;
            await EnsureReadyAsync();
            await _db.InsertOrReplaceAsync(image);
        }

        public async Task DeleteAsync(string ideaId)
        {
            if (string.IsNullOrEmpty(ideaId)) return;
            await EnsureReadyAsync();
            await _db.DeleteAsync<ArtifactImage>(ideaId);
        }
    }

    /// <summary>成果的展示口径。三处入口（想法库 / 四象限 / 同步）共用，别各写一套。</summary>
    public static class ArtifactHelper
    {
        public const int Text = 0;
        public const int Image = 1;
        public const int Voice = 2;

        /// <summary>有没有成果。图片类即使说明为空也算有（本体在图里）。</summary>
        public static bool HasAny(LocalIdea idea)
        {
            if (idea is null) return false;
            if (idea.ArtifactKind == Image) return true;
            return !string.IsNullOrWhiteSpace(idea.ArtifactText)
                || !string.IsNullOrWhiteSpace(idea.ArtifactUri);
        }

        /// <summary>成果文字：新字段优先，老数据回退到 ArtifactUri。</summary>
        public static string DisplayText(LocalIdea idea)
        {
            if (idea is null) return string.Empty;
            return string.IsNullOrWhiteSpace(idea.ArtifactText)
                ? idea.ArtifactUri ?? string.Empty
                : idea.ArtifactText;
        }
    }
}
