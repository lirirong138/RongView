using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RongView;

internal static class ReliabilityHarness
{
    const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
    static object Get(object w, string f) { return w.GetType().GetField(f, F).GetValue(w); }
    static void Set(object w, string f, object value) { w.GetType().GetField(f, F).SetValue(w, value); }
    static object Call(object w, string name, params object[] args) { return w.GetType().GetMethod(name, F).Invoke(w, args); }
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    static void Pump(Func<bool> done)
    {
        var watch = Stopwatch.StartNew(); var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (s,e) => { if (done() || watch.ElapsedMilliseconds > 8000) frame.Continue = false; };
        timer.Start(); Dispatcher.PushFrame(frame); timer.Stop(); Assert(done(), "Operation timed out");
    }
    static IEnumerable<DependencyObject> Children(DependencyObject item)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(item); i++)
        { var child = VisualTreeHelper.GetChild(item, i); yield return child; foreach (var nested in Children(child)) yield return nested; }
    }
    static string Label(Button button) { return System.Windows.Automation.AutomationProperties.GetName(button); }
    static Button Button(MainWindow window, string prefix)
    {
        return Children((Border)Get(window, "toolbarBorder")).OfType<Button>().Single(b => Label(b).StartsWith(prefix, StringComparison.Ordinal));
    }
    static void Close(MainWindow window) { Set(window, "allowExit", true); window.Close(); }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var window = new MainWindow(new string[0]);
            try { Viewer(window, args[0]); }
            finally { Close(window); }
            PsdLimits(args[0]); Pipes();
            Console.WriteLine("RELIABILITY=PASS"); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    static void Viewer(MainWindow window, string root)
    {
        var panel = (FrameworkElement)window.Content;
        panel.Measure(new Size(1180,650)); panel.Arrange(new Rect(0,0,1180,650)); panel.UpdateLayout();
        Assert(!Button(window,"保存").IsEnabled && !Button(window,"打印").IsEnabled, "Empty image commands must be disabled");
        Assert(Button(window,"截图").IsEnabled && Button(window,"打开图片").IsEnabled, "Non-image commands must remain usable");
        var menu = new ContextMenu(); var save = new MenuItem { Header = "保存" }; var print = new MenuItem { Header = "打印..." };
        menu.Items.Add(save); menu.Items.Add(print); Call(window,"ApplyMenuCommandStates",menu);
        Assert(!save.IsEnabled && !print.IsEnabled, "Empty context-menu commands must be disabled");
        Call(window,"SetLanguage","en-US");
        Assert(!Button(window,"Save (").IsEnabled && Button(window,"Print (").ToolTip.ToString().Contains("Open an image"), "Language and disabled tooltip were not refreshed");
        Assert(Children(panel).OfType<TextBlock>().Any(t => t.Text == "Open an image, take a screenshot, or pin a reference"), "English empty state missing");
        Assert(UiText.ReadSavedLanguage() == "en-US", "Language was not persisted");
        var reopened = new MainWindow(new string[0]);
        try { Assert((string)Get(reopened,"currentLanguage") == "en-US", "Restart did not restore language"); }
        finally { Close(reopened); }
        var result = new SnipTextExtractionWindow(null, false);
        Assert(result.Title == "Extract text", "OCR title did not use selected language"); result.Close();
        Call(window,"SetLanguage","zh-TW");
        Assert(Label(Button(window,"列印")) == "列印 (Ctrl+P)", "Traditional Chinese toolbar missing");
        Assert(UiText.Translate("文字已复制。") == "文字已複製。", "Traditional Chinese shared text missing: " + UiText.Translate("文字已复制。"));
        Call(window,"SetLanguage","zh-CN");
        Console.WriteLine("LANGUAGE=PASS; persisted=True; toolbar=True; emptyState=True; ocr=True; traditional=True");

        var folder = Path.Combine(root,"images"); Directory.CreateDirectory(folder);
        var path = Path.Combine(folder,"a.png");
        var pixels = new byte[80*60*4]; for(var i=0;i<pixels.Length;i+=4) { pixels[i+1]=150; pixels[i+3]=255; }
        var bitmap = BitmapSource.Create(80,60,96,96,PixelFormats.Bgra32,null,pixels,320); bitmap.Freeze();
        ImageProcessingService.SaveAsync(path,bitmap,null,95,CancellationToken.None).GetAwaiter().GetResult();
        var files = (List<string>)Get(window,"files"); files.Add(path); Call(window,"ShowImage",0);
        Pump(() => !(bool)Get(window,"imageLoading"));
        Assert(Button(window,"保存").IsEnabled && Button(window,"打印").IsEnabled,"Loaded commands did not enable");
        Set(window,"imageSaveInProgress",true); Call(window,"UpdateCommandStates");
        Assert(!Button(window,"保存").IsEnabled && !Button(window,"打印").IsEnabled,"Saving commands remain enabled");
        Set(window,"imageSaveInProgress",false); Set(window,"imagePath",Path.ChangeExtension(path,"psd")); Call(window,"UpdateCommandStates");
        Assert(!Button(window,"保存").IsEnabled && (bool)Call(window,"CanExecuteAction","SaveAs"),"Unsupported overwrite format must permit export only");
        Set(window,"imagePath",path); Call(window,"UpdateCommandStates");
        File.Delete(path); Call(window,"ShowImage",0);
        Pump(() => !(bool)Get(window,"imageLoading"));
        Assert(Get(window,"bitmap")==null && !Button(window,"保存").IsEnabled,"Deleted image did not enter recoverable failure state");
        Assert(((TextBlock)Get(window,"imageOperationMessage")).Text.Contains("F5"),"Retry guidance missing");
        ImageProcessingService.SaveAsync(path,bitmap,null,95,CancellationToken.None).GetAwaiter().GetResult();
        Set(window,"currentFolderPath",folder); Call(window,"ConfigureFolderWatcher",folder);
        Call(window,"RefreshFolderManually"); Pump(() => Get(window,"bitmap")!=null && !(bool)Get(window,"imageLoading"));
        Console.WriteLine("COMMANDS_AND_FILE_RACE=PASS; empty=True; saving=True; exportOnly=True; deletedFile=True; retry=True");

        var watcher = (FileSystemWatcher)Get(window,"folderWatcher");
        Call(window,"OnWatchedFolderError",watcher,new ErrorEventArgs(new InternalBufferOverflowException("test overflow")));
        Pump(() => Get(window,"folderWatcher")!=null && !ReferenceEquals(watcher,Get(window,"folderWatcher")));
        var replacement = Get(window,"folderWatcher");
        Call(window,"OnWatchedFolderError",watcher,new ErrorEventArgs(new IOException("stale event")));
        Assert(ReferenceEquals(replacement,Get(window,"folderWatcher")),"Stale watcher error replaced current watcher");
        var next = Path.Combine(folder,"b.png"); File.Copy(path,next,true);
        Pump(() => files.Contains(next));
        Call(window,"DisposeFolderWatcher");
        var moved = folder+"-offline"; Directory.Move(folder,moved);
        try
        {
            Call(window,"RefreshCurrentFolderKeepingSelection");
            Assert(((DispatcherTimer)Get(window,"watcherRetryTimer")).IsEnabled,"Missing folder did not schedule recovery");
        }
        finally { Directory.Move(moved,folder); }
        Pump(() => Get(window,"folderWatcher")!=null);
        Console.WriteLine("WATCHER_RECOVERY=PASS; replacement=True; staleIgnored=True; newFile=True; restoredDirectory=True");
    }

    static void PsdLimits(string root)
    {
        var path=Path.Combine(root,"invalid.psb");
        using (var stream=File.Create(path)) using(var writer=new BinaryWriter(stream))
        {
            writer.Write(new byte[]{56,66,80,83,0,2,0,0,0,0,0,0,0,3,0,0,0,1,0,0,0,1,0,8,0,3});
            writer.Write(new byte[16]); writer.Write(new byte[]{0,1});
            writer.Write(new byte[]{127,255,255,255,0,0,0,2,0,0,0,2});
        }
        var watch=Stopwatch.StartNew(); var refused=false;
        try { PsdDecoder.Decode(path,0); } catch(InvalidDataException) { refused=true; }
        Assert(refused && watch.ElapsedMilliseconds<1000,"Huge declared RLE row was not bounded before allocation");
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Write)) stream.SetLength(46);
        refused=false; try { PsdDecoder.Decode(path,0); } catch(EndOfStreamException) { refused=true; }
        Assert(refused,"Truncated row table was accepted");
        var cancelled=new CancellationTokenSource(); cancelled.Cancel();
        refused=false; try { PsdDecoder.Decode(path,0,cancelled.Token); } catch(OperationCanceledException) { refused=true; }
        cancelled.Dispose(); Assert(refused,"PSD cancellation was not propagated");
        Console.WriteLine("PSD_LIMITS=PASS; hugeRow=True; truncatedTable=True; cancellation=True");
    }

    static void Pipes()
    {
        var count=0;
        var delayed=Task.Run(() => {
            Thread.Sleep(850);
            using(var server=SingleInstanceService.CreateServer()) {
                server.WaitForConnection(); Assert(SingleInstanceService.ReadMessage(server,2000)=="测试.png","Unicode request changed");
                Interlocked.Increment(ref count); SingleInstanceService.WriteMessage(server,"ACCEPTED",1000);
            }
        });
        string error; Assert(SingleInstanceService.TryForward("测试.png",out error),"Startup retry failed: "+error);
        delayed.GetAwaiter().GetResult(); Assert(count==1,"Duplicate dispatch");
        using(var server=SingleInstanceService.CreateServer())
        {
            var noAck=Task.Run(() => { server.WaitForConnection(); SingleInstanceService.ReadMessage(server,2000); Thread.Sleep(2300); });
            Assert(!SingleInstanceService.TryForward("no-ack.png",out error) && !string.IsNullOrEmpty(error),"Missing acknowledgement reported success");
            noAck.GetAwaiter().GetResult();
        }
        using(var server=SingleInstanceService.CreateServer())
        using(var client=new NamedPipeClientStream(".",SingleInstanceService.PipeName,PipeDirection.InOut,PipeOptions.Asynchronous))
        {
            var blocked=Task.Run(() => {
                server.WaitForConnection(); try { SingleInstanceService.ReadMessage(server,150); return false; } catch(TimeoutException) { return true; }
            });
            client.Connect(1000); Assert(blocked.GetAwaiter().GetResult(),"Idle client was not timed out");
        }
        var invalid=false; using(var input=new MemoryStream(BitConverter.GetBytes(int.MaxValue)))
            try { SingleInstanceService.ReadMessage(input,1000); } catch(InvalidDataException) { invalid=true; }
        Assert(invalid,"Oversized IPC message accepted");
        Console.WriteLine("IPC=PASS; startupRetry=True; acknowledgement=True; idleTimeout=True; boundedMessage=True");
    }
}
