using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RongView;

internal static class SequenceViewHarness
{
    const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
    static object Get(object w, string f) { return w.GetType().GetField(f, F).GetValue(w); }
    static void Set(object w, string f, object v) { w.GetType().GetField(f, F).SetValue(w, v); }
    static object Call(object w, string m, params object[] a) { return w.GetType().GetMethod(m, F | BindingFlags.DeclaredOnly).Invoke(w, a); }
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    static void Near(double a, double b, string label) { Assert(Math.Abs(a - b) < .02, label + ": " + a + " vs " + b); }
    static void Pump(Func<bool> done)
    {
        var watch = Stopwatch.StartNew(); var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(5) };
        timer.Tick += (s,e) => { if (done() || watch.ElapsedMilliseconds > 10000) frame.Continue = false; };
        timer.Start(); Dispatcher.PushFrame(frame); timer.Stop(); Assert(done(), "Viewer timed out");
    }
    static void Settle() { var watch = Stopwatch.StartNew(); Pump(() => watch.ElapsedMilliseconds > 100); }
    static void StopPreload(MainWindow w)
    {
        ((CancellationTokenSource)Get(w,"preloadCancellation")).Cancel();
        Set(w,"preloadingTask",null); Set(w,"preloadingPath",null);
    }
    static void Cache(MainWindow w, string path, int limit)
    {
        var decoded = ImageProcessingService.DecodeResult(path, limit, CancellationToken.None);
        Call(w,"AddBitmapToCache",path,decoded.Bitmap,decoded.IsFullResolution,new FileInfo(path),decoded.OriginalWidth,decoded.OriginalHeight);
    }
    static string MakeImage(string folder, string name, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for(int i=0;i<pixels.Length;i+=4) { pixels[i]=90;pixels[i+1]=(byte)(i/4%200);pixels[i+2]=190;pixels[i+3]=255; }
        var bitmap = BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);bitmap.Freeze();
        var path = Path.Combine(folder,name);
        ImageProcessingService.SaveAsync(path,bitmap,null,95,CancellationToken.None).GetAwaiter().GetResult();return path;
    }
    static Point Landmark(Image image, ScrollViewer viewer) { return image.TranslatePoint(new Point(image.Width * .4,image.Height * .6),viewer); }
    [STAThread]
    static int Main(string[] args)
    {
        new Application(); SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        MainWindow w = null;
        try
        {
            var paths = new[] { MakeImage(args[0],"frame01.png",2400,1600), MakeImage(args[0],"frame02.png",2400,1600), MakeImage(args[0],"portrait.png",1200,1800) };
            w = new MainWindow(new string[0]);w.Width=1100;w.Height=720;w.ShowActivated=false;w.Show();
            ((List<string>)Get(w,"files")).AddRange(paths);
            foreach(var path in paths) Cache(w,path,0);
            Call(w,"ShowImage",0);Pump(()=>!(bool)Get(w,"imageLoading"));Settle();
            Call(w,"SetZoom",.75);
            var image=(Image)Get(w,"image");var viewer=(ScrollViewer)Get(w,"viewer");var pan=(TranslateTransform)Get(w,"translate");
            pan.X=47;pan.Y=-31;viewer.ScrollToHorizontalOffset(160);viewer.ScrollToVerticalOffset(120);Settle();
            double windowWidth=w.Width,windowHeight=w.Height,left=w.Left,top=w.Top;
            var point=Landmark(image,viewer);
            StopPreload(w);Cache(w,paths[1],384);
            var gate=(SemaphoreSlim)typeof(ImageProcessingService).GetField("DecodeGate",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
            gate.Wait();gate.Wait();
            try
            {
                Call(w,"NextImage");Settle();
                Assert(!(bool)Get(w,"bitmapIsFullResolution"),"Preview fixture unexpectedly upgraded");
                Near((double)Get(w,"zoom"),.75,"Preview zoom");Near(image.Width,1800,"Preview width");Near(image.Height,1200,"Preview height");
                Near(pan.X,47,"Pan X");Near(pan.Y,-31,"Pan Y");
                var after=Landmark(image,viewer);Near(after.X,point.X,"Viewport anchor X");Near(after.Y,point.Y,"Viewport anchor Y");
                Near(w.Width,windowWidth,"Window width");Near(w.Height,windowHeight,"Window height");
            }
            finally {gate.Release(2);}
            Pump(()=>(bool)Get(w,"bitmapIsFullResolution") && (int)Get(w,"resolutionUpgradeVersion")==-1);Settle();
            Near((double)Get(w,"zoom"),.75,"Full resolution zoom");Near(image.Width,1800,"Full resolution width");
            var upgraded=Landmark(image,viewer);Near(upgraded.X,point.X,"Upgrade anchor X");Near(upgraded.Y,point.Y,"Upgrade anchor Y");
            for(int i=0;i<8;i++){Call(w,"ShowImage",i%2);Pump(()=>!(bool)Get(w,"imageLoading"));Near((double)Get(w,"zoom"),.75,"Repeated navigation zoom");}
            Call(w,"ShowImage",2);Pump(()=>!(bool)Get(w,"imageLoading"));Settle();
            Near((double)Get(w,"zoom"),.75,"Mixed size zoom");Near(image.Width,900,"Mixed size display width");
            Near(w.Width,windowWidth,"Mixed size window width");Near(w.Height,windowHeight,"Mixed size window height");Near(w.Left,left,"Window left");Near(w.Top,top,"Window top");
            Call(w,"FitImage");Settle();Assert(!(bool)Get(w,"retainNavigationView") && (bool)Get(w,"fitToWindow"),"Fit did not exit manual mode");
            Call(w,"ShowImage",0);Pump(()=>!(bool)Get(w,"imageLoading"));Settle();
            Assert((bool)Get(w,"fitToWindow") && Math.Abs((double)Get(w,"zoom")-.75)>.01,"Fit did not resume automatic sizing");
            Call(w,"ActualSize");Settle();Call(w,"NextImage");Pump(()=>!(bool)Get(w,"imageLoading"));Settle();Near((double)Get(w,"zoom"),1,"Actual size retained");
            Call(w,"ToggleImageOnlyMode");Settle();Call(w,"SetZoom",.4);Settle();
            windowWidth=w.Width;windowHeight=w.Height;left=w.Left;top=w.Top;
            Call(w,"ShowImage",2);Pump(()=>!(bool)Get(w,"imageLoading"));Settle();
            Near((double)Get(w,"zoom"),.4,"Image-only zoom");Near(w.Width,windowWidth,"Image-only fixed width");Near(w.Height,windowHeight,"Image-only fixed height");
            Near(w.Left,left,"Image-only left");Near(w.Top,top,"Image-only top");
            Call(w,"ToggleImageOnlyMode");
            var folder=Path.Combine(args[0],"new-folder");Directory.CreateDirectory(folder);var newFile=MakeImage(folder,"new.png",400,300);
            Call(w,"LoadFolder",folder,newFile);Pump(()=>!(bool)Get(w,"imageLoading"));Settle();
            Assert(!(bool)Get(w,"retainNavigationView"),"New folder inherited old manual viewport");
            Console.WriteLine("SEQUENCE_VIEW=PASS; zoom/pan/scroll/window retained, original pixel scale, preview-to-full upgrade, repeated navigation, mixed dimensions, fit reset, 100%, image-only fixed bounds, new-folder reset");
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        finally{if(w!=null)w.Close();}
    }
}
