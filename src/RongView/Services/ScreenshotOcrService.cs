using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RongView
{
    internal static class ScreenshotOcrService
    {
        public static Task<string> RecognizeAsync(BitmapSource image, CancellationToken cancellation)
        {
            if (image == null) throw new ArgumentNullException("image");
            if (!image.IsFrozen) image = image.GetAsFrozen() as BitmapSource;
            var snapshot = image;
            return Task.Run(() => Recognize(snapshot, cancellation), cancellation);
        }

        private static Type RuntimeType(string name)
        {
            var runtimeType = Type.GetType(name + ", Windows, ContentType=WindowsRuntime", false);
            if (runtimeType == null)
                throw new InvalidOperationException("当前系统无法使用文字识别。需要 Windows 10/11，并安装相应的文字识别语言包。");
            return runtimeType;
        }

        private static string Recognize(BitmapSource image, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                // Resolve the Windows Runtime projection at runtime so the portable
                // .NET Framework build does not require a Windows SDK or extra DLLs.
                var engineType = RuntimeType("Windows.Media.Ocr.OcrEngine");
                var engine = engineType.GetMethod("TryCreateFromUserProfileLanguages").Invoke(null, null);
                if (engine == null)
                {
                    var languages = ((IEnumerable)engineType.GetProperty("AvailableRecognizerLanguages").GetValue(null, null)).Cast<object>();
                    var language = languages.FirstOrDefault();
                    if (language != null) engine = engineType.GetMethod("TryCreateFromLanguage").Invoke(null, new[] { language });
                }
                if (engine == null)
                    throw new InvalidOperationException("未找到可用的文字识别语言包。请在 Windows 设置 → 时间和语言 → 语言选项中安装中文或所需语言的文字识别功能。");

                var maximum = Convert.ToInt32(engineType.GetProperty("MaxImageDimension").GetValue(null, null));
                const int padding = 20;
                BitmapSource prepared = image;
                var scale = Math.Min(1, (double)(maximum - padding * 2) / Math.Max(image.PixelWidth, image.PixelHeight));
                if (scale < 1) prepared = new TransformedBitmap(image, new ScaleTransform(scale, scale));
                prepared = new FormatConvertedBitmap(prepared, PixelFormats.Gray8, null, 0);
                var stride = prepared.PixelWidth;
                var pixels = new byte[checked(stride * prepared.PixelHeight)];
                prepared.CopyPixels(pixels, stride, 0);
                // Give tightly cropped glyphs a margin so characters at the edge
                // are not discarded by the recognizer's layout detection.
                var width = prepared.PixelWidth + padding * 2;
                var height = prepared.PixelHeight + padding * 2;
                var paddedPixels = new byte[checked(width * height)];
                for (var i = 0; i < paddedPixels.Length; i++) paddedPixels[i] = 255;
                for (var row = 0; row < prepared.PixelHeight; row++)
                    Buffer.BlockCopy(pixels, row * stride, paddedPixels, (row + padding) * width + padding, stride);
                cancellation.ThrowIfCancellationRequested();

                var writerType = RuntimeType("Windows.Storage.Streams.DataWriter");
                var bitmapType = RuntimeType("Windows.Graphics.Imaging.SoftwareBitmap");
                var formatType = RuntimeType("Windows.Graphics.Imaging.BitmapPixelFormat");
                var alphaType = RuntimeType("Windows.Graphics.Imaging.BitmapAlphaMode");
                using (var writer = (IDisposable)Activator.CreateInstance(writerType))
                using (var bitmap = (IDisposable)Activator.CreateInstance(bitmapType, new[] {
                    Enum.Parse(formatType, "Gray8"), (object)width, height, Enum.Parse(alphaType, "Ignore") }))
                {
                    writerType.GetMethod("WriteBytes").Invoke(writer, new object[] { paddedPixels });
                    var buffer = writerType.GetMethod("DetachBuffer").Invoke(writer, null);
                    bitmapType.GetMethod("CopyFromBuffer").Invoke(bitmap, new[] { buffer });
                    var operation = engineType.GetMethod("RecognizeAsync").Invoke(engine, new object[] { bitmap });
                    var resultType = RuntimeType("Windows.Media.Ocr.OcrResult");
                    var extensions = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089")
                        .GetType("System.WindowsRuntimeSystemExtensions", true);
                    var asTask = extensions.GetMethods().Single(m => m.Name == "AsTask" && m.IsGenericMethodDefinition &&
                        m.GetGenericArguments().Length == 1 && m.GetParameters().Length == 1 &&
                        m.GetParameters()[0].ParameterType.Name == "IAsyncOperation`1");
                    var task = (Task)asTask.MakeGenericMethod(resultType).Invoke(null, new[] { operation });
                    // Recognition is bounded by the engine; keep its bitmap alive
                    // until it completes even if the result window was closed.
                    task.GetAwaiter().GetResult();
                    cancellation.ThrowIfCancellationRequested();
                    var result = task.GetType().GetProperty("Result").GetValue(task, null);
                    var lineType = RuntimeType("Windows.Media.Ocr.OcrLine");
                    var lines = ((IEnumerable)resultType.GetProperty("Lines").GetValue(result, null)).Cast<object>()
                        .Select(line => (string)lineType.GetProperty("Text").GetValue(line, null));
                    // Windows inserts word separators between Chinese glyphs.
                    // Remove those separators without joining English words or lines.
                    return Regex.Replace(string.Join(Environment.NewLine, lines), "(?<=[\u3400-\u9FFF]) +(?=[\u3400-\u9FFF])", "").Trim();
                }
            }
            catch (TargetInvocationException ex)
            {
                throw new InvalidOperationException("文字识别失败，请重试，或检查 Windows 的文字识别语言包。", ex.InnerException ?? ex);
            }
        }
    }
}
