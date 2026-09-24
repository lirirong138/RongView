using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RongView;

internal static class ViewerSafetyHarness
{
    const BindingFlags F=BindingFlags.NonPublic|BindingFlags.Instance;
    static object Get(object w,string f) {return w.GetType().GetField(f,F).GetValue(w);}
    static void Set(object w,string f,object v) {w.GetType().GetField(f,F).SetValue(w,v);}
    static object Call(object w,string m,params object[] a) {return w.GetType().GetMethod(m,F).Invoke(w,a);}
    static void Assert(bool v,string m) {if(!v) throw new Exception(m);}
    static void Pump(Func<bool> done)
    {
        var watch=Stopwatch.StartNew(); var frame=new DispatcherFrame(); var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(10)};
        timer.Tick+=(s,e)=> {if(done() || watch.ElapsedMilliseconds>10000) frame.Continue=false;}; timer.Start(); Dispatcher.PushFrame(frame); timer.Stop(); Assert(done(),"Async viewer operation timed out");
    }
    static IEnumerable<DependencyObject> Children(DependencyObject o)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(o);i++) {var c=VisualTreeHelper.GetChild(o,i);yield return c;foreach(var d in Children(c)) yield return d;}
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            new Application(); SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var w=new MainWindow(new string[0]);
            try
            {
                var paths=new List<string>();
                foreach(var name in new[]{"a","b"})
                {
                    var pixels=new byte[120*80*4];for(int i=0;i<pixels.Length;i+=4){pixels[i+2]=(byte)(name=="a"?230:30);pixels[i+3]=255;}
                    var bitmap=BitmapSource.Create(120,80,96,96,PixelFormats.Bgra32,null,pixels,480);bitmap.Freeze();
                    var path=Path.Combine(args[0],name+".png");
                    ImageProcessingService.SaveAsync(path,bitmap,null,95,CancellationToken.None).GetAwaiter().GetResult();paths.Add(path);
                }
                var bad=Path.Combine(args[0],"broken.png");File.WriteAllText(bad,"broken");paths.Add(bad);
                var files=(List<string>)Get(w,"files");files.AddRange(paths);
                var panel=(FrameworkElement)w.Content;panel.Measure(new Size(1180,650));panel.Arrange(new Rect(0,0,1180,650));panel.UpdateLayout();
                Call(w,"ShowImage",0);Pump(()=>!(bool)Get(w,"imageLoading"));
                foreach(int width in new[]{780,980,1180})
                {
                    panel.Measure(new Size(width,650));panel.Arrange(new Rect(0,0,width,650));panel.UpdateLayout();
                    var buttons=Children((Border)Get(w,"toolbarBorder")).OfType<Button>().Where(b=>Equals(b.Tag,"ToolbarButton")).ToArray();
                    Assert(buttons.All(b=>!string.IsNullOrWhiteSpace(new ButtonAutomationPeer(b).GetName())),"Unnamed toolbar action");
                    for(int i=0;i<buttons.Length;i++)for(int j=i+1;j<buttons.Length;j++)
                    {
                        var x=buttons[i].TransformToAncestor(panel).TransformBounds(new Rect(buttons[i].RenderSize));
                        var y=buttons[j].TransformToAncestor(panel).TransformBounds(new Rect(buttons[j].RenderSize));var overlap=Rect.Intersect(x,y);
                        Assert(overlap.IsEmpty || overlap.Width<=1 || overlap.Height<=1,"Toolbar overlap at "+width);
                    }
                    var image=new RenderTargetBitmap(width,650,96,96,PixelFormats.Pbgra32);image.Render(panel);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
                    using(var stream=File.Create(Path.Combine(args[0],"viewer-"+width+".png")))png.Save(stream);
                }
                var surface=(Image)Get(w,"image");var viewer=(ScrollViewer)Get(w,"viewer");
                foreach(double angle in new[]{0d,90d,180d,270d}) foreach(double mirror in new[]{1d,-1d})
                {
                    ((RotateTransform)Get(w,"rotate")).Angle=angle;((ScaleTransform)Get(w,"mirror")).ScaleX=mirror;
                    panel.UpdateLayout();
                    var anchor=surface.TranslatePoint(new Point(surface.ActualWidth*0.3,surface.ActualHeight*0.4),viewer);
                    Call(w,"ZoomAt",(double)Get(w,"zoom")*1.08,anchor);panel.UpdateLayout();
                    var after=surface.TranslatePoint(new Point(surface.ActualWidth*0.3,surface.ActualHeight*0.4),viewer);
                    Assert((after-anchor).Length<0.1,"Zoom anchor moved at angle "+angle+" mirror "+mirror);
                }
                var gate=(SemaphoreSlim)typeof(ImageProcessingService).GetField("DecodeGate",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
                gate.Wait();gate.Wait();
                try
                {
                    Call(w,"ShowImage",1);
                    Assert(surface.Source==null && Get(w,"bitmap")==null,"Old image visible during a new request");
                    Assert(!(bool)w.GetType().GetProperty("CanUseDisplayedImage",F).GetValue(w,null),"Unsafe commands enabled while loading");
                    Call(w,"SaveCurrent");Call(w,"DeleteCurrent");
                    Call(w,"ShowImage",0);
                }
                finally {gate.Release(2);}
                Pump(()=>!(bool)Get(w,"imageLoading"));Assert(Equals(Get(w,"imagePath"),paths[0]) && surface.Source!=null,"Stale request overwrote latest result");
                Call(w,"ShowImage",2);Pump(()=>!(bool)Get(w,"imageLoading"));Assert(surface.Source==null && Get(w,"bitmap")==null,"Broken file displayed old image");
                Call(w,"ShowImage",0);Pump(()=>!(bool)Get(w,"imageLoading"));
                ((RotateTransform)Get(w,"rotate")).Angle=90;
                var outputGate=(SemaphoreSlim)typeof(ImageProcessingService).GetField("OutputGate",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);outputGate.Wait();
                try {Call(w,"SaveCurrent");Call(w,"ShowImage",1);Pump(()=>!(bool)Get(w,"imageLoading"));}
                finally {outputGate.Release();}
                Pump(()=>!(bool)Get(w,"imageSaveInProgress"));
                Assert(Equals(Get(w,"imagePath"),paths[1]) && surface.Source!=null,"Save completion changed current image");
                var saved=ImageProcessingService.Decode(paths[0],0,CancellationToken.None);Assert(saved.PixelWidth==80 && saved.PixelHeight==120,"Save acted on wrong file");
                var formats=FormatSupportService.Inspect(true);
                foreach(var format in formats) Console.WriteLine("FORMAT_PROBE: " + format);
                Assert(formats.Take(6).All(x=>x.Contains("sample decoded successfully")),"A basic format probe failed");
                if (!formats[7].Contains("sample decoded successfully"))
                {
                    var avif=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"format-probes","sample.avif");
                    var destination=Path.Combine(args[0],"unsupported-avif-export.png");
                    var blocked=false;
                    try { ImageProcessingService.SaveDocumentAsync(avif,destination,90,false,false,CancellationToken.None).GetAwaiter().GetResult(); }
                    catch { blocked=true; }
                    Assert(blocked && !File.Exists(destination),"Unsupported codec exported an incomplete placeholder");
                }
                Console.WriteLine("VIEWER_SAFETY=PASS; toolbar=True; accessibleNames=True; zoomAnchor8Cases=True; pendingState=True; latestRequest=True; corruptFile=True; saveWhileNavigating=True");
            }
            finally {Set(w,"allowExit",true);w.Close();}
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
