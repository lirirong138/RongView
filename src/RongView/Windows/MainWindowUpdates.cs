using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace RongView
{
    public partial class MainWindow
    {
        private UpdateService updates;
        private Window updateWindow;
        private Action refreshUpdateWindow;
        private CancellationTokenSource updateCancellation;
        private bool updateApplying;
        private readonly DispatcherTimer updateTimer = new DispatcherTimer();

        private string UpdateText(string cn, string en, string tw) { return InteractionText(cn, en, tw); }

        private void RefreshUpdateNotice()
        {
            if (moreMenuButton == null) return;
            var available = updates != null && updates.Release != null &&
                (updates.Status == UpdateStatus.Available || updates.Status == UpdateStatus.Ready);
            moreMenuButton.Content = UpdateText("更多", "More", "更多") + (available ? " •" : " ▾");
            moreMenuButton.ToolTip = available ? GetUpdateStatusText() : null;
            if (available) moreMenuButton.Foreground = ThemeBrush("Accent"); else moreMenuButton.ClearValue(Control.ForegroundProperty);
            System.Windows.Automation.AutomationProperties.SetName(moreMenuButton,
                moreMenuButton.Content.ToString() + (available ? " · " + GetUpdateStatusText() : ""));
        }

        private void InitializeUpdates()
        {
            updates = new UpdateService(RongViewDiagnostics.AppDataFolder, AppDomain.CurrentDomain.BaseDirectory, GetApplicationVersion());
            updates.Changed += () => {
                if (Dispatcher.HasShutdownStarted) return;
                Dispatcher.BeginInvoke(new Action(() => {
                    if (windowClosed) return;
                    RefreshUpdateNotice();
                    if (refreshUpdateWindow != null) refreshUpdateWindow();
                }));
            };
            // Isolated test/harness instances never make background network requests.
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RONGVIEW_APPDATA")))
            {
                updateTimer.Interval = TimeSpan.FromSeconds(12);
                updateTimer.Tick += async (s, e) => {
                    updateTimer.Interval = TimeSpan.FromHours(1);
                    if (updates.IsDue(DateTime.UtcNow)) await RunUpdateCheck(false);
                };
                Loaded += (s, e) => updateTimer.Start();
            }
            Loaded += async (s, e) => {
                try
                {
                    await Task.Run(() => updates.RestoreCachedRelease(), appLifetimeCancellation.Token);
                    updates.Notify();
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { RongViewDiagnostics.LogException("Update.Restore", ex); }
            };
            Closed += (s, e) => { updateTimer.Stop(); if (updateCancellation != null) updateCancellation.Cancel(); };
        }

        private async Task RunUpdateCheck(bool manual)
        {
            if (updates.Busy || updateApplying) return;
            var dialog = manual ? updateWindow : null;
            if (updateCancellation != null) updateCancellation.Dispose();
            updateCancellation = CancellationTokenSource.CreateLinkedTokenSource(appLifetimeCancellation.Token);
            var cancellation = updateCancellation.Token;
            await updates.CheckAsync(manual, cancellation);
            if (ShouldApplyManualUpdate(dialog, cancellation)) await ApplyDownloadedUpdate(dialog);
        }

        private bool ShouldApplyManualUpdate(Window dialog, CancellationToken cancellation)
        {
            return dialog != null && dialog == updateWindow && dialog.IsVisible && !windowClosed &&
                !cancellation.IsCancellationRequested && !updates.Busy && !updateApplying &&
                updates.Status == UpdateStatus.Ready && string.IsNullOrEmpty(updates.Error);
        }

        private async Task RunUpdateDownload()
        {
            if (updates.Busy || updateApplying) return;
            var dialog = updateWindow;
            if (updateCancellation != null) updateCancellation.Dispose();
            updateCancellation = CancellationTokenSource.CreateLinkedTokenSource(appLifetimeCancellation.Token);
            var cancellation = updateCancellation.Token;
            await updates.DownloadAsync(cancellation);
            if (ShouldApplyManualUpdate(dialog, cancellation)) await ApplyDownloadedUpdate(dialog);
        }

        private string GetUpdateStatusText()
        {
            var version = updates.Release == null ? "" : updates.Release.Version;
            switch (updates.Status)
            {
                case UpdateStatus.Checking: return UpdateText("正在检查更新…", "Checking for updates…", "正在檢查更新…");
                case UpdateStatus.Downloading: return UpdateText("正在下载 ", "Downloading ", "正在下載 ") + version + " · " + updates.Progress + "%";
                case UpdateStatus.Available: return UpdateText("发现新版本 ", "New version available: ", "發現新版本 ") + version;
                case UpdateStatus.Ready: return UpdateText("新版本已下载并验证：", "Downloaded and verified: ", "新版本已下載並驗證：") + version;
                case UpdateStatus.Current: return UpdateText("当前已是最新正式版本。", "You have the latest stable version.", "目前已是最新正式版本。");
                case UpdateStatus.Unavailable: return UpdateText("更新源尚未提供可用版本。你可以继续使用，稍后再检查。", "The update feed is not available yet. You can keep using RongView and check later.", "更新來源尚未提供可用版本。你可以繼續使用，稍後再檢查。");
                case UpdateStatus.Failed: return UpdateText("更新未完成，当前版本可继续使用。请检查网络或稍后重试。", "Update did not finish. Keep using this version; check your connection or retry later.", "更新未完成，目前版本可繼續使用。請檢查網路或稍後重試。");
                default: return updates.CheckFrequency == UpdateCheckFrequency.Monthly
                    ? UpdateText("每月自动检查更新，也可以随时手动检查。", "Updates are checked monthly. You can also check manually.", "每月自動檢查更新，也可以隨時手動檢查。")
                    : UpdateText("每周自动检查更新，也可以随时手动检查。", "Updates are checked weekly. You can also check manually.", "每週自動檢查更新，也可以隨時手動檢查。");
            }
        }

        private void ShowUpdateWindow()
        {
            if (updateWindow != null) { updateWindow.Activate(); return; }
            var dialog = new Window { Owner = this, Title = UpdateText("软件更新", "Software update", "軟體更新"), Width = 580, Height = 480,
                MinWidth = 510, MinHeight = 420, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
            updateWindow = dialog;
            ViewerUiTheme.Apply(dialog, IsLightTheme()); ApplySettingsControlStyles(dialog);
            dialog.SourceInitialized += (s, e) => ApplyWindowChrome(dialog);
            var root = new StackPanel { Margin = new Thickness(24) };
            dialog.Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            root.Children.Add(new TextBlock { Text = "RongView " + GetApplicationVersion(), FontSize = 22, FontWeight = FontWeights.SemiBold });
            var state = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 8), FontSize = 14 };
            root.Children.Add(state);
            var progress = new ProgressBar { Height = 4, Minimum = 0, Maximum = 100, Margin = new Thickness(0, 0, 0, 12) }; root.Children.Add(progress);
            var notes = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 86, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 0, 0, 14) }; root.Children.Add(notes);
            var frequencyLabel = UpdateText("自动检查频率", "Automatic check frequency", "自動檢查頻率");
            root.Children.Add(new TextBlock { Text = frequencyLabel, Margin = new Thickness(0, 0, 0, 6) });
            var frequency = new ComboBox { MinHeight = 32, Margin = new Thickness(0, 0, 0, 8) };
            frequency.Items.Add(UpdateText("每周一次（默认）", "Weekly (default)", "每週一次（預設）"));
            frequency.Items.Add(UpdateText("每月一次", "Monthly", "每月一次"));
            frequency.SelectedIndex = updates.CheckFrequency == UpdateCheckFrequency.Monthly ? 1 : 0;
            System.Windows.Automation.AutomationProperties.SetName(frequency, frequencyLabel);
            root.Children.Add(frequency);
            root.Children.Add(new TextBlock { Text = UpdateText("自动检查始终开启。后台下载不会打断看图；手动检查发现新版后会下载并重启更新。有未保存修改或辅助窗口时会先提示处理。", "Automatic checks stay enabled. Background downloads do not interrupt browsing. Manual checks download and restart to update; unsaved edits or open tools must be handled first.", "自動檢查始終開啟。背景下載不會打斷看圖；手動檢查發現新版後會下載並重新啟動更新。有未儲存修改或輔助視窗時會先提示處理。"),
                TextWrapping = TextWrapping.Wrap, Foreground = ThemeBrush("MutedText"), Margin = new Thickness(0, 4, 0, 16) });
            bool restoringFrequency = false;
            frequency.SelectionChanged += (s, e) => {
                if (restoringFrequency) return;
                var previous = updates.CheckFrequency;
                try { updates.CheckFrequency = frequency.SelectedIndex == 1 ? UpdateCheckFrequency.Monthly : UpdateCheckFrequency.Weekly; updates.SavePreferences(); updates.Notify(); }
                catch (Exception ex) { updates.CheckFrequency = previous; restoringFrequency = true;
                    frequency.SelectedIndex = previous == UpdateCheckFrequency.Monthly ? 1 : 0; restoringFrequency = false;
                    MessageBox.Show(dialog, ex.Message, dialog.Title); }
            };
            var buttons = new WrapPanel(); root.Children.Add(buttons);
            Func<string, Button> add = label => { var b = CreateSettingsButton(label); b.Margin = new Thickness(0, 0, 8, 8); buttons.Children.Add(b); return b; };
            var check = add(UpdateText("检查并更新", "Check and update", "檢查並更新")); check.Click += async (s, e) => await RunUpdateCheck(true);
            var download = add(UpdateText("下载并更新", "Download and update", "下載並更新")); download.Click += async (s, e) => await RunUpdateDownload();
            var restart = add(UpdateText("重启更新", "Restart to update", "重新啟動更新")); restart.Tag = "PrimarySettingsButton";
            restart.Click += async (s, e) => await ApplyDownloadedUpdate(dialog);
            var cancel = add(UpdateText("取消下载", "Cancel download", "取消下載")); cancel.Click += (s, e) => { if (updateCancellation != null) updateCancellation.Cancel(); };
            var close = add(UpdateText("稍后", "Later", "稍後")); close.Click += (s, e) => dialog.Close();
            refreshUpdateWindow = () => {
                state.Text = updateApplying ? UpdateText("正在准备更新，请稍候…", "Preparing the update…", "正在準備更新，請稍候…") : GetUpdateStatusText();
                state.ToolTip = updates.Error;
                progress.IsIndeterminate = updates.Status == UpdateStatus.Checking || updateApplying;
                progress.Value = updates.Progress;
                progress.Visibility = updates.Busy || updateApplying ? Visibility.Visible : Visibility.Collapsed;
                notes.Text = updates.Release == null ? UpdateText("仅获取版本信息和更新包，不上传图片。", "Only version information and packages are downloaded. No images are uploaded.", "僅取得版本資訊和更新套件，不上傳圖片。") : updates.Release.Notes;
                check.IsEnabled = !updates.Busy && !updateApplying;
                download.Visibility = updates.Release != null && updates.Status != UpdateStatus.Ready ? Visibility.Visible : Visibility.Collapsed;
                download.IsEnabled = !updates.Busy && !updateApplying;
                restart.Visibility = updates.Status == UpdateStatus.Ready ? Visibility.Visible : Visibility.Collapsed;
                restart.IsEnabled = !updates.Busy && !updateApplying;
                cancel.Visibility = updates.Status == UpdateStatus.Downloading ? Visibility.Visible : Visibility.Collapsed;
                close.IsEnabled = !updateApplying; frequency.IsEnabled = !updateApplying;
            };
            dialog.Closing += (s, e) => { if (updateApplying) e.Cancel = true; };
            dialog.Closed += (s, e) => { refreshUpdateWindow = null; updateWindow = null; };
            dialog.PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape && !updateApplying) { e.Handled = true; dialog.Close(); } };
            refreshUpdateWindow(); dialog.Show();
        }

        private bool HasPendingUpdateWork()
        {
            return imageSaveInProgress || screenshotOverlayOpen || rotate.Angle != 0 || mirrorHorizontal ||
                Application.Current.Windows.Cast<Window>().Any(w => w != this && w != updateWindow && w.IsVisible);
        }

        private async Task ApplyDownloadedUpdate(Window owner)
        {
            if (updates.Status != UpdateStatus.Ready || updates.Busy || updateApplying) return;
            if (HasPendingUpdateWork())
            {
                MessageBox.Show(owner, UpdateText("请先保存或还原图片修改，并关闭贴图、截图、对比及其他辅助窗口，再重启更新。", "Save or reset image edits and close pinned images, captures, comparisons and other windows before restarting.", "請先儲存或還原圖片修改，並關閉貼圖、截圖、對比及其他輔助視窗，再重新啟動更新。"), owner.Title);
                return;
            }
            updateApplying = true; IsEnabled = false; if (refreshUpdateWindow != null) refreshUpdateWindow();
            try
            {
                var target = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                var cache = updates.CacheDirectory;
                await Task.Run(() => {
                    UpdateProtocol.RejectLinks(target);
                    var probe = Path.Combine(target, ".rongview-write-" + Guid.NewGuid().ToString("N"));
                    using (File.Create(probe)) { } File.Delete(probe);
                    foreach (var name in new[] { "updater.ready", "updater.apply", "result.txt" })
                        if (File.Exists(Path.Combine(cache, name))) File.Delete(Path.Combine(cache, name));
                    var helper = UpdateBootstrap.PrepareHelper(target, cache);
                    using (var process = UpdateBootstrap.StartHelper(helper, "--apply", target, cache))
                    {
                        var timer = Stopwatch.StartNew();
                        while (!File.Exists(Path.Combine(cache, "updater.ready")))
                        {
                            if (process.HasExited || File.Exists(Path.Combine(cache, "result.txt")))
                                throw new IOException(File.Exists(Path.Combine(cache, "result.txt")) ? File.ReadAllText(Path.Combine(cache, "result.txt")) : "The updater could not start.");
                            if (timer.Elapsed > TimeSpan.FromSeconds(60)) throw new IOException("Preparing the update timed out. Please retry later.");
                            Thread.Sleep(100);
                        }
                    }
                });
                if (HasPendingUpdateWork())
                    throw new IOException("Close any active image operation or auxiliary window before updating.");
                File.WriteAllText(Path.Combine(cache, "updater.apply"), "approved");
                updateApplying = false; IsEnabled = true;
                // Normal shutdown saves browsing state, cancels image I/O and releases the single-instance mutex.
                ExitFromTray();
            }
            catch (Exception ex)
            {
                updateApplying = false; IsEnabled = true;
                RongViewDiagnostics.LogException("Update.Apply", ex);
                if (refreshUpdateWindow != null) refreshUpdateWindow();
                MessageBox.Show(owner, UpdateText("暂时无法更新。请确认程序文件夹可写入；当前窗口已保留。", "Could not update. Check that the application folder is writable; your current window is retained.", "暫時無法更新。請確認程式資料夾可寫入；目前視窗已保留。") + "\n\n" + ex.Message,
                    owner.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
