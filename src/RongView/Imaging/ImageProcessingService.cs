using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RongView
{
    internal sealed class ImageDecodeResult
    {
        public BitmapSource Bitmap { get; set; }
        public bool IsFullResolution { get; set; }
        public int OriginalWidth { get; set; }
        public int OriginalHeight { get; set; }
    }

    internal sealed class MultiFrameExportException : InvalidOperationException
    {
        public MultiFrameExportException() : base("此图片包含多帧或多页。原文件已保护；请另存为副本，或明确导出当前帧。") { }
    }

    internal static class ImageProcessingService
    {
        private static readonly SemaphoreSlim DecodeGate = new SemaphoreSlim(2, 2);
        private static readonly SemaphoreSlim OutputGate = new SemaphoreSlim(1, 1);

        public static async Task<BitmapSource> DecodeAsync(string path, int decodeWidth, CancellationToken cancellationToken, bool upscaleSvg = false)
        {
            var result = await DecodeResultAsync(path, decodeWidth, cancellationToken, upscaleSvg).ConfigureAwait(false);
            return result.Bitmap;
        }

        public static async Task<ImageDecodeResult> DecodeResultAsync(string path, int maxDimension, CancellationToken cancellationToken, bool upscaleSvg = false)
        {
            await DecodeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await Task.Run(() => DecodeResult(path, maxDimension, cancellationToken, upscaleSvg), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                DecodeGate.Release();
            }
        }

        public static BitmapSource Decode(string path, int decodeWidth, CancellationToken cancellationToken)
        {
            return DecodeResult(path, decodeWidth, cancellationToken).Bitmap;
        }

        public static ImageDecodeResult DecodeResult(string path, int maxDimension, CancellationToken cancellationToken, bool upscaleSvg = false)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BitmapSource source;
            var effectiveDecodeWidth = 0;
            int originalWidth, originalHeight;
            var extension = Path.GetExtension(path);
            if (string.Equals(extension, SvgImageDecoder.Extension, StringComparison.OrdinalIgnoreCase))
                return SvgImageDecoder.Decode(path, maxDimension, upscaleSvg, cancellationToken);
            if (string.Equals(extension, ".gif", StringComparison.OrdinalIgnoreCase))
            {
                using (var gif = new GifFrameReader(path))
                {
                    originalWidth = gif.Width; originalHeight = gif.Height;
                    effectiveDecodeWidth = CalculateDecodePixelWidth(gif.Width, gif.Height, maxDimension);
                    source = gif.RenderFrame(0, maxDimension);
                }
            }
            else if (string.Equals(extension, ".psd", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(extension, ".psb", StringComparison.OrdinalIgnoreCase))
            {
                int width;
                int height;
                PsdDecoder.ReadDimensions(path, out width, out height);
                originalWidth = width; originalHeight = height;
                effectiveDecodeWidth = CalculateDecodePixelWidth(width, height, maxDimension);
                cancellationToken.ThrowIfCancellationRequested();
                source = PsdDecoder.Decode(path, effectiveDecodeWidth, cancellationToken);
            }
            else
            {
                int width;
                int height;
                ReadPixelDimensions(path, out width, out height);
                originalWidth = width; originalHeight = height;
                effectiveDecodeWidth = CalculateDecodePixelWidth(width, height, maxDimension);
                cancellationToken.ThrowIfCancellationRequested();
                using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var loaded = new BitmapImage();
                    loaded.BeginInit();
                    loaded.CacheOption = BitmapCacheOption.OnLoad;
                    if (effectiveDecodeWidth > 0) loaded.DecodePixelWidth = effectiveDecodeWidth;
                    loaded.StreamSource = stream;
                    loaded.EndInit();
                    if ((effectiveDecodeWidth == 0 && (loaded.PixelWidth != width || loaded.PixelHeight != height)) ||
                        (width > 1 && height > 1 && loaded.PixelWidth == 1 && loaded.PixelHeight == 1))
                        throw new InvalidDataException("系统解码器未返回完整图像。请安装对应的图像扩展，或将图片转换为 PNG/JPEG 后打开。");
                    loaded.Freeze();
                    source = loaded;
                }
                bool swapAxes;
                source = ApplyExifOrientation(source, path, out swapAxes);
                if (swapAxes) { originalWidth = height; originalHeight = width; }
            }
            cancellationToken.ThrowIfCancellationRequested();
            return new ImageDecodeResult
            {
                Bitmap = source,
                IsFullResolution = effectiveDecodeWidth <= 0,
                OriginalWidth = originalWidth,
                OriginalHeight = originalHeight
            };
        }

        private static void ReadPixelDimensions(string path, out int width, out int height)
        {
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
                if (decoder.Frames.Count == 0) throw new InvalidDataException("Image has no decodable frames.");
                width = decoder.Frames[0].PixelWidth;
                height = decoder.Frames[0].PixelHeight;
            }
        }

        private static int CalculateDecodePixelWidth(int width, int height, int maxDimension)
        {
            if (maxDimension <= 0 || width <= 0 || height <= 0 || Math.Max(width, height) <= maxDimension) return 0;
            if (width >= height) return maxDimension;
            return Math.Max(1, (int)Math.Round(width * maxDimension / (double)height));
        }

        public static async Task<BitmapSource> LoadForOutputAsync(
            string path,
            double angle,
            bool mirrored,
            CancellationToken cancellationToken)
        {
            var source = await DecodeAsync(path, 0, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return ApplyTransforms(source, angle, mirrored);
        }

        public static async Task<BitmapSource> ResizeAsync(
            BitmapSource source,
            int width,
            int height,
            CancellationToken cancellationToken)
        {
            await OutputGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await Task.Run(() => Resize(source, width, height, cancellationToken), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                OutputGate.Release();
            }
        }

        public static async Task SaveAsync(
            string targetPath,
            BitmapSource source,
            string format,
            int quality,
            CancellationToken cancellationToken,
            string metadataSourcePath = null)
        {
            await OutputGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await Task.Run(() => Save(targetPath, source, format, quality, cancellationToken, metadataSourcePath), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                OutputGate.Release();
            }
        }

        public static int ReadFrameCount(string path)
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension == ".psd" || extension == ".psb" || extension == SvgImageDecoder.Extension) return 1;
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                return BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames.Count;
        }

        public static bool SamePath(string left, string right)
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
        }

        private static string CanonicalExtension(string path)
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (new[] { ".jpeg", ".jpe", ".jfif" }.Contains(extension)) return ".jpg";
            if (extension == ".tiff") return ".tif";
            return extension;
        }

        // File-aware saves preserve an unchanged document byte-for-byte, including all pages and metadata.
        public static async Task<bool> SaveDocumentAsync(string sourcePath, string targetPath, double angle,
            bool mirrored, bool exportCurrentFrame, CancellationToken cancellationToken)
        {
            await OutputGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await Task.Run(() =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var unchanged = !mirrored && Math.Abs(angle % 360) < 0.001;
                    if (unchanged && SamePath(sourcePath, targetPath)) return false;
                    var original = new FileInfo(sourcePath);
                    var originalLength = original.Length;
                    var originalTime = original.LastWriteTimeUtc;
                    if (unchanged && CanonicalExtension(sourcePath) == CanonicalExtension(targetPath))
                    {
                        WriteAtomically(targetPath, stream =>
                        {
                            using (var input = File.Open(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read)) input.CopyTo(stream);
                        }, cancellationToken);
                        return true;
                    }
                    if (CanonicalExtension(targetPath) == SvgImageDecoder.Extension)
                        throw new NotSupportedException("SVG is supported for viewing and raster export.");
                    if (ReadFrameCount(sourcePath) > 1 && (!exportCurrentFrame || SamePath(sourcePath, targetPath)))
                        throw new MultiFrameExportException();
                    var source = ApplyTransforms(DecodeDocumentPixels(sourcePath, cancellationToken), angle, mirrored);
                    original.Refresh();
                    if (original.Length != originalLength || original.LastWriteTimeUtc != originalTime)
                        throw new IOException("图片在处理期间被其他程序修改，请重新打开后保存。");
                    Save(targetPath, source, null, 95, cancellationToken, sourcePath, true);
                    return true;
                }, cancellationToken).ConfigureAwait(false);
            }
            finally { OutputGate.Release(); }
        }

        private static BitmapSource DecodeDocumentPixels(string path, CancellationToken token)
        {
            var extension = CanonicalExtension(path);
            if (extension == ".psd" || extension == ".psb" || extension == ".gif" || extension == SvgImageDecoder.Extension)
                return Decode(path, 0, token);
            token.ThrowIfCancellationRequested();
            int expectedWidth; int expectedHeight;
            ReadPixelDimensions(path, out expectedWidth, out expectedHeight);
            BitmapImage bitmap;
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                // Retain original pixel values when reattaching the original ICC profile.
                bitmap.CreateOptions = BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                if (bitmap.PixelWidth != expectedWidth || bitmap.PixelHeight != expectedHeight)
                    throw new InvalidDataException("系统解码器未返回完整图像，已停止保存并保留原文件。");
                bitmap.Freeze();
            }
            return ApplyExifOrientation(bitmap, path);
        }

        internal static void WriteAtomically(string targetPath, Action<Stream> write, CancellationToken token)
        {
            targetPath = Path.GetFullPath(targetPath);
            var directory = Path.GetDirectoryName(targetPath);
            Directory.CreateDirectory(directory);
            var existed = File.Exists(targetPath);
            var before = existed ? new FileInfo(targetPath) : null;
            var beforeLength = existed ? before.Length : 0;
            var beforeTime = existed ? before.LastWriteTimeUtc : DateTime.MinValue;
            var temporary = Path.Combine(directory, "." + Path.GetFileName(targetPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    write(stream);
                    stream.Flush(true);
                }
                token.ThrowIfCancellationRequested();
                if (existed)
                {
                    before.Refresh();
                    if (!before.Exists || before.Length != beforeLength || before.LastWriteTimeUtc != beforeTime)
                        throw new IOException("目标文件已改变，未覆盖。请重新打开或选择其他文件名。");
                    // Never fall back to a truncating overwrite if atomic replacement is unsupported.
                    File.Replace(temporary, targetPath, null);
                }
                else File.Move(temporary, targetPath);
            }
            finally { try { if (File.Exists(temporary)) File.Delete(temporary); } catch { } }
        }

        public static BitmapSource ApplyTransforms(BitmapSource source, double angle, bool mirrored)
        {
            if (source == null) return null;
            var normalizedAngle = ((int)Math.Round(angle) % 360 + 360) % 360;
            if (!mirrored && normalizedAngle == 0) return source;

            var transforms = new TransformGroup();
            if (mirrored) transforms.Children.Add(new ScaleTransform(-1, 1));
            if (normalizedAngle != 0) transforms.Children.Add(new RotateTransform(normalizedAngle));
            var transformed = new TransformedBitmap(source, transforms);
            transformed.Freeze();
            return transformed;
        }

        public static BitmapSource Resize(BitmapSource source, int width, int height, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var context = visual.RenderOpen())
            {
                context.DrawImage(source, new Rect(0, 0, width, height));
            }

            var resized = new RenderTargetBitmap(width, height, source.DpiX, source.DpiY, PixelFormats.Pbgra32);
            resized.Render(visual);
            resized.Freeze();
            cancellationToken.ThrowIfCancellationRequested();
            return resized;
        }

        public static BitmapSource CreateMosaicPreview(BitmapSource source, Int32Rect crop, int blockSize)
        {
            if (source == null || crop.Width <= 0 || crop.Height <= 0) return null;
            blockSize = Math.Max(2, blockSize);
            var cropped = new CroppedBitmap(source, crop);
            var mosaicWidth = Math.Max(1, (int)Math.Ceiling(crop.Width / (double)blockSize));
            var mosaicHeight = Math.Max(1, (int)Math.Ceiling(crop.Height / (double)blockSize));
            var scale = new ScaleTransform(mosaicWidth / (double)crop.Width, mosaicHeight / (double)crop.Height);
            var mosaic = new TransformedBitmap(cropped, scale);
            mosaic.Freeze();
            return mosaic;
        }

        public static bool TryReadExifOrientation(string path, out ushort orientation)
        {
            orientation = 1;
            try
            {
                using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    // Metadata queries do not need to decode and cache the full image.
                    var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
                    if (decoder.Frames.Count == 0) return false;
                    var metadata = decoder.Frames[0].Metadata as BitmapMetadata;
                    if (metadata == null) return false;

                    object value = null;
                    try { value = metadata.GetQuery("/app1/ifd/{ushort=274}"); } catch { }
                    if (value == null)
                    {
                        try { value = metadata.GetQuery("/ifd/{ushort=274}"); } catch { }
                    }
                    if (value == null) return false;
                    orientation = Convert.ToUInt16(value);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static BitmapSource ApplyExifOrientation(BitmapSource source, string path)
        {
            bool swapAxes;
            return ApplyExifOrientation(source, path, out swapAxes);
        }

        private static BitmapSource ApplyExifOrientation(BitmapSource source, string path, out bool swapAxes)
        {
            swapAxes = false;
            if (source == null || string.IsNullOrWhiteSpace(path)) return source;
            var extension = Path.GetExtension(path);
            if (!new[] { ".jpg", ".jpeg", ".jpe", ".jfif", ".tif", ".tiff" }.Contains(extension, StringComparer.OrdinalIgnoreCase)) return source;

            ushort orientation;
            if (!TryReadExifOrientation(path, out orientation) || orientation <= 1 || orientation > 8) return source;
            swapAxes = orientation >= 5;

            var transforms = new TransformGroup();
            switch (orientation)
            {
                case 2: transforms.Children.Add(new ScaleTransform(-1, 1)); break;
                case 3: transforms.Children.Add(new RotateTransform(180)); break;
                case 4: transforms.Children.Add(new ScaleTransform(1, -1)); break;
                case 5:
                    transforms.Children.Add(new ScaleTransform(-1, 1));
                    transforms.Children.Add(new RotateTransform(-90));
                    break;
                case 6: transforms.Children.Add(new RotateTransform(90)); break;
                case 7:
                    transforms.Children.Add(new ScaleTransform(-1, 1));
                    transforms.Children.Add(new RotateTransform(90));
                    break;
                case 8: transforms.Children.Add(new RotateTransform(-90)); break;
            }

            if (transforms.Children.Count == 0) return source;
            var transformed = new TransformedBitmap(source, transforms);
            transformed.Freeze();
            return transformed;
        }

        private static void Save(
            string targetPath,
            BitmapSource source,
            string format,
            int quality,
            CancellationToken cancellationToken,
            string metadataSourcePath = null,
            bool preserveSourceColor = false)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var encoder = string.IsNullOrEmpty(format)
                ? CreateEncoderForPath(targetPath, quality)
                : CreateEncoderForFormat(format, quality);
            if (File.Exists(targetPath) && ReadFrameCount(targetPath) > 1) throw new MultiFrameExportException();
            Stream metadataStream = null;
            try
            {
                BitmapMetadata metadata = null;
                System.Collections.ObjectModel.ReadOnlyCollection<ColorContext> colors = null;
                var metadataPath = metadataSourcePath;
                var metadataExtension = string.IsNullOrEmpty(metadataPath) ? "" : CanonicalExtension(metadataPath);
                if (metadataExtension != "" && metadataExtension != ".psd" && metadataExtension != ".psb" && metadataExtension != SvgImageDecoder.Extension)
                {
                    metadataStream = File.Open(metadataPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    {
                        var decoder = BitmapDecoder.Create(metadataStream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                        colors = decoder.Frames[0].ColorContexts;
                        if (!preserveSourceColor && colors != null && colors.Count > 0)
                            colors = new System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>(new[] { new ColorContext(PixelFormats.Bgra32) });
                        if (decoder.CodecInfo.ContainerFormat == encoder.CodecInfo.ContainerFormat)
                        {
                            var originalMetadata = decoder.Frames[0].Metadata as BitmapMetadata;
                            if (originalMetadata != null) metadata = originalMetadata.Clone();
                        }
                    }
                    if (metadata != null)
                    {
                        foreach (var prefix in new[] { "/app1/ifd", "/ifd" })
                        {
                            if (metadata.ContainsQuery(prefix + "/{ushort=274}")) metadata.SetQuery(prefix + "/{ushort=274}", (ushort)1);
                            if (metadata.ContainsQuery(prefix + "/{ushort=256}")) metadata.SetQuery(prefix + "/{ushort=256}", (uint)source.PixelWidth);
                            if (metadata.ContainsQuery(prefix + "/{ushort=257}")) metadata.SetQuery(prefix + "/{ushort=257}", (uint)source.PixelHeight);
                            if (metadata.ContainsQuery(prefix + "/exif/{ushort=40962}")) metadata.SetQuery(prefix + "/exif/{ushort=40962}", (uint)source.PixelWidth);
                            if (metadata.ContainsQuery(prefix + "/exif/{ushort=40963}")) metadata.SetQuery(prefix + "/exif/{ushort=40963}", (uint)source.PixelHeight);
                        }
                    }
                }
                encoder.Frames.Add(BitmapFrame.Create(source, null, metadata, colors));
                WriteAtomically(targetPath, stream =>
                {
                    encoder.Save(stream);
                    // WIC metadata is lazy: keep its source alive through encoding, then release
                    // it before Windows opens the destination for atomic replacement.
                    if (metadataStream != null) { metadataStream.Dispose(); metadataStream = null; }
                }, cancellationToken);
            }
            finally { if (metadataStream != null) metadataStream.Dispose(); }
        }

        private static BitmapEncoder CreateEncoderForPath(string targetPath, int quality)
        {
            var extension = Path.GetExtension(targetPath).ToLowerInvariant();
            switch (extension)
            {
                case ".png": return new PngBitmapEncoder();
                case ".jpg":
                case ".jpeg":
                case ".jpe":
                case ".jfif": return new JpegBitmapEncoder { QualityLevel = Math.Max(1, Math.Min(100, quality)) };
                case ".bmp":
                case ".dib": return new BmpBitmapEncoder();
                case ".gif": return new GifBitmapEncoder();
                case ".tif":
                case ".tiff": return new TiffBitmapEncoder();
                case ".wdp":
                case ".jxr":
                case ".hdp": return new WmpBitmapEncoder();
                default: throw new NotSupportedException("Unsupported output format: " + extension);
            }
        }

        private static BitmapEncoder CreateEncoderForFormat(string format, int quality)
        {
            switch (format)
            {
                case "JPEG": return new JpegBitmapEncoder { QualityLevel = Math.Max(1, Math.Min(100, quality)) };
                case "BMP": return new BmpBitmapEncoder();
                case "GIF": return new GifBitmapEncoder();
                case "TIFF": return new TiffBitmapEncoder();
                default: return new PngBitmapEncoder();
            }
        }
    }
}
