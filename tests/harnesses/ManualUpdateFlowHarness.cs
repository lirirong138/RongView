using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace RongView
{
    // Test entry point only: production UI/service/updater code is unchanged.
    // The transport reads the real signed release locally, so no feed publication is needed.
    internal static class ManualUpdateFlowHarness
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        static System.Collections.Generic.IEnumerable<Button> Buttons(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is Button) yield return (Button)child;
                foreach (var button in Buttons(child)) yield return button;
            }
        }
        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                RongViewDiagnostics.Initialize();
                bool created;
                using (var mutex = SingleInstanceService.CreateMutex(out created))
                {
                    if (!created) throw new Exception("Isolated manual-update profile is already running.");
                    var app = new Application();
                    var window = new MainWindow(new[] { Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "format-probes", "sample.png") });
                    var service = (UpdateService)typeof(MainWindow).GetField("updates", Private).GetValue(window);
                    Action<string, Stream, long, Action<long>, CancellationToken> transport = (url, output, maximum, progress, token) =>
                    {
                        token.ThrowIfCancellationRequested();
                        var bytes = File.ReadAllBytes(url == UpdateProtocol.FeedUrl ? args[0] : args[1]);
                        if (bytes.Length > maximum) throw new Exception("Fixture exceeded the transport bound.");
                        output.Write(bytes, 0, bytes.Length);
                        if (progress != null) progress(bytes.Length);
                        File.AppendAllText(Path.Combine(args[2], "transport.txt"), url == UpdateProtocol.FeedUrl ? "manifest\n" : "package\n");
                    };
                    typeof(UpdateService).GetField("fetch", Private).SetValue(service, transport);
                    // A successful check just happened: this button must bypass both supported schedules.
                    service.CheckFrequency = UpdateCheckFrequency.Monthly;
                    service.LastCheckUtc = service.LastAttemptUtc = DateTime.UtcNow;
                    service.SavePreferences();
                    window.Loaded += async (sender, e) =>
                    {
                        await Task.Delay(400);
                        typeof(MainWindow).GetMethod("ShowUpdateWindow", Private).Invoke(window, null);
                        var dialog = (Window)typeof(MainWindow).GetField("updateWindow", Private).GetValue(window);
                        dialog.UpdateLayout();
                        var button = Buttons(dialog).Single(b => Convert.ToString(b.Content) == "检查并更新");
                        File.WriteAllText(Path.Combine(args[2], "clicked.txt"), "check-and-update");
                        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    };
                    var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(90) };
                    timeout.Tick += (s, e) => { File.WriteAllText(Path.Combine(args[2], "timeout.txt"), service.Status + ": " + service.Error); app.Shutdown(2); };
                    timeout.Start();
                    app.Run(window);
                    timeout.Stop();
                }
                return 0;
            }
            catch (Exception ex) { File.WriteAllText(Path.Combine(args[2], "failure.txt"), ex.ToString()); return 1; }
        }
    }
}
