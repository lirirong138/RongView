using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RongView
{
    internal static class SvgImageDecoder
    {
        internal const string Extension = ".svg";
        private const int MaxInputBytes = 32 * 1024 * 1024;
        private const int MaxPixelCount = 16 * 1024 * 1024;
        private const int MaxEdge = 8192;

        internal static ImageDecodeResult Decode(string path, int maxDimension, bool upscale, CancellationToken token)
        {
            var rendererFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "svg-renderer");
            var startInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(rendererFolder, "RongView.SvgRenderer.exe"),
                WorkingDirectory = rendererFolder,
                Arguments = Math.Max(0, maxDimension).ToString(CultureInfo.InvariantCulture) + (upscale ? " upscale" : ""),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                if (file.Length > MaxInputBytes) throw new InvalidDataException("SVG exceeds the 32 MiB input size limit.");
                token.ThrowIfCancellationRequested();
                using (var process = Process.Start(startInfo))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(15));
                    using (timeout.Token.Register(() => StopRenderer(process)))
                    {
                        var errorTask = process.StandardError.ReadToEndAsync();
                        var inputTask = Task.Run(() =>
                        {
                            using (var input = process.StandardInput.BaseStream) file.CopyTo(input);
                        });
                        try
                        {
                            using (var output = new BinaryReader(process.StandardOutput.BaseStream))
                            {
                                var result = ReadBitmap(output);
                                process.WaitForExit();
                                token.ThrowIfCancellationRequested();
                                if (timeout.IsCancellationRequested) throw new TimeoutException("SVG rendering timed out.");
                                if (process.ExitCode != 0) throw RenderFailure(errorTask);
                                inputTask.GetAwaiter().GetResult();
                                return result;
                            }
                        }
                        catch (EndOfStreamException)
                        {
                            token.ThrowIfCancellationRequested();
                            if (timeout.IsCancellationRequested) throw new TimeoutException("SVG rendering timed out.");
                            throw RenderFailure(errorTask);
                        }
                        finally
                        {
                            StopRenderer(process);
                            try { inputTask.GetAwaiter().GetResult(); }
                            catch (IOException) { } // The child may have already closed stdin.
                        }
                    }
                }
            }
        }

        private static ImageDecodeResult ReadBitmap(BinaryReader output)
        {
            var originalWidth = output.ReadInt32();
            var originalHeight = output.ReadInt32();
            var width = output.ReadInt32();
            var height = output.ReadInt32();
            if (originalWidth < 1 || originalHeight < 1 || width < 1 || height < 1 ||
                width > MaxEdge || height > MaxEdge || (long)width * height > MaxPixelCount)
                throw new InvalidDataException("Invalid SVG raster dimensions.");

            var stride = width * 4;
            var pixels = output.ReadBytes(stride * height);
            if (pixels.Length != stride * height) throw new EndOfStreamException();
            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            bitmap.Freeze();
            return new ImageDecodeResult
            {
                Bitmap = bitmap,
                OriginalWidth = originalWidth,
                OriginalHeight = originalHeight,
                IsFullResolution = width >= originalWidth && height >= originalHeight
            };
        }

        private static InvalidDataException RenderFailure(Task<string> errorTask)
        {
            var message = errorTask.GetAwaiter().GetResult().Trim();
            return new InvalidDataException(string.IsNullOrEmpty(message) ? "Could not render SVG." : message);
        }

        private static void StopRenderer(Process process)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
        }
    }
}
