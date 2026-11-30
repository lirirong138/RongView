using System;
using System.Collections.Generic;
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
using System.Xml;

// Exercise the shipped bytes. Private symbols are resolved from the separate build map;
// no test names or test entry points are retained in the protected application.
internal static class ProtectedPackageHarness
{
    static Assembly app;
    static XmlDocument map;
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static string Clean(string value) { return value.Substring(value.IndexOf(']') + 1).Replace('/', '+'); }
    static XmlElement Class(string original)
    {
        return map.SelectNodes("//renamedClass|//skippedClass").Cast<XmlElement>().Single(n =>
            Clean(n.HasAttribute("oldName") ? n.GetAttribute("oldName") : n.GetAttribute("name")) == original);
    }
    static Type T(string original) { var n = Class(original); return app.GetType(n.HasAttribute("newName") ? Clean(n.GetAttribute("newName")) : original, true); }
    static XmlElement Class(Type actual)
    {
        return map.SelectNodes("//renamedClass|//skippedClass").Cast<XmlElement>().Single(n =>
            Clean(n.HasAttribute("newName") ? n.GetAttribute("newName") : n.GetAttribute("name")) == actual.FullName);
    }
    static FieldInfo Field(object value, string original)
    {
        var n = Class(value.GetType()).SelectNodes("renamedField").Cast<XmlElement>().FirstOrDefault(e => e.GetAttribute("oldName").EndsWith("::" + original));
        return value.GetType().GetField(n == null ? original : n.GetAttribute("newName"), All);
    }
    static object F(object value, string name) { return Field(value, name).GetValue(value); }
    static void Set(object value, string name, object content) { Field(value, name).SetValue(value, content); }
    static object Call(object target, string original, params object[] args)
    {
        var type = target as Type ?? target.GetType();
        var node = Class(type).SelectNodes("renamedMethod").Cast<XmlElement>().FirstOrDefault(n => n.GetAttribute("oldName").Contains("::" + original + "[" + args.Length + "]("));
        var name = node == null ? original : node.GetAttribute("newName");
        var candidates = type.GetMethods(All).Where(m => m.Name == name && m.GetParameters().Length == args.Length &&
            m.GetParameters().Select((p, i) => args[i] == null || p.ParameterType.IsInstanceOfType(args[i])).All(v => v)).ToArray();
        if (candidates.Length != 1) throw new Exception("Ambiguous test mapping: " + original + " candidates=" + candidates.Length);
        return candidates[0].Invoke(target is Type ? null : target, args);
    }
    static void Assert(bool condition, string label) { if (!condition) throw new Exception(label); Console.WriteLine("PASS " + label); }
    static void Wait(Func<bool> predicate, string label)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 22000)
        {
            if (predicate()) return;
            var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame); Thread.Sleep(15);
        }
        throw new Exception("Timeout: " + label);
    }
    static IEnumerable<TElement> Children<TElement>(DependencyObject node) where TElement : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i); if (child is TElement) yield return (TElement)child;
            foreach (var nested in Children<TElement>(child)) yield return nested;
        }
    }
    static BitmapSource Sample()
    {
        var v = new DrawingVisual(); using (var dc = v.RenderOpen()) {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 700, 220));
            dc.DrawText(new FormattedText("Please select an area.\nRongView 12345", CultureInfo.GetCultureInfo("en-US"), FlowDirection.LeftToRight, new Typeface("Segoe UI"), 36, Brushes.Black, 1), new Point(24, 35));
        }
        var b = new RenderTargetBitmap(700, 220, 96, 96, PixelFormats.Pbgra32); b.Render(v); b.Freeze(); return b;
    }
    static void Save(BitmapSource bitmap, string path) { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using (var file = File.Create(path)) encoder.Save(file); }
    static void Render(Window window, string path) { window.UpdateLayout(); var b = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32); b.Render(window); Save(b, path); }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            app = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "RongView.exe"));
            map = new XmlDocument { XmlResolver = null }; map.Load(args[0]);
            new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Assert(app.GetType("RongView.PackageIntegrity") == null && app.GetType("RongView.UpdateProtocol") == null, "integrity and update implementation names removed");
            Assert(map.SelectNodes("//renamedMethod").Count > 300 && map.SelectNodes("//renamedField").Count > 300, "private implementation transformed");
            var bitmap = Sample(); var fixture = Path.Combine(args[1], "images"); Directory.CreateDirectory(fixture);
            var first = Path.Combine(fixture, "01-English.png"); var second = Path.Combine(fixture, "02-中文.png"); Save(bitmap, first); Save(bitmap, second);
            var viewer = (Window)Activator.CreateInstance(T("RongView.MainWindow"), new object[] { new[] { first } });
            try
            {
                viewer.Show(); Wait(() => (string)F(viewer, "imagePath") == first && !(bool)F(viewer, "imageLoading"), "load image");
                if (!(bool)F(viewer, "sidebarVisible")) Call(viewer, "ToggleSidebar");
                var list = (ListBox)F(viewer, "fileList");
                Wait(() => list.Items.Count == 2 && Children<TextBlock>(list).Any(t => t.Text == "02-中文.png"), "WPF filename binding");
                Assert(viewer.Title.Contains("荣学长看图"), "official visible title");
                var search = (TextBox)F(viewer, "searchBox"); search.Text = "中文";
                Wait(() => !(bool)F(viewer, "searchPending") && list.Items.Count == 1, "search binding");
                Call(viewer, "NextImage"); Wait(() => (string)F(viewer, "imagePath") == second && !(bool)F(viewer, "imageLoading"), "filtered navigation");
                Assert(((Image)F(viewer, "image")).Source != null, "protected viewer search and navigation");
                Render(viewer, Path.Combine(args[1], "protected-viewer.png"));
                Call(viewer, "ShowUpdateWindow");
                var updateDialog = (Window)F(viewer, "updateWindow");
                try {
                    updateDialog.UpdateLayout();
                    var cadence = Children<ComboBox>(updateDialog).Single();
                    Assert(cadence.Items.Count == 2 && !Children<CheckBox>(updateDialog).Any(), "protected update UI only offers weekly and monthly");
                    cadence.SelectedIndex = 1;
                    Wait(() => Children<TextBlock>(updateDialog).Any(t => t.Text.Contains("每月自动检查")), "monthly status refresh");
                    var updateService = F(viewer, "updates");
                    Assert(Convert.ToInt32(updateService.GetType().GetProperty("CheckFrequency", All).GetValue(updateService, null)) == 1, "protected monthly selection applies");
                    var checkedAt = new DateTime(2026, 1, 31, 9, 0, 0, DateTimeKind.Utc);
                    Set(updateService, "LastCheckUtc", checkedAt); Set(updateService, "LastAttemptUtc", checkedAt);
                    Assert(!(bool)Call(updateService, "IsDue", checkedAt.AddDays(27)) && (bool)Call(updateService, "IsDue", checkedAt.AddMonths(1)), "protected monthly scheduling handles month end");
                    Render(updateDialog, Path.Combine(args[1], "protected-update-monthly.png"));
                    Set(updateService, "Status", Enum.ToObject(T("RongView.UpdateStatus"), 4));
                    Assert((bool)Call(viewer, "ShouldApplyManualUpdate", updateDialog, CancellationToken.None) && !(bool)Call(viewer, "ShouldApplyManualUpdate", null, CancellationToken.None), "protected manual update proceeds while background does not restart");
                } finally { updateDialog.Close(); }
            }
            finally { Set(viewer, "allowExit", true); viewer.Close(); }
            var pin = (Window)Activator.CreateInstance(T("RongView.PinnedImageWindow"), new object[] { bitmap });
            try {
                pin.Show(); Call(pin, "RotateImage", 90);
                Assert(((BitmapSource)F(pin, "source")).PixelWidth == bitmap.PixelHeight, "pin rotation after obfuscation");
                Call(pin, "MirrorImage"); Assert(((BitmapSource)F(pin, "source")).PixelHeight == bitmap.PixelWidth, "pin mirror after obfuscation");
            } finally { pin.Close(); }
            var compare = (Window)Activator.CreateInstance(T("RongView.ComparisonWindow"), All, null, new object[] { first, second, new[] { first, second }, false, "zh-CN" }, CultureInfo.InvariantCulture);
            try { compare.Show(); Wait(() => F(F(compare, "leftPane"), "bitmap") != null && F(F(compare, "rightPane"), "bitmap") != null, "comparison loads"); Assert(true, "comparison decodes both images"); }
            finally { compare.Close(); }
            var ocr = (Task<string>)Call(T("RongView.ScreenshotOcrService"), "RecognizeAsync", bitmap, CancellationToken.None);
            Wait(() => ocr.IsCompleted, "WinRT OCR"); Assert(ocr.GetAwaiter().GetResult().Contains("12345"), "WinRT OCR reflection preserved");
            Func<string, CancellationToken, Task<string>> translation = (text, token) => Task.FromResult("请选择区域。");
            var result = (Window)Activator.CreateInstance(T("RongView.SnipTextExtractionWindow"), All, null, new object[] { bitmap, true, true, translation }, CultureInfo.InvariantCulture);
            try {
                result.Show(); Wait(() => (bool)F(result, "recognitionFinished"), "translation UI");
                Assert(((TextBox)F(result, "resultText")).Text.Contains("请选择"), "OCR to translation result");
                ((Button)F(result, "copy")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait(() => Clipboard.ContainsText() && Clipboard.GetText().Contains("请选择"), "clipboard native entry points");
                Set(result, "translator", new Func<string, CancellationToken, Task<string>>((text, token) => { var t = new TaskCompletionSource<string>(); t.SetException(new InvalidOperationException("测试断网，原文已保留")); return t.Task; }));
                ((Button)F(result, "retry")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait(() => !(bool)F(result, "operationInProgress"), "failed translation retry");
                Assert(((Button)F(result, "webTranslate")).IsEnabled && ((TextBox)F(result, "sourceText")).Text.Contains("12345"), "failure retains source and fallback");
                Render(result, Path.Combine(args[1], "protected-translation.png"));
            } finally { result.Close(); }
            var geometry = Activator.CreateInstance(T("RongView.ScreenCaptureGeometry"), new object[] { new System.Drawing.Rectangle(0, 0, 700, 220), new Size(1, 1) });
            var snapshot = Activator.CreateInstance(T("RongView.ScreenCaptureSnapshot"), new[] { geometry, bitmap });
            var overlay = (Window)Activator.CreateInstance(T("RongView.SnipOverlayWindow"), new object[] { true, snapshot });
            try {
                Set(overlay, "currentSelection", new Rect(20, 20, 400, 160)); Call(overlay, "FinalizeSelection");
                var crop = (BitmapSource)Call(overlay, "CaptureSelectionBitmap", new Rect(20, 20, 400, 160));
                Assert(crop.PixelWidth == 400 && crop.PixelHeight == 160, "screenshot crop after obfuscation");
            } finally { overlay.Close(); }
            Console.WriteLine("PROTECTED_PACKAGE_BEHAVIOR=PASS"); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
