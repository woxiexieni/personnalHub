using System.IO;

namespace PersonalHub.Client.Services
{
    /// <summary>
    /// 成果图压缩（R39）：只压一次 —— 先缩尺寸到长边 1080，再转 JPEG 质量 75。
    /// 顺序不能反：先压质量再缩尺寸等于白压一次，画质两次损失、体积还没省下来。
    /// 实测 790 KB 原图 → 65 KB，正好落在 SQLite BLOB 的甜点区（≤100 KB）。
    ///
    /// 用 Android 原生 Bitmap，不引 SkiaSharp 依赖（项目本来就没有直接引用，
    /// 用户也不希望为一张成果图改 csproj）。Windows 目标降级为原样存字节 ——
    /// 手机端才是主要使用场景。
    /// </summary>
    public static class ArtifactImageCompressor
    {
        public const int MaxEdge = 1080;
        public const int JpegQuality = 75;

        public static async Task<(byte[] Bytes, int Width, int Height)> CompressAsync(Stream source)
        {
#if ANDROID
            var original = await Task.Run(() => global::Android.Graphics.BitmapFactory.DecodeStream(source));
            if (original is null)
                throw new InvalidOperationException("这张图片读不出来，换一张试试");

            int w = original.Width;
            int h = original.Height;
            double scale = Math.Min(1d, (double)MaxEdge / Math.Max(w, h));
            int targetW = Math.Max(1, (int)Math.Round(w * scale));
            int targetH = Math.Max(1, (int)Math.Round(h * scale));

            var scaled = scale < 1d
                ? global::Android.Graphics.Bitmap.CreateScaledBitmap(original, targetW, targetH, true)
                : original;

            try
            {
                using var ms = new MemoryStream();
                // 重新编码顺带丢掉 EXIF（位置/拍摄时间），既省 15~30% 体积也不泄露元数据
                bool ok = await Task.Run(() => scaled.Compress(
                    global::Android.Graphics.Bitmap.CompressFormat.Jpeg, JpegQuality, ms));
                if (!ok) throw new InvalidOperationException("图片压缩失败");
                return (ms.ToArray(), scaled.Width, scaled.Height);
            }
            finally
            {
                if (!ReferenceEquals(scaled, original)) scaled.Dispose();
                original.Dispose();
            }
#else
            using var copy = new MemoryStream();
            await source.CopyToAsync(copy);
            return (copy.ToArray(), 0, 0);
#endif
        }
    }
}
