using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RongView;

internal static class GifPlaybackHarness
{
    const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
    static object Get(object w,string name) { return w.GetType().GetField(name,F).GetValue(w); }
    static void Set(object w,string name,object value) { w.GetType().GetField(name,F).SetValue(w,value); }
    static object Call(object w,string name,params object[] args) { return w.GetType().GetMethod(name,F).Invoke(w,args); }
    static void Assert(bool value,string message) { if(!value) throw new Exception(message); }
    static void Pump(int milliseconds) { var timer=Stopwatch.StartNew();while(timer.ElapsedMilliseconds<milliseconds) { var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);Thread.Sleep(3); } }
    static void Until(Func<bool> ready,string message) { var clock=Stopwatch.StartNew();while(!ready() && clock.ElapsedMilliseconds<5000) Pump(10);Assert(ready(),message); }
    static byte[] Pixels(BitmapSource source) { var converted=new FormatConvertedBitmap(source,PixelFormats.Pbgra32,null,0);var bytes=new byte[converted.PixelWidth*converted.PixelHeight*4];converted.CopyPixels(bytes,converted.PixelWidth*4,0);return bytes; }
    static void Open(MainWindow w,int index) { Call(w,"ShowImage",index);Until(()=>!(bool)Get(w,"imageLoading"),"Load timed out");Assert(Get(w,"bitmap")!=null,"Image did not load"); }
    static IEnumerable<DependencyObject> Controls(DependencyObject root)
    {
        yield return root;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++) foreach(var child in Controls(VisualTreeHelper.GetChild(root,i))) yield return child;
    }
    static void CheckSettingsUi(MainWindow w)
    {
        Exception failure=null;
        w.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(()=>
        {
            var dialog=Application.Current.Windows.OfType<Window>().First(x=>x.Owner==w);
            try
            {
                var controls=Controls(dialog).ToArray();
                var enabled=controls.OfType<CheckBox>().First(x=>Convert.ToString(x.Content).StartsWith("启用幻灯片快捷键"));
                var combo=controls.OfType<ComboBox>().First(x=>x.Items.Contains("Space") && x.Items.Contains("F5"));
                Assert(enabled.IsChecked!=true && !combo.IsEnabled,"Settings shortcut must start disabled");
                enabled.IsChecked=true;Assert(combo.IsEnabled,"Shortcut selector did not enable");combo.SelectedItem="Shift+Space";
                var ok=controls.OfType<Button>().First(x=>Convert.ToString(x.Content)==(string)Call(w,"T","OK"));
                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            catch(Exception ex) {failure=ex;dialog.Close();}
        }));
        Call(w,"ShowSettingsWindow");
        if(failure!=null) throw failure;
        Assert((bool)Get(w,"slideshowHotkeyEnabled") && (string)Get(w,"slideshowHotkey")=="Shift+Space" && !(bool)Get(w,"slideshow"),"Settings controls did not apply shortcut independently of playback");
        Set(w,"slideshowHotkeyEnabled",false);Call(w,"SaveSettings");
    }

    [STAThread] static int Main(string[] args)
    {
        try
        {
            var assets=args[0];
            foreach(var name in new[]{"keep","background","previous"})
                using(var gif=new GifFrameReader(Path.Combine(assets,name+".gif")))
                {
                    Assert(gif.FrameCount==4 && gif.PlayCount==0,"GIF frame count/loop mismatch");
                    Assert(Enumerable.Range(0,4).Select(gif.DelayMilliseconds).SequenceEqual(new[]{60,120,80,160}),"GIF delays lost");
                    for(int round=0;round<2;round++) for(int i=0;i<4;i++)
                    {
                        var frame=gif.RenderFrame(i,0);
                        var expected=ImageProcessingService.Decode(Path.Combine(assets,name+"-"+i+".png"),0,CancellationToken.None);
                        Assert(Pixels(frame).SequenceEqual(Pixels(expected)),"Composition mismatch: "+name+" frame "+i+" round "+round);
                    }
                    var scaled=gif.RenderFrame(0,20);Assert(scaled.PixelWidth==20 && scaled.PixelHeight==15,"GIF preview scaling failed");
                }
            foreach(var pair in new[]{new {Name="once",Plays=1},new{Name="finite",Plays=2},new{Name="infinite",Plays=0}})
                using(var gif=new GifFrameReader(Path.Combine(assets,pair.Name+".gif"))) Assert(gif.PlayCount==pair.Plays,"Loop policy mismatch: "+pair.Name);
            Console.WriteLine("GIF_DECODER=PASS; disposal1/2/3, transparency, subframes, timing, loop counts, scaling");

            new Application();SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var w=new MainWindow(new string[0]);
            try
            {
                w.Show();Pump(150);
                var files=(List<string>)Get(w,"files");
                files.Clear();files.AddRange(new[]{"infinite.gif","keep-0.png","once.gif","finite.gif","single.gif"}.Select(n=>Path.Combine(assets,n)));
                var image=(Image)Get(w,"image");
                Open(w,0);var first=Pixels((BitmapSource)image.Source);Until(()=>!Pixels((BitmapSource)image.Source).SequenceEqual(first),"GIF never displayed a different frame");
                Assert(!(bool)Get(w,"slideshow"),"GIF started slideshow");
                Call(w,"RotateRight");Call(w,"ToggleMirror");Call(w,"SetZoom",3d);
                var transformed=Pixels((BitmapSource)image.Source);
                Until(()=>!Pixels((BitmapSource)image.Source).SequenceEqual(transformed),"Rotate/mirror/zoom froze GIF playback");
                var turn=((RotateTransform)Get(w,"rotate")).Angle;
                Assert(turn==90 && (bool)Get(w,"mirrorHorizontal"),"GIF frames reset the view transform");
                var source=PresentationSource.FromVisual(w);
                var space=new KeyEventArgs(Keyboard.PrimaryDevice,source,0,Key.Space){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                w.RaiseEvent(space);Assert(space.Handled && !(bool)Get(w,"slideshow"),"Space started slideshow");
                Assert(!(bool)Get(w,"slideshowHotkeyEnabled") && (string)Get(w,"slideshowHotkey")=="Space","Shortcut defaults changed");
                Set(w,"slideshowHotkeyEnabled",true);
                w.Activate();w.Focus();Pump(50);
                Assert(!(bool)Get(w,"slideshow"),"Enabling shortcut started playback");
                Assert((bool)Call(w,"HandleSlideshowHotkey",Key.Space,ModifierKeys.None,false) && (bool)Get(w,"slideshow"),"Enabled Space failed to start slideshow");
                Call(w,"HandleSlideshowHotkey",Key.Space,ModifierKeys.None,true);Assert((bool)Get(w,"slideshow"),"Key repeat toggled slideshow");
                Call(w,"HandleSlideshowHotkey",Key.Space,ModifierKeys.None,false);Assert(!(bool)Get(w,"slideshow"),"Space failed to stop slideshow");
                Set(w,"slideshowHotkey","F5");
                Assert(!(bool)Call(w,"HandleSlideshowHotkey",Key.Space,ModifierKeys.None,false),"Old shortcut still active");
                Assert(!(bool)Call(w,"HandleSlideshowHotkey",Key.F5,ModifierKeys.Control,false),"Modified key matched plain shortcut");
                Call(w,"HandleSlideshowHotkey",Key.F5,ModifierKeys.None,false);Assert((bool)Get(w,"slideshow"),"Configured key failed");
                Call(w,"StopSlideshow");
                Assert((bool)Call(w,"SaveSettings"),"Shortcut settings save failed");
                Set(w,"slideshowHotkeyEnabled",false);Set(w,"slideshowHotkey","Space");Call(w,"LoadSettings");
                Assert((bool)Get(w,"slideshowHotkeyEnabled") && (string)Get(w,"slideshowHotkey")=="F5" && !(bool)Get(w,"slideshow"),"Shortcut preferences did not persist independently of playback");
                w.Hide();Assert(!(bool)Call(w,"HandleSlideshowHotkey",Key.F5,ModifierKeys.None,false),"Hidden window accepted shortcut");w.Show();
                Set(w,"slideshowHotkeyEnabled",false);Call(w,"SaveSettings");
                Assert(!(bool)Call(w,"HandleSlideshowHotkey",Key.F5,ModifierKeys.None,false),"Disabled shortcut remained active");
                Console.WriteLine("SLIDESHOW_SHORTCUT=PASS; default off/Space, explicit opt-in, toggle, no repeats, custom key, exact modifiers, persistence, hidden rejection, disable");
                CheckSettingsUi(w);
                Console.WriteLine("SLIDESHOW_SETTINGS_UI=PASS; checkbox, disabled selector, apply, no auto-start");
                Open(w,1);var still=image.Source;Pump(350);Assert(image.Source==still,"Old GIF changed a new image");
                var timer=(DispatcherTimer)Get(w,"slideTimer");timer.Interval=TimeSpan.FromMilliseconds(80);
                ((Button)Get(w,"slideshowButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert((bool)Get(w,"slideshow") && timer.IsEnabled,"Manual button did not start slideshow");
                Until(()=>(int)Get(w,"currentIndex")!=1,"Manual slideshow did not advance");
                w.WindowState=WindowState.Minimized;Pump(100);Assert(!(bool)Get(w,"slideshow") && !timer.IsEnabled,"Minimizing did not stop slideshow");
                w.WindowState=WindowState.Normal;w.Show();var index=(int)Get(w,"currentIndex");
                for(int i=0;i<2000;i++) Call(w,"OnSlideshowTick",null,EventArgs.Empty);
                Pump(250);Assert((int)Get(w,"currentIndex")==index && !(bool)Get(w,"slideshow"),"Restore/idle auto-started slideshow");
                Open(w,0);w.Hide();Pump(50);var hidden=image.Source;Pump(200);Assert(image.Source==hidden && Get(w,"gifCancellation")==null,"Hidden GIF still running");
                w.Show();Until(()=>image.Source!=hidden,"GIF did not resume after restore");Assert(!(bool)Get(w,"slideshow"),"GIF restore started slideshow");
                Open(w,2);Until(()=>(bool)Get(w,"gifCompleted"),"Once-only GIF did not stop");var last=image.Source;Pump(350);Assert(image.Source==last,"Once-only GIF kept looping");
                Open(w,3);Until(()=>(bool)Get(w,"gifCompleted"),"Finite GIF did not stop");
                Open(w,4);Pump(150);Assert(Get(w,"bitmap")!=null,"Single-frame GIF failed");
                Open(w,0);var worker=(Task)Get(w,"gifPlaybackTask");Open(w,1);Until(()=>worker.IsCompleted,"GIF cancellation leaked worker");
                using(var exclusive=File.Open(Path.Combine(assets,"infinite.gif"),FileMode.Open,FileAccess.ReadWrite,FileShare.None)) { }
                Console.WriteLine("PLAYBACK_LIFECYCLE=PASS; real WPF animation, switch cancellation, handle release, finite loops, hidden pause/resume, Space blocked, manual-only slideshow, 2000 idle ticks");
            }
            finally { Set(w,"allowExit",true);w.Close();Pump(50); }
            return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e);return 1; }
    }
}
