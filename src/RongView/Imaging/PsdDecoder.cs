using System;
using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RongView
{
    internal static class PsdDecoder
    {
        private const int PsdMaxDimension = 30000;
        private const int PsbMaxDimension = 300000;
        private const long MaxDecodedPixelCount = 40000000;
        private const int MaxRleRowCount = 20000000;
        private const long MaxDecodeBytes = 512L * 1024 * 1024;

        private sealed class PhotoshopHeader
        {
            public ushort Version;
            public int ChannelCount;
            public int Width;
            public int Height;
            public int Depth;
            public int ColorMode;

            public bool IsPsb { get { return Version == 2; } }
            public string FormatName { get { return IsPsb ? "PSB" : "PSD"; } }
        }

        public static void ReadDimensions(string path, out int width, out int height)
        {
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new BinaryReader(stream))
            {
                var header = ReadHeader(reader, stream);
                width = header.Width;
                height = header.Height;
            }
        }

        public static BitmapSource Decode(string path, int decodeWidth)
        {
            return Decode(path, decodeWidth, CancellationToken.None);
        }

        public static BitmapSource Decode(string path, int decodeWidth, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new BinaryReader(stream))
            {
                var header = ReadHeader(reader, stream);
                ValidateCompositeHeader(header);

                // Color mode data and image resources keep 32-bit lengths in both PSD and PSB.
                SkipSection(reader, stream, false);
                SkipSection(reader, stream, false);
                // Layer and mask information is the section whose length becomes 64-bit in PSB.
                SkipSection(reader, stream, header.IsPsb);

                if (stream.Length - stream.Position < 2)
                {
                    throw new NotSupportedException(header.FormatName + " 未包含可供看图软件预览的合成图。请在 Photoshop 中开启“最大兼容性”后重新保存。");
                }

                var compression = ReadUInt16BigEndian(reader);
                if (compression != 0 && compression != 1)
                {
                    throw new NotSupportedException("当前 " + header.FormatName + " 预览支持 Raw 和 RLE 合成图；此文件使用了暂不支持的 ZIP 压缩。可先在 Photoshop 中导出一份兼容预览。");
                }

                int targetWidth;
                int targetHeight;
                CalculateTargetSize(header.Width, header.Height, decodeWidth, out targetWidth, out targetHeight);
                var targetPixelCount = (long)targetWidth * targetHeight;
                if (targetPixelCount > MaxDecodedPixelCount)
                {
                    throw new NotSupportedException(header.FormatName + " 全分辨率尺寸过大。适应窗口预览仍可使用；如需原始尺寸操作，请先在 Photoshop 中导出较小版本。");
                }

                var storedChannelCount = GetStoredChannelCount(header.ColorMode, header.ChannelCount);
                // Include sampled channels, BGRA staging, WPF's pixel copy and the row table.
                var workingBytes = targetPixelCount * (storedChannelCount + 8L) +
                    (compression == 1 ? (long)header.ChannelCount * header.Height * 4 : 0) +
                    ((long)header.Width * 8 + header.Height * 4L + targetWidth * 4L);
                if (workingBytes > MaxDecodeBytes)
                    throw new NotSupportedException(header.FormatName + " 解码内存需求过大，请使用适应窗口预览或导出较小版本。");
                if (compression == 0 && (long)header.Width * header.Height * header.ChannelCount * (header.Depth / 8) > stream.Length - stream.Position)
                    throw new EndOfStreamException("PSD/PSB Raw data is truncated.");
                cancellationToken.ThrowIfCancellationRequested();
                var pixelsPerChannel = checked(targetWidth * targetHeight);
                var channels = new byte[storedChannelCount][];
                for (var channel = 0; channel < storedChannelCount; channel++)
                {
                    channels[channel] = new byte[pixelsPerChannel];
                }

                var sourceColumns = BuildSourceCoordinates(header.Width, targetWidth);
                var targetRowsBySource = BuildTargetRowsBySource(header.Height, targetHeight);
                var bytesPerSample = header.Depth / 8;

                if (compression == 0)
                {
                    ReadRawChannels(reader, channels, header.ChannelCount, header.Width, header.Height, bytesPerSample, sourceColumns, targetRowsBySource, targetWidth, cancellationToken);
                }
                else
                {
                    ReadRleChannels(reader, channels, header, bytesPerSample, sourceColumns, targetRowsBySource, targetWidth, cancellationToken);
                }

                return CreateBitmap(header, channels, targetWidth, targetHeight, cancellationToken);
            }
        }

        private static PhotoshopHeader ReadHeader(BinaryReader reader, Stream stream)
        {
            if (ReadAscii(reader, 4) != "8BPS")
            {
                throw new InvalidDataException("不是有效的 PSD/PSB 文件。");
            }

            var version = ReadUInt16BigEndian(reader);
            if (version != 1 && version != 2)
            {
                throw new NotSupportedException("无法识别的 Photoshop 文档版本。");
            }

            SkipExactly(stream, 6);
            var header = new PhotoshopHeader
            {
                Version = version,
                ChannelCount = ReadUInt16BigEndian(reader),
                Height = ReadInt32BigEndian(reader),
                Width = ReadInt32BigEndian(reader),
                Depth = ReadUInt16BigEndian(reader),
                ColorMode = ReadUInt16BigEndian(reader)
            };

            var maxDimension = header.IsPsb ? PsbMaxDimension : PsdMaxDimension;
            if (header.Width <= 0 || header.Height <= 0 || header.Width > maxDimension || header.Height > maxDimension)
            {
                throw new InvalidDataException(header.FormatName + " 尺寸无效或超出格式上限。");
            }

            if (header.ChannelCount < 1 || header.ChannelCount > 56)
            {
                throw new InvalidDataException(header.FormatName + " 通道数量无效。");
            }

            return header;
        }

        private static void ValidateCompositeHeader(PhotoshopHeader header)
        {
            if (header.Depth != 8 && header.Depth != 16)
            {
                throw new NotSupportedException("当前支持 8 位和 16 位 " + header.FormatName + " 合成图预览。");
            }

            if (header.ColorMode != 1 && header.ColorMode != 3 && header.ColorMode != 4)
            {
                throw new NotSupportedException("当前支持灰度、RGB 和 CMYK 模式的 " + header.FormatName + " 合成图预览。");
            }

            if (header.ColorMode == 3 && header.ChannelCount < 3)
            {
                throw new InvalidDataException("RGB " + header.FormatName + " 缺少颜色通道。");
            }

            if (header.ColorMode == 4 && header.ChannelCount < 4)
            {
                throw new InvalidDataException("CMYK " + header.FormatName + " 缺少颜色通道。");
            }
        }

        private static int GetStoredChannelCount(int colorMode, int channelCount)
        {
            var required = colorMode == 1 ? 2 : (colorMode == 3 ? 4 : 5);
            return Math.Min(channelCount, required);
        }

        private static void CalculateTargetSize(int width, int height, int decodeWidth, out int targetWidth, out int targetHeight)
        {
            if (decodeWidth <= 0 || width <= decodeWidth)
            {
                targetWidth = width;
                targetHeight = height;
                return;
            }

            targetWidth = decodeWidth;
            targetHeight = Math.Max(1, (int)Math.Round((double)height * targetWidth / width));
        }

        private static int[] BuildSourceCoordinates(int sourceLength, int targetLength)
        {
            var coordinates = new int[targetLength];
            for (var target = 0; target < targetLength; target++)
            {
                var source = (int)(((long)(target * 2 + 1) * sourceLength) / ((long)targetLength * 2));
                coordinates[target] = Math.Min(sourceLength - 1, source);
            }
            return coordinates;
        }

        private static int[] BuildTargetRowsBySource(int sourceHeight, int targetHeight)
        {
            var rows = new int[sourceHeight];
            for (var row = 0; row < rows.Length; row++) rows[row] = -1;

            var sourceRows = BuildSourceCoordinates(sourceHeight, targetHeight);
            for (var targetRow = 0; targetRow < sourceRows.Length; targetRow++)
            {
                rows[sourceRows[targetRow]] = targetRow;
            }
            return rows;
        }

        private static void ReadRawChannels(BinaryReader reader, byte[][] channels, int sourceChannelCount, int width, int height, int bytesPerSample, int[] sourceColumns, int[] targetRowsBySource, int targetWidth, CancellationToken cancellationToken)
        {
            var rowByteLength = checked(width * bytesPerSample);
            var decodedRow = new byte[rowByteLength];
            for (var channel = 0; channel < sourceChannelCount; channel++)
            {
                for (var row = 0; row < height; row++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var targetRow = targetRowsBySource[row];
                    if (channel >= channels.Length || targetRow < 0)
                    {
                        SkipExactly(reader.BaseStream, rowByteLength);
                        continue;
                    }

                    ReadExactly(reader, decodedRow, rowByteLength);
                    SampleRow(decodedRow, channels[channel], targetRow, sourceColumns, targetWidth, bytesPerSample);
                }
            }
        }

        private static void ReadRleChannels(BinaryReader reader, byte[][] channels, PhotoshopHeader header, int bytesPerSample, int[] sourceColumns, int[] targetRowsBySource, int targetWidth, CancellationToken cancellationToken)
        {
            var rowCountLong = (long)header.ChannelCount * header.Height;
            if (rowCountLong > MaxRleRowCount)
            {
                throw new NotSupportedException(header.FormatName + " 的 RLE 行表过大，无法安全预览。");
            }

            var rowCount = (int)rowCountLong;
            if (rowCountLong * (header.IsPsb ? 4 : 2) > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new EndOfStreamException("PSD/PSB RLE row table is truncated.");
            var rowLengths = new uint[rowCount];
            long encodedTotal = 0;
            for (var i = 0; i < rowCount; i++)
            {
                if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
                rowLengths[i] = header.IsPsb ? ReadUInt32BigEndian(reader) : ReadUInt16BigEndian(reader);
                // Bound allocation even for malicious PSB row lengths or excessive no-op runs.
                if (rowLengths[i] > (long)header.Width * bytesPerSample * 2 + 1024)
                    throw new InvalidDataException(header.FormatName + " RLE 行长度超出安全上限。");
                encodedTotal += rowLengths[i];
            }
            if (encodedTotal > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new EndOfStreamException("PSD/PSB RLE data is truncated.");

            var decodedRowLength = checked(header.Width * bytesPerSample);
            var decodedRow = new byte[decodedRowLength];
            for (var channel = 0; channel < header.ChannelCount; channel++)
            {
                for (var row = 0; row < header.Height; row++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var encodedLengthValue = rowLengths[channel * header.Height + row];
                    if (encodedLengthValue > int.MaxValue)
                    {
                        throw new InvalidDataException(header.FormatName + " RLE 行长度无效。");
                    }

                    var encodedLength = (int)encodedLengthValue;
                    var targetRow = targetRowsBySource[row];
                    if (channel >= channels.Length || targetRow < 0)
                    {
                        SkipExactly(reader.BaseStream, encodedLength);
                        continue;
                    }

                    var encoded = new byte[encodedLength];
                    ReadExactly(reader, encoded, encodedLength);
                    DecodePackBits(encoded, decodedRow, header.FormatName);
                    SampleRow(decodedRow, channels[channel], targetRow, sourceColumns, targetWidth, bytesPerSample);
                }
            }
        }

        private static void SampleRow(byte[] source, byte[] destination, int targetRow, int[] sourceColumns, int targetWidth, int bytesPerSample)
        {
            var destinationOffset = targetRow * targetWidth;
            for (var targetX = 0; targetX < targetWidth; targetX++)
            {
                // For 16-bit Photoshop data the high byte is the 8-bit preview value.
                destination[destinationOffset + targetX] = source[sourceColumns[targetX] * bytesPerSample];
            }
        }

        private static BitmapSource CreateBitmap(PhotoshopHeader header, byte[][] channels, int width, int height, CancellationToken cancellationToken)
        {
            var pixelsPerChannel = checked(width * height);
            var stride = checked(width * 4);
            var bgra = new byte[checked(stride * height)];
            for (var i = 0; i < pixelsPerChannel; i++)
            {
                if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
                byte r;
                byte g;
                byte b;
                byte a = 255;
                if (header.ColorMode == 1)
                {
                    r = g = b = channels[0][i];
                    if (header.ChannelCount == 2) a = channels[1][i];
                }
                else if (header.ColorMode == 3)
                {
                    r = channels[0][i];
                    g = channels[1][i];
                    b = channels[2][i];
                    if (header.ChannelCount == 4) a = channels[3][i];
                }
                else
                {
                    // Photoshop stores CMYK composite samples inverted: 0 means 100% ink and 255 means 0% ink.
                    var k = channels[3][i] / 255d;
                    r = (byte)Math.Round(channels[0][i] * k);
                    g = (byte)Math.Round(channels[1][i] * k);
                    b = (byte)Math.Round(channels[2][i] * k);
                    if (header.ChannelCount == 5) a = channels[4][i];
                }

                var offset = i * 4;
                bgra[offset] = b;
                bgra[offset + 1] = g;
                bgra[offset + 2] = r;
                bgra[offset + 3] = a;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgra, stride);
            bitmap.Freeze();
            return bitmap;
        }

        private static void DecodePackBits(byte[] encoded, byte[] destination, string formatName)
        {
            var sourceIndex = 0;
            var destinationIndex = 0;
            while (sourceIndex < encoded.Length)
            {
                var header = unchecked((sbyte)encoded[sourceIndex++]);
                if (header >= 0)
                {
                    var count = header + 1;
                    if (sourceIndex + count > encoded.Length || destinationIndex + count > destination.Length)
                    {
                        throw new InvalidDataException(formatName + " RLE 数据损坏。");
                    }
                    Buffer.BlockCopy(encoded, sourceIndex, destination, destinationIndex, count);
                    sourceIndex += count;
                    destinationIndex += count;
                }
                else if (header != -128)
                {
                    var count = 1 - header;
                    if (sourceIndex >= encoded.Length || destinationIndex + count > destination.Length)
                    {
                        throw new InvalidDataException(formatName + " RLE 数据损坏。");
                    }
                    var value = encoded[sourceIndex++];
                    for (var i = 0; i < count; i++) destination[destinationIndex++] = value;
                }
            }

            if (destinationIndex != destination.Length)
            {
                throw new InvalidDataException(formatName + " RLE 行长度无效。");
            }
        }

        private static void SkipSection(BinaryReader reader, Stream stream, bool use64BitLength)
        {
            long length;
            if (use64BitLength)
            {
                var unsignedLength = ReadUInt64BigEndian(reader);
                if (unsignedLength > long.MaxValue) throw new InvalidDataException("PSB 区块长度无效。");
                length = (long)unsignedLength;
            }
            else
            {
                length = ReadUInt32BigEndian(reader);
            }
            SkipExactly(stream, length);
        }

        private static void SkipExactly(Stream stream, long count)
        {
            if (count < 0 || count > stream.Length - stream.Position) throw new EndOfStreamException();
            stream.Seek(count, SeekOrigin.Current);
        }

        private static void ReadExactly(BinaryReader reader, byte[] destination, int count)
        {
            var offset = 0;
            while (offset < count)
            {
                var read = reader.Read(destination, offset, count - offset);
                if (read <= 0) throw new EndOfStreamException();
                offset += read;
            }
        }

        private static string ReadAscii(BinaryReader reader, int count)
        {
            var bytes = reader.ReadBytes(count);
            if (bytes.Length != count) throw new EndOfStreamException();
            return System.Text.Encoding.ASCII.GetString(bytes);
        }

        private static ushort ReadUInt16BigEndian(BinaryReader reader)
        {
            return (ushort)((reader.ReadByte() << 8) | reader.ReadByte());
        }

        private static uint ReadUInt32BigEndian(BinaryReader reader)
        {
            return ((uint)reader.ReadByte() << 24) | ((uint)reader.ReadByte() << 16) | ((uint)reader.ReadByte() << 8) | reader.ReadByte();
        }

        private static ulong ReadUInt64BigEndian(BinaryReader reader)
        {
            return ((ulong)ReadUInt32BigEndian(reader) << 32) | ReadUInt32BigEndian(reader);
        }

        private static int ReadInt32BigEndian(BinaryReader reader)
        {
            var value = ReadUInt32BigEndian(reader);
            if (value > int.MaxValue) throw new InvalidDataException("PSD/PSB 尺寸无效。");
            return (int)value;
        }
    }
}
