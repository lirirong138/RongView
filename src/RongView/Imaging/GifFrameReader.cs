using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Imaging = System.Drawing.Imaging;

namespace RongView
{
    // GDI+ composites GIF sub-rectangles and disposal methods. Decode on one worker,
    // keep only the current rendered frame, and retain the stream until disposal.
    internal sealed class GifFrameReader : IDisposable
    {
        private Stream stream;
        private Drawing.Image gif;
        private byte[] delays;
        public int Width { get { return gif.Width; } }
        public int Height { get { return gif.Height; } }
        public int FrameCount { get; private set; }
        public int PlayCount { get; private set; } // 0 = infinite; no loop extension = once.

        public GifFrameReader(string path)
        {
            try
            {
                stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                PlayCount = ReadPlayCount(stream);
                stream.Position = 0;
                gif = Drawing.Image.FromStream(stream, true, false);
                FrameCount = gif.GetFrameCount(Imaging.FrameDimension.Time);
                delays = ReadProperty(0x5100);
            }
            catch { Dispose(); throw; }
        }

        private byte[] ReadProperty(int id)
        {
            try { return gif.GetPropertyItem(id).Value; }
            catch (ArgumentException) { return null; }
        }

        // GDI+ synthesizes a zero loop-count property even when the GIF has no
        // looping extension. Read the container to distinguish once from forever.
        private static int ReadPlayCount(Stream input)
        {
            var header = new byte[13];
            ReadExactly(input, header);
            if (header[0] != 'G' || header[1] != 'I' || header[2] != 'F') throw new InvalidDataException("Invalid GIF header.");
            if ((header[10] & 128) != 0) Skip(input, 3 * (1 << ((header[10] & 7) + 1)));
            while (true)
            {
                var kind = input.ReadByte();
                if (kind == 0x3b || kind < 0) return 1;
                if (kind == 0x2c)
                {
                    var descriptor = new byte[9]; ReadExactly(input, descriptor);
                    if ((descriptor[8] & 128) != 0) Skip(input, 3 * (1 << ((descriptor[8] & 7) + 1)));
                    Skip(input, 1); // LZW minimum code size.
                    SkipBlocks(input);
                }
                else if (kind == 0x21)
                {
                    var label = input.ReadByte();
                    if (label == 0xff)
                    {
                        var size = input.ReadByte(); if (size < 0) throw new EndOfStreamException();
                        if (size == 0) continue;
                        var identifier = new byte[size]; ReadExactly(input, identifier);
                        var name = System.Text.Encoding.ASCII.GetString(identifier);
                        if (name == "NETSCAPE2.0" || name == "ANIMEXTS1.0")
                        {
                            var count = input.ReadByte(); if (count < 0) throw new EndOfStreamException();
                            var data = new byte[count]; ReadExactly(input, data);
                            if (count >= 3 && data[0] == 1)
                            {
                                var repeats = data[1] | (data[2] << 8);
                                return repeats == 0 ? 0 : repeats + 1;
                            }
                            if (count == 0) continue;
                        }
                    }
                    SkipBlocks(input);
                }
                else throw new InvalidDataException("Invalid GIF block.");
            }
        }

        private static void ReadExactly(Stream input, byte[] buffer)
        {
            var offset = 0;
            while (offset < buffer.Length)
            {
                var read = input.Read(buffer, offset, buffer.Length - offset);
                if (read == 0) throw new EndOfStreamException();
                offset += read;
            }
        }

        private static void Skip(Stream input, int count)
        {
            if (count > input.Length - input.Position) throw new EndOfStreamException();
            input.Seek(count, SeekOrigin.Current);
        }

        private static void SkipBlocks(Stream input)
        {
            int size;
            while ((size = input.ReadByte()) > 0) Skip(input, size);
            if (size < 0) throw new EndOfStreamException();
        }

        public int DelayMilliseconds(int index)
        {
            var ticks = delays != null && delays.Length >= (index + 1) * 4 ? BitConverter.ToUInt32(delays, index * 4) : 10;
            return ticks < 2 ? 100 : (int)Math.Min(ticks, 65535u) * 10;
        }

        public BitmapSource RenderFrame(int index, int maxDimension)
        {
            gif.SelectActiveFrame(Imaging.FrameDimension.Time, index);
            var scale = maxDimension > 0 ? Math.Min(1, maxDimension / (double)Math.Max(Width, Height)) : 1;
            var width = Math.Max(1, (int)Math.Round(Width * scale));
            var height = Math.Max(1, (int)Math.Round(Height * scale));
            using (var canvas = new Drawing.Bitmap(width, height, Imaging.PixelFormat.Format32bppPArgb))
            {
                using (var graphics = Drawing.Graphics.FromImage(canvas))
                {
                    graphics.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                    graphics.Clear(Drawing.Color.Transparent);
                    graphics.DrawImage(gif, new Drawing.Rectangle(0, 0, width, height), 0, 0, Width, Height, Drawing.GraphicsUnit.Pixel);
                }
                var data = canvas.LockBits(new Drawing.Rectangle(0, 0, width, height), Imaging.ImageLockMode.ReadOnly, Imaging.PixelFormat.Format32bppPArgb);
                try
                {
                    var stride = checked(width * 4);
                    var pixels = new byte[checked(stride * height)];
                    for (var row = 0; row < height; row++) Marshal.Copy(IntPtr.Add(data.Scan0, row * data.Stride), pixels, row * stride, stride);
                    var frame = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
                    frame.Freeze();
                    return frame;
                }
                finally { canvas.UnlockBits(data); }
            }
        }

        public void Dispose()
        {
            if (gif != null) { gif.Dispose(); gif = null; }
            if (stream != null) { stream.Dispose(); stream = null; }
        }
    }
}
