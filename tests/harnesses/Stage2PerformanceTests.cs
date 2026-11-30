using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RongView
{
    internal static class Stage2PerformanceTests
    {
        [STAThread]
        public static int Main()
        {
            var testRoot = Path.Combine(Path.GetTempPath(), "RongView-Stage2-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(testRoot);
            try
            {
                TestNaturalSort();
                TestLargeFolder(testRoot);
                TestImagePipeline(testRoot);
                TestExifMetadata(testRoot);
                TestPhotoshopLargeDocument(testRoot);
                Console.WriteLine("STAGE2_TESTS=PASS");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("STAGE2_TESTS=FAIL");
                Console.Error.WriteLine(ex);
                return 1;
            }
            finally
            {
                var fullRoot = Path.GetFullPath(testRoot);
                var fullTemp = Path.GetFullPath(Path.GetTempPath());
                if (fullRoot.StartsWith(fullTemp, StringComparison.OrdinalIgnoreCase) && Directory.Exists(fullRoot))
                {
                    Directory.Delete(fullRoot, true);
                }
            }
        }

        private static void TestNaturalSort()
        {
            var values = new List<string> { "image10.png", "image2.png", "image01.png", "image1.png" };
            values.Sort((left, right) => NaturalStringComparer.Compare(left, right));
            var actual = string.Join(",", values.ToArray());
            const string expected = "image1.png,image01.png,image2.png,image10.png";
            Assert(actual == expected, "Natural sort mismatch: " + actual);
            Console.WriteLine("NATURAL_SORT=" + actual);
        }

        private static void TestLargeFolder(string testRoot)
        {
            var folder = Path.Combine(testRoot, "large-folder");
            Directory.CreateDirectory(folder);
            const int count = 20000;
            for (var i = count; i >= 1; i--)
            {
                using (File.Create(Path.Combine(folder, "image" + i + ".jpg"))) { }
            }

            var timer = Stopwatch.StartNew();
            var result = FolderCatalogService.Scan(
                folder,
                path => string.Equals(Path.GetExtension(path), ".jpg", StringComparison.OrdinalIgnoreCase),
                FolderCatalogService.NameAscending,
                CancellationToken.None,
                null);
            timer.Stop();
            Assert(result.Count == count, "Large folder count mismatch.");
            Assert(Path.GetFileName(result[0]) == "image1.jpg", "Large folder first item mismatch.");
            Assert(Path.GetFileName(result[9]) == "image10.jpg", "Large folder natural order mismatch.");

            var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            var cancellationObserved = false;
            try
            {
                FolderCatalogService.Scan(folder, path => true, FolderCatalogService.NameAscending, cancelled.Token, null);
            }
            catch (OperationCanceledException)
            {
                cancellationObserved = true;
            }
            Assert(cancellationObserved, "Folder scan did not observe cancellation.");
            Console.WriteLine("FOLDER_SCAN_COUNT=" + result.Count);
            Console.WriteLine("FOLDER_SCAN_MS=" + timer.ElapsedMilliseconds);
            Console.WriteLine("FOLDER_CANCEL=PASS");
        }

        private static void TestImagePipeline(string testRoot)
        {
            const int width = 2048;
            const int height = 1536;
            var stride = width * 4;
            var pixels = new byte[stride * height];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var index = y * stride + x * 4;
                    pixels[index] = (byte)(x % 256);
                    pixels[index + 1] = (byte)(y % 256);
                    pixels[index + 2] = (byte)((x + y) % 256);
                    pixels[index + 3] = 255;
                }
            }

            var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            source.Freeze();
            var inputPath = Path.Combine(testRoot, "pipeline-input.png");
            var outputPath = Path.Combine(testRoot, "pipeline-output.jpg");
            var smallPath = Path.Combine(testRoot, "small-input.png");
            var portraitPath = Path.Combine(testRoot, "portrait-input.png");

            var timer = Stopwatch.StartNew();
            ImageProcessingService.SaveAsync(inputPath, source, "PNG", 95, CancellationToken.None).GetAwaiter().GetResult();
            var smallSource = new CroppedBitmap(source, new Int32Rect(0, 0, 64, 32));
            smallSource.Freeze();
            ImageProcessingService.SaveAsync(smallPath, smallSource, "PNG", 95, CancellationToken.None).GetAwaiter().GetResult();
            var smallPreview = ImageProcessingService.DecodeResultAsync(smallPath, 512, CancellationToken.None).GetAwaiter().GetResult();
            Assert(smallPreview.IsFullResolution && smallPreview.Bitmap.PixelWidth == 64 && smallPreview.Bitmap.PixelHeight == 32,
                "Small image was unnecessarily enlarged.");

            var portraitSource = new CroppedBitmap(source, new Int32Rect(0, 0, 256, 1536));
            portraitSource.Freeze();
            ImageProcessingService.SaveAsync(portraitPath, portraitSource, "PNG", 95, CancellationToken.None).GetAwaiter().GetResult();
            var portraitPreview = ImageProcessingService.DecodeResultAsync(portraitPath, 512, CancellationToken.None).GetAwaiter().GetResult();
            Assert(portraitPreview.OriginalWidth == 256 && portraitPreview.OriginalHeight == 1536, "Preview lost original dimensions.");
            Assert(portraitPreview.Bitmap.PixelHeight <= 512 && portraitPreview.Bitmap.PixelHeight >= 500 && portraitPreview.Bitmap.PixelWidth <= 86,
                "Portrait preview was not constrained by its longest edge: " + portraitPreview.Bitmap.PixelWidth + "x" + portraitPreview.Bitmap.PixelHeight);

            var preview = ImageProcessingService.DecodeAsync(inputPath, 512, CancellationToken.None).GetAwaiter().GetResult();
            Assert(preview.PixelWidth <= 512, "Preview decode width was not constrained.");
            var full = ImageProcessingService.LoadForOutputAsync(inputPath, 90, true, CancellationToken.None).GetAwaiter().GetResult();
            var resized = ImageProcessingService.ResizeAsync(full, 800, 600, CancellationToken.None).GetAwaiter().GetResult();
            ImageProcessingService.SaveAsync(outputPath, resized, "JPEG", 90, CancellationToken.None).GetAwaiter().GetResult();
            timer.Stop();

            using (var stream = File.OpenRead(outputPath))
            {
                var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                Assert(frame.PixelWidth == 800 && frame.PixelHeight == 600, "Output dimensions mismatch.");
            }

            var mosaicTimer = Stopwatch.StartNew();
            var mosaic = ImageProcessingService.CreateMosaicPreview(source, new Int32Rect(0, 0, width, height), 12);
            mosaicTimer.Stop();
            Assert(mosaic.PixelWidth == 171 && mosaic.PixelHeight == 128, "Mosaic preview dimensions mismatch.");
            Console.WriteLine("IMAGE_PIPELINE_MS=" + timer.ElapsedMilliseconds);
            Console.WriteLine("MOSAIC_MS=" + mosaicTimer.ElapsedMilliseconds);
            Console.WriteLine("IMAGE_OUTPUT=800x600");
            Console.WriteLine("SMALL_IMAGE_NO_UPSCALE=PASS");
            Console.WriteLine("PORTRAIT_LONG_EDGE=PASS");
        }

        private static void TestExifMetadata(string testRoot)
        {
            // Asymmetric dimensions catch orientation regressions in the lazy metadata path.
            var pixels = new byte[80 * 40 * 4];
            for (int i = 0; i < pixels.Length; i += 4) { pixels[i + 2] = 255; pixels[i + 3] = 255; }
            var source = BitmapSource.Create(80, 40, 96, 96, PixelFormats.Bgra32, null, pixels, 320);
            source.Freeze();
            for (ushort orientation = 1; orientation <= 8; orientation++)
            {
                var path = Path.Combine(testRoot, "orientation-" + orientation + ".jpg");
                var metadata = new BitmapMetadata("jpg");
                metadata.SetQuery("/app1/ifd/{ushort=274}", orientation);
                var encoder = new JpegBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(source, null, metadata, null));
                using (var stream = File.Create(path)) encoder.Save(stream);
                ushort read;
                Assert(ImageProcessingService.TryReadExifOrientation(path, out read) && read == orientation, "EXIF orientation was lost.");
                var decoded = ImageProcessingService.DecodeResult(path, 0, CancellationToken.None);
                Assert(decoded.Bitmap.IsFrozen && decoded.IsFullResolution, "Full-resolution output contract changed.");
                Assert(decoded.Bitmap.PixelWidth == (orientation >= 5 ? 40 : 80) && decoded.Bitmap.PixelHeight == (orientation >= 5 ? 80 : 40), "EXIF dimensions incorrect.");
                var thumbnail = ImageProcessingService.DecodeResult(path, 20, CancellationToken.None);
                Assert(thumbnail.OriginalWidth == decoded.Bitmap.PixelWidth && thumbnail.OriginalHeight == decoded.Bitmap.PixelHeight,
                    "Oriented preview lost original dimensions.");
                // The decoder and metadata reader must both release the file immediately.
                using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            }
            Console.WriteLine("EXIF_ORIENTATIONS_1_TO_8=PASS");

            const int width = 6000, height = 4000;
            var largePixels = new byte[width * height * 3];
            new Random(42).NextBytes(largePixels);
            var large = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, largePixels, width * 3);
            var largePath = Path.Combine(testRoot, "metadata-benchmark.jpg");
            var largeMetadata = new BitmapMetadata("jpg"); largeMetadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
            var jpg = new JpegBitmapEncoder { QualityLevel = 85 };
            jpg.Frames.Add(BitmapFrame.Create(large, null, largeMetadata, null));
            using (var stream = File.Create(largePath)) jpg.Save(stream);
            var legacyTimes = new List<double>(); var lazyTimes = new List<double>();
            for (int iteration = 0; iteration < 6; iteration++)
            {
                var timer = Stopwatch.StartNew();
                using (var stream = File.OpenRead(largePath))
                {
                    var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    var metadata = (BitmapMetadata)decoder.Frames[0].Metadata;
                    Assert(Convert.ToUInt16(metadata.GetQuery("/app1/ifd/{ushort=274}")) == 6, "Legacy fixture invalid.");
                }
                timer.Stop(); if (iteration > 0) legacyTimes.Add(timer.Elapsed.TotalMilliseconds);
                timer.Restart(); ushort read;
                Assert(ImageProcessingService.TryReadExifOrientation(largePath, out read) && read == 6, "Large image metadata invalid.");
                timer.Stop(); if (iteration > 0) lazyTimes.Add(timer.Elapsed.TotalMilliseconds);
            }
            legacyTimes.Sort(); lazyTimes.Sort();
            Console.WriteLine("EXIF_24MP_LEGACY_MEDIAN_MS=" + legacyTimes[2].ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
            Console.WriteLine("EXIF_24MP_LAZY_MEDIAN_MS=" + lazyTimes[2].ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
        }

        private static void TestPhotoshopLargeDocument(string testRoot)
        {
            var red = new byte[] { 255, 0, 0, 255 };
            var green = new byte[] { 0, 255, 0, 255 };
            var blue = new byte[] { 0, 0, 255, 255 };
            var channels = new[] { red, green, blue };

            var rawPath = Path.Combine(testRoot, "raw-8bit.psb");
            WritePhotoshopComposite(rawPath, 2, 2, 2, 8, false, channels);
            var retainedFixture = Environment.GetEnvironmentVariable("RONGVIEW_PSB_FIXTURE");
            if (!string.IsNullOrWhiteSpace(retainedFixture))
            {
                var fixtureDirectory = Path.GetDirectoryName(retainedFixture);
                if (!string.IsNullOrWhiteSpace(fixtureDirectory)) Directory.CreateDirectory(fixtureDirectory);
                File.Copy(rawPath, retainedFixture, true);
            }
            int width;
            int height;
            PsdDecoder.ReadDimensions(rawPath, out width, out height);
            Assert(width == 2 && height == 2, "PSB dimensions were not read correctly.");
            var rawResult = ImageProcessingService.DecodeResultAsync(rawPath, 512, CancellationToken.None).GetAwaiter().GetResult();
            Assert(rawResult.IsFullResolution, "Small PSB should be decoded at full resolution.");
            AssertPixels(rawResult.Bitmap, new byte[]
            {
                0, 0, 255, 255,
                0, 255, 0, 255,
                255, 0, 0, 255,
                255, 255, 255, 255
            }, "PSB Raw 8-bit pixels");

            var rlePath = Path.Combine(testRoot, "rle-8bit.psb");
            WritePhotoshopComposite(rlePath, 2, 2, 2, 8, true, channels);
            AssertPixels(PsdDecoder.Decode(rlePath, 0), new byte[]
            {
                0, 0, 255, 255,
                0, 255, 0, 255,
                255, 0, 0, 255,
                255, 255, 255, 255
            }, "PSB RLE 8-bit pixels");

            var psdRegressionPath = Path.Combine(testRoot, "rle-8bit.psd");
            WritePhotoshopComposite(psdRegressionPath, 1, 2, 2, 8, true, channels);
            AssertPixels(PsdDecoder.Decode(psdRegressionPath, 0), new byte[]
            {
                0, 0, 255, 255,
                0, 255, 0, 255,
                255, 0, 0, 255,
                255, 255, 255, 255
            }, "PSD RLE regression pixels");

            var sixteenBitPath = Path.Combine(testRoot, "raw-16bit.psb");
            WritePhotoshopComposite(sixteenBitPath, 2, 2, 1, 16, false, new[]
            {
                new byte[] { 12, 210 },
                new byte[] { 34, 180 },
                new byte[] { 56, 150 }
            });
            AssertPixels(PsdDecoder.Decode(sixteenBitPath, 0), new byte[]
            {
                56, 34, 12, 255,
                150, 180, 210, 255
            }, "PSB Raw 16-bit pixels");

            const int largeWidth = 100000;
            const int largeHeight = 2;
            var largeChannels = new byte[3][];
            for (var channel = 0; channel < largeChannels.Length; channel++)
            {
                largeChannels[channel] = new byte[largeWidth * largeHeight];
                for (var i = 0; i < largeChannels[channel].Length; i++)
                {
                    largeChannels[channel][i] = (byte)(40 + channel * 60);
                }
            }
            var largePath = Path.Combine(testRoot, "large-canvas.psb");
            WritePhotoshopComposite(largePath, 2, largeWidth, largeHeight, 8, false, largeChannels);
            PsdDecoder.ReadDimensions(largePath, out width, out height);
            Assert(width == largeWidth && height == largeHeight, "Large PSB header dimensions were rejected.");
            var largePreview = PsdDecoder.Decode(largePath, 1000);
            Assert(largePreview.PixelWidth == 1000 && largePreview.PixelHeight == 1, "Large PSB preview dimensions mismatch.");

            Console.WriteLine("PSB_RAW_8=PASS");
            Console.WriteLine("PSB_RLE_8=PASS");
            Console.WriteLine("PSB_RAW_16=PASS");
            Console.WriteLine("PSD_RLE_REGRESSION=PASS");
            Console.WriteLine("PSB_LARGE_PREVIEW=" + largePreview.PixelWidth + "x" + largePreview.PixelHeight);
        }

        private static void WritePhotoshopComposite(string path, ushort version, int width, int height, ushort depth, bool useRle, byte[][] channels)
        {
            using (var stream = File.Create(path))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(System.Text.Encoding.ASCII.GetBytes("8BPS"));
                WriteUInt16BigEndian(writer, version);
                writer.Write(new byte[6]);
                WriteUInt16BigEndian(writer, (ushort)channels.Length);
                WriteUInt32BigEndian(writer, (uint)height);
                WriteUInt32BigEndian(writer, (uint)width);
                WriteUInt16BigEndian(writer, depth);
                WriteUInt16BigEndian(writer, 3);
                WriteUInt32BigEndian(writer, 0);
                WriteUInt32BigEndian(writer, 0);
                if (version == 2) WriteUInt64BigEndian(writer, 0);
                else WriteUInt32BigEndian(writer, 0);
                WriteUInt16BigEndian(writer, useRle ? (ushort)1 : (ushort)0);

                var bytesPerSample = depth / 8;
                if (!useRle)
                {
                    for (var channel = 0; channel < channels.Length; channel++)
                    {
                        for (var i = 0; i < channels[channel].Length; i++)
                        {
                            writer.Write(channels[channel][i]);
                            if (bytesPerSample == 2) writer.Write((byte)0x7f);
                        }
                    }
                    return;
                }

                var encodedRows = new List<byte[]>();
                for (var channel = 0; channel < channels.Length; channel++)
                {
                    for (var row = 0; row < height; row++)
                    {
                        var rowBytes = new byte[width * bytesPerSample];
                        for (var x = 0; x < width; x++)
                        {
                            rowBytes[x * bytesPerSample] = channels[channel][row * width + x];
                            if (bytesPerSample == 2) rowBytes[x * bytesPerSample + 1] = 0x7f;
                        }
                        encodedRows.Add(EncodePackBitsLiterals(rowBytes));
                    }
                }

                foreach (var encodedRow in encodedRows)
                {
                    if (version == 2) WriteUInt32BigEndian(writer, (uint)encodedRow.Length);
                    else WriteUInt16BigEndian(writer, (ushort)encodedRow.Length);
                }
                foreach (var encodedRow in encodedRows) writer.Write(encodedRow);
            }
        }

        private static byte[] EncodePackBitsLiterals(byte[] source)
        {
            using (var stream = new MemoryStream())
            {
                var offset = 0;
                while (offset < source.Length)
                {
                    var count = Math.Min(128, source.Length - offset);
                    stream.WriteByte((byte)(count - 1));
                    stream.Write(source, offset, count);
                    offset += count;
                }
                return stream.ToArray();
            }
        }

        private static void AssertPixels(BitmapSource bitmap, byte[] expected, string message)
        {
            var actual = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyPixels(actual, bitmap.PixelWidth * 4, 0);
            Assert(actual.SequenceEqual(expected), message + " mismatch.");
        }

        private static void WriteUInt16BigEndian(BinaryWriter writer, ushort value)
        {
            writer.Write((byte)(value >> 8));
            writer.Write((byte)value);
        }

        private static void WriteUInt32BigEndian(BinaryWriter writer, uint value)
        {
            writer.Write((byte)(value >> 24));
            writer.Write((byte)(value >> 16));
            writer.Write((byte)(value >> 8));
            writer.Write((byte)value);
        }

        private static void WriteUInt64BigEndian(BinaryWriter writer, ulong value)
        {
            WriteUInt32BigEndian(writer, (uint)(value >> 32));
            WriteUInt32BigEndian(writer, (uint)value);
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
