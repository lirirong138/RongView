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
    static void CheckSvg(MainWindow window, Image surface, List<string> files, string output, string pngPath)
    {
        var folder = Path.Combine(output, "svg-browsing");
        Directory.CreateDirectory(folder);
        var svgPath = Path.Combine(folder, "透明预览.SVG");
        var rasterPath = Path.Combine(folder, "reference.png");
        File.Copy(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "format-probes", "sample.svg"), svgPath, true);
        File.Copy(pngPath, rasterPath, true);

        Call(window, "OpenPath", svgPath);
        Pump(() => !(bool)Get(window, "imageLoading") && files.Count == 2);
        var preview = surface.Source as BitmapSource;
        Assert(Equals(Get(window, "imagePath"), svgPath) && preview != null, "SVG did not open in the main viewer");
        Assert((int)Get(window, "originalPixelWidth") == 32 && (int)Get(window, "originalPixelHeight") == 24 &&
            preview.PixelWidth > 32 && preview.Format == PixelFormats.Pbgra32, "SVG preview lost native dimensions or transparency");
        var pixel = new byte[4];
        preview.CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
        Assert(pixel[3] == 0, "SVG background must be transparent");
        preview.CopyPixels(new Int32Rect(preview.PixelWidth / 2, preview.PixelHeight / 2, 1, 1), pixel, 4, 0);
        Assert(pixel[3] == 255 && pixel[0] > pixel[2], "SVG gradient did not render");
        Call(window, "NextImage");
        Pump(() => !(bool)Get(window, "imageLoading"));
        Assert(Equals(Get(window, "imagePath"), rasterPath) && surface.Source != null, "SVG did not browse alongside PNG");
        Call(window, "PreviousImage");
        Pump(() => !(bool)Get(window, "imageLoading"));
        Assert(Equals(Get(window, "imagePath"), svgPath) && surface.Source != null, "Browsing back to SVG failed");

        var thumbnail = new ThumbnailCache().GetAsync(svgPath, CancellationToken.None).GetAwaiter().GetResult();
        Assert(thumbnail != null && thumbnail.PixelWidth == 192 && thumbnail.PixelHeight == 144, "SVG did not produce a sidebar thumbnail");
        using (var comparison = new ComparisonPane("A", false, "en-US"))
        {
            comparison.Load(svgPath);
            Pump(() => Get(comparison, "bitmap") != null);
            comparison.ActualSize();
            Assert(((Image)Get(comparison, "image")).Width == 32 && ((BitmapSource)Get(comparison, "bitmap")).PixelWidth > 32,
                "SVG comparison lost its native 100% size or sharp preview");
        }
        var export = Path.Combine(output, "svg-export.png");
        ImageProcessingService.SaveDocumentAsync(svgPath, export, 90, false, false, CancellationToken.None).GetAwaiter().GetResult();
        var bitmap = ImageProcessingService.Decode(export, 0, CancellationToken.None);
        Assert(bitmap.PixelWidth == 24 && bitmap.PixelHeight == 32, "SVG export lost the rotation or original size");

        var utf16Path = Path.Combine(output, "svg-paper-size.svg");
        File.WriteAllText(utf16Path, "<svg xmlns='http://www.w3.org/2000/svg' width='2in' height='1in'><text x='5' y='35'>SVG</text></svg>", System.Text.Encoding.Unicode);
        var textImage = ImageProcessingService.DecodeResult(utf16Path, 96, CancellationToken.None);
        Assert(textImage.OriginalWidth == 192 && textImage.OriginalHeight == 96 &&
            textImage.Bitmap.PixelWidth == 96 && textImage.Bitmap.PixelHeight == 48, "SVG unit conversion or preview sizing failed");
        var textPixels = new byte[96 * 48 * 4];
        textImage.Bitmap.CopyPixels(textPixels, 96 * 4, 0);
        Assert(textPixels.Any(value => value > 0), "SVG text did not render");

        var broken = Path.Combine(output, "broken.svg");
        File.WriteAllText(broken, "<svg");
        var rejected = false;
        try { ImageProcessingService.Decode(broken, 0, CancellationToken.None); }
        catch (InvalidDataException) { rejected = true; }
        Assert(rejected, "Malformed SVG was accepted");
        var externalImage = Path.Combine(output, "svg-with-image-link.svg");
        File.WriteAllText(externalImage, "<svg xmlns='http://www.w3.org/2000/svg' width='32' height='24'>" +
            "<image width='32' height='24' href='" + System.Security.SecurityElement.Escape(rasterPath) + "'/></svg>");
        var externalPreview = ImageProcessingService.Decode(externalImage, 0, CancellationToken.None);
        externalPreview.CopyPixels(new Int32Rect(16, 12, 1, 1), pixel, 4, 0);
        Assert(pixel[3] == 0, "SVG preview loaded an external image");
        Console.WriteLine("SVG_VIEWER=PASS; mixedFolder=True; transparency=True; gradient=True; thumbnail=True; comparison=True; export=True; text=True; malformed=True; externalImageIgnored=True");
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
                ((CancellationTokenSource)Get(w,"preloadCancellation")).Cancel();
                Set(w,"preloadingTask",null); Call(w,"RemoveImageCache",paths[1]);
                gate.Wait();gate.Wait();
                try
                {
                    var heldFrame=surface.Source;
                    Call(w,"ShowImage",1);
                    Assert(ReferenceEquals(surface.Source,heldFrame) && surface.Visibility==Visibility.Visible && Get(w,"bitmap")==null,"Loading must retain pixels without enabling edits");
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
                Assert(formats.Any(format => format.StartsWith("SVG — sample decoded successfully")), "SVG format probe failed");
                CheckSvg(w, surface, files, args[0], paths[0]);
                Console.WriteLine("VIEWER_SAFETY=PASS; toolbar=True; accessibleNames=True; zoomAnchor8Cases=True; pendingState=True; latestRequest=True; corruptFile=True; saveWhileNavigating=True");
            }
            finally {Set(w,"allowExit",true);w.Close();}
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
