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

namespace RongView
{
    internal static class NativeMethods
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint serverProcessId);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool AllowSetForegroundWindow(uint processId);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hwnd, int command);

        public const int WM_HOTKEY = 0x0312;
        public const int ScreenshotHotkeyId = 0x4943;
        public const int SM_XVIRTUALSCREEN = 76;
        public const int SM_YVIRTUALSCREEN = 77;
        public const int SM_CXVIRTUALSCREEN = 78;
        public const int SM_CYVIRTUALSCREEN = 79;
        private const uint MonitorDefaultToNearest = 2;
        private const int MonitorDpiTypeEffective = 0;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;
        private const uint GetAncestorRoot = 2;
        private const int DwmwaCloaked = 14;
        private const int GwlExStyle = -20;
        private const long WsExTransparent = 0x00000020L;
        private const long WsExNoActivate = 0x08000000L;
        private static readonly string[] IgnoredChildClassNames =
        {
            "button", "edit", "static", "combobox", "combolbox", "listbox", "scrollbar",
            "toolbarwindow32", "tooltips_class32", "systabcontrol32", "sysheader32",
            "systreeview32", "syslistview32", "msctls_statusbar32", "richedit"
        };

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

        internal sealed class WindowCaptureTarget
        {
            public IntPtr Handle { get; private set; }
            public NativeRect Bounds { get; private set; }
            public bool IsChildWindow { get; private set; }
            public string ClassName { get; private set; }
            public string Title { get; private set; }

            public WindowCaptureTarget(IntPtr handle, NativeRect bounds)
                : this(handle, bounds, false, string.Empty, string.Empty)
            {
            }

            public WindowCaptureTarget(IntPtr handle, NativeRect bounds, bool isChildWindow, string className, string title)
            {
                Handle = handle;
                Bounds = bounds;
                IsChildWindow = isChildWindow;
                ClassName = className ?? string.Empty;
                Title = title ?? string.Empty;
            }
        }

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr ChildWindowFromPointEx(IntPtr parentWindow, Win32Point point, uint flags);

        [DllImport("user32.dll")]
        private static extern bool ScreenToClient(IntPtr hwnd, ref Win32Point point);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hwnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDesktopWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong32(IntPtr hwnd, int index);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hwnd, int index);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out Win32Point point);

        [DllImport("user32.dll")]
        public static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(Win32Point point, uint flags);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(
            IntPtr hwnd,
            IntPtr insertAfter,
            int x,
            int y,
            int width,
            int height,
            uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hwnd, int id, int fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hwnd, int id);

        [DllImport("user32.dll")]
        private static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int count);

        [DllImport("user32.dll")]
        private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder text, int count);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out NativeRect rect, int attributeSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int attributeSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int attributeValue, int attributeSize);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr objectHandle);

        [DllImport("shell32.dll")]
        internal static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);

        public static uint TryGetDpiForWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return 0;
            try
            {
                return GetDpiForWindow(hwnd);
            }
            catch (EntryPointNotFoundException)
            {
                return 0;
            }
            catch
            {
                return 0;
            }
        }

        public static bool TryGetDpiForPoint(Win32Point point, out uint dpiX, out uint dpiY)
        {
            dpiX = 0;
            dpiY = 0;
            try
            {
                var monitor = MonitorFromPoint(point, MonitorDefaultToNearest);
                return monitor != IntPtr.Zero &&
                       GetDpiForMonitor(monitor, MonitorDpiTypeEffective, out dpiX, out dpiY) == 0 &&
                       dpiX >= 48 && dpiX <= 768 && dpiY >= 48 && dpiY <= 768;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
            catch (DllNotFoundException)
            {
                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool SetWindowPixelBounds(IntPtr hwnd, Drawing.Rectangle bounds)
        {
            if (hwnd == IntPtr.Zero || bounds.Width <= 0 || bounds.Height <= 0) return false;
            return SetWindowPos(
                hwnd,
                IntPtr.Zero,
                bounds.Left,
                bounds.Top,
                bounds.Width,
                bounds.Height,
                SwpNoZOrder | SwpNoActivate);
        }

        public static void ApplyDarkWindowChrome(IntPtr hwnd)
        {
            ApplyWindowChrome(hwnd, true, "#171A20", "#2A3038", "#E7EAEF");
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

        public static WindowCaptureTarget GetForegroundCaptureTarget()
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return null;

            var root = GetAncestor(hwnd, GetAncestorRoot);
            if (root != IntPtr.Zero) hwnd = root;

            WindowCaptureTarget target;
            return TryCreateCaptureTarget(hwnd, out target) ? target : null;
        }

        internal static bool TryCreateCaptureTarget(IntPtr hwnd, out WindowCaptureTarget target)
        {
            target = null;
            NativeRect rect;
            if (!TryGetCaptureCandidateRect(hwnd, IntPtr.Zero, true, out rect)) return false;
            var root = GetAncestor(hwnd, GetAncestorRoot);
            target = new WindowCaptureTarget(
                hwnd,
                rect,
                root != IntPtr.Zero && root != hwnd,
                GetWindowClassName(hwnd),
                GetWindowTitle(hwnd));
            return true;
        }

        public static NativeRect? FindVisibleWindowRectAtPoint(Win32Point point, IntPtr ignoredWindow)
        {
            var target = FindVisibleWindowTargetAtPoint(point, ignoredWindow, true);
            return target == null ? (NativeRect?)null : target.Bounds;
        }

        internal static WindowCaptureTarget FindVisibleWindowTargetAtPoint(Win32Point point, IntPtr ignoredWindow, bool includeChildWindows)
        {
            var targets = FindVisibleWindowTargetsAtPoint(point, ignoredWindow);
            if (targets.Count == 0) return null;
            return includeChildWindows ? targets[targets.Count - 1] : targets[0];
        }

        internal static List<WindowCaptureTarget> FindVisibleWindowTargetsAtPoint(Win32Point point, IntPtr ignoredWindow)
        {
            var targets = new List<WindowCaptureTarget>();
            WindowCaptureTarget topmostTarget = null;
            EnumWindows((hwnd, lParam) =>
            {
                NativeRect rect;
                if (!TryGetCaptureCandidateRect(hwnd, ignoredWindow, false, out rect)) return true;
                if (!ContainsPoint(rect, point)) return true;

                // EnumWindows walks top-level windows in Z order. The first valid
                // hit is therefore the visible window the user actually sees,
                // even when a smaller window exists behind it.
                topmostTarget = new WindowCaptureTarget(hwnd, rect, false, GetWindowClassName(hwnd), GetWindowTitle(hwnd));
                return false;
            }, IntPtr.Zero);
            if (topmostTarget == null) return targets;

            targets.Add(topmostTarget);
            AppendChildCaptureTargets(topmostTarget, point, targets);
            return targets;
        }

        private static void AppendChildCaptureTargets(WindowCaptureTarget rootTarget, Win32Point screenPoint, List<WindowCaptureTarget> targets)
        {
            const uint CwpSkipInvisible = 0x0001;
            const uint CwpSkipTransparent = 0x0004;
            var rootArea = Math.Max(1L, (long)rootTarget.Bounds.Width * rootTarget.Bounds.Height);
            var currentParent = rootTarget.Handle;
            var currentParentBounds = rootTarget.Bounds;
            var seen = new HashSet<IntPtr> { currentParent };

            for (var depth = 0; depth < 16; depth++)
            {
                var clientPoint = screenPoint;
                if (!ScreenToClient(currentParent, ref clientPoint)) break;
                var child = ChildWindowFromPointEx(currentParent, clientPoint, CwpSkipInvisible | CwpSkipTransparent);
                if (child == IntPtr.Zero || child == currentParent || !seen.Add(child)) break;

                NativeRect rect;
                if (!TryGetCaptureCandidateRect(child, IntPtr.Zero, false, out rect)) break;
                // Clip to the accumulated visible parent bounds, not only the
                // top-level window. Docked child HWNDs can geometrically extend
                // beyond their parent even though Windows clips their painting.
                rect = IntersectRects(rect, currentParentBounds);
                if (!ContainsPoint(rect, screenPoint)) break;

                var area = (long)rect.Width * rect.Height;
                var areaRatio = area / (double)rootArea;
                var className = GetWindowClassName(child);
                var title = GetWindowTitle(child);
                var priority = GetChildCapturePriority(className, title, areaRatio);
                var sameAsParent = NearlySameBounds(rect, currentParentBounds, 2);
                var duplicatesPrevious = targets.Count > 0 && NearlySameBounds(rect, targets[targets.Count - 1].Bounds, 2);
                if (rect.Width >= 96 && rect.Height >= 64 && areaRatio >= 0.015 &&
                    IsChildAreaRatioAllowed(className, areaRatio) &&
                    priority >= 0 && !sameAsParent && !duplicatesPrevious)
                {
                    targets.Add(new WindowCaptureTarget(child, rect, true, className, title));
                }

                currentParent = child;
                currentParentBounds = rect;
            }
        }

        private static int GetChildCapturePriority(string className, string title, double areaRatio)
        {
            var lowerClass = (className ?? string.Empty).Trim().ToLowerInvariant();
            if (IsIgnoredChildClass(lowerClass)) return -1;

            if (lowerClass.Contains("unityguiviewwndclass") || lowerClass.Contains("unitycontainerwndclass")) return 400;
            if (lowerClass.Contains("renderwidgethost") || lowerClass.Contains("mozillawindowclass")) return 320;
            if (lowerClass.Contains("qt") && lowerClass.Contains("window")) return 280;
            if (!string.IsNullOrWhiteSpace(title)) return 240;
            return areaRatio >= 0.08 ? 120 : -1;
        }

        private static bool IsHighConfidenceChildClass(string className)
        {
            var lowerClass = (className ?? string.Empty).Trim().ToLowerInvariant();
            return lowerClass.Contains("unityguiviewwndclass") ||
                   lowerClass.Contains("unitycontainerwndclass") ||
                   lowerClass.Contains("renderwidgethost") ||
                   lowerClass.Contains("mozillawindowclass") ||
                   (lowerClass.Contains("qt") && lowerClass.Contains("window"));
        }

        internal static bool IsChildAreaRatioAllowed(string className, double areaRatio)
        {
            return areaRatio <= (IsHighConfidenceChildClass(className) ? 1.0 : 0.94);
        }

        private static bool IsIgnoredChildClass(string lowerClass)
        {
            if (string.IsNullOrEmpty(lowerClass)) return false;
            for (var index = 0; index < IgnoredChildClassNames.Length; index++)
            {
                var value = IgnoredChildClassNames[index];
                if (lowerClass == value || lowerClass.StartsWith(value, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static NativeRect IntersectRects(NativeRect first, NativeRect second)
        {
            return new NativeRect
            {
                Left = Math.Max(first.Left, second.Left),
                Top = Math.Max(first.Top, second.Top),
                Right = Math.Min(first.Right, second.Right),
                Bottom = Math.Min(first.Bottom, second.Bottom)
            };
        }

        private static bool NearlySameBounds(NativeRect first, NativeRect second, int tolerance)
        {
            return Math.Abs(first.Left - second.Left) <= tolerance &&
                   Math.Abs(first.Top - second.Top) <= tolerance &&
                   Math.Abs(first.Right - second.Right) <= tolerance &&
                   Math.Abs(first.Bottom - second.Bottom) <= tolerance;
        }

        private static string GetWindowClassName(IntPtr hwnd)
        {
            var text = new System.Text.StringBuilder(256);
            return GetClassName(hwnd, text, text.Capacity) > 0 ? text.ToString() : string.Empty;
        }

        private static string GetWindowTitle(IntPtr hwnd)
        {
            var text = new System.Text.StringBuilder(512);
            return GetWindowText(hwnd, text, text.Capacity) > 0 ? text.ToString() : string.Empty;
        }

        private static bool TryGetCaptureCandidateRect(IntPtr hwnd, IntPtr ignoredWindow, bool allowPassiveOverlay, out NativeRect rect)
        {
            rect = new NativeRect();
            if (hwnd == IntPtr.Zero || hwnd == ignoredWindow || hwnd == GetDesktopWindow() || hwnd == GetShellWindow()) return false;
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || IsWindowCloaked(hwnd)) return false;
            if (!allowPassiveOverlay && IsPassiveTransparentOverlay(hwnd)) return false;
            if (!TryGetWindowRect(hwnd, out rect)) return false;
            return rect.Width >= 24 && rect.Height >= 24;
        }

        private static bool ContainsPoint(NativeRect rect, Win32Point point)
        {
            return point.X >= rect.Left && point.X < rect.Right &&
                   point.Y >= rect.Top && point.Y < rect.Bottom;
        }

        private static bool IsWindowCloaked(IntPtr hwnd)
        {
            try
            {
                int cloaked;
                return DwmGetWindowAttribute(hwnd, DwmwaCloaked, out cloaked, Marshal.SizeOf(typeof(int))) == 0 && cloaked != 0;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsPassiveTransparentOverlay(IntPtr hwnd)
        {
            try
            {
                var exStyle = IntPtr.Size == 8
                    ? GetWindowLongPtr64(hwnd, GwlExStyle).ToInt64()
                    : GetWindowLong32(hwnd, GwlExStyle);
                return (exStyle & WsExTransparent) != 0 && (exStyle & WsExNoActivate) != 0;
            }
            catch
            {
                return false;
            }
        }

        public static bool TryGetWindowRect(IntPtr hwnd, out NativeRect rect)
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
