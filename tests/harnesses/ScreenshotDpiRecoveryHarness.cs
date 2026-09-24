using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace RongView
{
    internal static class ScreenshotDpiRecoveryHarness
    {
        [STAThread]
        public static int Main()
        {
            var application = new Application();
            var bounds = ScreenCaptureHelper.GetVirtualScreenBounds();
            var actualScale = ScreenCaptureHelper.GetDpiScaleForVirtualScreen(bounds);
            var wrongFactor = actualScale.Width < 1.4 ? 1.5 : 0.75;
            var wrongScale = new Size(actualScale.Width * wrongFactor, actualScale.Height * wrongFactor);
            var preferredBounds = new NativeMethods.NativeRect
            {
                Left = bounds.Left + bounds.Width / 8,
                Top = bounds.Top + bounds.Height / 8,
                Right = bounds.Left + bounds.Width * 5 / 8,
                Bottom = bounds.Top + bounds.Height * 5 / 8
            };
            var preferredTarget = new NativeMethods.WindowCaptureTarget(new IntPtr(0x1234), preferredBounds);
            var overlay = new SnipOverlayWindow(false, bounds, wrongScale, preferredTarget);
            var exitCode = 1;
            var deadline = DateTime.UtcNow.AddSeconds(5);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };

            timer.Tick += (sender, e) =>
            {
                if (overlay.Opacity < 0.999)
                {
                    if (DateTime.UtcNow < deadline) return;
                    Console.Error.WriteLine("Overlay did not reveal after DPI stabilization.");
                    timer.Stop();
                    overlay.Close();
                    return;
                }

                var renderScale = ScreenCaptureHelper.GetDpiScale(overlay);
                var root = overlay.Content as Grid;
                var desktopImage = root == null ? null : root.Children.OfType<Image>().FirstOrDefault();
                NativeMethods.NativeRect actualBounds;
                var exactWindow = NativeMethods.TryGetWindowRect(new System.Windows.Interop.WindowInteropHelper(overlay).Handle, out actualBounds) &&
                                  actualBounds.Left == bounds.Left && actualBounds.Top == bounds.Top &&
                                  actualBounds.Width == bounds.Width && actualBounds.Height == bounds.Height;
                var contentPixelWidth = desktopImage == null ? 0 : (int)Math.Round(desktopImage.ActualWidth * renderScale.Width);
                var contentPixelHeight = desktopImage == null ? 0 : (int)Math.Round(desktopImage.ActualHeight * renderScale.Height);
                var exactContent = contentPixelWidth == bounds.Width && contentPixelHeight == bounds.Height;
                var recoveredFromWrongScale = Math.Abs(renderScale.Width - wrongScale.Width) > 0.01 ||
                                              Math.Abs(renderScale.Height - wrongScale.Height) > 0.01;
                var hoverSelectionField = typeof(SnipOverlayWindow).GetField("hoverSelection", BindingFlags.Instance | BindingFlags.NonPublic);
                var hasHoverSelectionField = typeof(SnipOverlayWindow).GetField("hasHoverSelection", BindingFlags.Instance | BindingFlags.NonPublic);
                var hoverSelection = hoverSelectionField == null ? Rect.Empty : (Rect)hoverSelectionField.GetValue(overlay);
                var hasHoverSelection = hasHoverSelectionField != null && (bool)hasHoverSelectionField.GetValue(overlay);
                var expectedPreferred = new Rect(
                    (preferredBounds.Left - bounds.Left) / renderScale.Width,
                    (preferredBounds.Top - bounds.Top) / renderScale.Height,
                    preferredBounds.Width / renderScale.Width,
                    preferredBounds.Height / renderScale.Height);
                var exactPreferredSelection = hasHoverSelection &&
                                              Math.Abs(hoverSelection.Left - expectedPreferred.Left) <= 0.75 &&
                                              Math.Abs(hoverSelection.Top - expectedPreferred.Top) <= 0.75 &&
                                              Math.Abs(hoverSelection.Width - expectedPreferred.Width) <= 0.75 &&
                                              Math.Abs(hoverSelection.Height - expectedPreferred.Height) <= 0.75;
                var preferredPinnedField = typeof(SnipOverlayWindow).GetField("preferredWindowSelectionPinned", BindingFlags.Instance | BindingFlags.NonPublic);
                var updateHoverMethod = typeof(SnipOverlayWindow).GetMethod("UpdateHoverWindow", BindingFlags.Instance | BindingFlags.NonPublic);
                var pinnedBeforeMove = preferredPinnedField != null && (bool)preferredPinnedField.GetValue(overlay);
                NativeMethods.Win32Point cursorPosition;
                var simulatedMoveReleasedPreference = false;
                if (pinnedBeforeMove && updateHoverMethod != null && NativeMethods.GetCursorPos(out cursorPosition))
                {
                    var movedX = cursorPosition.X + 4 < bounds.Right ? cursorPosition.X + 4 : cursorPosition.X - 4;
                    try
                    {
                        if (NativeMethods.SetCursorPos(movedX, cursorPosition.Y))
                        {
                            var simulatedPoint = new Point(
                                (movedX - bounds.Left) / renderScale.Width,
                                (cursorPosition.Y - bounds.Top) / renderScale.Height);
                            updateHoverMethod.Invoke(overlay, new object[] { simulatedPoint });
                            simulatedMoveReleasedPreference = !(bool)preferredPinnedField.GetValue(overlay);
                        }
                    }
                    finally
                    {
                        NativeMethods.SetCursorPos(cursorPosition.X, cursorPosition.Y);
                    }
                }

                Console.WriteLine(
                    "DPI_RECOVERY=" + (exactWindow && exactContent && recoveredFromWrongScale && exactPreferredSelection && simulatedMoveReleasedPreference ? "PASS" : "FAIL") +
                    "; wrong=" + wrongScale.Width.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "x" +
                    wrongScale.Height.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) +
                    "; render=" + renderScale.Width.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "x" +
                    renderScale.Height.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) +
                    "; window=" + actualBounds.Width + "x" + actualBounds.Height +
                    "; content=" + contentPixelWidth + "x" + contentPixelHeight +
                    "; preferredSelection=" + exactPreferredSelection +
                    "; preferredReleasesAfterMove=" + simulatedMoveReleasedPreference +
                    "; preferredActual=" + hoverSelection.Left.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "," +
                    hoverSelection.Top.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " " +
                    hoverSelection.Width.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "x" +
                    hoverSelection.Height.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) +
                    "; preferredExpected=" + expectedPreferred.Left.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "," +
                    expectedPreferred.Top.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " " +
                    expectedPreferred.Width.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "x" +
                    expectedPreferred.Height.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                exitCode = exactWindow && exactContent && recoveredFromWrongScale && exactPreferredSelection && simulatedMoveReleasedPreference ? 0 : 2;
                timer.Stop();
                overlay.Close();
            };
            overlay.Loaded += (sender, e) => timer.Start();
            overlay.Closed += (sender, e) => application.Shutdown();
            application.Run(overlay);
            return exitCode;
        }
    }
}
