using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RongView;

internal static class NavigationButtonVisualHarness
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
            RenderTheme(window, "Dark", Path.Combine(args[0], "navigation-dark.png"));
            RenderTheme(window, "Light", Path.Combine(args[0], "navigation-light.png"));
            RenderFitIconTheme(window, "Dark", Path.Combine(args[0], "fit-icon-dark.png"));
            RenderFitIconTheme(window, "Light", Path.Combine(args[0], "fit-icon-light.png"));
            return 0;
        }
        finally
        {
            window.Close();
            app.Shutdown();
        }
    }

    private static void RenderTheme(MainWindow window, string theme, string outputPath)
    {
        var windowType = typeof(MainWindow);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        windowType.GetField("appTheme", flags).SetValue(window, theme);

        var createButton = windowType.GetMethod("CreateImageNavigationButton", flags);
        var createStyle = windowType.GetMethod("CreateImageNavigationButtonStyle", flags);
        var createChecker = windowType.GetMethod("CreateCheckerBrush", flags);
        if (createButton == null || createStyle == null || createChecker == null)
            throw new InvalidOperationException("Navigation button rendering methods were not found.");

        var button = (Button)createButton.Invoke(window, new object[]
        {
            "下一个",
            "下一张",
            HorizontalAlignment.Center,
            new RoutedEventHandler((sender, e) => { })
        });
        button.Style = (Style)createStyle.Invoke(window, null);
        button.Margin = new Thickness(0);
        button.HorizontalAlignment = HorizontalAlignment.Center;
        button.VerticalAlignment = VerticalAlignment.Center;

        var host = new Grid
        {
            Width = 144,
            Height = 144,
            Background = (Brush)createChecker.Invoke(window, null)
        };
        host.Children.Add(button);
        host.Measure(new Size(host.Width, host.Height));
        host.Arrange(new Rect(0, 0, host.Width, host.Height));
        host.UpdateLayout();

        var bitmap = new RenderTargetBitmap(
            (int)host.Width,
            (int)host.Height,
            96,
            96,
            PixelFormats.Pbgra32);
        bitmap.Render(host);
        bitmap.Freeze();

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(outputPath)) encoder.Save(stream);
    }

    private static void RenderFitIconTheme(MainWindow window, string theme, string outputPath)
    {
        var windowType = typeof(MainWindow);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        windowType.GetField("appTheme", flags).SetValue(window, theme);

        var addSvgButton = windowType.GetMethod("AddSvgIconButton", flags);
        var themeBrush = windowType.GetMethod("ThemeBrush", flags);
        if (addSvgButton == null || themeBrush == null)
            throw new InvalidOperationException("Toolbar icon rendering methods were not found.");

        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        addSvgButton.Invoke(window, new object[]
        {
            panel,
            "适应屏幕",
            "适应窗口 (Ctrl+0)",
            new RoutedEventHandler((sender, e) => { })
        });

        var host = new Grid
        {
            Width = 72,
            Height = 56,
            Background = (Brush)themeBrush.Invoke(window, new object[] { "Surface" })
        };
        host.Children.Add(panel);
        host.Measure(new Size(host.Width, host.Height));
        host.Arrange(new Rect(0, 0, host.Width, host.Height));
        host.UpdateLayout();

        var bitmap = new RenderTargetBitmap(
            (int)host.Width,
            (int)host.Height,
            96,
            96,
            PixelFormats.Pbgra32);
        bitmap.Render(host);
        bitmap.Freeze();

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(outputPath)) encoder.Save(stream);
    }
}
