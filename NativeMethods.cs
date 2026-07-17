using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace ImageViwer
{
    internal static class NativeMethods
    {
        public const int WM_HOTKEY = 0x0312;
        public const int ScreenshotHotkeyId = 0x4943;

        public struct Win32Point
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;

            public int Width { get { return Right - Left; } }
            public int Height { get { return Bottom - Top; } }
        }

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out Win32Point point);

        [DllImport("user32.dll")]
        public static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hwnd, int id, int fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hwnd, int id);

        [DllImport("user32.dll")]
        private static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int count);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out NativeRect rect, int attributeSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int attributeValue, int attributeSize);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr objectHandle);

        public static void ApplyDarkWindowChrome(IntPtr hwnd)
        {
            ApplyWindowChrome(hwnd, true, "#111820", "#24313C", "#A8B4C2");
        }

        public static void ApplyWindowChrome(IntPtr hwnd, bool dark, string captionHex, string borderHex, string textHex)
        {
            if (hwnd == IntPtr.Zero) return;

            var darkValue = dark ? 1 : 0;
            SetDwmIntAttribute(hwnd, 20, darkValue); // DWMWA_USE_IMMERSIVE_DARK_MODE on Windows 10 20H1+
            SetDwmIntAttribute(hwnd, 19, darkValue); // Older dark-mode attribute used by some Windows builds
            SetDwmIntAttribute(hwnd, 35, ToColorRef(captionHex)); // DWMWA_CAPTION_COLOR
            SetDwmIntAttribute(hwnd, 36, ToColorRef(borderHex)); // DWMWA_BORDER_COLOR
            SetDwmIntAttribute(hwnd, 37, ToColorRef(textHex)); // DWMWA_TEXT_COLOR
        }

        private static void SetDwmIntAttribute(IntPtr hwnd, int attribute, int value)
        {
            try
            {
                DwmSetWindowAttribute(hwnd, attribute, ref value, Marshal.SizeOf(typeof(int)));
            }
            catch
            {
            }
        }

        private static int ToColorRef(byte r, byte g, byte b)
        {
            return r | (g << 8) | (b << 16);
        }

        private static int ToColorRef(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return ToColorRef(0x11, 0x18, 0x20);
            hex = hex.Trim().TrimStart('#');
            if (hex.Length != 6) return ToColorRef(0x11, 0x18, 0x20);

            byte r;
            byte g;
            byte b;
            if (!byte.TryParse(hex.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out r)) return ToColorRef(0x11, 0x18, 0x20);
            if (!byte.TryParse(hex.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out g)) return ToColorRef(0x11, 0x18, 0x20);
            if (!byte.TryParse(hex.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out b)) return ToColorRef(0x11, 0x18, 0x20);
            return ToColorRef(r, g, b);
        }

        public static NativeRect? FindVisibleWindowRectAtPoint(Win32Point point, IntPtr ignoredWindow)
        {
            NativeRect? bestRect = null;
            long bestArea = long.MaxValue;
            EnumWindows((hwnd, lParam) =>
            {
                if (hwnd == IntPtr.Zero || hwnd == ignoredWindow || !IsWindowVisible(hwnd)) return true;

                NativeRect rect;
                if (!TryGetWindowRect(hwnd, out rect)) return true;
                if (rect.Width < 24 || rect.Height < 24) return true;
                if (point.X < rect.Left || point.X > rect.Right || point.Y < rect.Top || point.Y > rect.Bottom) return true;

                var area = (long)rect.Width * rect.Height;
                if (area < bestArea)
                {
                    bestArea = area;
                    bestRect = rect;
                }
                return true;
            }, IntPtr.Zero);
            return bestRect;
        }

        private static bool TryGetWindowRect(IntPtr hwnd, out NativeRect rect)
        {
            const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf(typeof(NativeRect))) == 0)
            {
                return rect.Width > 0 && rect.Height > 0;
            }
            return GetWindowRect(hwnd, out rect) && rect.Width > 0 && rect.Height > 0;
        }
    }
}
