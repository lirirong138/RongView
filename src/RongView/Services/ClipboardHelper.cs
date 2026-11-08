using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;

namespace RongView
{
    internal static class ClipboardHelper
    {
        private const uint CfDib = 8;
        private const uint CfUnicodeText = 13;
        private const uint GmemMoveable = 0x0002;

        public static bool TrySetImage(BitmapSource source, Window owner)
        {
            if (source == null) return false;

            Exception lastError = null;
            BitmapSource prepared;
            try
            {
                prepared = PrepareImageForClipboard(source);
            }
            catch (Exception ex)
            {
                ShowClipboardError(owner, ex);
                return false;
            }

            try
            {
                if (TrySetDibImage(prepared, owner, out lastError)) return true;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }

            ShowClipboardError(owner, lastError);
            return false;
        }

        public static void SetImageAsync(BitmapSource source, Window owner, Action<bool> completed)
        {
            if (source == null)
            {
                if (completed != null) completed(false);
                return;
            }

            if (source.CanFreeze && !source.IsFrozen) source.Freeze();
            var dispatcher = owner == null ? null : owner.Dispatcher;
            var ownerHandle = GetOwnerHandle(owner);
            var thread = new Thread(() =>
            {
                var success = false;
                try
                {
                    BitmapSource prepared = PrepareImageForClipboard(source);
                    Exception ignored;
                    success = TrySetDibImage(prepared, ownerHandle, out ignored);
                }
                catch
                {
                    success = false;
                }

                if (completed == null) return;
                if (dispatcher != null)
                {
                    dispatcher.BeginInvoke(new Action(() => completed(success)));
                }
                else
                {
                    completed(success);
                }
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        public static bool TrySetText(string text, Window owner)
        {
            if (text == null) return false;

            Exception lastError = null;
            try
            {
                if (TrySetUnicodeText(text, owner, out lastError)) return true;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }

            ShowClipboardError(owner, lastError);
            return false;
        }

        public static void SetTextAsync(string text, Window owner, Action<bool> completed)
        {
            if (text == null)
            {
                if (completed != null) completed(false);
                return;
            }

            var dispatcher = owner == null ? null : owner.Dispatcher;
            var ownerHandle = GetOwnerHandle(owner);
            var thread = new Thread(() =>
            {
                var success = false;
                try
                {
                    Exception error;
                    success = TrySetUnicodeText(text, ownerHandle, out error);
                    if (!success && error != null) RongViewDiagnostics.LogException("Clipboard.Text", error);
                }
                catch (Exception ex)
                {
                    RongViewDiagnostics.LogException("Clipboard.Text", ex);
                }

                if (completed == null) return;
                if (dispatcher != null)
                {
                    dispatcher.BeginInvoke(new Action(() => completed(success)));
                }
                else
                {
                    completed(success);
                }
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        private static BitmapSource PrepareImageForClipboard(BitmapSource source)
        {
            BitmapSource prepared = source;
            if (source.Format != PixelFormats.Bgra32)
            {
                prepared = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            }
            if (prepared.CanFreeze) prepared.Freeze();
            return prepared;
        }

        private static bool TrySetDibImage(BitmapSource source, Window owner, out Exception error)
        {
            return TrySetDibImage(source, GetOwnerHandle(owner), out error);
        }

        private static bool TrySetDibImage(BitmapSource source, IntPtr ownerHandle, out Exception error)
        {
            error = null;
            var dibBytes = CreateDibBytes(source);
            var opened = false;
            for (var attempt = 0; attempt < 20; attempt++)
            {
                if (OpenClipboard(ownerHandle))
                {
                    opened = true;
                    break;
                }
                error = new ExternalException("OpenClipboard failed.", Marshal.GetHRForLastWin32Error());
                Thread.Sleep(50);
            }

            if (!opened) return false;

            var memory = IntPtr.Zero;
            try
            {
                if (!EmptyClipboard())
                {
                    error = new ExternalException("EmptyClipboard failed.", Marshal.GetHRForLastWin32Error());
                    return false;
                }

                memory = GlobalAlloc(GmemMoveable, (UIntPtr)dibBytes.Length);
                if (memory == IntPtr.Zero)
                {
                    error = new OutOfMemoryException("Could not allocate clipboard memory.");
                    return false;
                }

                var pointer = GlobalLock(memory);
                if (pointer == IntPtr.Zero)
                {
                    error = new ExternalException("GlobalLock failed.", Marshal.GetHRForLastWin32Error());
                    return false;
                }

                try
                {
                    Marshal.Copy(dibBytes, 0, pointer, dibBytes.Length);
                }
                finally
                {
                    GlobalUnlock(memory);
                }

                if (SetClipboardData(CfDib, memory) == IntPtr.Zero)
                {
                    error = new ExternalException("SetClipboardData failed.", Marshal.GetHRForLastWin32Error());
                    return false;
                }

                memory = IntPtr.Zero;
                return true;
            }
            finally
            {
                if (memory != IntPtr.Zero) GlobalFree(memory);
                CloseClipboard();
            }
        }

        private static bool TrySetUnicodeText(string text, Window owner, out Exception error)
        {
            return TrySetUnicodeText(text, GetOwnerHandle(owner), out error);
        }

        private static bool TrySetUnicodeText(string text, IntPtr ownerHandle, out Exception error)
        {
            error = null;
            var bytes = Encoding.Unicode.GetBytes(text + "\0");
            var opened = false;
            for (var attempt = 0; attempt < 20; attempt++)
            {
                if (OpenClipboard(ownerHandle))
                {
                    opened = true;
                    break;
                }
                error = new ExternalException("OpenClipboard failed.", Marshal.GetHRForLastWin32Error());
                Thread.Sleep(50);
            }

            if (!opened) return false;

            var memory = IntPtr.Zero;
            try
            {
                if (!EmptyClipboard())
                {
                    error = new ExternalException("EmptyClipboard failed.", Marshal.GetHRForLastWin32Error());
                    return false;
                }

                memory = GlobalAlloc(GmemMoveable, (UIntPtr)bytes.Length);
                if (memory == IntPtr.Zero)
                {
                    error = new OutOfMemoryException("Could not allocate clipboard memory.");
                    return false;
                }

                var pointer = GlobalLock(memory);
                if (pointer == IntPtr.Zero)
                {
                    error = new ExternalException("GlobalLock failed.", Marshal.GetHRForLastWin32Error());
                    return false;
                }

                try
                {
                    Marshal.Copy(bytes, 0, pointer, bytes.Length);
                }
                finally
                {
                    GlobalUnlock(memory);
                }

                if (SetClipboardData(CfUnicodeText, memory) == IntPtr.Zero)
                {
                    error = new ExternalException("SetClipboardData failed.", Marshal.GetHRForLastWin32Error());
                    return false;
                }

                memory = IntPtr.Zero;
                return true;
            }
            finally
            {
                if (memory != IntPtr.Zero) GlobalFree(memory);
                CloseClipboard();
            }
        }

        private static byte[] CreateDibBytes(BitmapSource source)
        {
            var encoder = new BmpBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream);
                var bitmapBytes = stream.ToArray();
                const int fileHeaderSize = 14;
                if (bitmapBytes.Length <= fileHeaderSize) throw new InvalidOperationException("Invalid bitmap data.");

                var dibBytes = new byte[bitmapBytes.Length - fileHeaderSize];
                Buffer.BlockCopy(bitmapBytes, fileHeaderSize, dibBytes, 0, dibBytes.Length);
                return dibBytes;
            }
        }

        private static IntPtr GetOwnerHandle(Window owner)
        {
            if (owner == null) return IntPtr.Zero;
            try
            {
                return new WindowInteropHelper(owner).Handle;
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        private static void ShowClipboardError(Window owner, Exception ex)
        {
            var message = "\u590D\u5236\u5230\u526A\u8D34\u677F\u5931\u8D25\u3002";
            if (ex != null && !string.IsNullOrWhiteSpace(ex.Message))
            {
                message += "\n" + ex.Message;
            }

            if (owner != null)
            {
                MessageBox.Show(owner, message, "RongView", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else
            {
                MessageBox.Show(message, "RongView", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseClipboard();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalFree(IntPtr hMem);
    }
}
