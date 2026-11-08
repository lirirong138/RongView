using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RongView;

internal static class ScreenshotOcrHarness
{
    private static readonly Assembly Assembly = typeof(MainWindow).Assembly;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var image = Sample();
            var text = Recognize(image, CancellationToken.None);
            Assert(text.Contains("截图提取文字"), "Chinese text missing: " + text);
            Assert(text.Contains("RongView") && text.Contains("12345"), "Latin/digits missing: " + text);
            Assert(text.Contains(Environment.NewLine), "Line breaks were lost");
            File.WriteAllText(Path.Combine(args[0], "recognized.txt"), text);
            Save(image, Path.Combine(args[0], "sample.png"));
            var blank = new RenderTargetBitmap(400, 200, 96, 96, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 400, 200));
            blank.Render(visual); blank.Freeze();
            Assert(string.IsNullOrWhiteSpace(Recognize(blank, CancellationToken.None)), "Blank image produced text");
            using (var cancellation = new CancellationTokenSource())
            {
                cancellation.Cancel();
                try { Recognize(image, cancellation.Token); throw new Exception("Cancellation ignored"); }
                catch (OperationCanceledException) { }
            }
            RunWindow(image, args[0], true);
            RunWindow(image, args[0], false);
            RunToolbar(image, args[0]);
            Console.WriteLine("SCREENSHOT_OCR=PASS; native Chinese/Latin/digits, multiline, blank, cancellation, editable result, clipboard, close during recognition, toolbar/crop");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static string Recognize(BitmapSource image, CancellationToken cancellation)
    {
        var task = (Task<string>)Assembly.GetType("RongView.ScreenshotOcrService").GetMethod("RecognizeAsync")
            .Invoke(null, new object[] { image, cancellation });
        Wait(() => task.IsCompleted, "OCR did not finish");
        return task.GetAwaiter().GetResult();
    }

    private static void RunWindow(BitmapSource image, string output, bool light)
    {
        var type = Assembly.GetType("RongView.SnipTextExtractionWindow");
        var window = (Window)Activator.CreateInstance(type, new object[] { image, light });
        try
        {
            window.Show();
            var text = (TextBox)type.GetField("resultText", Private).GetValue(window);
            var copy = (Button)type.GetField("copy", Private).GetValue(window);
            Wait(() => !text.IsReadOnly && text.Text.Contains("截图提取文字"), "Result window did not show text");
            Assert(copy.IsEnabled, "Copy button not enabled");
            text.Text = "已校对的截图文字\r\nRongView 12345";
            copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var status = (TextBlock)type.GetField("status", Private).GetValue(window);
            try { Wait(() => status.Text == "文字已复制。", "Copy did not finish"); }
            catch { Console.Error.WriteLine("Copy status=" + status.Text + "; enabled=" + copy.IsEnabled + "; closed=" + type.GetField("closed", Private).GetValue(window)); throw; }
            Wait(() => ClipboardMatches(text.Text), "Copied text differs from edited result");
            var rendered = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            rendered.Render(window);
            Save(rendered, Path.Combine(output, light ? "result-light.png" : "result-dark.png"));
        }
        finally { window.Close(); }
        var early = (Window)Activator.CreateInstance(type, new object[] { image, light });
        early.Show(); early.Close();
        Wait(() => (bool)type.GetField("recognitionFinished", Private).GetValue(early), "Close during recognition did not finish safely");
    }

    private static void RunToolbar(BitmapSource image, string output)
    {
        var type = Assembly.GetType("RongView.SnipOverlayWindow");
        var geometry = Activator.CreateInstance(Assembly.GetType("RongView.ScreenCaptureGeometry"),
            new object[] { new System.Drawing.Rectangle(0, 0, image.PixelWidth, image.PixelHeight), new Size(1, 1) });
        var snapshot = Activator.CreateInstance(Assembly.GetType("RongView.ScreenCaptureSnapshot"), new[] { geometry, image });
        var overlay = (Window)Activator.CreateInstance(type, new object[] { true, snapshot });
        try
        {
            overlay.Show();
            Wait(() => (bool)type.GetField("overlayRevealed", Private).GetValue(overlay), "Test overlay was not revealed");
            type.GetField("currentSelection", Private).SetValue(overlay, new Rect(20, 20, 680, 180));
            type.GetMethod("FinalizeSelection", Private).Invoke(overlay, null);
            var toolbar = (WrapPanel)type.GetField("toolBar", Private).GetValue(overlay);
            Assert(toolbar.Children.OfType<Button>().Any(b => (string)b.ToolTip == "提取文字"), "OCR toolbar button missing");
            var cropped = (BitmapSource)type.GetMethod("CaptureSelectionBitmap", Private).Invoke(overlay, new object[] { new Rect(20, 20, 680, 180) });
            Save(cropped, Path.Combine(output, "crop.png"));
            var text = Recognize(cropped, CancellationToken.None);
            Assert(text.Contains("截图提取文字") && !text.Contains("区域外"), "OCR did not honor crop: " + text);
            var annotationCanvas = (Canvas)type.GetField("annotationCanvas", Private).GetValue(overlay);
            var annotation = new System.Windows.Shapes.Rectangle { Width = 40, Height = 20, Stroke = Brushes.Red, StrokeThickness = 2 };
            Canvas.SetLeft(annotation, 500); Canvas.SetTop(annotation, 170);
            annotationCanvas.Children.Add(annotation);
            var selectionBefore = type.GetField("currentSelection", Private).GetValue(overlay);
            string failure = null;
            var deadline = Stopwatch.StartNew();
            var monitor = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            monitor.Tick += (s, e) => {
                var resultWindow = Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w.GetType().Name == "SnipTextExtractionWindow");
                if (resultWindow == null) return;
                var result = (TextBox)resultWindow.GetType().GetField("resultText", Private).GetValue(resultWindow);
                if (result.IsReadOnly && deadline.ElapsedMilliseconds < 20000) return;
                if (!result.Text.Contains("图提取文字")) failure = "Toolbar click did not recognize selected screenshot: " + result.Text;
                if (!(bool)type.GetField("exportInProgress", Private).GetValue(overlay)) failure = "Overlay was editable while extracting";
                monitor.Stop();
                resultWindow.Close();
            };
            monitor.Start();
            toolbar.Children.OfType<Button>().First(b => (string)b.ToolTip == "提取文字").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            monitor.Stop();
            Assert(failure == null, failure);
            Assert(!(bool)type.GetField("exportInProgress", Private).GetValue(overlay) && toolbar.IsEnabled, "Returning from OCR left screenshot locked");
            Assert(selectionBefore.Equals(type.GetField("currentSelection", Private).GetValue(overlay)) && annotationCanvas.Children.Contains(annotation), "OCR discarded selection or annotations");
        }
        finally { overlay.Close(); }
    }

    private static BitmapSource Sample()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 800, 360));
            var font = new Typeface("Microsoft YaHei");
            dc.DrawText(new FormattedText("截图提取文字", CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight, font, 40, Brushes.Black, 1), new Point(40, 30));
            dc.DrawText(new FormattedText("RongView OCR 12345", CultureInfo.GetCultureInfo("en-US"), FlowDirection.LeftToRight, font, 36, Brushes.Black, 1), new Point(40, 110));
            dc.DrawText(new FormattedText("区域外内容", CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight, font, 32, Brushes.Black, 1), new Point(40, 290));
        }
        var bitmap = new RenderTargetBitmap(800, 360, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual); bitmap.Freeze(); return bitmap;
    }

    private static void Save(BitmapSource image, string path)
    {
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        using (var file = File.Create(path)) encoder.Save(file);
    }

    private static void Wait(Func<bool> condition, string message)
    {
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 20000)
        {
            if (condition()) return;
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(10);
        }
        throw new Exception(message);
    }

    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }

    private static bool ClipboardMatches(string expected)
    {
        try { return Clipboard.GetText() == expected; }
        catch (System.Runtime.InteropServices.ExternalException) { return false; }
    }
}
