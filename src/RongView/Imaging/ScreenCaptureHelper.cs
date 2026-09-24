using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Globalization;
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
    internal sealed class ScreenCaptureGeometry
    {
        public Drawing.Rectangle PixelBounds { get; private set; }
        public double DpiScaleX { get; private set; }
        public double DpiScaleY { get; private set; }

        public Rect DipBounds
        {
            get
            {
                return new Rect(
                    PixelBounds.Left / DpiScaleX,
                    PixelBounds.Top / DpiScaleY,
                    PixelBounds.Width / DpiScaleX,
                    PixelBounds.Height / DpiScaleY);
            }
        }

        public ScreenCaptureGeometry(Drawing.Rectangle pixelBounds, Size dpiScale)
        {
            if (pixelBounds.Width <= 0 || pixelBounds.Height <= 0)
                throw new ArgumentOutOfRangeException("pixelBounds", "The virtual screen must have a positive pixel size.");
            PixelBounds = pixelBounds;
            DpiScaleX = ScreenCaptureHelper.NormalizeScale(dpiScale.Width);
            DpiScaleY = ScreenCaptureHelper.NormalizeScale(dpiScale.Height);
        }

        public ScreenCaptureGeometry WithDpiScale(Size dpiScale)
        {
            return new ScreenCaptureGeometry(PixelBounds, dpiScale);
        }

        public string Describe()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "pixels={0},{1} {2}x{3}; scale={4:0.###}x{5:0.###}; dips={6:0.##}x{7:0.##}",
                PixelBounds.Left,
                PixelBounds.Top,
                PixelBounds.Width,
                PixelBounds.Height,
                DpiScaleX,
                DpiScaleY,
                DipBounds.Width,
                DipBounds.Height);
        }
    }

    internal sealed class ScreenCaptureSnapshot
    {
        public ScreenCaptureGeometry Geometry { get; private set; }
        public BitmapSource Image { get; private set; }

        public ScreenCaptureSnapshot(ScreenCaptureGeometry geometry, BitmapSource image)
        {
            if (geometry == null) throw new ArgumentNullException("geometry");
            if (image == null) throw new ArgumentNullException("image");
            if (image.PixelWidth != geometry.PixelBounds.Width || image.PixelHeight != geometry.PixelBounds.Height)
                throw new ArgumentException("The captured bitmap must match the virtual screen pixel bounds.", "image");
            Geometry = geometry;
            Image = image;
        }
    }

    internal static class ScreenCaptureHelper
    {
        public static Drawing.Rectangle GetVirtualScreenBounds()
        {
            var bounds = new Drawing.Rectangle(
                NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN),
                NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN),
                NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN),
                NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN));
            return bounds.Width > 0 && bounds.Height > 0
                ? bounds
                : Forms.SystemInformation.VirtualScreen;
        }

        public static Size GetDpiScale(Visual referenceVisual)
        {
            Size visualScale;
            if (TryGetVisualDpiScale(referenceVisual, out visualScale))
            {
                return visualScale;
            }

            if (referenceVisual != null)
            {
                var window = referenceVisual as Window;
                if (window != null)
                {
                    var dpi = NativeMethods.TryGetDpiForWindow(new WindowInteropHelper(window).Handle);
                    if (dpi >= 48 && dpi <= 768)
                    {
                        var scale = dpi / 96.0;
                        return new Size(scale, scale);
                    }
                }
            }
            return GetSystemDpiScale();
        }

        public static bool TryGetVisualDpiScale(Visual referenceVisual, out Size dpiScale)
        {
            dpiScale = new Size(1, 1);
            if (referenceVisual == null) return false;

            var source = PresentationSource.FromVisual(referenceVisual);
            if (source == null || source.CompositionTarget == null) return false;

            var transform = source.CompositionTarget.TransformToDevice;
            if (!IsUsableScale(transform.M11, transform.M22)) return false;

            dpiScale = new Size(transform.M11, transform.M22);
            return true;
        }

        public static Size GetDpiScaleForVirtualScreen(Drawing.Rectangle bounds)
        {
            uint dpiX;
            uint dpiY;
            var anchor = new NativeMethods.Win32Point { X = bounds.Left, Y = bounds.Top };
            if (NativeMethods.TryGetDpiForPoint(anchor, out dpiX, out dpiY))
            {
                return new Size(dpiX / 96.0, dpiY / 96.0);
            }
            return GetSystemDpiScale();
        }

        public static Size GetDpiScaleForWindow(IntPtr hwnd, Size fallback)
        {
            var dpi = NativeMethods.TryGetDpiForWindow(hwnd);
            if (dpi >= 48 && dpi <= 768)
            {
                var scale = dpi / 96.0;
                return new Size(scale, scale);
            }
            return new Size(NormalizeScale(fallback.Width), NormalizeScale(fallback.Height));
        }

        public static ScreenCaptureGeometry GetVirtualScreenGeometry()
        {
            var bounds = GetVirtualScreenBounds();
            return new ScreenCaptureGeometry(bounds, GetDpiScaleForVirtualScreen(bounds));
        }

        public static ScreenCaptureSnapshot CaptureVirtualScreenSnapshot()
        {
            ScreenCaptureGeometry geometry = null;
            BitmapSource image = null;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                geometry = GetVirtualScreenGeometry();
                image = CaptureVirtualScreen(geometry.PixelBounds);
                var current = GetVirtualScreenGeometry();
                if (current.PixelBounds == geometry.PixelBounds &&
                    Math.Abs(current.DpiScaleX - geometry.DpiScaleX) < 0.001 &&
                    Math.Abs(current.DpiScaleY - geometry.DpiScaleY) < 0.001)
                {
                    return new ScreenCaptureSnapshot(geometry, image);
                }
                RongViewDiagnostics.LogWarning(
                    "Screenshot.Geometry",
                    "Display geometry changed during capture; retrying. before=" + geometry.Describe() + "; after=" + current.Describe());
            }
            return new ScreenCaptureSnapshot(geometry, image);
        }

        public static Size GetSystemDpiScale()
        {
            try
            {
                using (var graphics = Drawing.Graphics.FromHwnd(IntPtr.Zero))
                {
                    var scaleX = Math.Max(graphics.DpiX, 1) / 96.0;
                    var scaleY = Math.Max(graphics.DpiY, 1) / 96.0;
                    return IsUsableScale(scaleX, scaleY) ? new Size(scaleX, scaleY) : new Size(1, 1);
                }
            }
            catch
            {
                return new Size(1, 1);
            }
        }

        internal static double NormalizeScale(double scale)
        {
            return !double.IsNaN(scale) && !double.IsInfinity(scale) && scale >= 0.5 && scale <= 8 ? scale : 1;
        }

        private static bool IsUsableScale(double scaleX, double scaleY)
        {
            return !double.IsNaN(scaleX) && !double.IsInfinity(scaleX) && scaleX >= 0.5 && scaleX <= 8 &&
                   !double.IsNaN(scaleY) && !double.IsInfinity(scaleY) && scaleY >= 0.5 && scaleY <= 8;
        }

        public static BitmapSource CaptureVirtualScreen(Drawing.Rectangle bounds)
        {
            using (var bitmap = new Drawing.Bitmap(bounds.Width, bounds.Height, Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var graphics = Drawing.Graphics.FromImage(bitmap))
                {
                    graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, Drawing.CopyPixelOperation.SourceCopy);
                }
                var hBitmap = bitmap.GetHbitmap();
                try
                {
                    var source = Imaging.CreateBitmapSourceFromHBitmap(hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    source.Freeze();
                    return source;
                }
                finally
                {
                    NativeMethods.DeleteObject(hBitmap);
                }
            }
        }
    }

}
