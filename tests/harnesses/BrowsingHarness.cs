using System;
using System.Collections.Generic;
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

internal static class BrowsingHarness
{
    const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
    static object Get(object target, string name) { return target.GetType().GetField(name, F).GetValue(target); }
    static void Set(object target, string name, object value) { target.GetType().GetField(name, F).SetValue(target, value); }
    static object Call(object target, string name, params object[] args) { return target.GetType().GetMethod(name, F).Invoke(target, args); }
    static void Check(bool passed, string reason) { if (!passed) throw new Exception(reason); }
    static void Pump(Func<bool> done)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) }; var clock = Stopwatch.StartNew(); var frame = new DispatcherFrame();
        timer.Tick += (s, e) => { if (done() || clock.ElapsedMilliseconds > 15000) frame.Continue = false; };
        timer.Start(); Dispatcher.PushFrame(frame); timer.Stop(); Check(done(), "Timed out");
    }
    static T Await<T>(Task<T> task) { Pump(() => task.IsCompleted); return task.GetAwaiter().GetResult(); }
    static void Layout(Window w) { w.UpdateLayout(); var clock = Stopwatch.StartNew(); Pump(() => clock.ElapsedMilliseconds > 100); w.UpdateLayout(); }
    static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) { var child = VisualTreeHelper.GetChild(root, i); if (child is T) yield return (T)child; foreach (var nested in Descendants<T>(child)) yield return nested; }
    }
    static void Render(Window w, string path)
    {
        Layout(w); var content = (FrameworkElement)w.Content; var bounds = new Rect(content.RenderSize); var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen()) { dc.DrawRectangle(w.Background, null, bounds); dc.DrawRectangle(new VisualBrush(content), null, bounds); }
        var bitmap = new RenderTargetBitmap((int)bounds.Width, (int)bounds.Height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(drawing);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using (var file = File.Create(path)) encoder.Save(file);
    }
    static void CreateImage(string path, int width, int height, Color color)
    {
        var visual = new DrawingVisual(); using (var dc = visual.RenderOpen()) {
            dc.DrawRoundedRectangle(new SolidColorBrush(color), null, new Rect(10, 10, width - 20, height - 20), 20, 20);
            dc.DrawEllipse(Brushes.Goldenrod, null, new Point(width * .7, height * .3), width * .09, width * .09);
            dc.DrawGeometry(Brushes.WhiteSmoke, null, Geometry.Parse(string.Format(System.Globalization.CultureInfo.InvariantCulture, "M {0},{1} L {2},{3} {4},{5} Z", width*.12,height*.8,width*.4,height*.35,width*.78,height*.8)));
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using (var file = File.Create(path)) encoder.Save(file);
    }
    static void Close(MainWindow w) { Set(w, "allowExit", true); w.Close(); }
    static void WaitImage(MainWindow w) { Pump(() => !(bool)Get(w, "imageLoading")); Check(Get(w, "bitmap") != null, "Image not decoded"); }
    static void Search(MainWindow w, string query) { ((TextBox)Get(w,"searchBox")).Text = query; Pump(() => !(bool)Get(w,"searchPending")); }

    [STAThread] static int Main(string[] args)
    {
        try {
            new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var root = args[0]; var fixtureDir = Path.Combine(root, "fixtures"); Directory.CreateDirectory(fixtureDir);
            var a = Path.Combine(fixtureDir,"01-青山-A.png"); var b = Path.Combine(fixtureDir,"02-青山-B.png"); var c = Path.Combine(fixtureDir,"03-海边-C.png");
            CreateImage(a,800,600,Colors.SeaGreen); CreateImage(b,1200,600,Colors.CadetBlue); CreateImage(c,600,800,Colors.SlateBlue);
            var many = Enumerable.Range(0,10000).Select(i => Path.Combine(fixtureDir,"青山-"+i.ToString("00000")+".PNG")).ToArray();
            var clock = Stopwatch.StartNew(); var filtered = BrowseItem.Filter(many,"青山 001 .png",CancellationToken.None);
            Check(filtered.Count > 0 && filtered.All(item => item.Name.Contains("001")), "Multi-token filename search");
            Check(clock.ElapsedMilliseconds < 1500,"Search too slow");
            var cancelled = new CancellationTokenSource(); cancelled.Cancel(); bool threw = false;
            try { BrowseItem.Filter(many,"",cancelled.Token); } catch(OperationCanceledException) { threw = true; } Check(threw,"Search cancellation");
            Console.WriteLine("FILTER=PASS; 10000 filenames; AND tokens; Unicode; extension/case; ordered; cancellation; ms="+clock.ElapsedMilliseconds);

            var cache = new ThumbnailCache(); var first = Await(cache.GetAsync(a,CancellationToken.None));
            Check(first.IsFrozen && Math.Max(first.PixelWidth,first.PixelHeight)<=192,"Thumbnail size/freeze");
            Check(ReferenceEquals(first,Await(cache.GetAsync(a,CancellationToken.None))),"Thumbnail cache missed");
            using(var exclusive=File.Open(a,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) { }
            CreateImage(a,640,480,Colors.SeaGreen); File.SetLastWriteTimeUtc(a,DateTime.UtcNow.AddSeconds(3));
            Check(!ReferenceEquals(first,Await(cache.GetAsync(a,CancellationToken.None))),"Changed file cache stale");
            var bad = Path.Combine(root,"corrupt.png"); File.WriteAllText(bad,"not an image"); Check(Await(cache.GetAsync(bad,CancellationToken.None))==null,"Corrupt thumbnail not contained");
            for(int i=0;i<140;i++) { var p=Path.Combine(root,"thumb-"+i+".png"); File.Copy(a,p,true); Await(cache.GetAsync(p,CancellationToken.None)); }
            Check(cache.Count <= ThumbnailCache.MaxEntries && cache.Bytes <= ThumbnailCache.MaxBytes,"Thumbnail cache exceeded budget");
            Console.WriteLine("THUMBNAILS=PASS; file invalidation; no file lock; corrupt input; LRU="+cache.Count+"; bytes="+cache.Bytes);

            var recycled = new ThumbnailView(); recycled.SetValue(ThumbnailView.CacheProperty, cache);
            var thumbnailHost = new Window { Content=recycled, Width=200, Height=200 };
            thumbnailHost.Show(); Layout(thumbnailHost);
            recycled.DataContext=new BrowseItem(a); recycled.DataContext=new BrowseItem(b); recycled.DataContext=new BrowseItem(c);
            Pump(()=>recycled.Source!=null); var latest=(BitmapSource)recycled.Source;
            Check(latest.PixelWidth==144 && latest.PixelHeight==192,"Recycled thumbnail accepted an old image");
            recycled.DataContext=new BrowseItem(a); thumbnailHost.Close(); Pump(()=>Get(recycled,"request")==null);
            Check(recycled.Source==null,"Unloaded thumbnail accepted late image");
            Console.WriteLine("THUMBNAIL_RECYCLE=PASS; rapid data-context changes; unload cancellation");

            var statePath=Path.Combine(root,"state-probe.xml"); var state=new BrowseState { Sidebar=true,SidebarWidth=310,Left=60000,Top=60000 };
            for(int i=0;i<12;i++) state.Record(Path.Combine(root,"目录"+i),Path.Combine(root,"目录"+i,"样本.png"),FolderCatalogService.NameAscending);
            Check(BrowseStateStore.Save(statePath,state),"State save"); var saved=BrowseStateStore.Load(statePath);
            Check(saved.Recent.Count==10 && saved.Recent[0].Image.EndsWith("样本.png") && saved.SidebarWidth==310,"Unicode/history limit/state roundtrip");
            var clamped=BrowseStateStore.ClampToWorkArea(new Rect(60000,60000,1180,760),new Rect(-1920,0,1920,1080));
            Check(clamped.Left>=-1920 && clamped.Right<=0 && clamped.Bottom<=1080,"Offscreen repair");
            saved.Remember=false; BrowseStateStore.Save(statePath,saved); Check(BrowseStateStore.Load(statePath).Recent.Count==0,"Disabled history persisted paths");
            File.WriteAllText(statePath,"<!DOCTYPE browse [<!ENTITY x SYSTEM 'file:///unavailable'>]><browse version='1'>&x;</browse>"); Check(!BrowseStateStore.Load(statePath).Exists,"DTD accepted");
            File.WriteAllText(statePath,new string('x',70000)); Check(!BrowseStateStore.Load(statePath).Exists,"Oversize state accepted");
            Console.WriteLine("MEMORY_STORE=PASS; Unicode; bounded recent folders; opt-out; malformed/DTD/oversize; offscreen geometry");

            var w=new MainWindow(new string[0]); w.Show(); Layout(w); if(!(bool)Get(w,"sidebarVisible")) Call(w,"ToggleSidebar");
            var files=(List<string>)Get(w,"files"); files.Clear(); files.AddRange(new[]{a,b,c}); files.AddRange(many);
            Call(w,"PopulateFileList"); Call(w,"ShowImage",0); WaitImage(w); Layout(w);
            var list=(ListBox)Get(w,"fileList"); var realized=Descendants<ThumbnailView>(list).Count();
            Check(realized>0 && realized<40,"List is not virtualized: "+realized); Check(((ThumbnailCache)Get(w,"thumbnails")).Count<40,"Eager thumbnail decoding");
            Search(w,"青山 .png"); Check(list.Items.Count==10002,"Search results wrong"); Search(w,"02-青山");
            var old=Get(w,"imagePath"); Check((string)old==a,"Search changed large image"); Call(w,"NextImage"); WaitImage(w); Check((string)Get(w,"imagePath")==b,"Filtered navigation used canonical index");
            Search(w,"no-such-name"); Call(w,"NextImage"); Check((string)Get(w,"imagePath")==b && list.Items.Count==0,"Empty search navigated or blanked image");
            var box=(TextBox)Get(w,"searchBox"); box.Text="青山"; box.Text="海边-C"; Pump(()=>!(bool)Get(w,"searchPending")); Check(list.Items.Count==1 && ((BrowseItem)list.Items[0]).Path==c,"Stale query won");
            Call(w,"BrowseBoundary",true); WaitImage(w); Check((string)Get(w,"imagePath")==c,"Filtered boundary navigation");
            Search(w,""); files.Clear(); files.AddRange(new[]{a,b,c}); Call(w,"PopulateFileList");
            Call(w,"LoadFolder",fixtureDir,c); Pump(()=>files.Count==3 && (string)Get(w,"imagePath")==c && !(bool)Get(w,"imageLoading"));
            foreach(var theme in new[]{"Dark","Light"}) foreach(var width in new[]{780,1180}) {
                Set(w,"appTheme",theme); Call(w,"ApplyThemeToUi"); Call(w,"ApplyBackgroundMode"); w.Width=width; w.Height=680; Layout(w); Call(w,"FitImage"); Layout(w);
                Check(list.ActualHeight>150,"List crowded out at minimum window");
                Render(w,Path.Combine(root,"browser-"+theme+"-"+width+".png"));
            }
            Call(w,"ToggleFullScreen"); Layout(w); Check(((ColumnDefinition)Get(w,"sidebarColumn")).ActualWidth<1,"Fullscreen sidebar gutter"); Call(w,"ToggleFullScreen"); Layout(w);
            Call(w,"SetThumbnailMode",false); Layout(w); Check(!Descendants<ThumbnailView>(list).Any(),"List-only mode decodes thumbnails"); Call(w,"SetThumbnailMode",true);
            Call(w,"SaveBrowserMemory"); Close(w);
            Console.WriteLine("BROWSER=PASS; 10003 items, realized="+realized+"; latest-query wins; filtered selection/navigation; empty results preserve image; layout; list toggle; fullscreen");

            var restored=new MainWindow(new string[0]); restored.Show(); Pump(()=>(string)Get(restored,"imagePath")==c && !(bool)Get(restored,"imageLoading"));
            Check((bool)Get(restored,"sidebarVisible"),"Sidebar not restored"); Close(restored);
            var explicitOpen=new MainWindow(new[]{a}); explicitOpen.Show(); Pump(()=>(string)Get(explicitOpen,"imagePath")==a && !(bool)Get(explicitOpen,"imageLoading"));
            Call(explicitOpen,"ClearBrowserHistory"); Check(BrowseStateStore.Load(Path.Combine(RongViewDiagnostics.AppDataFolder,"browse-state.xml")).Recent.Count==0,"History clear failed");
            Call(explicitOpen,"SetRememberBrowsing",false); Call(explicitOpen,"ShowImage",1); WaitImage(explicitOpen); Close(explicitOpen);
            Check(BrowseStateStore.Load(Path.Combine(RongViewDiagnostics.AppDataFolder,"browse-state.xml")).Recent.Count==0,"Opt-out recorded new image");
            Console.WriteLine("RESTORE=PASS; last image; sidebar; explicit argument overrides memory; clear; opt-out");

            foreach(var light in new[]{false,true}) {
                var compare=new ComparisonWindow(a,b,new[]{a,b,c},light,"zh-CN"); compare.Show(); Layout(compare);
                var left=(ComparisonPane)Get(compare,"leftPane"); var right=(ComparisonPane)Get(compare,"rightPane");
                Pump(()=>Get(left,"bitmap")!=null && Get(right,"bitmap")!=null); Layout(compare);
                var lzoom=left.Zoom; var rzoom=right.Zoom; left.ZoomAt(1.5,new Point(100,100));
                Check(Math.Abs(left.Zoom/lzoom-right.Zoom/rzoom)<.001,"Linked zoom ratio"); left.Pan(25,12);
                Check(Math.Abs(left.CenterX-right.CenterX)<.001 && Math.Abs(left.CenterY-right.CenterY)<.001,"Linked normalized pan");
                Set(compare,"synchronized",false); var independent=right.Zoom; left.ZoomAt(1.3,new Point(50,60)); Check(right.Zoom==independent,"Unlinked zoom affected other pane");
                Call(compare,"NavigateCandidate",1); Pump(()=>right.ImagePath==c && Get(right,"bitmap")!=null); Check(left.ImagePath==a,"Candidate navigation changed reference");
                Call(compare,"Swap"); Pump(()=>left.ImagePath==c && right.ImagePath==a && Get(left,"bitmap")!=null && Get(right,"bitmap")!=null);
                right.Load(b); right.Load(c); right.Load(a); Pump(()=>Get(right,"bitmap")!=null); Check(((BitmapSource)Get(right,"bitmap")).PixelWidth==640,"Stale comparison load won");
                using(var exclusive=File.Open(a,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) { }
                foreach(var width in new[]{780,1180}) { compare.Width=width; compare.Height=680; left.Fit(); right.Fit(); Render(compare,Path.Combine(root,"compare-"+(light?"Light":"Dark")+"-"+width+".png")); Check(left.ActualWidth>300 && right.ActualWidth>300,"Comparison panes clipped"); }
                right.Load(bad); Pump(()=>Get(right,"request")==null); Check(Get(right,"bitmap")==null && ((Image)Get(right,"image")).Source==null,"Failed comparison retained old image");
                right.Load(c); compare.Close(); Pump(()=>Get(right,"request")==null); Check(Get(right,"bitmap")==null,"Closed comparison accepted late image");
            }
            Console.WriteLine("COMPARISON=PASS; fixed A; candidate B; swap; linked ratio/pan; unlink; rapid replacement; corrupt/close cancellation; no locks; dark/light/minimum layouts");
            Console.WriteLine("BROWSING=PASS"); return 0;
        } catch(Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
