using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RongView;
using Drawing = System.Drawing;

internal static class InteractionHarness
{
    [DllImport("user32.dll", EntryPoint = "mouse_event")]
    static extern void SendMouseButton(uint flags, uint x, uint y, uint data, UIntPtr extra);

    const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
    static object Get(object w, string f) { return w.GetType().GetField(f, F).GetValue(w); }
    static void Set(object w, string f, object value) { w.GetType().GetField(f, F).SetValue(w, value); }
    static object Call(object w, string name, params object[] args) { return w.GetType().GetMethod(name, F).Invoke(w, args); }
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    static void Pump(Func<bool> done, string operation = "Operation")
    {
        var watch = Stopwatch.StartNew(); var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (s, e) => { if (done() || watch.ElapsedMilliseconds > 8000) frame.Continue = false; };
        timer.Start(); Dispatcher.PushFrame(frame); timer.Stop(); Assert(done(), operation + " timed out");
    }
    static void Layout(Window window)
    {
        // Native WM_SIZE and template regeneration can arrive after the first managed layout pass.
        window.UpdateLayout(); var settle = Stopwatch.StartNew(); Pump(() => settle.ElapsedMilliseconds >= 90); window.UpdateLayout();
    }
    static IEnumerable<DependencyObject> Children(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) { var child = VisualTreeHelper.GetChild(root, i); yield return child; foreach (var nested in Children(child)) yield return nested; }
    }
    static void Render(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        var image = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(window.Background, null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
            drawing.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, content.ActualWidth, content.ActualHeight) }, null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
        }
        image.Render(visual); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image)); using (var file = File.Create(path)) png.Save(file);
    }
    static BitmapSource Fixture()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(220, 44, 136, 116)), null, new Rect(42, 24, 316, 230), 28, 28);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(235, 190, 100)), null, new Point(265, 105), 42, 42);
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(215, 231, 227)), null, Geometry.Parse("M 60,230 L 150,110 210,180 245,145 340,230 Z"));
        }
        var image = new RenderTargetBitmap(400, 280, 96, 96, PixelFormats.Pbgra32); image.Render(visual); image.Freeze(); return image;
    }
    static KeyEventArgs Preview(Window window, Key key)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        var target = Keyboard.FocusedElement as UIElement; (target ?? window).RaiseEvent(e); return e;
    }

    static void MovePointer(Point screen)
    {
        Assert(NativeMethods.SetCursorPos((int)Math.Round(screen.X), (int)Math.Round(screen.Y)), "Could not move test pointer");
    }

    static Point ScreenCenter(FrameworkElement element)
    {
        return element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
    }

    static Border ButtonFrame(Button button)
    {
        return (Border)button.Template.FindName("ButtonFrame", button);
    }

    static void CheckFramePixels(Button button, string path)
    {
        var frame = ButtonFrame(button);
        var outline = ((SolidColorBrush)frame.BorderBrush).Color;
        var fill = ((SolidColorBrush)frame.Background).Color;
        var start = button.PointToScreen(new Point(0, 0));
        var end = button.PointToScreen(new Point(button.ActualWidth, button.ActualHeight));
        var width = (int)Math.Round(end.X - start.X);
        var height = (int)Math.Round(end.Y - start.Y);
        var tolerance = (Math.Abs(outline.R - fill.R) + Math.Abs(outline.G - fill.G) + Math.Abs(outline.B - fill.B)) * 0.65;
        using (var capture = new Drawing.Bitmap(width, height))
        {
            using (var graphics = Drawing.Graphics.FromImage(capture))
                graphics.CopyFromScreen((int)Math.Round(start.X), (int)Math.Round(start.Y), 0, 0, capture.Size);
            capture.Save(path, Drawing.Imaging.ImageFormat.Png);
            Func<int, int, bool> matches = (x, y) =>
            {
                var pixel = capture.GetPixel(x, y);
                return Math.Abs(pixel.R - outline.R) + Math.Abs(pixel.G - outline.G) + Math.Abs(pixel.B - outline.B) <= tolerance;
            };
            foreach (var sample in new[] { 0.33, 0.50, 0.67 })
            {
                var x = (int)(width * sample);
                var y = (int)(height * sample);
                Assert(Enumerable.Range(0, 6).Any(i => matches(i, y)) && Enumerable.Range(0, 6).Any(i => matches(width - 1 - i, y)) &&
                    Enumerable.Range(0, 6).Any(i => matches(x, i)) && Enumerable.Range(0, 6).Any(i => matches(x, height - 1 - i)),
                    "Button outline had a missing edge in " + path);
            }
        }
    }

    static void CheckButtonPointer(Button button, Point outside, bool light, string captureBase)
    {
        var name = button.ToolTip ?? button.Content;
        var center = ScreenCenter(button);
        MovePointer(center);
        try { Pump(() => button.IsMouseOver, "Hover on " + name + " at " + center); }
        catch
        {
            var window = Window.GetWindow(button);
            NativeMethods.Win32Point pointer;
            NativeMethods.GetCursorPos(out pointer);
            Console.WriteLine("POINTER_DIAG active=" + window.IsActive + "; visual hit=" + window.InputHitTest(window.PointFromScreen(center)) +
                "; direct hit=" + Mouse.DirectlyOver + "; capture=" + Mouse.Captured + "; size=" + button.RenderSize + "; pointer=" + pointer.X + "," + pointer.Y);
            throw;
        }
        var frame = ButtonFrame(button);
        var theme = new ViewerUiTheme(light);
        var primary = Equals(button.Tag, "PrimarySettingsButton");
        Assert(frame != null && frame.Background.ToString() == theme.ThemeBrush(primary ? "AccentHover" : "Hover").ToString(), "Missing hover fill for " + button.ToolTip +
            ": actual=" + (frame == null ? "missing frame" : frame.Background.ToString()) + "; pressed=" + button.IsPressed + "; selected=" + Selector.GetIsSelected(button));
        var bounds = frame.RenderSize;
        if (captureBase != null) CheckFramePixels(button, captureBase + "-hover.png");
        SendMouseButton(0x0002, 0, 0, 0, UIntPtr.Zero);
        try
        {
            Pump(() => button.IsPressed, "Press on " + name);
            Assert(frame.Background.ToString() == theme.ThemeBrush(primary ? "AccentPressed" : "Pressed").ToString() && frame.RenderSize == bounds,
                "Pressed state was missing or moved the outline for " + button.ToolTip);
            if (captureBase != null) CheckFramePixels(button, captureBase + "-pressed.png");
            MovePointer(outside);
            button.ReleaseMouseCapture();
            Pump(() => !button.IsPressed, "Cancel press on " + name);
        }
        finally { SendMouseButton(0x0004, 0, 0, 0, UIntPtr.Zero); }
        Pump(() => !button.IsMouseCaptured && Mouse.LeftButton == MouseButtonState.Released, "Release from " + name);
    }

    static void CheckViewerButtonStates(MainWindow window, string root)
    {
        NativeMethods.Win32Point originalPointer;
        NativeMethods.GetCursorPos(out originalPointer);
        var toolbar = (Border)Get(window, "toolbarBorder");
        var sidebar = (Border)Get(window, "sidebar");
        var export = (Button)Get(window, "exportMenuButton");
        var viewer = (ScrollViewer)Get(window, "viewer");
        var count = 0;
        var topmost = window.Topmost;
        try
        {
            window.Topmost = true;
            window.Width = 1180;
            window.Activate();
            foreach (var theme in new[] { "Light", "Dark" })
            {
                Set(window, "appTheme", theme);
                Call(window, "ApplyThemeToUi");
                Layout(window);
                var outside = ScreenCenter(viewer);
                foreach (var button in Children(toolbar).Concat(Children(sidebar)).OfType<Button>().Where(b => b.IsVisible && b.IsEnabled))
                {
                    CheckButtonPointer(button, outside, theme == "Light", button == export ? Path.Combine(root, "export-" + theme) : null);
                    count++;
                }
                MovePointer(ScreenCenter(export));
                Pump(() => export.IsMouseOver);
                SendMouseButton(0x0002, 0, 0, 0, UIntPtr.Zero);
                SendMouseButton(0x0004, 0, 0, 0, UIntPtr.Zero);
                Pump(() => Selector.GetIsSelected(export));
                var menu = PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>()
                    .Where(source => source.RootVisual != null).SelectMany(source => Children(source.RootVisual))
                    .OfType<ContextMenu>().FirstOrDefault(candidate => candidate.IsOpen && candidate.PlacementTarget == export);
                Assert(menu != null, "Click did not open the export menu");
                try
                {
                    var item = menu.Items.OfType<MenuItem>().First(i => i.IsEnabled);
                    MovePointer(ScreenCenter(item));
                    Pump(() => item.IsHighlighted);
                    var frame = (Border)item.Template.FindName("Chrome", item);
                    var colors = new ViewerUiTheme(theme == "Light");
                    Assert(frame.Background.ToString() == colors.ThemeBrush("MenuHover").ToString(), "Menu item hover missing");
                    SendMouseButton(0x0002, 0, 0, 0, UIntPtr.Zero);
                    try
                    {
                        Pump(() => item.IsPressed);
                        Assert(frame.Background.ToString() == colors.ThemeBrush("Pressed").ToString(), "Menu item pressed state missing");
                        menu.IsOpen = false;
                    }
                    finally { SendMouseButton(0x0004, 0, 0, 0, UIntPtr.Zero); }
                }
                finally { menu.IsOpen = false; }
                Pump(() => !Selector.GetIsSelected(export));
            }
        }
        finally
        {
            window.Topmost = topmost;
            MovePointer(new Point(originalPointer.X, originalPointer.Y));
        }
        Console.WriteLine("BUTTON_POINTER_STATES=PASS; toolbar/sidebar checks=" + count + "; complete outlines; real hover/press; menu open/close; DPI=" + VisualTreeHelper.GetDpi(window).PixelsPerInchX);
    }

    static int CheckAuxiliaryButtons(FrameworkElement panel, bool light)
    {
        // Exercise the auxiliary templates without taking over the desktop pointer.
        const BindingFlags properties = BindingFlags.Static | BindingFlags.NonPublic;
        var hover = (DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey", properties).GetValue(null);
        var press = (DependencyPropertyKey)typeof(ButtonBase).GetField("IsPressedPropertyKey", properties).GetValue(null);
        var theme = new ViewerUiTheme(light);
        var buttons = Children(panel).OfType<Button>().Where(button => button.IsVisible).ToArray();
        Assert(buttons.Length > 0, "No visible auxiliary actions to check");
        foreach (var button in buttons)
        {
            button.ApplyTemplate();
            var frame = ButtonFrame(button);
            var primary = Equals(button.Tag, "PrimarySettingsButton");
            object previousHover = button.GetValue(UIElement.IsMouseOverProperty);
            object previousPress = button.GetValue(ButtonBase.IsPressedProperty);
            try
            {
                button.SetValue(hover, false);
                button.SetValue(press, false);
                var normal = frame.Background;
                button.SetValue(hover, true);
                var hovered = button.IsEnabled ? theme.ThemeBrush(primary ? "AccentHover" : "Hover") : normal;
                Assert(frame.Background.ToString() == hovered.ToString(), "Incorrect auxiliary hover for " + button.Content);
                button.SetValue(press, true);
                var pressed = button.IsEnabled ? theme.ThemeBrush(primary ? "AccentPressed" : "Pressed") : normal;
                Assert(frame.Background.ToString() == pressed.ToString(), "Incorrect auxiliary press for " + button.Content);
            }
            finally
            {
                button.SetValue(press, previousPress);
                button.SetValue(hover, previousHover);
            }
        }
        return buttons.Length;
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var root = args[0]; var fixture = Fixture();
            var pointerStates = args.Length > 1 && bool.Parse(args[1]);
            var paths = new[] { Path.Combine(root, "01-transparent-landscape.png"), Path.Combine(root, "02-very-long-name-for-ellipsis-and-keyboard-navigation.png") };
            foreach (var path in paths) { var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(fixture)); using (var f = File.Create(path)) png.Save(f); }
            var window = new MainWindow(new string[0]) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 80, Top = 90 };
            try
            {
                window.Show(); Layout(window);
                foreach (var language in new[] { "zh-CN", "en-US", "zh-TW" })
                {
                    Set(window, "currentLanguage", language); Call(window, "RefreshLanguageUi");
                    var edit = (ContextMenu)Call(window, "BuildToolbarMenu", "Edit");
                    var exportEmpty = (ContextMenu)Call(window, "BuildToolbarMenu", "Export");
                    var more = (ContextMenu)Call(window, "BuildToolbarMenu", "More");
                    Assert(edit.Items.OfType<MenuItem>().All(m => !m.IsEnabled), "Empty edit menu has an enabled image action: " + language);
                    Assert(exportEmpty.Items.OfType<MenuItem>().All(m => !m.IsEnabled), "Empty export menu has an enabled image action: " + language);
                    Assert(!more.Items.OfType<MenuItem>().Single(m => System.Windows.Automation.AutomationProperties.GetAutomationId(m) == "ImageOnly").IsEnabled, "Image-only menu lost command state after stripping shortcut");
                }
                Console.WriteLine("MENU_STATES=PASS; all three languages; empty edit/export/image-only commands disabled");
                CheckAuxiliaryButtons((FrameworkElement)Get(window, "emptyState"), (bool)Call(window, "IsLightTheme"));
                var files = (List<string>)Get(window, "files"); files.AddRange(paths); Call(window, "ShowImage", 0); Pump(() => !(bool)Get(window, "imageLoading"));
                foreach (var language in new[] { "zh-CN", "en-US", "zh-TW" }) foreach (var theme in new[] { "Dark", "Light" }) foreach (var width in new[] { 780, 980, 1180 })
                {
                    Set(window, "currentLanguage", language); Set(window, "appTheme", theme); Call(window, "RefreshLanguageUi"); Call(window, "ApplyThemeToUi"); Call(window, "ApplyBackgroundMode");
                    window.Width = width; window.Height = 680; Layout(window); Call(window, "FitImage"); Layout(window);
                    var toolbar = (Border)Get(window, "toolbarBorder");
                    Assert(toolbar.ActualHeight < 50, "Toolbar wrapped: " + width + language);
                    var buttons = Children(toolbar).OfType<Button>().Where(b => b.IsVisible).ToArray();
                    var bounds = buttons.Select(b => b.TransformToAncestor(toolbar).TransformBounds(new Rect(b.RenderSize))).ToArray();
                    for (var i = 0; i < bounds.Length; i++)
                    {
                        Assert(bounds[i].Left >= 0 && bounds[i].Right <= toolbar.ActualWidth, "Toolbar clipped: " + width + language);
                        for (var j = i + 1; j < bounds.Length; j++) { var overlap = Rect.Intersect(bounds[i], bounds[j]); if (!overlap.IsEmpty && overlap.Width >= 1 && overlap.Height >= 1) { Render(window, Path.Combine(root, "layout-failure.png")); foreach (var button in buttons) Console.WriteLine("LAYOUT_DIAG " + button.Content + " desired=" + button.DesiredSize + " actual=" + button.RenderSize + " slot=" + System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(button) + " valid=" + button.IsMeasureValid + "/" + button.IsArrangeValid); } Assert(overlap.IsEmpty || overlap.Width < 1 || overlap.Height < 1, "Toolbar overlap: " + width + language + " " + buttons[i].ToolTip + " " + bounds[i] + " / " + buttons[j].ToolTip + " " + bounds[j]); }
                    }
                    var mat = (Border)Get(window, "imageMat"); var image = (Image)Get(window, "image");
                    Assert(mat.Visibility == Visibility.Visible && mat.Background is DrawingBrush && ((ScrollViewer)Get(window, "viewer")).Background is SolidColorBrush, "Checkerboard leaked outside image");
                    Assert(Math.Abs(mat.ActualWidth - image.ActualWidth) < 0.1 && Math.Abs(mat.ActualHeight - image.ActualHeight) < 0.1, "Checkerboard size mismatch");
                    Render(window, Path.Combine(root, "viewer-" + language + "-" + theme + "-" + width + ".png"));
                }
                var status = (TextBlock)Get(window, "statusText"); status.Text = "操作完成 / Operation completed";
                Call(window, "SetZoom", 1.25d); Assert(status.Text.Contains("Operation completed"), "Zoom overwrote operation feedback");
                Assert(((TextBlock)Get(window, "statusFile")).Text == Path.GetFileName(paths[0]), "Stable filename was lost");
                Call(window, "RotateRight"); Call(window, "ToggleMirror"); Call(window, "ResetPreviewTransform");
                Assert(((RotateTransform)Get(window, "rotate")).Angle == 0 && ((ScaleTransform)Get(window, "mirror")).ScaleX == 1, "Preview reset failed");
                Call(window, "UpdateNavigationReveal", false); var next = (Button)Get(window, "nextImageOverlayButton");
                Assert(next.Opacity == 0 && !next.IsHitTestVisible, "Hidden navigation intercepts canvas input");
                Call(window, "UpdateNavigationReveal", true); Assert(next.Opacity == 1 && next.IsHitTestVisible, "Navigation edge reveal failed");
                Set(window, "backgroundMode", "CanvasGrid"); Call(window, "ApplyBackgroundMode"); Assert(((ScrollViewer)Get(window, "viewer")).Background is DrawingBrush, "Full canvas grid option failed");
                Set(window, "backgroundMode", "Grid"); Call(window, "ApplyBackgroundMode");
                Console.WriteLine("LAYOUT=PASS; 18 width/language/theme combinations; no overlap; image checkerboard; status separation; reset; navigation hit testing");

                // Real WPF focus: native controls must receive keys before the viewer handles navigation.
                window.Activate(); window.Focus(); Layout(window);
                var host = (Grid)Get(window, "mainGrid"); var editor = new TextBox { Text = "keep text", Width = 180, Height = 30 };
                Grid.SetColumn(editor, 1); host.Children.Add(editor); editor.Focus(); Layout(window);
                Assert(Keyboard.FocusedElement == editor, "Test text box could not get keyboard focus");
                Assert(!Preview(window, Key.Delete).Handled && File.Exists(paths[0]), "Viewer intercepted textbox Delete");
                Assert(!Preview(window, Key.Enter).Handled && !(bool)Get(window, "fullscreen"), "Viewer intercepted textbox Enter"); host.Children.Remove(editor);
                Call(window, "ToggleSidebar"); Layout(window);
                var list = (ListBox)Get(window, "fileList"); list.Focus(); list.SelectedIndex = 1; Pump(() => !(bool)Get(window, "imageLoading")); Layout(window);
                Assert(list.IsKeyboardFocusWithin, "Image completion stole file-list focus");
                Assert(!Preview(window, Key.Down).Handled, "Viewer intercepted native list navigation");
                var play = (Button)Get(window, "slideshowButton"); play.Focus(); Layout(window);
                Assert(!Preview(window, Key.Space).Handled && !Preview(window, Key.Enter).Handled, "Viewer intercepted focused button activation");
                Assert(Preview(window, Key.F11).Handled && (bool)Get(window, "fullscreen"), "Focused toolbar button blocked F11");
                Preview(window, Key.F11); Assert(!(bool)Get(window, "fullscreen"), "F11 did not exit fullscreen");
                Layout(window); play.Focus(); Layout(window);
                var frame = ButtonFrame(play); Assert(frame.BorderThickness.Left == 1 && frame.BorderBrush.ToString().EndsWith(ViewerUiTheme.Hex(true, "Focus").Substring(1), StringComparison.OrdinalIgnoreCase), "Keyboard focus ring missing");
                Keyboard.Focus((ScrollViewer)Get(window, "viewer")); Layout(window); var canvasSpace = Preview(window, Key.Space); Assert(canvasSpace.Handled && !(bool)Get(window, "slideshow"), "Canvas Space changed slideshow default; focus=" + Keyboard.FocusedElement + "; handled=" + canvasSpace.Handled + "; playing=" + Get(window, "slideshow"));
                var export = (ContextMenu)Call(window, "BuildToolbarMenu", "Export");
                Assert(export.Items.OfType<MenuItem>().Any(m => m.InputGestureText == "Ctrl+Shift+S" && m.IsEnabled), "Save As was lost during toolbar grouping");
                Console.WriteLine("FOCUS=PASS; editable text; list selection; focused button Enter/Space; F11 from toolbar; visible focus ring; canvas Space; export discoverability");
                if (pointerStates) CheckViewerButtonStates(window, root);
                var comparison = new ComparisonWindow(paths[0], paths[1], paths, true, "zh-CN") { Owner = window };
                try
                {
                    comparison.Show();
                    Layout(comparison);
                    Console.WriteLine("COMPARISON_BUTTONS=PASS; checked=" + CheckAuxiliaryButtons((FrameworkElement)comparison.Content, true));
                }
                finally { comparison.Close(); }
                var pinned = new PinnedImageWindow(fixture) { Owner = window, Left = window.Left + 90, Top = window.Top + 90 };
                try
                {
                    pinned.Show();
                    Call(pinned, "ToggleToolbar");
                    Layout(pinned);
                    Console.WriteLine("PINNED_BUTTONS=PASS; checked=" + CheckAuxiliaryButtons((FrameworkElement)Get(pinned, "toolbar"), false));
                }
                finally { pinned.Close(); }
                var updates = (UpdateService)Get(window, "updates");
                foreach (var theme in new[] { "Dark", "Light" }) foreach (var language in new[] { "zh-CN", "en-US", "zh-TW" })
                {
                    Set(window, "appTheme", theme); Set(window, "currentLanguage", language); Call(window, "ApplySettingsToUi", false);
                    window.Width = 780; Layout(window);
                    updates.Release = new UpdateRelease { Version = "1.2.1", Notes = "优化图片浏览体验，修复已知问题。\nImprove browsing and fix known issues." };
                    updates.Status = UpdateStatus.Ready; updates.Notify(); Layout(window);
                    var moreButton = (Button)Get(window, "moreMenuButton");
                    Assert(moreButton.Content.ToString().Contains("•"), "Update badge missing");
                    Assert(moreButton.TransformToAncestor(window).TransformBounds(new Rect(moreButton.RenderSize)).Right <= window.ActualWidth, "Update badge overflow");
                    Call(window, "ShowUpdateWindow"); var updateDialog = (Window)Get(window, "updateWindow");
                    try
                    {
                        updateDialog.Width = 510; Layout(updateDialog);
                        var frequency = Children((FrameworkElement)updateDialog.Content).OfType<ComboBox>().Single();
                        Assert(frequency.Items.Count == 2 && !Children((FrameworkElement)updateDialog.Content).OfType<CheckBox>().Any(), "Update UI must only offer weekly/monthly with no off switch");
                        frequency.SelectedIndex = 1; Layout(updateDialog);
                        Assert(updates.CheckFrequency == UpdateCheckFrequency.Monthly, "Monthly selection did not apply");
                        var persistedUpdates = new UpdateService(RongViewDiagnostics.AppDataFolder, AppDomain.CurrentDomain.BaseDirectory, "1.2.7");
                        Assert(persistedUpdates.CheckFrequency == UpdateCheckFrequency.Monthly, "Monthly selection did not persist");
                        frequency.SelectedIndex = 0; Layout(updateDialog);
                        Assert(updates.CheckFrequency == UpdateCheckFrequency.Weekly, "Weekly selection did not apply");
                        Assert((bool)Call(window, "ShouldApplyManualUpdate", updateDialog, CancellationToken.None), "Manual verified update should continue to install");
                        Assert(!(bool)Call(window, "ShouldApplyManualUpdate", null, CancellationToken.None), "Background checks must not trigger restart");
                        Assert(!(bool)Call(window, "ShouldApplyManualUpdate", updateDialog, new CancellationToken(true)), "Canceled manual update must not restart");
                        updates.Error = "offline cached fallback";
                        Assert(!(bool)Call(window, "ShouldApplyManualUpdate", updateDialog, CancellationToken.None), "Failed check must not silently install cached release");
                        updates.Error = "";
                        Assert(!(bool)Call(window, "HasPendingUpdateWork"), "Unexpected pending work in isolated update test");
                        foreach (var field in new[] { "imageSaveInProgress", "screenshotOverlayOpen", "mirrorHorizontal" })
                        { Set(window, field, true); Assert((bool)Call(window, "HasPendingUpdateWork"), "Unfinished work must block update: " + field); Set(window, field, false); }
                        var rotation = (RotateTransform)Get(window, "rotate"); rotation.Angle = 90;
                        Assert((bool)Call(window, "HasPendingUpdateWork"), "Unsaved rotation must block update"); rotation.Angle = 0;
                        var auxiliary = new Window { Width = 200, Height = 100 }; auxiliary.Show();
                        try { Assert((bool)Call(window, "HasPendingUpdateWork"), "Auxiliary windows must block update"); } finally { auxiliary.Close(); }
                        foreach (var button in Children((FrameworkElement)updateDialog.Content).OfType<Button>().Where(b => b.IsVisible))
                            Assert(button.TransformToAncestor(updateDialog).TransformBounds(new Rect(button.RenderSize)).Right <= updateDialog.ActualWidth, "Update action clipped");
                        if (language == "zh-CN")
                            CheckAuxiliaryButtons((FrameworkElement)updateDialog.Content, theme == "Light");
                        Render(updateDialog, Path.Combine(root, "updates-" + language + "-" + theme + ".png"));
                        foreach (var state in new[] { UpdateStatus.Checking, UpdateStatus.Downloading, UpdateStatus.Failed, UpdateStatus.Unavailable, UpdateStatus.Current })
                        {
                            updates.Status = state; updates.Notify(); Layout(updateDialog);
                            Assert(!string.IsNullOrEmpty((string)Call(window, "GetUpdateStatusText")), "Missing update state text");
                        }
                    }
                    finally { updateDialog.Close(); }
                    updates.Status = UpdateStatus.Ready;
                    Assert(!(bool)Call(window, "ShouldApplyManualUpdate", updateDialog, CancellationToken.None), "Closing update dialog must withdraw automatic restart");
                }
                Console.WriteLine("UPDATE_UI=PASS; six theme/language combinations; weekly/monthly persistence; no off switch; manual restart/cancel/close/failure gates; unsaved work safeguards; minimum width");
            }
            finally { Set(window, "allowExit", true); window.Close(); }
            foreach (var theme in new[] { false, true }) foreach (var language in new[] { "zh-CN", "en-US", "zh-TW" })
            {
                UiText.Language = language;
                var result = new SnipTextExtractionWindow(fixture, theme, true, (text, token) => Task.FromResult("译文"));
                Set(result, "recognitionFinished", true); Set(result, "operationInProgress", true);
                ((TextBox)Get(result, "sourceText")).Text = "Editable source text.\nPlease select an image region.";
                ((TextBox)Get(result, "resultText")).Text = "可编辑的中文译文。\n请选择图片区域。";
                Set(result, "operationInProgress", false);
                try
                {
                    result.Show();
                    foreach (var width in new[] { 1120, 720, 1120, 720 })
                    {
                        result.Width = width; Layout(result);
                        Assert((bool)Get(result, "compactLayout") == (width == 720), "Translation layout breakpoint failed");
                        Assert(((TextBox)Get(result, "resultText")).Text.Contains("中文译文"), "Resize lost edited translation");
                        foreach (var button in Children((FrameworkElement)result.Content).OfType<Button>().Where(b => b.IsVisible))
                        {
                            var rect = button.TransformToAncestor(result).TransformBounds(new Rect(button.RenderSize));
                            Assert(rect.Right <= result.ActualWidth && rect.Bottom <= result.ActualHeight, "Dialog action clipped: " + language);
                        }
                        Render(result, Path.Combine(root, "translation-" + language + "-" + (theme ? "Light" : "Dark") + "-" + width + ".png"));
                    }
                    if (language == "zh-CN") CheckAuxiliaryButtons((FrameworkElement)result.Content, theme);
                }
                finally { result.Close(); }
            }
            Console.WriteLine("AUXILIARY=PASS; 12 responsive/theme/language combinations; repeated resize retains text; actions stay within bounds");
            Console.WriteLine("INTERACTION=PASS"); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
