using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RongView;

internal static class PrintFeatureHarness
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args == null || args.Length != 1) return 2;
        Directory.CreateDirectory(args[0]);
        var app = new Application();
        var window = new MainWindow(new string[0]);
        try
        {
            VerifyTranslations(window);
            VerifyShortcut();
            VerifyToolbarEntry(window);
            VerifyPrintableLayout(window);
            RenderPrintIconTheme(window, "Dark", Path.Combine(args[0], "print-icon-dark.png"));
            RenderPrintIconTheme(window, "Light", Path.Combine(args[0], "print-icon-light.png"));
            Console.WriteLine("PRINT_FEATURE=PASS");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            window.Close();
            app.Shutdown();
        }
    }

    private static void VerifyTranslations(MainWindow window)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var language = typeof(MainWindow).GetField("currentLanguage", flags);
        var translate = typeof(MainWindow).GetMethod("T", flags);
        Assert(language != null && translate != null, "Translation members were not found.");

        language.SetValue(window, "zh-CN");
        Assert((string)translate.Invoke(window, new object[] { "Print" }) == "\u6253\u5370 (Ctrl+P)", "Simplified Chinese print label mismatch.");
        Assert(((string)translate.Invoke(window, new object[] { "NoPrinters" })).Contains("Microsoft Print to PDF"), "No-printer guidance is missing.");
        language.SetValue(window, "en-US");
        Assert((string)translate.Invoke(window, new object[] { "Print" }) == "Print (Ctrl+P)", "English print label mismatch.");
        language.SetValue(window, "zh-TW");
        Assert((string)translate.Invoke(window, new object[] { "Print" }) == "\u5217\u5370 (Ctrl+P)", "Traditional Chinese print label mismatch.");
        language.SetValue(window, "zh-CN");
    }

    private static void VerifyShortcut()
    {
        var shortcut = typeof(MainWindow).GetMethod("IsPrintShortcut", BindingFlags.Static | BindingFlags.NonPublic);
        Assert(shortcut != null, "Print shortcut matcher was not found.");
        Assert((bool)shortcut.Invoke(null, new object[] { Key.P, ModifierKeys.Control }), "Ctrl+P was not accepted.");
        Assert(!(bool)shortcut.Invoke(null, new object[] { Key.P, ModifierKeys.None }), "Plain P must remain previous-image navigation.");
        Assert(!(bool)shortcut.Invoke(null, new object[] { Key.P, ModifierKeys.Control | ModifierKeys.Shift }), "Ctrl+Shift+P must not trigger printing.");
    }

    private static void VerifyToolbarEntry(MainWindow window)
    {
        var toolbarField = typeof(MainWindow).GetField("toolbarBorder", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert(toolbarField != null, "Toolbar was not found.");
        var toolbar = (DependencyObject)toolbarField.GetValue(window);
        var printButton = FindButtons(toolbar).SingleOrDefault(button => AutomationProperties.GetName(button) == "\u6253\u5370 (Ctrl+P)");
        Assert(printButton != null, "Visible print toolbar entry was not found.");
        Assert(printButton.Width == 34 && printButton.Height == 32, "Print button does not match toolbar sizing.");
        Assert(printButton.Content is Viewbox, "Print button did not load the themed SVG icon.");
    }

    private static void VerifyPrintableLayout(MainWindow window)
    {
        var createPrintable = typeof(MainWindow).GetMethod("CreatePrintableVisual", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert(createPrintable != null, "Printable layout helper was not found.");

        var pixels = Enumerable.Repeat(unchecked((int)0xFF000000), 200 * 100).ToArray();
        var source = new WriteableBitmap(200, 100, 96, 96, PixelFormats.Bgra32, null);
        source.WritePixels(new Int32Rect(0, 0, 200, 100), pixels, 200 * 4, 0);
        source.Freeze();

        var page = (FrameworkElement)createPrintable.Invoke(window, new object[] { source, 600d, 800d });
        Assert(page.Width == 600 && page.Height == 800, "Printable page size mismatch.");
        var grid = page as Grid;
        Assert(grid != null && grid.Children.Count == 1, "Printable page structure mismatch.");
        var image = grid.Children[0] as Image;
        Assert(image != null && ReferenceEquals(image.Source, source), "Printable page source mismatch.");
        Assert(image.Stretch == Stretch.Uniform, "Printable image must preserve aspect ratio.");

        var rendered = new RenderTargetBitmap(600, 800, 96, 96, PixelFormats.Pbgra32);
        rendered.Render(page);
        var topPixel = new byte[4];
        var centerPixel = new byte[4];
        rendered.CopyPixels(new Int32Rect(300, 20, 1, 1), topPixel, 4, 0);
        rendered.CopyPixels(new Int32Rect(300, 400, 1, 1), centerPixel, 4, 0);
        Assert(topPixel[0] > 245 && topPixel[1] > 245 && topPixel[2] > 245, "Printable image is not vertically centered on white paper.");
        Assert(centerPixel[0] < 10 && centerPixel[1] < 10 && centerPixel[2] < 10, "Printable image content was not rendered.");

        var safePage = (FrameworkElement)createPrintable.Invoke(window, new object[] { source, double.NaN, -1d });
        Assert(safePage.Width == 1 && safePage.Height == 1, "Invalid printable bounds were not handled safely.");
    }

    private static void RenderPrintIconTheme(MainWindow window, string theme, string outputPath)
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(MainWindow).GetField("appTheme", flags).SetValue(window, theme);
        var addSvgButton = typeof(MainWindow).GetMethod("AddSvgIconButton", flags);
        var themeBrush = typeof(MainWindow).GetMethod("ThemeBrush", flags);
        Assert(addSvgButton != null && themeBrush != null, "Toolbar rendering methods were not found.");

        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        addSvgButton.Invoke(window, new object[]
        {
            panel,
            "\u6253\u5370",
            theme == "Dark" ? "\u6253\u5370 (Ctrl+P)" : "Print (Ctrl+P)",
            new RoutedEventHandler((sender, e) => { })
        });
        var host = new Grid
        {
            Width = 72,
            Height = 56,
            Background = (Brush)themeBrush.Invoke(window, new object[] { "Surface" })
        };
        panel.HorizontalAlignment = HorizontalAlignment.Center;
        panel.VerticalAlignment = VerticalAlignment.Center;
        host.Children.Add(panel);
        host.Measure(new Size(host.Width, host.Height));
        host.Arrange(new Rect(0, 0, host.Width, host.Height));
        host.UpdateLayout();

        var bitmap = new RenderTargetBitmap((int)host.Width, (int)host.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(outputPath)) encoder.Save(stream);
    }

    private static System.Collections.Generic.IEnumerable<Button> FindButtons(DependencyObject root)
    {
        if (root == null) yield break;
        var button = root as Button;
        if (button != null) yield return button;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            foreach (var child in FindButtons(VisualTreeHelper.GetChild(root, index))) yield return child;
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
