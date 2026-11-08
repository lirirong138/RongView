using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal static class SingleInstanceActivationHarness
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr processId);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint source, uint target, bool attach);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            using (var launcher = new Form { Text = "RongView activation test launcher", Width = 360, Height = 180 })
            {
                launcher.Show();
                Run(args[0], args[1], launcher, false, false, false);
                Run(args[0], args[1], launcher, true, false, false);
                Run(args[0], args[1], launcher, false, true, false);
                Run(args[0], args[1], launcher, false, false, true);
            }
            Console.WriteLine("SINGLE_INSTANCE_ACTIVATION=PASS");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Run(string executable, string testRoot, Form launcher, bool imageOnly, bool tray, bool topmost)
    {
        var name = imageOnly ? "image-only" : tray ? "tray" : topmost ? "topmost" : "normal";
        var data = Path.Combine(testRoot, name);
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "settings.ini"),
            "Language=en-US\nStartWithWindows=false\nMinimizeToTrayOnClose=" + tray.ToString().ToLowerInvariant() +
            "\nOpenImageOnlyOnOpen=" + imageOnly.ToString().ToLowerInvariant() +
            "\nStartAlwaysOnTop=" + topmost.ToString().ToLowerInvariant() + "\n");
        var first = Path.Combine(data, "first.png");
        var second = Path.Combine(data, "second.png");
        using (var bitmap = new Bitmap(240, 160))
        {
            using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(Color.CornflowerBlue);
            bitmap.Save(first, System.Drawing.Imaging.ImageFormat.Png);
            bitmap.Save(second, System.Drawing.Imaging.ImageFormat.Png);
        }
        Process primary = null;
        try
        {
            ForegroundLauncher(launcher);
            primary = Launch(executable, first, data);
            IntPtr window = IntPtr.Zero;
            Wait(() => { primary.Refresh(); window = primary.MainWindowHandle; return window != IntPtr.Zero; }, "Primary window missing");
            Wait(() => TitleContains(window, "first.png"), "Initial image missing");
            Pump(300);
            if (imageOnly) Wait(() => (GetWindowLong(window, -16) & 0x00C00000) == 0, "Image-only mode missing");
            CheckOpen(executable, second, data, launcher, window, name + ":covered", topmost);
            ShowWindow(window, 6); // SW_MINIMIZE; no foreground grant to the viewer.
            Wait(() => IsIconic(window), "Window did not minimize");
            CheckOpen(executable, first, data, launcher, window, name + ":minimized", topmost);
            if (!imageOnly)
            {
                ShowWindow(window, 3); // SW_MAXIMIZE
                Wait(() => IsZoomed(window), "Window did not maximize");
                CheckOpen(executable, second, data, launcher, window, name + ":maximized", topmost);
                Assert(IsZoomed(window), "External open lost maximized state");
            }
            if (tray)
            {
                PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero); // Real close-to-tray path.
                Wait(() => !IsWindowVisible(window), "Window did not hide in tray");
                CheckOpen(executable, first, data, launcher, window, name + ":hidden", topmost);
            }
            ForegroundLauncher(launcher);
            using (var forwarded = Launch(executable, null, data))
                Wait(() => forwarded.HasExited, "Show-only launcher did not exit");
            Wait(() => GetForegroundWindow() == window, "Show-only command did not activate viewer");
            Console.WriteLine(name + ":show-only=PASS");
        }
        finally
        {
            // Only terminate the isolated process created by this harness.
            if (primary != null)
            {
                if (!primary.HasExited) { primary.Kill(); primary.WaitForExit(4000); }
                primary.Dispose();
            }
        }
    }

    private static void CheckOpen(string executable, string image, string data, Form launcher, IntPtr window, string label, bool topmost)
    {
        ForegroundLauncher(launcher);
        // Only the launcher is made foreground. Production code must transfer
        // the child process's permission back to the existing viewer itself.
        using (var forwarded = Launch(executable, image, data))
            Wait(() => forwarded.HasExited, "Secondary process did not exit");
        try
        {
            Wait(() => GetForegroundWindow() == window && IsWindowVisible(window) && !IsIconic(window) &&
                TitleContains(window, Path.GetFileName(image)), label + " failed to display the requested image in foreground");
        }
        catch
        {
            var text = new StringBuilder(512);
            GetWindowText(window, text, text.Capacity);
            Console.Error.WriteLine("Expected=" + window + "; foreground=" + GetForegroundWindow() + "; visible=" + IsWindowVisible(window) + "; minimized=" + IsIconic(window) + "; title=" + text);
            throw;
        }
        Assert(((GetWindowLong(window, -20) & 8) != 0) == topmost, "Always-on-top setting changed");
        Pump(150);
        var foreground = GetForegroundWindow();
        var foregroundTitle = new StringBuilder(512);
        GetWindowText(foreground, foregroundTitle, foregroundTitle.Capacity);
        Assert(foreground == window, "Foreground was lost after dispatch: " + label + "; expected=" + window + "; actual=" + foreground + "; title=" + foregroundTitle);
        Console.WriteLine(label + "=PASS");
    }

    private static Process Launch(string executable, string image, string data)
    {
        var info = new ProcessStartInfo(executable, image == null ? "" : "\"" + image + "\"") { UseShellExecute = false };
        info.EnvironmentVariables["RONGVIEW_APPDATA"] = data;
        return Process.Start(info);
    }

    private static bool TitleContains(IntPtr window, string value)
    {
        var title = new StringBuilder(512);
        GetWindowText(window, title, title.Capacity);
        return title.ToString().Contains(value);
    }

    private static void ForegroundLauncher(Form launcher)
    {
        var current = GetCurrentThreadId();
        var foreground = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero);
        var attached = foreground != 0 && foreground != current && AttachThreadInput(current, foreground, true);
        try { launcher.Activate(); SetForegroundWindow(launcher.Handle); }
        finally { if (attached) AttachThreadInput(current, foreground, false); }
        Wait(() => GetForegroundWindow() == launcher.Handle, "Could not prepare foreground launcher");
    }

    private static void Wait(Func<bool> condition, string message)
    {
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 6000) { if (condition()) return; Pump(25); }
        throw new Exception(message);
    }

    private static void Pump(int milliseconds)
    {
        var timer = Stopwatch.StartNew();
        do { Application.DoEvents(); Thread.Sleep(5); } while (timer.ElapsedMilliseconds < milliseconds);
    }

    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
}
