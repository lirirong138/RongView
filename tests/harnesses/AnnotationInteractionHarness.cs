using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using RongView;

internal static class AnnotationInteractionHarness
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    private static Type type = typeof(MainWindow).Assembly.GetType("RongView.SnipOverlayWindow");
    private static object Call(object target, string method, params object[] args) { return type.GetMethod(method, Flags).Invoke(target, args); }
    private static object Field(object target, string name) { return type.GetField(name, Flags).GetValue(target); }
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Tool(object window, string name)
    {
        Call(window, "SelectAnnotationTool", Enum.Parse(type.GetNestedType("SnipTool", BindingFlags.NonPublic), name));
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Directory.CreateDirectory(args[0]);
            new Application();
            foreach (bool light in new[] { true, false }) Run(light, args[0]);
            Console.WriteLine("ANNOTATION_INTERACTION=PASS");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Run(bool light, string output)
    {
        var assembly = typeof(MainWindow).Assembly;
        var geometry = Activator.CreateInstance(assembly.GetType("RongView.ScreenCaptureGeometry"),
            new object[] { new System.Drawing.Rectangle(0, 0, 1000, 700), new Size(1, 1) });
        var bitmap = BitmapSource.Create(1000, 700, 96, 96, PixelFormats.Bgra32, null, new byte[1000 * 700 * 4], 4000);
        bitmap.Freeze();
        var snapshot = Activator.CreateInstance(assembly.GetType("RongView.ScreenCaptureSnapshot"), new[] { geometry, bitmap });
        var window = (Window)Activator.CreateInstance(type, new object[] { light, snapshot });
        try
        {
            type.GetField("currentSelection", Flags).SetValue(window, new Rect(40, 40, 900, 500));
            Call(window, "FinalizeSelection");
            var canvas = (Canvas)Field(window, "annotationCanvas");
            var rectangle = new Rectangle { Width = 180, Height = 120, Stroke = Brushes.Red, StrokeThickness = 3, Fill = Brushes.Transparent };
            Canvas.SetLeft(rectangle, 100); Canvas.SetTop(rectangle, 100); canvas.Children.Add(rectangle);
            canvas.Measure(new Size(1000, 700)); canvas.Arrange(new Rect(0, 0, 1000, 700)); canvas.UpdateLayout();
            Assert(Call(window, "HitTestAnnotation", new Point(180, 150)) == null, "Hollow rectangle interior intercepted selection.");
            Assert(Call(window, "HitTestAnnotation", new Point(101, 150)) == rectangle, "Rectangle edge cannot be selected.");
            Tool(window, "Pen");
            Call(window, "HandleReadyPointerDown", new Point(101, 150), 1);
            Assert(Field(window, "interactionMode").ToString() == "DrawingAnnotation", "Drawing over an old shape moved it.");
            Call(window, "UpdateEdit", new Point(200, 180));
            Call(window, "EndEdit", new Point(200, 180));
            Assert(canvas.Children.Count == 2, "Overlapping stroke was not retained.");
            Tool(window, "Rectangle");
            Call(window, "HandleReadyPointerDown", new Point(41, 300), 1);
            Assert(Field(window, "interactionMode").ToString() == "DrawingAnnotation", "Crop edge intercepted drawing.");
            Call(window, "UpdateEdit", new Point(90, 350)); Call(window, "EndEdit", new Point(90, 350));
            Tool(window, "Select");
            Call(window, "HandleReadyPointerDown", new Point(101, 210), 1);
            Assert(Field(window, "interactionMode").ToString() == "MovingAnnotation", "Select tool could not move old shape.");
            Call(window, "UpdateMoveAnnotation", new Point(131, 230));
            Call(window, "EndMoveAnnotation");
            Assert(Canvas.GetLeft(rectangle) == 130, "Move did not move annotation.");
            Call(window, "UndoAnnotation"); Assert(Canvas.GetLeft(rectangle) == 100, "Move undo failed.");
            Call(window, "RedoAnnotation"); Assert(Canvas.GetLeft(rectangle) == 130, "Move redo failed.");
            Call(window, "UndoAnnotation");
            Call(window, "SelectAnnotation", rectangle);
            var handle = Enum.Parse(type.GetNestedType("ResizeHandle", BindingFlags.NonPublic), "BottomRight");
            Call(window, "BeginResizeAnnotation", new Point(280, 220), handle);
            Call(window, "UpdateResizeAnnotation", new Point(320, 250));
            Call(window, "EndResizeAnnotation");
            Assert(rectangle.Width > 180, "Resize did not change width.");
            Call(window, "UndoAnnotation"); Assert(rectangle.Width == 180, "Resize undo failed.");
            Tool(window, "Eraser");
            Call(window, "HandleReadyPointerDown", new Point(180, 120), 1);
            Assert(canvas.Children.Contains(rectangle), "Eraser deleted a hollow shape through its interior.");
            Call(window, "HandleReadyPointerDown", new Point(101, 210), 1);
            Assert(!canvas.Children.Contains(rectangle), "Eraser did not erase the edge.");
            Call(window, "UndoAnnotation");
            Assert(canvas.Children.Contains(rectangle) && canvas.Children.IndexOf(rectangle) == 0, "Undo erase did not restore original layer order.");
            Call(window, "RedoAnnotation");
            Assert(!canvas.Children.Contains(rectangle), "Redo erase failed.");
            Tool(window, "Text");
            Call(window, "HandleReadyPointerDown", new Point(400, 200), 1);
            var text = (TextBox)Field(window, "selectedAnnotation");
            Assert(text != null, "Text creation failed.");
            var font = text.FontSize;
            Call(window, "ChangeTextFontSize", 6d);
            Call(window, "UndoAnnotation"); Assert(text.FontSize == font, "Font size undo failed.");
            Call(window, "SelectAnnotation", text);
            Call(window, "SetAnnotationColor", Brushes.DodgerBlue);
            Call(window, "UndoAnnotation"); Assert(text.Foreground == Brushes.Red, "Color undo failed.");
            text.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, 0, null, text)
                { RoutedEvent = System.Windows.Input.Keyboard.GotKeyboardFocusEvent });
            var originalText = text.Text;
            text.Text = "Edited caption";
            Call(window, "CommitTextHistory");
            Call(window, "UndoAnnotation"); Assert(text.Text == originalText, "Caption text undo failed.");
            Call(window, "RedoAnnotation"); Assert(text.Text == "Edited caption", "Caption text redo failed.");
            var crop = (Rect)Field(window, "currentSelection");
            Call(window, "BeginMoveSelection", new Point(100, 100));
            Call(window, "UpdateMoveSelection", new Point(115, 115));
            Call(window, "EndMoveSelection");
            Call(window, "UndoAnnotation"); Assert((Rect)Field(window, "currentSelection") == crop, "Crop move undo failed.");
            Tool(window, "Pen"); Assert(!text.IsHitTestVisible, "Old text intercepts drawing tool input.");
            Tool(window, "Select");
            var host = (Border)Field(window, "toolBarHost");
            host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            host.Arrange(new Rect(host.DesiredSize)); host.UpdateLayout();
            var render = new RenderTargetBitmap((int)Math.Ceiling(host.ActualWidth), (int)Math.Ceiling(host.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            render.Render(host);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(render));
            using (var stream = File.Create(System.IO.Path.Combine(output, light ? "toolbar-light.png" : "toolbar-dark.png"))) encoder.Save(stream);
        }
        finally { window.Close(); }
    }
}
