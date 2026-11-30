using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace RongView
{
    public partial class MainWindow
    {
        private readonly TextBlock zoomLabel = new TextBlock();
        private readonly TextBlock statusIndex = new TextBlock();
        private readonly TextBlock statusFile = new TextBlock();
        private readonly TextBlock statusDetails = new TextBlock();
        private readonly Border feedbackBorder = new Border();
        private readonly Border imageMat = new Border();
        private readonly DispatcherTimer feedbackTimer = new DispatcherTimer();
        private DependencyPropertyDescriptor feedbackDescriptor;
        private Button compactFolderButton, compactActualButton, editMenuButton, exportMenuButton, moreMenuButton, resetPreviewButton;
        private bool compactToolbar, alwaysShowNavigation;
        private long statusFileLength;

        private string InteractionText(string simplified, string english, string traditional)
        {
            return currentLanguage == "en-US" ? english : currentLanguage == "zh-TW" ? traditional : simplified;
        }

        private void BuildCompactToolbar()
        {
            var layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition());
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            toolbarBorder.Child = layout;
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var center = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            layout.Children.Add(left); Grid.SetColumn(center, 1); layout.Children.Add(center); Grid.SetColumn(right, 2); layout.Children.Add(right);
            sidebarToggleButton = AddSvgIconButton(left, "列表侧边栏", T("ShowImageList"), (s, e) => ToggleSidebar());
            AddSvgIconButton(left, "打开", T("OpenImage"), (s, e) => ChooseImage());
            compactFolderButton = AddSvgIconButton(left, "打开文件夹", T("OpenFolder"), (s, e) => ChooseFolder());
            AddSvgIconButton(center, "上一个", T("PreviousImage"), (s, e) => PreviousImage());
            AddSvgIconButton(center, "下一个", T("NextImage"), (s, e) => NextImage());
            slideshowButton = AddSvgIconButton(center, "播放", T("Slideshow"), (s, e) => ToggleSlideshow());
            center.Children.Add(new Border { Width = 1, Height = 20, Margin = new Thickness(8, 0, 8, 0), Tag = "ToolbarSeparator", Background = ThemeBrush("Separator") });
            AddSvgIconButton(center, "缩小", T("ZoomOut"), (s, e) => SetZoom(zoom / 1.15));
            zoomLabel.Width = 54; zoomLabel.FontSize = 12; zoomLabel.TextAlignment = TextAlignment.Center;
            zoomLabel.VerticalAlignment = VerticalAlignment.Center; zoomLabel.IsHitTestVisible = false; center.Children.Add(zoomLabel);
            AddSvgIconButton(center, "放大", T("ZoomIn"), (s, e) => SetZoom(zoom * 1.15));
            AddSvgIconButton(center, "适应屏幕", T("FitToWindow"), (s, e) => FitImage());
            compactActualButton = AddSvgIconButton(center, "1：1", T("ActualSize"), (s, e) => ActualSize());
            AddSvgIconButton(right, "保存", T("Save"), (s, e) => SaveCurrent());
            AddSvgIconButton(right, "打印", T("Print"), (s, e) => PrintCurrentImage());
            editMenuButton = AddToolbarMenu(right, "Edit");
            exportMenuButton = AddToolbarMenu(right, "Export");
            AddSvgIconButton(right, "截图", T("Screenshot"), (s, e) => CaptureScreenshot());
            moreMenuButton = AddToolbarMenu(right, "More");
            toolbarBorder.SizeChanged += (s, e) => UpdateToolbarDensity();
            UpdateInteractionLanguage();
        }

        private Button AddToolbarMenu(Panel panel, string group)
        {
            var button = new Button { Width = 68, Height = 32, Padding = new Thickness(9, 0, 9, 0), Margin = new Thickness(1, 0, 1, 0),
                Tag = "ToolbarButton", Style = CreateToolbarButtonStyle(), Cursor = Cursors.Hand, FontSize = 12 };
            button.Click += (s, e) => OpenToolbarMenu(button, group);
            panel.Children.Add(button);
            return button;
        }

        private void UpdateToolbarDensity()
        {
            compactToolbar = toolbarBorder.ActualWidth > 0 && toolbarBorder.ActualWidth < 1000;
            compactFolderButton.Visibility = compactToolbar ? Visibility.Collapsed : Visibility.Visible;
            compactActualButton.Visibility = compactToolbar ? Visibility.Collapsed : Visibility.Visible;
        }

        private ContextMenu BuildToolbarMenu(string group)
        {
            var menu = new ContextMenu();
            if (group == "Edit")
            {
                AddMenuItem(menu, T("RotateLeftContext"), "逆时针旋转", "[", (s, e) => RotateLeft());
                AddMenuItem(menu, T("RotateRightContext"), "顺时针旋转", "]", (s, e) => RotateRight());
                var mirrored = AddMenuItem(menu, T("MirrorContext"), "镜像", "M", (s, e) => ToggleMirror());
                mirrored.IsCheckable = true; mirrored.IsChecked = mirrorHorizontal;
                var reset = AddMenuItem(menu, ResetPreviewLabel(), "逆时针旋转", "", (s, e) => ResetPreviewTransform());
                reset.IsEnabled = CanUseDisplayedImage && HasPreviewTransform;
                AddMenuSeparator(menu);
                var delete = AddMenuItem(menu, T("DeleteImage"), "删除", "Delete", (s, e) => DeleteCurrent()); delete.Tag = "DangerMenuItem";
                AddMenuItem(menu, T("UndoDeleteContext"), "逆时针旋转", "Ctrl+Z", (s, e) => UndoPendingDelete());
            }
            else if (group == "Export")
            {
                AddMenuItem(menu, T("SaveContext"), "保存", "Ctrl+S", (s, e) => SaveCurrent());
                AddMenuItem(menu, T("SaveAsContext"), "另存为", "Ctrl+Shift+S", (s, e) => SaveAs());
                AddMenuItem(menu, T("PrintContext"), "打印", "Ctrl+P", (s, e) => PrintCurrentImage());
                AddMenuItem(menu, T("ResizeImage"), "1：1", "", (s, e) => ShowResizeImageWindow());
                AddMenuSeparator(menu);
                AddMenuItem(menu, T("CopyImage"), "复制", CopyImageGesture(), (s, e) => CopyCurrentImage());
                AddMenuItem(menu, T("CopyPathContext"), "复制", "Ctrl+C", (s, e) => CopyPath());
            }
            else
            {
                AddMenuItem(menu, T("OpenFolder"), "打开文件夹", "Ctrl+Shift+O", (s, e) => ChooseFolder());
                AddBrowserMenuItems(menu);
                AddMenuItem(menu, T("ActualContext"), "1：1", "Ctrl+1", (s, e) => ActualSize());
                AddMenuSeparator(menu);
                AddMenuItem(menu, T("ImageOnly"), "纯图片模式", "B", (s, e) => ToggleImageOnlyMode());
                AddMenuItem(menu, T("PinImageContext"), "贴到屏幕", "", (s, e) => PinCurrentImageToScreen());
                var top = AddMenuItem(menu, T("AlwaysOnTopContext"), "置顶", "T", (s, e) => ToggleAlwaysOnTop()); top.IsCheckable = true; top.IsChecked = alwaysOnTop;
                AddMenuItem(menu, fullscreen ? T("ExitFullscreen") : T("Fullscreen"), "全屏", "F11", (s, e) => ToggleFullScreen());
                var canvas = CreateContextMenuItem(InteractionText("画布背景", "Canvas background", "畫布背景"), "", "");
                AddBackgroundChoice(canvas, "Grid", InteractionText("图片区域棋盘格", "Checkerboard behind image", "圖片區域棋盤格"));
                AddBackgroundChoice(canvas, "CanvasGrid", InteractionText("全画布棋盘格", "Full canvas checkerboard", "全畫布棋盤格"));
                AddBackgroundChoice(canvas, "Dark", T("Dark"));
                AddBackgroundChoice(canvas, "White", T("White"));
                menu.Items.Add(canvas);
                var navigation = AddMenuItem(menu, InteractionText("始终显示切图箭头", "Always show navigation arrows", "始終顯示切圖箭頭"), "", "", (s, e) => {
                    alwaysShowNavigation = !alwaysShowNavigation; UpdateNavigationReveal(false); SaveSettings();
                }); navigation.IsCheckable = true; navigation.IsChecked = alwaysShowNavigation;
                AddMenuSeparator(menu);
                var language = CreateContextMenuItem(T("Language"), "切换语言", "");
                AddLanguageSubMenuItem(language, "简体中文", "zh-CN"); AddLanguageSubMenuItem(language, "English", "en-US"); AddLanguageSubMenuItem(language, "繁體中文", "zh-TW"); menu.Items.Add(language);
                AddMenuItem(menu, T("Settings"), "设置", "Ctrl+,", (s, e) => ShowSettingsWindow());
                AddMenuItem(menu, updates != null && updates.Status == UpdateStatus.Ready ? UpdateText("重启更新…", "Restart to update…", "重新啟動更新…") :
                    UpdateText("软件更新…", "Software update…", "軟體更新…"), "", "", (s, e) => ShowUpdateWindow());
                AddMenuItem(menu, InteractionText("快捷键与操作", "Keyboard shortcuts", "快捷鍵與操作"), "", "F1", (s, e) => ShowKeyboardHelp());
            }
            ApplyMenuCommandStates(menu); ApplyMenuTheme(menu);
            return menu;
        }

        private void AddBackgroundChoice(MenuItem parent, string mode, string label)
        {
            var item = AddMenuItem(parent, label, "", "", (s, e) => { backgroundMode = mode; ApplyBackgroundMode(); SaveSettings(); });
            item.IsCheckable = true; item.IsChecked = backgroundMode == mode;
        }

        private void OpenToolbarMenu(Button button, string group)
        {
            var menu = BuildToolbarMenu(group);
            menu.PlacementTarget = button; menu.Placement = PlacementMode.Bottom;
            menu.Opened += (s, e) => Selector.SetIsSelected(button, true);
            menu.Closed += (s, e) =>
            {
                Selector.SetIsSelected(button, false);
                if (IsActive && !windowClosed && Keyboard.FocusedElement == null) button.Focus();
            };
            menu.IsOpen = true;
        }

        private void BuildStatusAndFeedback()
        {
            statusBorder.BorderThickness = new Thickness(0, 1, 0, 0);
            statusBorder.Padding = new Thickness(14, 6, 14, 6);
            DockPanel.SetDock(statusBorder, Dock.Bottom); rootPanel.Children.Add(statusBorder);
            var layout = new Grid();
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition());
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            statusBorder.Child = layout;
            statusIndex.Margin = new Thickness(0, 0, 12, 0); layout.Children.Add(statusIndex);
            statusFile.TextTrimming = TextTrimming.CharacterEllipsis; statusFile.Margin = new Thickness(0, 0, 12, 0);
            Grid.SetColumn(statusFile, 1); layout.Children.Add(statusFile);
            Grid.SetColumn(statusDetails, 3); layout.Children.Add(statusDetails);
            foreach (var text in new[] { statusIndex, statusFile, statusDetails }) { text.FontSize = 12; text.VerticalAlignment = VerticalAlignment.Center; }
            resetPreviewButton = new Button { Padding = new Thickness(7, 0, 7, 0), Height = 24, Margin = new Thickness(0, -2, 12, -2), Style = CreateToolbarButtonStyle(), FontSize = 11 };
            resetPreviewButton.Click += (s, e) => ResetPreviewTransform(); Grid.SetColumn(resetPreviewButton, 2); layout.Children.Add(resetPreviewButton);
            statusText.TextWrapping = TextWrapping.Wrap; statusText.FontSize = 12; statusText.MaxWidth = 520;
            feedbackBorder.Child = statusText; feedbackBorder.Padding = new Thickness(14, 9, 14, 9);
            feedbackBorder.CornerRadius = new CornerRadius(8); feedbackBorder.BorderThickness = new Thickness(1);
            feedbackBorder.HorizontalAlignment = HorizontalAlignment.Center; feedbackBorder.VerticalAlignment = VerticalAlignment.Bottom;
            feedbackBorder.Margin = new Thickness(16, 0, 16, 20); feedbackBorder.IsHitTestVisible = false; feedbackBorder.Visibility = Visibility.Collapsed;
            Grid.SetColumn(feedbackBorder, 1); Panel.SetZIndex(feedbackBorder, 22); mainGrid.Children.Add(feedbackBorder);
            feedbackTimer.Interval = TimeSpan.FromSeconds(6);
            feedbackTimer.Tick += (s, e) => { feedbackTimer.Stop(); statusText.Text = ""; };
            feedbackDescriptor = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
            feedbackDescriptor.AddValueChanged(statusText, OnFeedbackChanged);
            Closed += (s, e) => { feedbackTimer.Stop(); feedbackDescriptor.RemoveValueChanged(statusText, OnFeedbackChanged); };
            UpdateStatusText();
            RefreshUpdateNotice();
        }

        private void OnFeedbackChanged(object sender, EventArgs args)
        {
            feedbackTimer.Stop();
            feedbackBorder.Visibility = string.IsNullOrWhiteSpace(statusText.Text) ? Visibility.Collapsed : Visibility.Visible;
            if (feedbackBorder.Visibility == Visibility.Visible) feedbackTimer.Start();
        }

        private bool HasPreviewTransform { get { return mirrorHorizontal || Math.Abs(rotate.Angle % 360) > 0.01; } }
        private string ResetPreviewLabel() { return InteractionText("还原预览", "Reset preview", "還原預覽"); }
        private void ResetPreviewTransform()
        {
            if (!CanUseDisplayedImage) return;
            rotate.Angle = 0; mirrorHorizontal = false; mirror.ScaleX = 1; UpdateMirrorButtonState();
            if (fitToWindow) FitImage(); else RefreshTransform();
        }

        private void UpdateInteractionLanguage()
        {
            if (editMenuButton == null) return;
            editMenuButton.Content = InteractionText("编辑", "Edit", "編輯") + " ▾";
            exportMenuButton.Content = InteractionText("导出", "Export", "匯出") + " ▾";
            moreMenuButton.Content = InteractionText("更多", "More", "更多") + " ▾";
            foreach (var button in new[] { editMenuButton, exportMenuButton, moreMenuButton })
            {
                System.Windows.Automation.AutomationProperties.SetName(button, button.Content.ToString());
            }
            UpdateStatusText();
        }

        private void UpdateInteractionTheme()
        {
            RefreshUpdateNotice();
            zoomLabel.Foreground = ThemeBrush("Text"); statusFile.Foreground = ThemeBrush("Text");
            statusIndex.Foreground = statusDetails.Foreground = ThemeBrush("MutedText"); statusText.Foreground = ThemeBrush("Text");
            feedbackBorder.Background = ThemeBrush("MenuSurface"); feedbackBorder.BorderBrush = ThemeBrush("MenuBorder");
            if (resetPreviewButton != null) resetPreviewButton.Style = CreateToolbarButtonStyle();
        }

        private void InitializeImageMat()
        {
            imageMat.HorizontalAlignment = HorizontalAlignment.Center; imageMat.VerticalAlignment = VerticalAlignment.Center;
            imageMat.LayoutTransform = imageLayoutTransform; imageMat.RenderTransform = translate;
            imageMat.RenderTransformOrigin = new Point(0.5, 0.5); imageMat.IsHitTestVisible = false;
            imageMat.SetBinding(WidthProperty, new Binding("Width") { Source = image }); imageMat.SetBinding(HeightProperty, new Binding("Height") { Source = image });
            Panel.SetZIndex(imageMat, 0); imageHost.Children.Add(imageMat);
            mainGrid.PreviewMouseMove += (s, e) => {
                var point = e.GetPosition(viewer);
                UpdateNavigationReveal(point.Y >= 0 && point.Y <= viewer.ActualHeight && point.X >= 0 && point.X <= viewer.ActualWidth &&
                    (point.X < 96 || point.X > viewer.ActualWidth - 96));
            };
            mainGrid.MouseLeave += (s, e) => UpdateNavigationReveal(false);
            viewer.Focusable = true;
            viewer.IsTabStop = false;
            viewer.PreviewMouseDown += (s, e) => { if (!IsControlFocusOwner(e.OriginalSource as DependencyObject, Key.Enter, ModifierKeys.None)) Keyboard.Focus(viewer); };
            UpdateNavigationReveal(false);
        }

        private void UpdateNavigationReveal(bool nearEdge)
        {
            var show = alwaysShowNavigation || nearEdge;
            foreach (var button in new[] { previousImageOverlayButton, nextImageOverlayButton })
                if (button != null) { button.Opacity = show ? 1 : 0; button.IsHitTestVisible = show; }
        }

        private string CopyImageGesture() { return IsScreenshotHotkey(Key.C, ModifierKeys.Control | ModifierKeys.Alt) ? "" : "Ctrl+Alt+C"; }

        // Let editable fields, lists and menus own their keys. Buttons keep native Enter/Space activation.
        private static bool IsControlFocusOwner(DependencyObject current, Key key, ModifierKeys modifiers)
        {
            while (current != null)
            {
                if (current is TextBoxBase || current is PasswordBox || current is Selector || current is Slider || current is MenuBase || current is MenuItem) return true;
                if (current is ButtonBase && (key == Key.Enter || key == Key.Space || key == Key.Tab ||
                    key == Key.Left || key == Key.Right || key == Key.Up || key == Key.Down || key == Key.Home || key == Key.End)) return true;
                var content = current as FrameworkContentElement;
                current = content != null ? content.Parent : current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
            }
            return false;
        }

        private void ShowKeyboardHelp()
        {
            var dialog = new Window { Title = InteractionText("快捷键与操作", "Keyboard shortcuts", "快捷鍵與操作"), Owner = this, Width = 560, Height = 540,
                MinWidth = 440, MinHeight = 360, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            ViewerUiTheme.Apply(dialog, IsLightTheme()); dialog.SourceInitialized += (s, e) => ApplyWindowChrome(dialog);
            var root = new DockPanel { Margin = new Thickness(24) }; dialog.Content = root;
            var close = new Button { Content = T("Close"), IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 90, Margin = new Thickness(0, 16, 0, 0) };
            close.Click += (s, e) => dialog.Close(); DockPanel.SetDock(close, Dock.Bottom); root.Children.Add(close);
            var lines = new StackPanel(); root.Children.Add(new ScrollViewer { Content = lines, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var entries = new[] {
                "Ctrl+O  /  Ctrl+Shift+O|" + T("OpenImage") + " / " + T("OpenFolder"),
                "Ctrl+F / Ctrl+D|" + InteractionText("搜索当前目录 / 双图对比", "Search this folder / Compare images", "搜尋目前資料夾 / 雙圖比較"),
                "← / →   PageUp / PageDown|" + T("PreviousImage") + " / " + T("NextImage"),
                "+ / −   Ctrl+0 / Ctrl+1|" + T("ZoomIn") + " / " + T("FitContext") + " / 100%",
                "[ / ]   M|" + T("RotateLeftContext") + " / " + T("RotateRightContext") + " / " + T("MirrorContext"),
                "Ctrl+S / Ctrl+Shift+S / Ctrl+P|" + T("SaveContext") + " / " + T("SaveAsContext") + " / " + T("PrintContext"),
                "Ctrl+C|" + T("CopyPathContext"), CopyImageGesture() + "|" + T("CopyImage"),
                FormatScreenshotHotkey() + "|" + T("ScreenshotContext"), "L / B / T / F11|" + T("ShowImageList") + " / " + T("ImageOnly") + " / " + T("AlwaysOnTopContext") + " / " + T("Fullscreen"),
                "Delete / Ctrl+Z|" + T("DeleteImage") + " / " + T("UndoDeleteContext"),
                "F5 / Ctrl+,|" + InteractionText("刷新目录 / 设置", "Refresh folder / Settings", "重新整理目錄 / 設定"),
                (slideshowHotkeyEnabled ? slideshowHotkey : "—") + "|" + SlideshowToolTip() };
            foreach (var entry in entries) { var parts = entry.Split('|'); lines.Children.Add(new TextBlock { Text = parts[0], Foreground = ThemeBrush("Accent"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 3) }); lines.Children.Add(new TextBlock { Text = parts[1], TextWrapping = TextWrapping.Wrap }); }
            lines.Children.Add(new TextBlock { Text = InteractionText("文本框、列表和菜单保留各自的按键操作；Tab 移动焦点，Enter / 空格激活按钮。", "Text fields, lists and menus keep their own keys. Tab moves focus; Enter / Space activates buttons.", "文字框、清單和選單保留各自的按鍵操作；Tab 移動焦點，Enter / 空格啟用按鈕。"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 18, 0, 0), Foreground = ThemeBrush("MutedText") });
            dialog.ShowDialog();
        }
    }
}
