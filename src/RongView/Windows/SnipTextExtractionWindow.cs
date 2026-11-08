using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RongView
{
    internal sealed class SnipTextExtractionWindow : Window
    {
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly TextBox resultText;
        private readonly TextBlock status;
        private readonly ProgressBar progress;
        private readonly Button copy;
        private readonly BitmapSource snapshot;
        private readonly bool translate;
        private readonly Func<string, CancellationToken, Task<string>> translator;
        private readonly TextBox sourceText;
        private readonly Button retry;
        private readonly Button webTranslate;
        private readonly Button copySource;
        private readonly Button stopTranslation;
        private readonly TextBlock translationHint;
        private readonly ScreenshotTranslationSession translationSession = new ScreenshotTranslationSession();
        private readonly DispatcherTimer translationUiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        private CancellationTokenSource translationCancellation;
        private DateTime translationStarted, retryAllowedAt;
        private bool stopRequested, browserOpening, browserMode, resultPartial;
        private TranslationProgress lastTranslationProgress;
        private Action<string> browserLauncher = url => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        private readonly string language = UiText.Language;
        private string L(string text) { return UiText.Translate(text, language); }
        private bool closed;
        private bool recognitionFinished;
        private bool operationInProgress;
        private readonly Grid body = new Grid();
        private readonly TabControl compactTabs = new TabControl();
        private FrameworkElement[] panes;
        private string[] paneTitles;
        private bool compactLayout;
        private int preferredPane;

        public SnipTextExtractionWindow(BitmapSource snapshot, bool lightTheme)
            : this(snapshot, lightTheme, false)
        {
        }

        public SnipTextExtractionWindow(BitmapSource snapshot, bool lightTheme, bool translate)
            : this(snapshot, lightTheme, translate, null)
        {
        }

        internal SnipTextExtractionWindow(BitmapSource snapshot, bool lightTheme, bool translate, Func<string, CancellationToken, Task<string>> translator)
        {
            this.snapshot = snapshot;
            this.translate = translate;
            this.translator = translator;
            Title = translate ? L("截图翻译 · 中文") : L("提取文字");
            Width = Math.Min(translate ? 1120 : 860, SystemParameters.WorkArea.Width - 40);
            Height = Math.Min(560, SystemParameters.WorkArea.Height - 40);
            MinWidth = Math.Min(translate ? 720 : 480, Width);
            MinHeight = Math.Min(300, Height);
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Topmost = true;
            ViewerUiTheme.Apply(this, lightTheme);
            UseLayoutRounding = true;
            var theme = new ViewerUiTheme(lightTheme);
            SourceInitialized += (s, e) => NativeMethods.ApplyWindowChrome(new WindowInteropHelper(this).Handle, !lightTheme,
                ViewerUiTheme.Hex(lightTheme, "Surface"), ViewerUiTheme.Hex(lightTheme, "Border"), ViewerUiTheme.Hex(lightTheme, "Text"));
            var panel = new Grid { Margin = new Thickness(18), Background = Background };
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition());
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Content = panel;
            status = new TextBlock { Text = L("正在识别截图中的文字…"), Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap };
            var heading = new StackPanel();
            heading.Children.Add(status);
            if (translate) heading.Children.Add(new TextBlock { Text = L("联网翻译：仅将识别原文发送至 Google 翻译。"), Opacity = 0.75, FontSize = 12, Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap });
            translationHint = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = theme.ThemeBrush("MutedText"),
                FontSize = 12, Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };
            heading.Children.Add(translationHint);
            panel.Children.Add(heading);
            body.ColumnDefinitions.Add(new ColumnDefinition());
            body.ColumnDefinitions.Add(new ColumnDefinition());
            if (translate) body.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetRow(body, 1);
            panel.Children.Add(body);
            var preview = new Border { Background = theme.ThemeBrush("PanelAlt"), BorderBrush = theme.ThemeBrush("Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(8),
                Child = new Image { Source = snapshot, Stretch = Stretch.Uniform } };
            var previewPanel = Labeled(L("截图预览"), preview);
            body.Children.Add(previewPanel);
            resultText = new TextBox {
                AcceptsReturn = true, AcceptsTab = false, TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Top,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 15,
                Padding = new Thickness(10), Background = theme.ThemeBrush("Input"),
                Foreground = Foreground, IsReadOnly = true
            };
            System.Windows.Automation.AutomationProperties.SetName(resultText, translate ? L("中文译文，可编辑并复制") : L("识别结果，可编辑并复制"));
            var resultPanel = Labeled(translate ? L("中文译文") : L("识别结果"), resultText);
            Grid.SetColumn(resultPanel, translate ? 2 : 1);
            body.Children.Add(resultPanel);
            FrameworkElement sourcePanel = null;
            if (translate)
            {
                sourceText = new TextBox { AcceptsReturn = true, AcceptsTab = false, TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Top,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 15, Padding = new Thickness(10),
                    Background = resultText.Background, Foreground = Foreground, IsReadOnly = true };
                System.Windows.Automation.AutomationProperties.SetName(sourceText, L("识别原文，可校对后重新翻译"));
                sourcePanel = Labeled(L("识别原文"), sourceText);
                Grid.SetColumn(sourcePanel, 1);
                body.Children.Add(sourcePanel);
            }
            panes = translate ? new[] { previewPanel, sourcePanel, resultPanel } : new[] { previewPanel, resultPanel };
            preferredPane = panes.Length - 1;
            paneTitles = translate ? new[] { L("截图预览"), L("识别原文"), L("中文译文") } : new[] { L("截图预览"), L("识别结果") };
            ConfigureCompactTabs(theme);
            SizeChanged += (s, e) => UpdateResponsiveLayout();
            var footer = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            footer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            footer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(footer, 2);
            panel.Children.Add(footer);
            progress = new ProgressBar { IsIndeterminate = true, Height = 3, Margin = new Thickness(0, 0, 0, 10), Foreground = theme.ThemeBrush("Accent"), Background = theme.ThemeBrush("Border") };
            footer.Children.Add(progress);
            var actions = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetRow(actions, 1);
            footer.Children.Add(actions);
            if (translate)
            {
                copySource = new Button { Content = L("复制原文"), Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 10, 0), IsEnabled = false };
                copySource.Click += (s, e) => CopySourceText(); actions.Children.Add(copySource);
                stopTranslation = new Button { Content = L("停止等待"), Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 10, 0), Visibility = Visibility.Collapsed };
                stopTranslation.Click += (s, e) => StopTranslation(); actions.Children.Add(stopTranslation);
                retry = new Button { Content = L("重新翻译"), MinWidth = 100, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 10, 0), IsEnabled = false };
                retry.Click += (s, e) => RetryTranslation();
                actions.Children.Add(retry);
                webTranslate = new Button { Content = L("网页翻译"), ToolTip = L("复制完整原文并打开 Google 翻译网页"), MinWidth = 100, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 10, 0), IsEnabled = false };
                webTranslate.Click += (s, e) => OpenBrowserTranslation();
                actions.Children.Add(webTranslate);
                sourceText.TextChanged += (s, e) => {
                    if (operationInProgress) return;
                    resultText.Clear();
                    resultPartial = false; copy.Content = L("复制译文");
                    RefreshTranslationActions();
                    status.Text = L("原文已修改，点击“重新翻译”更新中文译文。");
                };
            }
            copy = new Button { Content = translate ? L("复制译文") : L("复制文字"), Tag = "PrimarySettingsButton", MinWidth = 100, Padding = new Thickness(12, 7, 12, 7), IsEnabled = false };
            copy.Click += (s, e) => CopyText();
            actions.Children.Add(copy);
            var back = new Button { Content = L("返回截图"), MinWidth = 100, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(10, 0, 0, 0), IsCancel = true };
            back.Click += (s, e) => Close();
            actions.Children.Add(back);
            resultText.TextChanged += (s, e) => copy.IsEnabled = !resultText.IsReadOnly && !string.IsNullOrWhiteSpace(resultText.Text);
            foreach (Button action in actions.Children) { var margin = action.Margin; margin.Bottom = 6; action.Margin = margin; }
            translationUiTimer.Tick += (s, e) => RefreshTranslationActions();
            Loaded += (s, e) => { UpdateResponsiveLayout(); if (translate) translationUiTimer.Start(); Recognize(); };
            PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; Close(); } };
            Closed += (s, e) => {
                closed = true;
                translationUiTimer.Stop();
                lifetime.Cancel();
                if (!operationInProgress) lifetime.Dispose();
            };
        }

        private void ConfigureCompactTabs(ViewerUiTheme theme)
        {
            compactTabs.Background = theme.ThemeBrush("Window"); compactTabs.BorderBrush = theme.ThemeBrush("Border");
            compactTabs.Foreground = theme.ThemeBrush("Text"); compactTabs.Padding = new Thickness(0, 12, 0, 0);
            var style = new Style(typeof(TabItem));
            style.Setters.Add(new Setter(Control.ForegroundProperty, theme.ThemeBrush("MutedText")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, theme.ThemeBrush("Panel")));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(14, 9, 14, 9)));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6, 6, 0, 0));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 2));
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });
            var content = new FrameworkElementFactory(typeof(ContentPresenter)); content.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            content.SetBinding(ContentPresenter.MarginProperty, new Binding("Padding") { RelativeSource = RelativeSource.TemplatedParent }); border.AppendChild(content);
            style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(TabItem)) { VisualTree = border }));
            var selected = new Trigger { Property = Selector.IsSelectedProperty, Value = true };
            selected.Setters.Add(new Setter(Control.BackgroundProperty, theme.ThemeBrush("Selection")));
            selected.Setters.Add(new Setter(Control.ForegroundProperty, theme.ThemeBrush("Text")));
            selected.Setters.Add(new Setter(Control.BorderBrushProperty, theme.ThemeBrush("Accent"))); style.Triggers.Add(selected);
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Control.BorderBrushProperty, theme.ThemeBrush("Focus"))); style.Triggers.Add(focus);
            compactTabs.ItemContainerStyle = style;
            compactTabs.SelectionChanged += (s, e) => { if (compactTabs.SelectedIndex >= 0) preferredPane = compactTabs.SelectedIndex; };
        }

        private void UpdateResponsiveLayout()
        {
            var compact = ActualWidth < (translate ? 940 : 660);
            if (compact == compactLayout && (compact || body.Children.Count == panes.Length))
            {
                for (var i = 0; !compact && i < panes.Length; i++) panes[i].Margin = new Thickness(0, 0, i < panes.Length - 1 ? 12 : 0, 0);
                return;
            }
            var selected = compactTabs.SelectedIndex >= 0 ? compactTabs.SelectedIndex : preferredPane;
            // Detach before reparenting; retain the same text boxes, selection and recognition task.
            foreach (TabItem item in compactTabs.Items) item.Content = null;
            compactTabs.Items.Clear(); body.Children.Clear(); body.ColumnDefinitions.Clear();
            compactLayout = compact;
            if (compact)
            {
                foreach (var pane in panes) pane.Margin = new Thickness(0);
                for (var i = 0; i < panes.Length; i++) compactTabs.Items.Add(new TabItem { Header = paneTitles[i], Content = panes[i] });
                body.Children.Add(compactTabs); compactTabs.SelectedIndex = selected;
            }
            else
            {
                for (var i = 0; i < panes.Length; i++)
                {
                    body.ColumnDefinitions.Add(new ColumnDefinition()); Grid.SetColumn(panes[i], i);
                    panes[i].Margin = new Thickness(0, 0, i < panes.Length - 1 ? 12 : 0, 0); body.Children.Add(panes[i]);
                }
            }
        }

        private void FocusResult()
        {
            preferredPane = panes.Length - 1;
            if (compactLayout) compactTabs.SelectedIndex = panes.Length - 1;
            resultText.Focus();
        }

        private static FrameworkElement Labeled(string title, UIElement content)
        {
            var panel = new DockPanel();
            var label = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(label, Dock.Top);
            panel.Children.Add(label);
            panel.Children.Add(content);
            return panel;
        }

        private async void Recognize()
        {
            if (closed || recognitionFinished || operationInProgress) return;
            operationInProgress = true;
            try
            {
                var text = await ScreenshotOcrService.RecognizeAsync(snapshot, lifetime.Token);
                if (closed) return;
                if (translate)
                {
                    sourceText.Text = text;
                    RefreshTranslationActions();
                    if (string.IsNullOrWhiteSpace(text)) status.Text = L("未识别到文字。可以返回截图，重新选择更清晰的文字区域。");
                    else await TranslateSource();
                    return;
                }
                resultText.IsReadOnly = false;
                resultText.Text = text;
                status.Text = string.IsNullOrWhiteSpace(text) ? L("未识别到文字。可以返回截图，重新选择更清晰的文字区域。") : L("识别完成，可修改文字后复制。");
                FocusResult();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException(translate ? "Screenshot.Translation" : "Screenshot.Ocr", ex);
                if (!closed) ShowTranslationFailure(ex);
            }
            finally
            {
                recognitionFinished = true;
                FinishOperation();
            }
        }

        private async Task TranslateSource()
        {
            resultText.IsReadOnly = true;
            copy.IsEnabled = false;
            sourceText.IsReadOnly = true;
            retry.IsEnabled = false;
            progress.Visibility = Visibility.Visible;
            status.Text = L("正在翻译成中文…");
            translationStarted = DateTime.UtcNow; stopRequested = false; lastTranslationProgress = null;
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            translationCancellation = cancellation; cancellation.CancelAfter(TimeSpan.FromSeconds(45));
            RefreshTranslationActions();
            try
            {
                var source = sourceText.Text;
                Action<TranslationProgress> report = value => {
                    lastTranslationProgress = value;
                    if (Dispatcher.HasShutdownStarted) return;
                    Dispatcher.BeginInvoke(new Action(() => {
                        if (closed || translationCancellation != cancellation || !operationInProgress || cancellation.IsCancellationRequested) return;
                        ApplyTranslationProgress(value);
                        status.Text = value.Retrying ? L("连接暂时中断，正在自动重试一次…") :
                            string.Format(L("正在翻译第 {0}/{1} 段…"), Math.Min(value.Completed + 1, value.Total), value.Total);
                    }));
                };
                var translated = translator != null ? await translator(source, cancellation.Token) : await translationSession.TranslateAsync(source, report, cancellation.Token);
                if (closed) return;
                cancellation.Token.ThrowIfCancellationRequested();
                resultText.IsReadOnly = false;
                resultText.Text = translated;
                resultPartial = false; copy.Content = L("复制译文"); copy.Tag = "PrimarySettingsButton"; webTranslate.Tag = null;
                status.Text = L("翻译完成，可编辑并复制中文译文。");
                FocusResult();
            }
            catch (OperationCanceledException)
            {
                if (!closed)
                {
                    ApplyTranslationProgress(lastTranslationProgress);
                    if (!browserMode) status.Text = L(stopRequested ? "已停止等待，原文和已有译文已保留。可重新翻译或打开网页继续。" : "等待时间较长，已停止请求。原文和已有译文已保留，可重试或使用网页翻译。");
                }
            }
            finally { translationCancellation = null; cancellation.Dispose(); }
        }

        private async void RetryTranslation()
        {
            if (closed || operationInProgress || DateTime.UtcNow < retryAllowedAt || string.IsNullOrWhiteSpace(sourceText.Text)) return;
            operationInProgress = true;
            try { await TranslateSource(); }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Screenshot.Translation", ex);
                if (!closed) ShowTranslationFailure(ex);
            }
            finally { FinishOperation(); }
        }

        private void FinishOperation()
        {
            operationInProgress = false;
            if (closed) { lifetime.Dispose(); return; }
            progress.Visibility = Visibility.Collapsed;
            if (translate)
            {
                sourceText.IsReadOnly = false;
                resultText.IsReadOnly = false;
                copy.IsEnabled = !string.IsNullOrWhiteSpace(resultText.Text);
                RefreshTranslationActions();
            }
        }

        private void ApplyTranslationProgress(TranslationProgress value)
        {
            if (value == null || value.Completed == 0 || string.IsNullOrWhiteSpace(value.Text)) return;
            resultText.Text = value.Text; resultPartial = value.Completed < value.Total;
            copy.Content = L(resultPartial ? "复制已有译文" : "复制译文");
        }

        private void ShowTranslationFailure(Exception ex)
        {
            if (!translate) { status.Text = L(ex.Message); return; }
            ApplyTranslationProgress(lastTranslationProgress);
            var failure = ex as TranslationException;
            if (failure != null && failure.RetryAfterSeconds > 0) retryAllowedAt = DateTime.UtcNow.AddSeconds(failure.RetryAfterSeconds);
            status.Text = L(ex.Message);
            if (resultPartial && lastTranslationProgress != null)
                status.Text += " " + string.Format(L("已保留 {0}/{1} 段译文，重试会复用已完成的段落。"), lastTranslationProgress.Completed, lastTranslationProgress.Total);
            webTranslate.Tag = "PrimarySettingsButton"; copy.Tag = null;
            preferredPane = string.IsNullOrWhiteSpace(resultText.Text) ? 1 : panes.Length - 1;
            if (compactLayout) compactTabs.SelectedIndex = preferredPane;
        }

        private void RefreshTranslationActions()
        {
            if (!translate || closed || retry == null) return;
            var hasSource = !string.IsNullOrWhiteSpace(sourceText.Text);
            var remaining = Math.Max(0, (int)Math.Ceiling((retryAllowedAt - DateTime.UtcNow).TotalSeconds));
            retry.Content = remaining > 0 ? string.Format(L("{0} 秒后重试"), remaining) : L("重新翻译");
            retry.IsEnabled = !operationInProgress && hasSource && remaining == 0;
            webTranslate.IsEnabled = hasSource && !browserOpening;
            copySource.IsEnabled = hasSource;
            stopTranslation.Visibility = translationCancellation != null ? Visibility.Visible : Visibility.Collapsed;
            stopTranslation.IsEnabled = translationCancellation != null && !stopRequested;
            string hint = null;
            if (remaining > 0) hint = L("服务正在限制请求，倒计时结束后可重试；现在可以复制原文或打开网页翻译。");
            else if (translationCancellation != null && DateTime.UtcNow - translationStarted >= TimeSpan.FromSeconds(6))
                hint = L("等待较久，可以停止等待，或直接打开网页继续翻译。");
            translationHint.Text = hint ?? "";
            translationHint.Visibility = hint == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private void StopTranslation()
        {
            if (translationCancellation == null) return;
            stopRequested = true; translationCancellation.Cancel(); RefreshTranslationActions();
        }

        private void CopySourceText()
        {
            if (closed || string.IsNullOrWhiteSpace(sourceText.Text)) return;
            ClipboardHelper.SetTextAsync(sourceText.Text, this, success => {
                if (!closed) status.Text = L(success ? "原文已复制。" : "复制原文失败，请重试。");
            });
        }

        private void OpenBrowserTranslation()
        {
            if (closed || browserOpening || string.IsNullOrWhiteSpace(sourceText.Text)) return;
            var text = sourceText.Text;
            StopTranslation(); browserOpening = true;
            webTranslate.IsEnabled = false;
            ClipboardHelper.SetTextAsync(text, this, success => {
                if (closed) return;
                browserOpening = false; webTranslate.IsEnabled = true;
                if (!success) { status.Text = L("复制原文失败，请重试。"); return; }
                try
                {
                    browserLauncher(ScreenshotTranslationService.BuildBrowserUrl(text));
                    // Keep this result on the taskbar while the browser is in use.
                    // The screenshot caller restores the retained overlay on return.
                    var screenshotOwner = Owner;
                    Owner = null;
                    ShowInTaskbar = true;
                    Topmost = false;
                    if (screenshotOwner != null) screenshotOwner.Hide();
                    browserMode = true;
                    status.Text = L("原文已复制，已打开 Google 翻译网页。长文本可在网页中粘贴；关闭此窗口返回截图。");
                    WindowState = WindowState.Minimized;
                }
                catch (Exception ex)
                {
                    RongViewDiagnostics.LogException("Screenshot.TranslationBrowser", ex);
                    status.Text = L("原文已复制，但未能打开浏览器。请手动打开 Google 翻译后粘贴。");
                }
            });
        }

        private void CopyText()
        {
            copy.IsEnabled = false;
            ClipboardHelper.SetTextAsync(resultText.Text, this, success => {
                if (closed) return;
                status.Text = success ? (translate ? L("译文已复制。") : L("文字已复制。")) : L("复制失败，结果已保留，请重试。");
                copy.IsEnabled = !string.IsNullOrWhiteSpace(resultText.Text);
            });
        }
    }
}
