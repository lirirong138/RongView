using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RongView;

internal static class ScreenshotTranslationHarness
{
    private static readonly Assembly Assembly = typeof(MainWindow).Assembly;
    private static readonly Type Service = Assembly.GetType("RongView.ScreenshotTranslationService");
    private static readonly Type WindowType = Assembly.GetType("RongView.SnipTextExtractionWindow");
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static object Field(object target, string name) { return WindowType.GetField(name, Private).GetValue(target); }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            TestService();
            var image = Sample();
            TestRetryAndClose(image);
            TestCooldownAndStop(image, args[0]);
            TestFailureLayouts(image, args[0]);
            TestBrowserFallback(image);
            TestToolbar(image, args.Length > 1);
            if (args.Length > 1 && args[1] == "live") TestLive(image, args[0]);
            Console.WriteLine("SCREENSHOT_TRANSLATION=PASS; parsing, chunking, cancellation, failure/retry, source editing, clipboard, close during request, cooldown, stop/restart, retained translation, browser fallback and screenshot return" + (args.Length > 1 ? ", live OCR-to-Chinese" : ""));
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void TestService()
    {
        var parsed = (string)Service.GetMethod("ParseResponse", Static).Invoke(null, new object[] { "[[[\"请选择区域。\\n\",\"Select an area.\"],[\"复制译文。\",\"Copy translation.\"]],null,\"en\"]" });
        Assert(parsed == "请选择区域。\n复制译文。", "Multi-segment response was truncated");
        foreach (var invalid in new[] { "<html>Unavailable</html>", "[]", "[[[null]]]", "[[[\"\"]]]" })
        {
            try { Service.GetMethod("ParseResponse", Static).Invoke(null, new object[] { invalid }); throw new Exception("Malformed response accepted"); }
            catch (TargetInvocationException ex) { Assert(ex.InnerException is InvalidOperationException, "Malformed response error not actionable"); }
        }
        var original = new string('x', 2999) + "😀" + new string('y', 3200) + "\nLast paragraph.";
        var chunks = ((System.Collections.Generic.IEnumerable<string>)Service.GetMethod("SplitText", Static).Invoke(null, new object[] { original, 3000 })).ToArray();
        Assert(string.Concat(chunks) == original && chunks.All(p => p.Length <= 3000 && !char.IsHighSurrogate(p[p.Length - 1])), "Chunking lost text or split a surrogate pair");
        var browserUrl = (string)Service.GetMethod("BuildBrowserUrl", Static).Invoke(null, new object[] { "A&B? #中文" });
        Assert(browserUrl.Contains("A%26B%3F%20%23") && browserUrl.StartsWith("https://translate.google.com/"), "Browser translation URL did not escape text safely");
        var longUrl = (string)Service.GetMethod("BuildBrowserUrl", Static).Invoke(null, new object[] { new string('中', 6000) });
        Assert(!longUrl.Contains("&text="), "Long browser URL silently truncated source text");
        var oversizedUrl = (string)Service.GetMethod("BuildBrowserUrl", Static).Invoke(null, new object[] { new string('x', 40000) });
        Assert(!oversizedUrl.Contains("&text="), "Oversized source failed browser fallback");
        using (var cancel = new CancellationTokenSource())
        {
            cancel.Cancel();
            var task = (Task<string>)Service.GetMethod("TranslateToChineseAsync").Invoke(null, new object[] { "text", cancel.Token });
            try { task.GetAwaiter().GetResult(); throw new Exception("Cancellation ignored"); }
            catch (OperationCanceledException) { }
        }
    }

    private static void TestRetryAndClose(BitmapSource image)
    {
        var calls = 0;
        string received = null;
        Func<string, CancellationToken, Task<string>> translator = (text, token) => {
            received = text;
            calls++;
            if (calls == 1) { var failed = new TaskCompletionSource<string>(); failed.SetException(new InvalidOperationException("测试网络失败，原文已保留。")); return failed.Task; }
            return Task.FromResult("请选择区域。\r\n复制翻译后的文字。");
        };
        var window = Create(image, translator);
        try
        {
            window.Show();
            var source = (TextBox)Field(window, "sourceText");
            var result = (TextBox)Field(window, "resultText");
            var retry = (Button)Field(window, "retry");
            var copy = (Button)Field(window, "copy");
            Wait(() => (bool)Field(window, "recognitionFinished"), "OCR/translation did not finish");
            Assert(source.Text.Contains("Please") && retry.IsEnabled && !copy.IsEnabled && result.Text.Length == 0, "Network failure lost source or enabled stale copy");
            source.Text = "Please select an area.\nCopy translated text.";
            retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => copy.IsEnabled, "Retry did not produce translation");
            Assert(received == source.Text && result.Text.Contains("请选择区域"), "Retry did not use corrected source");
            result.Text = "已校对的中文译文";
            copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => ((TextBlock)Field(window, "status")).Text == "译文已复制。", "Translation copy did not complete");
            Wait(() => ClipboardMatches(result.Text), "Copied source instead of edited translation");
            source.Text += " Changed.";
            Assert(result.Text.Length == 0 && !copy.IsEnabled, "Editing source left stale translation copyable");
        }
        finally { window.Close(); }

        var started = false;
        var cancelled = false;
        Func<string, CancellationToken, Task<string>> pending = (text, token) => {
            started = true;
            var completion = new TaskCompletionSource<string>();
            token.Register(() => { cancelled = true; completion.TrySetCanceled(); });
            return completion.Task;
        };
        var early = Create(image, pending);
        early.Show();
        Wait(() => started, "Test translation did not start");
        early.Close();
        Wait(() => (bool)Field(early, "recognitionFinished"), "Close did not finish cancellation");
        Assert(cancelled, "Closing result did not cancel translation");
    }

    private static Window Create(BitmapSource image, Func<string, CancellationToken, Task<string>> translator, bool light = true)
    {
        return (Window)Activator.CreateInstance(WindowType, BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object[] { image, light, true, translator }, CultureInfo.InvariantCulture);
    }

    private static void Set(object target, string field, object value) { WindowType.GetField(field, Private).SetValue(target, value); }
    private static Task<string> Failed(Exception error) { var task = new TaskCompletionSource<string>(); task.SetException(error); return task.Task; }

    private static void TestCooldownAndStop(BitmapSource image, string output)
    {
        var limited = (Exception)Service.GetMethod("FailureForStatus", Static).Invoke(null, new object[] { 429, 30 });
        int calls = 0;
        var window = Create(image, (text, token) => { calls++; return Failed(limited); });
        try
        {
            window.Show(); Wait(() => (bool)Field(window, "recognitionFinished"), "Rate limit did not finish");
            var retry = (Button)Field(window, "retry");
            Assert(!retry.IsEnabled && retry.Content.ToString().Contains("秒"), "Rate limit countdown missing");
            retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Assert(calls == 1, "Countdown allowed another request");
            Assert(((Button)Field(window, "webTranslate")).IsEnabled && ((Button)Field(window, "copySource")).IsEnabled, "Fallback actions blocked by cooldown");
            ((Button)Field(window, "copySource")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => ClipboardMatches(((TextBox)Field(window, "sourceText")).Text), "Source copy failed during cooldown");
            window.Width = 720; window.UpdateLayout();
            Assert(((TabControl)Field(window, "compactTabs")).SelectedIndex == 1, "Failure hid the preserved source after resize");
            Render(window, Path.Combine(output, "rate-limit-light.png"));
            Set(window, "retryAllowedAt", DateTime.UtcNow.AddMilliseconds(-1));
            WindowType.GetMethod("RefreshTranslationActions", Private).Invoke(window, null);
            Assert(retry.IsEnabled && retry.Content.ToString() == "重新翻译", "Countdown did not restore retry");
        }
        finally { window.Close(); }

        bool started = false, canceled = false; calls = 0;
        window = Create(image, (text, token) => {
            if (++calls > 1) return Task.FromResult("重试成功");
            started = true; var task = new TaskCompletionSource<string>(); token.Register(() => { canceled = true; task.TrySetCanceled(); }); return task.Task;
        });
        try
        {
            window.Show(); Wait(() => started, "Stop fixture never started");
            Assert(((Button)Field(window, "webTranslate")).IsEnabled, "Browser fallback disabled during request");
            ((Button)Field(window, "stopTranslation")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => !(bool)Field(window, "operationInProgress"), "Stop did not finish");
            Assert(canceled && ((TextBox)Field(window, "sourceText")).Text.Contains("Please"), "Stop lost source or did not cancel");
            ((Button)Field(window, "retry")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => ((TextBox)Field(window, "resultText")).Text == "重试成功", "Stop poisoned future retry");
            Set(window, "translator", new Func<string, CancellationToken, Task<string>>((text, token) => Failed(new InvalidOperationException("retry failed"))));
            ((Button)Field(window, "retry")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => !(bool)Field(window, "operationInProgress"), "Failed retry hung");
            Assert(((TextBox)Field(window, "resultText")).Text == "重试成功" && ((Button)Field(window, "copy")).IsEnabled, "Failed retry erased previous translation");
        }
        finally { window.Close(); }

        started = false;
        window = Create(image, (text, token) => {
            started = true; var task = new TaskCompletionSource<string>(); token.Register(() => task.TrySetCanceled()); return task.Task;
        });
        try
        {
            window.Show(); Wait(() => started, "Timeout fixture never started");
            ((CancellationTokenSource)Field(window, "translationCancellation")).CancelAfter(20);
            Wait(() => !(bool)Field(window, "operationInProgress"), "Timeout did not release controls");
            Assert(((TextBlock)Field(window, "status")).Text.Contains("等待时间较长") && ((Button)Field(window, "retry")).IsEnabled, "Timeout did not preserve recovery actions");
        }
        finally { window.Close(); }
    }

    private static void TestFailureLayouts(BitmapSource image, string output)
    {
        var languageField = Assembly.GetType("RongView.UiText").GetField("Language", Static);
        var previousLanguage = languageField.GetValue(null);
        try
        {
            foreach (var language in new[] { "zh-CN", "zh-TW", "en-US" }) foreach (var light in new[] { true, false })
            {
                languageField.SetValue(null, language);
                var window = Create(image, (text, token) => Task.FromResult("译文"), light);
                try
                {
                    Set(window, "recognitionFinished", true); Set(window, "operationInProgress", true);
                    ((TextBox)Field(window, "sourceText")).Text = "Please select an area.\nCopy translated text.";
                    Set(window, "operationInProgress", false);
                    window.Width = 720; window.Show(); window.UpdateLayout();
                    var error = (Exception)Service.GetMethod("FailureForStatus", Static).Invoke(null, new object[] { 429, 120 });
                    WindowType.GetMethod("ShowTranslationFailure", Private).Invoke(window, new object[] { error });
                    WindowType.GetMethod("FinishOperation", Private).Invoke(window, null);
                    foreach (var height in new[] { 560, 300 })
                    {
                        window.Height = height; window.UpdateLayout();
                        foreach (string name in new[] { "copySource", "retry", "webTranslate", "copy" })
                        {
                            var button = (Button)Field(window, name);
                            var rect = button.TransformToAncestor(window).TransformBounds(new Rect(button.RenderSize));
                            Assert(rect.Left >= 0 && rect.Top >= 0 && rect.Right <= window.ActualWidth && rect.Bottom <= window.ActualHeight, "Failure action clipped: " + language + "/" + height + "/" + name);
                        }
                    }
                    window.Height = 560; window.UpdateLayout();
                    Render(window, Path.Combine(output, "rate-limit-" + language + "-" + (light ? "light" : "dark") + ".png"));
                }
                finally { window.Close(); }
            }
        }
        finally { languageField.SetValue(null, previousLanguage); }
    }

    private static void Render(Window window, string path)
    {
        window.UpdateLayout();
        var rendered = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        rendered.Render(window); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(rendered));
        using (var file = File.Create(path)) encoder.Save(file);
    }

    private static void TestBrowserFallback(BitmapSource image)
    {
        var overlayType = Assembly.GetType("RongView.SnipOverlayWindow");
        var geometry = Activator.CreateInstance(Assembly.GetType("RongView.ScreenCaptureGeometry"),
            new object[] { new System.Drawing.Rectangle(0, 0, image.PixelWidth, image.PixelHeight), new Size(1, 1) });
        var snapshot = Activator.CreateInstance(Assembly.GetType("RongView.ScreenCaptureSnapshot"), new[] { geometry, image });
        var overlay = (Window)Activator.CreateInstance(overlayType, new object[] { true, snapshot });
        Window window = null;
        try
        {
            overlay.Show(); Wait(() => (bool)overlayType.GetField("overlayRevealed", Private).GetValue(overlay), "Overlay not ready");
            var selection = new Rect(15, 15, 300, 180);
            overlayType.GetField("currentSelection", Private).SetValue(overlay, selection);
            window = Create(image, (text, token) => Task.FromResult("测试译文")); window.Owner = overlay;
            string url = null;
            Set(window, "browserLauncher", new Action<string>(value => url = value));
            overlayType.GetMethod("ShowModelessTextResult", Private).Invoke(overlay, new object[] { window });
            Wait(() => (bool)Field(window, "recognitionFinished"), "Browser fixture not ready");
            Assert(!overlay.IsEnabled, "Screenshot stayed interactive behind translation");
            ((Button)Field(window, "webTranslate")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => (bool)Field(window, "browserMode"), "Browser fallback failed to detach result window");
            Assert(url.StartsWith("https://translate.google.com/") && window.Owner == null && !overlay.IsVisible && window.ShowInTaskbar && window.WindowState == WindowState.Minimized,
                "Browser handoff lost result or left screenshot blocking desktop");
            window.WindowState = WindowState.Normal; window.Close(); window = null;
            Assert(overlay.IsVisible && overlay.IsEnabled && selection.Equals(overlayType.GetField("currentSelection", Private).GetValue(overlay)), "Returning from browser lost screenshot selection");
            Assert(((WrapPanel)overlayType.GetField("toolBar", Private).GetValue(overlay)).IsEnabled, "Screenshot toolbar was not restored");

            window = Create(image, (text, token) => Task.FromResult("测试译文")); window.Owner = overlay;
            Set(window, "browserLauncher", new Action<string>(value => { throw new IOException("No browser"); }));
            overlayType.GetMethod("ShowModelessTextResult", Private).Invoke(overlay, new object[] { window });
            Wait(() => (bool)Field(window, "recognitionFinished"), "Second browser fixture not ready");
            ((Button)Field(window, "webTranslate")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => ((TextBlock)Field(window, "status")).Text.Contains("未能打开浏览器"), "Browser launch failure not actionable");
            Assert(window.IsVisible && window.Owner == overlay && ClipboardMatches(((TextBox)Field(window, "sourceText")).Text), "Browser launch failure lost retained source");
            Set(window, "browserLauncher", new Action<string>(value => url = value));
            ((Button)Field(window, "webTranslate")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => (bool)Field(window, "browserMode"), "Second browser handoff failed");
            overlay.Close();
            Assert((bool)Field(window, "closed"), "Closing screenshot left detached translation orphaned");
        }
        finally { if (window != null && !(bool)Field(window, "closed")) window.Close(); overlay.Close(); }
    }

    private static void TestToolbar(BitmapSource image, bool live)
    {
        var overlayType = Assembly.GetType("RongView.SnipOverlayWindow");
        var geometry = Activator.CreateInstance(Assembly.GetType("RongView.ScreenCaptureGeometry"),
            new object[] { new System.Drawing.Rectangle(0, 0, image.PixelWidth, image.PixelHeight), new Size(1, 1) });
        var snapshot = Activator.CreateInstance(Assembly.GetType("RongView.ScreenCaptureSnapshot"), new[] { geometry, image });
        var overlay = (Window)Activator.CreateInstance(overlayType, new object[] { true, snapshot });
        try
        {
            var toolbar = (WrapPanel)overlayType.GetField("toolBar", Private).GetValue(overlay);
            var button = toolbar.Children.OfType<Button>().Single(b => (string)b.ToolTip == "翻译成中文（联网）");
            Assert(System.Windows.Automation.AutomationProperties.GetName(button) == "翻译成中文", "Translation button accessibility name missing");
            if (live)
            {
                overlay.Show();
                Wait(() => (bool)overlayType.GetField("overlayRevealed", Private).GetValue(overlay), "Screenshot overlay did not appear");
                var bounds = (Rect)overlayType.GetField("virtualBoundsDip", Private).GetValue(overlay);
                var selection = new Rect(0, 0, bounds.Width, bounds.Height);
                overlayType.GetField("currentSelection", Private).SetValue(overlay, selection);
                overlayType.GetMethod("FinalizeSelection", Private).Invoke(overlay, null);
                string error = null;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                timer.Tick += (s, e) => {
                    var dialog = Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w.GetType() == WindowType);
                    if (dialog == null || !(bool)Field(dialog, "recognitionFinished")) return;
                    var translated = ((TextBox)Field(dialog, "resultText")).Text;
                    if (!(bool)Field(dialog, "translate") || !translated.Contains("区域")) error = "Toolbar did not display a Chinese translation: " + ((TextBlock)Field(dialog, "status")).Text;
                    timer.Stop(); dialog.Close();
                };
                timer.Start();
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait(() => !timer.IsEnabled, "Modeless toolbar translation did not finish");
                timer.Stop();
                Assert(error == null, error);
                Assert(toolbar.IsEnabled && selection.Equals(overlayType.GetField("currentSelection", Private).GetValue(overlay)), "Returning from translation lost the selection or toolbar");
            }
        }
        finally { overlay.Close(); }
    }

    private static void TestLive(BitmapSource image, string output)
    {
        foreach (var light in new[] { true, false })
        {
            var window = (Window)Activator.CreateInstance(WindowType, new object[] { image, light, true });
            try
            {
                window.Show();
                Wait(() => (bool)Field(window, "recognitionFinished"), "Live translation timed out");
                var source = ((TextBox)Field(window, "sourceText")).Text;
                var result = ((TextBox)Field(window, "resultText")).Text;
                if (string.IsNullOrEmpty(result)) Console.Error.WriteLine("Live diagnostic: TLS=" + System.Net.ServicePointManager.SecurityProtocol + "; source=" + source);
                Assert(source.Contains("Please") && Regex.IsMatch(result, "[\u3400-\u9fff]") && result.Contains("区域"), "Live OCR-to-Chinese failed: " + ((TextBlock)Field(window, "status")).Text);
                File.WriteAllText(Path.Combine(output, "live-result.txt"), source + "\r\n---\r\n" + result);
                var rendered = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rendered.Render(window);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(rendered));
                using (var file = File.Create(Path.Combine(output, light ? "translation-light.png" : "translation-dark.png"))) encoder.Save(file);
            }
            finally { window.Close(); }
        }
    }

    private static BitmapSource Sample()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 900, 260));
            dc.DrawText(new FormattedText("Please select an area.\nCopy translated text.", CultureInfo.GetCultureInfo("en-US"), FlowDirection.LeftToRight, new Typeface("Segoe UI"), 40, Brushes.Black, 1), new Point(40, 45));
        }
        var bitmap = new RenderTargetBitmap(900, 260, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual); bitmap.Freeze(); return bitmap;
    }

    private static void Wait(Func<bool> condition, string message)
    {
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 22000)
        {
            if (condition()) return;
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame); Thread.Sleep(10);
        }
        throw new Exception(message);
    }
    private static bool ClipboardMatches(string expected)
    {
        try { return Clipboard.GetText() == expected; }
        catch (System.Runtime.InteropServices.ExternalException) { return false; }
    }
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
}
