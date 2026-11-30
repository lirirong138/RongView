using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RongView;

internal static class SequenceBrowsingHarness
{
    const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    static object Get(object w, string f) { return w.GetType().GetField(f, F).GetValue(w); }
    static void Set(object w, string f, object v) { w.GetType().GetField(f, F).SetValue(w, v); }
    static object Call(object w, string m, params object[] a) { return w.GetType().GetMethod(m, F | BindingFlags.DeclaredOnly).Invoke(w, a); }
    static void Assert(bool v, string m) { if (!v) throw new Exception(m); }
    static void Pump(Func<bool> done, int timeout)
    {
        var watch = Stopwatch.StartNew(); var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(5) };
        timer.Tick += (s, e) => { if (done() || watch.ElapsedMilliseconds > timeout) frame.Continue = false; };
        timer.Start(); Dispatcher.PushFrame(frame); timer.Stop(); Assert(done(), "Async test timeout");
    }
    static void Delay(int ms) { var time = Stopwatch.StartNew(); Pump(() => time.ElapsedMilliseconds >= ms, ms + 2000); }
    static void StopPreload(MainWindow w)
    {
        ((CancellationTokenSource)Get(w, "preloadCancellation")).Cancel();
        Set(w, "preloadingTask", null);
        Set(w, "preloadingPath", null);
    }
    [STAThread]
    static int Main(string[] args)
    {
        new Application(); SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        MainWindow w = null;
        try
        {
            var paths = new List<string>();
            for (int n = 0; n < 24; n++)
            {
                var pixels = new byte[1280 * 720 * 4];
                for (int y = 0; y < 720; y++) for (int x = 0; x < 1280; x++)
                {
                    int i = (y * 1280 + x) * 4;
                    pixels[i] = (byte)(20 + n * 8); pixels[i + 1] = (byte)(x / 6); pixels[i + 2] = (byte)(y / 3); pixels[i + 3] = 255;
                }
                var bitmap = BitmapSource.Create(1280, 720, 96, 96, PixelFormats.Bgra32, null, pixels, 5120); bitmap.Freeze();
                var path = Path.Combine(args[0], "sequence-" + n.ToString("000") + ".png");
                ImageProcessingService.SaveAsync(path, bitmap, null, 95, CancellationToken.None).GetAwaiter().GetResult(); paths.Add(path);
            }
            w = new MainWindow(new string[0]); w.ShowActivated = false; w.Show();
            ((List<string>)Get(w, "files")).AddRange(paths);
            var surface = (Image)Get(w, "image");
            Call(w, "ShowImage", 0); Pump(() => !(bool)Get(w, "imageLoading"), 10000);
            // Deterministically stall decoding while a prefetched frame is promoted.
            StopPreload(w); foreach (var path in paths.Skip(1)) Call(w, "RemoveImageCache", path);
            var gate = (SemaphoreSlim)typeof(ImageProcessingService).GetField("DecodeGate", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            gate.Wait(); gate.Wait();
            try
            {
                Call(w, "RotateRight");
                var held = surface.Source; var angle = ((RotateTransform)Get(w, "rotate")).Angle;
                Call(w, "PreloadAdjacentImages");
                var prefetched = (Task)Get(w, "preloadingTask");
                var owner = (CancellationTokenSource)Get(w, "preloadCancellation");
                Assert(prefetched != null, "No next-frame prefetch");
                Call(w, "NextImage");
                Assert(!owner.IsCancellationRequested && ReferenceEquals(prefetched, Get(w, "preloadingTask")), "Next frame restarted the prefetch");
                Assert(ReferenceEquals(held, surface.Source) && surface.Visibility == Visibility.Visible, "Blank surface during decode");
                Assert(((RotateTransform)Get(w, "rotate")).Angle == angle, "Old frame transform reset while waiting");
                Assert(Get(w, "bitmap") == null && !(bool)w.GetType().GetProperty("CanUseDisplayedImage", F).GetValue(w, null), "Pending frame permits editing");
                Assert(((TextBlock)Get(w, "imageOperationMessage")).Visibility == Visibility.Collapsed, "Loading overlay flashes immediately");
                Delay(220);
                Assert(((TextBlock)Get(w, "imageOperationMessage")).Visibility == Visibility.Visible, "Slow load has no feedback");
                for (int repeat = 0; repeat < 40; repeat++)
                {
                    var repeated = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), 0, Key.Right) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                    typeof(KeyEventArgs).GetField("_isRepeat", F).SetValue(repeated, true);
                    Call(w, "OnPreviewKeyDown", w, repeated);
                    Assert(repeated.Handled && (int)Get(w, "currentIndex") == 1 && !owner.IsCancellationRequested,
                        "Held key starved an outstanding decode");
                }
                Call(w, "NextImage"); Call(w, "ShowImage", 1);
            }
            finally { gate.Release(2); }
            Pump(() => !(bool)Get(w, "imageLoading"), 10000); Delay(60);
            Assert((string)Get(w, "imagePath") == paths[1], "Cancelled prefetch was reused or superseded decode replaced latest frame");
            Call(w, "ShowImage", 0); Pump(() => !(bool)Get(w, "imageLoading"), 10000);
            Set(w, "browseDirection", 1); Call(w, "PreloadAdjacentImages");
            Pump(() => Get(w, "preloadingTask") == null, 10000);
            var cache = (IDictionary)Get(w, "imageCache");
            Assert(paths.Skip(1).Take(4).All(path => cache.Contains(path)), "Forward lookahead missing");
            int blankChanges = 0, sourceChanges = 0, blankRenders = 0, rendered = 0, loadingOverlays = 0;
            var descriptor = DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image));
            EventHandler changed = (s, e) => { if (surface.Source == null) blankChanges++; else sourceChanges++; };
            EventHandler rendering = (s, e) =>
            {
                rendered++;
                if (surface.Source == null || surface.Visibility != Visibility.Visible) blankRenders++;
                if (((TextBlock)Get(w, "imageOperationMessage")).Visibility == Visibility.Visible) loadingOverlays++;
            };
            descriptor.AddValueChanged(surface, changed); CompositionTarget.Rendering += rendering;
            var requestTimes = new List<double>(); var elapsed = Stopwatch.StartNew();
            int requests = 0;
            var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(33) };
            timer.Tick += (s, e) =>
            {
                var sw = Stopwatch.StartNew();
                // Exercise the actual direction-key handler, including the repeat path.
                var key = requests < 48 ? Key.Right : Key.Left;
                var ev = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                if (requests != 0 && requests != 48) typeof(KeyEventArgs).GetField("_isRepeat", F).SetValue(ev, true);
                Call(w, "OnPreviewKeyDown", w, ev);
                Assert(ev.Handled, "Arrow key did not reach navigation");
                requestTimes.Add(sw.Elapsed.TotalMilliseconds);
                if (++requests >= 72) timer.Stop();
            };
            try { timer.Start(); Pump(() => requests >= 72 && !(bool)Get(w, "imageLoading"), 15000); Delay(60); }
            finally { timer.Stop(); descriptor.RemoveValueChanged(surface, changed); CompositionTarget.Rendering -= rendering; }
            Assert(blankChanges == 0 && blankRenders == 0 && rendered > 0, "Sequence exposed an empty frame");
            var finalIndex = (int)Get(w, "currentIndex");
            Assert((string)Get(w, "imagePath") == paths[finalIndex], "Final sequence position incorrect");
            var sample = new byte[4]; ((BitmapSource)surface.Source).CopyPixels(new Int32Rect(0, 0, 1, 1), sample, 4, 0);
            Assert(sample[0] == (byte)(20 + finalIndex * 8), "Displayed frame does not match selected filename");
            Assert(sourceChanges > 0, "Sequence did not advance");
            Assert(cache.Count <= 12, "Prefetch grew beyond cache budget");
            var latency = requestTimes.OrderBy(v => v).ToArray();
            Console.WriteLine("SEQUENCE_BROWSING=PASS requests=" + requests + " presentedChanges=" + sourceChanges + " renderSamples=" + rendered +
                " blankSourceChanges=" + blankChanges + " blankRenders=" + blankRenders + " loadingOverlays=" + loadingOverlays +
                " keyHandlerP95Ms=" + latency[(int)(latency.Length * .95)].ToString("F2") + " elapsedMs=" + elapsed.ElapsedMilliseconds + " cacheItems=" + cache.Count);
            Console.WriteLine("PENDING_SAFETY=PASS; retained transformed surface, delayed feedback, shared prefetch, four-frame lookahead, stale decode rejection, 40 blocked key repeats, forward/reverse, bounded cache");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { if (w != null) w.Close(); }
    }
}
