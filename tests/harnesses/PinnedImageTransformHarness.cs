using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RongView;

internal static class PinnedImageTransformHarness
{
    private static readonly Type PinType = typeof(MainWindow).Assembly.GetType("RongView.PinnedImageWindow");
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static object Call(Window pin, string name, params object[] args) { return PinType.GetMethod(name, Private).Invoke(pin, args); }
    private static BitmapSource Source(Window pin) { return (BitmapSource)PinType.GetField("source", Private).GetValue(pin); }
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Click(ContextMenu menu, string gesture)
    {
        menu.Items.OfType<MenuItem>().Single(i => i.InputGestureText == gesture).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
    private static byte[] Pixels(BitmapSource bitmap)
    {
        var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var bytes = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(bytes, converted.PixelWidth * 4, 0);
        return bytes;
    }
    private static void Expect(Window pin, BitmapSource original, int width, params int[] indices)
    {
        var actual = Source(pin);
        Assert(actual.PixelWidth == width && actual.PixelHeight == indices.Length / width, "Pixel dimensions");
        var before = Pixels(original); var after = Pixels(actual);
        for (int i = 0; i < indices.Length; i++)
            for (int channel = 0; channel < 4; channel++)
                Assert(before[indices[i] * 4 + channel] == after[i * 4 + channel], "Pixel order / alpha changed");
    }
    private static void Render(Window pin, string path)
    {
        pin.UpdateLayout();
        var target = new RenderTargetBitmap((int)pin.Width, (int)pin.Height, 96, 96, PixelFormats.Pbgra32);
        target.Render((Visual)pin.Content);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(target));
        using (var output = File.Create(path)) png.Save(output);
    }
    [STAThread]
    private static int Main(string[] args)
    {
        var app = new Application(); Window pin = null; Window plainPin = null;
        try
        {
            Directory.CreateDirectory(args[0]);
            byte[] bytes = { 0,0,255,255, 0,255,0,128, 255,0,0,255, 0,255,255,255, 255,0,255,64, 255,255,0,255 };
            var original = BitmapSource.Create(3, 2, 120, 120, PixelFormats.Bgra32, null, bytes, 12);
            original.Freeze();
            pin = (Window)Activator.CreateInstance(PinType, new object[] { original, 240.0, 160.0 });
            pin.Left = 300; pin.Top = 300; pin.ShowActivated = false; pin.Show();
            Call(pin, "SetScale", 1.5);
            var menu = (ContextMenu)Call(pin, "CreateContextMenu");
            double centerX = pin.Left + pin.Width / 2, centerY = pin.Top + pin.Height / 2;
            Render(pin, Path.Combine(args[0], "before.png"));
            Click(menu, "]");
            Expect(pin, original, 2, 3,0,4,1,5,2);
            Assert(pin.Width == 240 && pin.Height == 360, "Screenshot DIP geometry / zoom not preserved");
            Assert(Math.Abs(pin.Left + pin.Width / 2 - centerX) < 0.01 && Math.Abs(pin.Top + pin.Height / 2 - centerY) < 0.01, "Rotation center moved");
            Render(pin, Path.Combine(args[0], "rotated-right.png"));
            Click(menu, "M");
            Expect(pin, original, 2, 0,3,1,4,2,5);
            Click(menu, "M"); Click(menu, "[");
            Expect(pin, original, 3, 0,1,2,3,4,5);
            Click(menu, "["); Expect(pin, original, 2, 2,5,1,4,0,3);
            Call(pin, "RestoreOriginal");
            for (int i = 0; i < 40; i++) Click(menu, "]");
            Expect(pin, original, 3, 0,1,2,3,4,5);
            Assert(Source(pin) is WriteableBitmap && Source(pin).IsFrozen, "Transforms retain lazy source chains");
            Click(menu, "]");
            var gray = (BitmapSource)Call(pin, "CreateGrayscaleBitmap", Source(pin));
            Call(pin, "SetSource", gray, false);
            Call(pin, "RestoreOriginal");
            Expect(pin, original, 3, 0,1,2,3,4,5);
            Assert(pin.Width == 360 && pin.Height == 240, "Restore lost screenshot DIP dimensions or zoom");
            var replacement = BitmapSource.Create(2, 3, 96, 96, PixelFormats.Bgra32, null, bytes, 8);
            replacement.Freeze(); Call(pin, "SetSource", replacement, true);
            Click(menu, "]"); Call(pin, "RestoreOriginal");
            Assert(ReferenceEquals(Source(pin), replacement) && Math.Abs(pin.Width - 2) <= 1 && Math.Abs(pin.Height - 3) <= 1,
                "Restore replaced picture: same=" + ReferenceEquals(Source(pin), replacement) + "; size=" + pin.Width + "x" + pin.Height);
            // Ordinary picture pins share the same menu and pixel transformations.
            plainPin = (Window)Activator.CreateInstance(PinType, new object[] { original });
            plainPin.ShowActivated = false; plainPin.Show();
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(plainPin), 0, Key.OemCloseBrackets) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            plainPin.RaiseEvent(key);
            Assert(key.Handled, "Rotation shortcut not handled");
            Expect(plainPin, original, 2, 3,0,4,1,5,2);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(Source(plainPin)));
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream); stream.Position = 0;
                var decoded = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                Assert(Pixels(decoded).SequenceEqual(Pixels(Source(plainPin))), "PNG export differs from transformed image");
            }
            var bounds = (Rect)Call(pin, "GetVirtualScreenBounds");
            Call(pin, "SetSource", original, true); Call(pin, "SetScale", 8.0);
            pin.Left = bounds.Right - pin.Width; pin.Top = bounds.Bottom - pin.Height;
            Click(menu, "]"); pin.UpdateLayout();
            Assert(pin.Left + pin.Width <= bounds.Right + 0.01 && pin.Top + pin.Height <= bounds.Bottom + 0.01, "Rotated window escaped screen edge");
            Console.WriteLine("PINNED_IMAGE_TRANSFORMS=PASS; menu, shortcut, left/right, mirror-after-rotation, alpha, 40 rotations, screenshot DIP/zoom/center, restore, replace, PNG, screen edges");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { if (pin != null) pin.Close(); if (plainPin != null) plainPin.Close(); app.Shutdown(); }
    }
}
