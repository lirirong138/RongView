using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace RongView
{
    internal static class WindowRecognitionHarness
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr processId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint sourceThread, uint targetThread, bool attach);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern IntPtr SetFocus(IntPtr hwnd);

        private sealed class PassiveOverlayForm : Form
        {
            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    var parameters = base.CreateParams;
                    parameters.ExStyle |= 0x00000020; // WS_EX_TRANSPARENT
                    parameters.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                    return parameters;
                }
            }
        }

        [STAThread]
        public static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var screen = Screen.PrimaryScreen.Bounds;
            var width = Math.Max(320, Math.Min(760, screen.Width - 120));
            var height = Math.Max(240, Math.Min(460, screen.Height - 120));
            // Keep the synthetic desktop away from centered system dialogs so
            // an unrelated crash prompt cannot invalidate the Z-order fixture.
            var left = screen.Left + 40;
            var top = screen.Top + 40;
            var mainBounds = new Rectangle(left, top, width, height);
            var smallerBounds = new Rectangle(left + width / 4, top + height / 4, width / 3, height / 3);
            var point = new NativeMethods.Win32Point
            {
                X = smallerBounds.Left + smallerBounds.Width / 2,
                Y = smallerBounds.Top + smallerBounds.Height / 2
            };

            using (var smallerBehind = CreateForm(smallerBounds, "Behind"))
            using (var activeContentWindow = CreateForm(mainBounds, string.Empty))
            using (var passiveOverlay = new PassiveOverlayForm
            {
                StartPosition = FormStartPosition.Manual,
                Bounds = mainBounds,
                FormBorderStyle = FormBorderStyle.None,
                ShowInTaskbar = false,
                TopMost = true,
                Opacity = 0.02
            })
            {
                var gamePane = new Panel
                {
                    Bounds = new Rectangle(0, 0, width / 2, height),
                    Text = "Game"
                };
                var scenePane = new Panel
                {
                    Bounds = new Rectangle(width / 2, 0, width - width / 2, height),
                    Text = "Scene"
                };
                var nestedButton = new Button
                {
                    Bounds = new Rectangle(
                        Math.Max(4, point.X - mainBounds.Left - 55),
                        Math.Max(4, point.Y - mainBounds.Top - 28),
                        110,
                        56),
                    Text = "Toolbar control"
                };
                var overflowingRenderPane = new Panel
                {
                    Bounds = new Rectangle(width / 8, height * 3 / 4, width / 2, height / 2),
                    Text = "Overflow render pane"
                };
                gamePane.Controls.Add(nestedButton);
                gamePane.Controls.Add(overflowingRenderPane);
                activeContentWindow.Controls.Add(gamePane);
                activeContentWindow.Controls.Add(scenePane);

                smallerBehind.Show();
                activeContentWindow.TopMost = true;
                activeContentWindow.Show();
                activeContentWindow.BringToFront();
                activeContentWindow.Activate();
                ForceForeground(activeContentWindow.Handle);
                Application.DoEvents();
                Thread.Sleep(120);
                Application.DoEvents();

                var foregroundTarget = NativeMethods.GetForegroundCaptureTarget();
                NativeMethods.WindowCaptureTarget explicitTarget;
                var explicitTargetFound = NativeMethods.TryCreateCaptureTarget(activeContentWindow.Handle, out explicitTarget);
                if (!explicitTargetFound || explicitTarget == null)
                {
                    Console.Error.WriteLine("Could not create a capture target for a visible borderless content window.");
                    return 2;
                }
                NativeMethods.WindowCaptureTarget gamePaneTarget;
                if (!NativeMethods.TryCreateCaptureTarget(gamePane.Handle, out gamePaneTarget) || gamePaneTarget == null)
                {
                    Console.Error.WriteLine("Could not create a capture target for the synthetic Game pane.");
                    return 2;
                }
                NativeMethods.WindowCaptureTarget scenePaneTarget;
                if (!NativeMethods.TryCreateCaptureTarget(scenePane.Handle, out scenePaneTarget) || scenePaneTarget == null)
                {
                    Console.Error.WriteLine("Could not create a capture target for the synthetic Scene pane.");
                    return 2;
                }
                NativeMethods.WindowCaptureTarget overflowingRenderPaneTarget;
                if (!NativeMethods.TryCreateCaptureTarget(overflowingRenderPane.Handle, out overflowingRenderPaneTarget) ||
                    overflowingRenderPaneTarget == null)
                {
                    Console.Error.WriteLine("Could not create a capture target for the overflowing render pane.");
                    return 2;
                }

                passiveOverlay.Show();
                Application.DoEvents();
                Thread.Sleep(80);
                Application.DoEvents();

                // The point is inside all three windows. The passive transparent
                // overlay must be ignored, and the smaller window behind the active
                // content window must not win merely because it has less area.
                var gameHierarchy = NativeMethods.FindVisibleWindowTargetsAtPoint(point, IntPtr.Zero);
                var topTarget = gameHierarchy.Count == 0 ? null : gameHierarchy[0];
                var deepestTarget = gameHierarchy.Count == 0 ? null : gameHierarchy[gameHierarchy.Count - 1];
                var exactTopmostWindow = topTarget != null &&
                                         topTarget.Handle == activeContentWindow.Handle &&
                                         RectEquals(topTarget.Bounds, explicitTarget.Bounds);
                var exactGamePane = deepestTarget != null &&
                                    deepestTarget.Handle == gamePane.Handle &&
                                    RectEquals(deepestTarget.Bounds, gamePaneTarget.Bounds);
                var smallControlIgnored = deepestTarget != null && deepestTarget.Handle != nestedButton.Handle;
                var wholeWindowChoice = NativeMethods.FindVisibleWindowTargetAtPoint(point, IntPtr.Zero, false);
                var childPaneChoice = NativeMethods.FindVisibleWindowTargetAtPoint(point, IntPtr.Zero, true);
                var parentChildChoices = wholeWindowChoice != null && childPaneChoice != null &&
                                         wholeWindowChoice.Handle == activeContentWindow.Handle &&
                                         childPaneChoice.Handle == gamePane.Handle;

                var scenePoint = new NativeMethods.Win32Point
                {
                    X = mainBounds.Left + width * 3 / 4,
                    Y = mainBounds.Top + height / 2
                };
                var sceneHierarchy = NativeMethods.FindVisibleWindowTargetsAtPoint(scenePoint, IntPtr.Zero);
                var sceneDeepestTarget = sceneHierarchy.Count == 0 ? null : sceneHierarchy[sceneHierarchy.Count - 1];
                var exactScenePane = sceneDeepestTarget != null &&
                                     sceneDeepestTarget.Handle == scenePane.Handle &&
                                     RectEquals(sceneDeepestTarget.Bounds, scenePaneTarget.Bounds);

                var clippingPoint = new NativeMethods.Win32Point
                {
                    X = mainBounds.Left + width / 4,
                    Y = mainBounds.Top + height * 7 / 8
                };
                var clippingHierarchy = NativeMethods.FindVisibleWindowTargetsAtPoint(clippingPoint, IntPtr.Zero);
                var clippingTarget = clippingHierarchy.Count == 0 ? null : clippingHierarchy[clippingHierarchy.Count - 1];
                var expectedClippedBounds = Intersect(overflowingRenderPaneTarget.Bounds, gamePaneTarget.Bounds);
                var ancestorClipping = clippingTarget != null &&
                                       clippingTarget.Handle == overflowingRenderPane.Handle &&
                                       RectEquals(clippingTarget.Bounds, expectedClippedBounds) &&
                                       clippingTarget.Bounds.Right <= gamePaneTarget.Bounds.Right &&
                                       clippingTarget.Bounds.Bottom <= gamePaneTarget.Bounds.Bottom;
                var highAreaUnityAccepted =
                    NativeMethods.IsChildAreaRatioAllowed("UnityGUIViewWndClass", 0.985) &&
                    NativeMethods.IsChildAreaRatioAllowed("UnityContainerWndClass", 0.985) &&
                    !NativeMethods.IsChildAreaRatioAllowed("GenericWindowClass", 0.985);

                const int performanceIterations = 1000;
                var hitTestMilliseconds = new double[performanceIterations];
                for (var index = 0; index < performanceIterations; index++)
                {
                    var started = Stopwatch.GetTimestamp();
                    NativeMethods.FindVisibleWindowTargetsAtPoint((index & 1) == 0 ? point : scenePoint, IntPtr.Zero);
                    var finished = Stopwatch.GetTimestamp();
                    hitTestMilliseconds[index] = (finished - started) * 1000.0 / Stopwatch.Frequency;
                }
                Array.Sort(hitTestMilliseconds);
                var p95Milliseconds = hitTestMilliseconds[(int)Math.Ceiling(performanceIterations * 0.95) - 1];
                var responsiveHitTesting = p95Milliseconds < 8.0;
                var exactForegroundWindow = foregroundTarget != null &&
                                            foregroundTarget.Handle == activeContentWindow.Handle &&
                                            RectEquals(foregroundTarget.Bounds, explicitTarget.Bounds);

                activeContentWindow.WindowState = FormWindowState.Minimized;
                Application.DoEvents();
                NativeMethods.WindowCaptureTarget minimizedTarget;
                var minimizedRejected = !NativeMethods.TryCreateCaptureTarget(activeContentWindow.Handle, out minimizedTarget);

                Console.WriteLine(
                    "WINDOW_RECOGNITION=" + (exactTopmostWindow && exactGamePane && exactScenePane && smallControlIgnored && parentChildChoices && ancestorClipping && highAreaUnityAccepted && responsiveHitTesting && minimizedRejected ? "PASS" : "FAIL") +
                    "; foreground=" + exactForegroundWindow +
                    "; zOrder=" + exactTopmostWindow +
                    "; gamePane=" + exactGamePane +
                    "; scenePane=" + exactScenePane +
                    "; smallControlIgnored=" + smallControlIgnored +
                    "; parentChildChoices=" + parentChildChoices +
                    "; ancestorClipping=" + ancestorClipping +
                    "; highAreaUnity=" + highAreaUnityAccepted +
                    "; gameHierarchy=" + gameHierarchy.Count +
                    "; sceneHierarchy=" + sceneHierarchy.Count +
                    "; p95Ms=" + p95Milliseconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                    "; passiveOverlay=ignored" +
                    "; minimizedRejected=" + minimizedRejected +
                    "; actualRoot=0x" + (topTarget == null ? "0" : topTarget.Handle.ToInt64().ToString("X")) +
                    "; actualClass=" + (topTarget == null ? string.Empty : topTarget.ClassName) +
                    "; actualTitle=" + (topTarget == null ? string.Empty : topTarget.Title) +
                    "; expectedRoot=0x" + activeContentWindow.Handle.ToInt64().ToString("X") +
                    "; overlay=0x" + passiveOverlay.Handle.ToInt64().ToString("X") +
                    "; behind=0x" + smallerBehind.Handle.ToInt64().ToString("X") +
                    "; actualChild=0x" + (deepestTarget == null ? "0" : deepestTarget.Handle.ToInt64().ToString("X")) +
                    "; expectedGame=0x" + gamePane.Handle.ToInt64().ToString("X") +
                    "; bounds=" + explicitTarget.Bounds.Left + "," + explicitTarget.Bounds.Top + " " +
                    explicitTarget.Bounds.Width + "x" + explicitTarget.Bounds.Height);
                return exactTopmostWindow && exactGamePane && exactScenePane && smallControlIgnored &&
                       parentChildChoices && ancestorClipping && highAreaUnityAccepted &&
                       responsiveHitTesting && minimizedRejected ? 0 : 3;
            }
        }

        private static Form CreateForm(Rectangle bounds, string title)
        {
            return new Form
            {
                StartPosition = FormStartPosition.Manual,
                Bounds = bounds,
                Text = title,
                FormBorderStyle = FormBorderStyle.None,
                ShowInTaskbar = false,
                Opacity = 0.02
            };
        }

        private static void ForceForeground(IntPtr hwnd)
        {
            var currentThread = GetCurrentThreadId();
            var foregroundWindow = GetForegroundWindow();
            var foregroundThread = foregroundWindow == IntPtr.Zero
                ? 0
                : GetWindowThreadProcessId(foregroundWindow, IntPtr.Zero);
            var attached = foregroundThread != 0 && foregroundThread != currentThread &&
                           AttachThreadInput(currentThread, foregroundThread, true);
            try
            {
                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
                SetFocus(hwnd);
            }
            finally
            {
                if (attached) AttachThreadInput(currentThread, foregroundThread, false);
            }
        }

        private static bool RectEquals(NativeMethods.NativeRect left, NativeMethods.NativeRect right)
        {
            return left.Left == right.Left && left.Top == right.Top &&
                   left.Right == right.Right && left.Bottom == right.Bottom;
        }

        private static NativeMethods.NativeRect Intersect(NativeMethods.NativeRect first, NativeMethods.NativeRect second)
        {
            return new NativeMethods.NativeRect
            {
                Left = Math.Max(first.Left, second.Left),
                Top = Math.Max(first.Top, second.Top),
                Right = Math.Min(first.Right, second.Right),
                Bottom = Math.Min(first.Bottom, second.Bottom)
            };
        }
    }
}
