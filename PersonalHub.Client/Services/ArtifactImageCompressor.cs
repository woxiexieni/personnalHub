using System.IO;

namespace PersonalHub.Client.Services
{
    /// <summary>
    /// 成果图压缩（R39 起，R50 加裁切 + 清晰度档位）。
    /// 顺序不能反：先按裁切框裁、再缩尺寸、最后压 JPEG，否则画质两次损失、体积还没省下来。
    ///
    /// 三处入口（成果图 / 回答图 / 复盘对话图）共用，且都先经 ImageCropPage 手动裁切 + 选档位，
    /// 预览和最终保存走同一个 CropCompress 方法，保证所见即所得。
    /// 用 Android 原生 Bitmap，不引 SkiaSharp；Windows 目标降级为原样存字节。
    /// </summary>
    public static class ArtifactImageCompressor
    {
        // 默认档（老调用 CompressAsync(source) 仍走这个，不破坏兼容）
        public const int MaxEdge = 1080;
        public const int JpegQuality = 75;

        /// <summary>清晰度档位：长边上限 + JPEG 质量 + 显示名。改这里即全 App 生效。</summary>
        public static readonly (int MaxEdge, int Quality, string Name)[] Levels =
        {
            (1080, 75, "省流量"),
            (1440, 82, "标准"),
            (1920, 90, "清晰"),
            (2560, 95, "高清"),
        };

        public const int DefaultLevel = 2; // 默认「清晰」

        /// <summary>老接口：不裁切、按默认档压缩（保留兼容）。</summary>
        public static async Task<(byte[] Bytes, int Width, int Height)> CompressAsync(Stream source)
        {
            return await CropCompressAsync(source, 0, 0, 1, 1, MaxEdge, JpegQuality);
        }

        /// <summary>
        /// 按归一化裁切框 (left,top,right,bottom ∈ 0~1) 裁原图，再缩到 maxEdge、压 JPEG。
        /// 预览和最终保存都调它，所见即所得。
        /// </summary>
        public static async Task<(byte[] Bytes, int Width, int Height)> CropCompressAsync(
            Stream source, double left, double top, double right, double bottom, int maxEdge, int quality)
        {
#if ANDROID
            var original = await Task.Run(() => global::Android.Graphics.BitmapFactory.DecodeStream(source));
            if (original is null)
                throw new InvalidOperationException("这张图片读不出来，换一张试试");
            try
            {
                return await Task.Run(() => CropCompressBitmap(original, left, top, right, bottom, maxEdge, quality));
            }
            finally { original.Dispose(); }
#else
            using var copy = new MemoryStream();
            await source.CopyToAsync(copy);
            return (copy.ToArray(), 0, 0);
#endif
        }

#if ANDROID
        /// <summary>
        /// 对已解码的 Bitmap 做裁切 + 缩放 + 压缩。编辑器里预览反复调用时，
        /// 可先把原图解码一次常驻，再反复调这个方法，避免每次预览都重新解码大图。
        /// </summary>
        public static (byte[] Bytes, int Width, int Height) CropCompressBitmap(
            global::Android.Graphics.Bitmap original,
            double left, double top, double right, double bottom, int maxEdge, int quality)
        {
            int ow = original.Width, oh = original.Height;
            int x = Clamp((int)Math.Round(left * ow), 0, ow - 1);
            int y = Clamp((int)Math.Round(top * oh), 0, oh - 1);
            int x2 = Clamp((int)Math.Round(right * ow), x + 1, ow);
            int y2 = Clamp((int)Math.Round(bottom * oh), y + 1, oh);
            int cw = x2 - x, ch = y2 - y;

            var cropped = global::Android.Graphics.Bitmap.CreateBitmap(original, x, y, cw, ch);
            try
            {
                double scale = Math.Min(1d, (double)maxEdge / Math.Max(cropped.Width, cropped.Height));
                int targetW = Math.Max(1, (int)Math.Round(cropped.Width * scale));
                int targetH = Math.Max(1, (int)Math.Round(cropped.Height * scale));
                var scaled = scale < 1d
                    ? global::Android.Graphics.Bitmap.CreateScaledBitmap(cropped, targetW, targetH, true)
                    : cropped;
                try
                {
                    using var ms = new MemoryStream();
                    // 重新编码顺带丢掉 EXIF（位置/拍摄时间），既省体积也不泄露元数据
                    bool ok = scaled.Compress(global::Android.Graphics.Bitmap.CompressFormat.Jpeg, quality, ms);
                    if (!ok) throw new InvalidOperationException("图片压缩失败");
                    return (ms.ToArray(), scaled.Width, scaled.Height);
                }
                finally { if (!ReferenceEquals(scaled, cropped)) scaled.Dispose(); }
            }
            finally { cropped.Dispose(); }
        }

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);
#endif
    }
}
