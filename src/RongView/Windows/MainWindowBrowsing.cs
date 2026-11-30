using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace RongView
{
    public partial class MainWindow
    {
        private BrowseState browseState;
        private readonly ThumbnailCache thumbnails = new ThumbnailCache();
        private readonly TextBox searchBox = new TextBox();
        private readonly TextBlock searchHint = new TextBlock(), searchCount = new TextBlock(), noSearchResults = new TextBlock(), referenceLabel = new TextBlock();
        private readonly DispatcherTimer searchTimer = new DispatcherTimer(), browseSaveTimer = new DispatcherTimer();
        private readonly GridSplitter sidebarSplitter = new GridSplitter();
        private Button thumbnailsButton, namesButton, referenceButton, compareButton, clearReferenceButton, infoDisclosureButton, clearSearchButton;
        private ScrollViewer browserInfo;
        private List<BrowseItem> browseItems = new List<BrowseItem>();
        private CancellationTokenSource searchCancellation;
        private int searchVersion, browserOpenVersion;
        private bool syncingBrowseSelection, searchPending, selectAfterSearch, browserMemoryReady;
        private string referencePath;
        private string BrowseStatePath { get { return Path.Combine(RongViewDiagnostics.AppDataFolder, "browse-state.xml"); } }
        private bool HasSearch { get { return !string.IsNullOrWhiteSpace(searchBox.Text); } }
        private int NavigationCount { get { return HasSearch ? browseItems.Count : files.Count; } }
        private bool CanBrowseImages { get { return !searchPending && (NavigationCount > 1 || (HasSearch && NavigationCount == 1 && !string.Equals(browseItems[0].Path, imagePath, StringComparison.OrdinalIgnoreCase))); } }

        private void BuildBrowserSearch(DockPanel sideDock)
        {
            var controls = new StackPanel { Margin = new Thickness(10, 0, 10, 8) };
            DockPanel.SetDock(controls, Dock.Top); sideDock.Children.Add(controls);
            var searchRow = new Grid(); searchRow.ColumnDefinitions.Add(new ColumnDefinition()); searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            searchBox.Height = 32; searchBox.Padding = new Thickness(8, 4, 8, 4); searchBox.Style = CreateSettingsTextBoxStyle();
            searchBox.ToolTip = InteractionText("按文件名搜索当前目录；空格分隔多个关键词", "Search filenames in this folder; separate words with spaces", "依檔名搜尋目前資料夾；空格分隔多個關鍵字");
            System.Windows.Automation.AutomationProperties.SetName(searchBox, InteractionText("搜索文件名", "Search filenames", "搜尋檔名"));
            searchRow.Children.Add(searchBox);
            searchHint.Margin = new Thickness(9, 0, 0, 0); searchHint.VerticalAlignment = VerticalAlignment.Center; searchHint.FontSize = 12; searchHint.IsHitTestVisible = false;
            searchRow.Children.Add(searchHint);
            clearSearchButton = new Button { Content = "×", Width = 26, Height = 30, Style = CreateToolbarButtonStyle() };
            Grid.SetColumn(clearSearchButton, 1);
            searchRow.Children.Add(clearSearchButton);
            clearSearchButton.Click += (s, e) => { searchBox.Clear(); searchBox.Focus(); };
            controls.Children.Add(searchRow);
            var modes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 7, 0, 0) };
            thumbnailsButton = BrowserButton("", (s, e) => SetThumbnailMode(true));
            namesButton = BrowserButton("", (s, e) => SetThumbnailMode(false));
            modes.Children.Add(thumbnailsButton); modes.Children.Add(namesButton); controls.Children.Add(modes);
            searchCount.FontSize = 11; searchCount.Margin = new Thickness(2, 5, 0, 0); controls.Children.Add(searchCount);
            searchTimer.Interval = TimeSpan.FromMilliseconds(160);
            searchTimer.Tick += (s, e) => { searchTimer.Stop(); ApplyBrowserSearch(); };
            searchBox.TextChanged += (s, e) =>
            {
                searchHint.Visibility = searchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                searchPending = true; searchVersion++;
                if (searchCancellation != null) searchCancellation.Cancel();
                StopSlideshow(); searchTimer.Stop(); searchTimer.Start(); UpdateBrowserCounts(); UpdateImageNavigationVisibility();
            };
            searchBox.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { searchBox.Clear(); e.Handled = true; }
                else if (e.Key == Key.Enter || e.Key == Key.Down)
                {
                    if (searchPending) { selectAfterSearch = true; searchTimer.Stop(); ApplyBrowserSearch(); }
                    else SelectFirstSearchResult();
                    e.Handled = true;
                }
            };
        }

        private Button BrowserButton(string text, RoutedEventHandler action)
        {
            var button = new Button { Content = text, Style = CreateToolbarButtonStyle(), Height = 29, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(0, 0, 4, 0), FontSize = 12 };
            button.Click += action; return button;
        }

        private void BuildBrowserFooter(DockPanel sideDock)
        {
            var footer = new StackPanel { Margin = new Thickness(10, 5, 10, 8) };
            DockPanel.SetDock(footer, Dock.Bottom); sideDock.Children.Add(footer);
            var actions = new WrapPanel();
            referenceButton = BrowserButton("", (s, e) => SetComparisonReference(imagePath));
            compareButton = BrowserButton("", (s, e) => OpenComparison());
            actions.Children.Add(referenceButton); actions.Children.Add(compareButton); footer.Children.Add(actions);
            var referenceRow = new DockPanel { Margin = new Thickness(2, 3, 0, 3) };
            clearReferenceButton = BrowserButton("×", (s, e) => { referencePath = null; UpdateBrowserCommands(); });
            clearReferenceButton.Width = 24; clearReferenceButton.ToolTip = InteractionText("清除参考图", "Clear reference", "清除參考圖");
            DockPanel.SetDock(clearReferenceButton, Dock.Right); referenceRow.Children.Add(clearReferenceButton);
            referenceLabel.TextTrimming = TextTrimming.CharacterEllipsis; referenceLabel.FontSize = 11; referenceLabel.VerticalAlignment = VerticalAlignment.Center;
            referenceRow.Children.Add(referenceLabel); footer.Children.Add(referenceRow);
            infoDisclosureButton = BrowserButton("", (s, e) => { browserInfo.Visibility = browserInfo.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; });
            infoDisclosureButton.HorizontalAlignment = HorizontalAlignment.Left; footer.Children.Add(infoDisclosureButton);
            infoText.Padding = new Thickness(2, 6, 2, 3); infoText.FontSize = 11; infoText.LineHeight = 17;
            browserInfo = new ScrollViewer { Content = infoText, MaxHeight = 130, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
            footer.Children.Add(browserInfo);
        }

        private void ConfigureBrowserList(DockPanel sideDock)
        {
            fileList.ItemTemplate = CreateBrowserItemTemplate();
            ScrollViewer.SetHorizontalScrollBarVisibility(fileList, ScrollBarVisibility.Disabled);
            var listHost = new Grid(); listHost.Children.Add(fileList); sideDock.Children.Add(listHost);
            noSearchResults.Margin = new Thickness(20); noSearchResults.TextWrapping = TextWrapping.Wrap;
            noSearchResults.TextAlignment = TextAlignment.Center; noSearchResults.VerticalAlignment = VerticalAlignment.Center;
            noSearchResults.Visibility = Visibility.Collapsed; noSearchResults.IsHitTestVisible = false; listHost.Children.Add(noSearchResults);
            sidebarSplitter.Width = 5; sidebarSplitter.HorizontalAlignment = HorizontalAlignment.Right; sidebarSplitter.VerticalAlignment = VerticalAlignment.Stretch;
            sidebarSplitter.ResizeDirection = GridResizeDirection.Columns; sidebarSplitter.ResizeBehavior = GridResizeBehavior.CurrentAndNext;
            sidebarSplitter.Background = Brushes.Transparent; sidebarSplitter.ShowsPreview = true; sidebarSplitter.Focusable = false;
            sidebarSplitter.Visibility = Visibility.Collapsed; Grid.SetColumn(sidebarSplitter, 0); Panel.SetZIndex(sidebarSplitter, 30); mainGrid.Children.Add(sidebarSplitter);
            sidebarSplitter.DragCompleted += (s, e) => { browseState.SidebarWidth = Math.Max(220, Math.Min(480, sidebarColumn.ActualWidth)); sidebarColumn.Width = new GridLength(browseState.SidebarWidth); QueueBrowseSave(); };
        }

        private DataTemplate CreateBrowserItemTemplate()
        {
            var row = new FrameworkElementFactory(typeof(DockPanel));
            row.SetValue(FrameworkElement.HeightProperty, browseState.Thumbnails ? 64.0 : 25.0);
            row.SetBinding(FrameworkElement.ToolTipProperty, new Binding("Path"));
            if (browseState.Thumbnails)
            {
                var frame = new FrameworkElementFactory(typeof(Border));
                frame.SetValue(FrameworkElement.WidthProperty, 76.0); frame.SetValue(FrameworkElement.HeightProperty, 56.0);
                frame.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0)); frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
                frame.SetValue(Border.BackgroundProperty, ThemeBrush("SurfaceAlt")); frame.SetValue(Border.BorderBrushProperty, ThemeBrush("Border")); frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
                frame.SetValue(DockPanel.DockProperty, Dock.Left);
                var content = new FrameworkElementFactory(typeof(Grid));
                var extension = new FrameworkElementFactory(typeof(TextBlock)); extension.SetBinding(TextBlock.TextProperty, new Binding("Extension"));
                var placeholderStyle = new Style(typeof(TextBlock));
                placeholderStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
                var empty = new DataTrigger { Binding = new Binding("Source") { ElementName = "BrowserThumbnail" }, Value = null };
                empty.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible)); placeholderStyle.Triggers.Add(empty);
                extension.SetValue(FrameworkElement.StyleProperty, placeholderStyle);
                extension.SetValue(TextBlock.ForegroundProperty, ThemeBrush("MutedText")); extension.SetValue(TextBlock.FontSizeProperty, 10.0);
                extension.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center); extension.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                content.AppendChild(extension);
                var thumbnail = new FrameworkElementFactory(typeof(ThumbnailView)); thumbnail.SetValue(ThumbnailView.CacheProperty, thumbnails);
                thumbnail.Name = "BrowserThumbnail";
                thumbnail.SetValue(Image.StretchProperty, Stretch.Uniform); thumbnail.SetValue(FrameworkElement.MarginProperty, new Thickness(2)); thumbnail.SetValue(UIElement.IsHitTestVisibleProperty, false);
                content.AppendChild(thumbnail); frame.AppendChild(content); row.AppendChild(frame);
            }
            var label = new FrameworkElementFactory(typeof(TextBlock)); label.SetBinding(TextBlock.TextProperty, new Binding("Name"));
            label.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis); label.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            label.SetValue(TextBlock.FontSizeProperty, 12.0); row.AppendChild(label);
            return new DataTemplate { VisualTree = row };
        }

        private void SetThumbnailMode(bool enabled)
        {
            browseState.Thumbnails = enabled; fileList.ItemTemplate = CreateBrowserItemTemplate(); UpdateBrowserTheme(); QueueBrowseSave();
        }

        private async void ApplyBrowserSearch()
        {
            var version = ++searchVersion;
            var old = searchCancellation; if (old != null) old.Cancel();
            var owner = new CancellationTokenSource(); searchCancellation = owner; var token = owner.Token;
            var snapshot = files.ToArray(); var query = searchBox.Text; searchPending = true; UpdateBrowserCounts();
            try
            {
                var results = await Task.Run(() => BrowseItem.Filter(snapshot, query, token), token);
                if (windowClosed || token.IsCancellationRequested || version != searchVersion) return;
                browseItems = results; searchPending = false;
                syncingBrowseSelection = true;
                try { fileList.ItemsSource = sidebarVisible ? browseItems : null; fileListPopulated = sidebarVisible; SyncBrowserSelection(true); }
                finally { syncingBrowseSelection = false; }
                UpdateBrowserCounts(); UpdateCommandStates(); UpdateImageNavigationVisibility(); UpdateStatusText();
                if (selectAfterSearch) { selectAfterSearch = false; SelectFirstSearchResult(); }
            }
            catch (OperationCanceledException) { }
            finally { if (ReferenceEquals(searchCancellation, owner)) searchCancellation = null; owner.Dispose(); }
        }

        private void PopulateBrowserList()
        {
            // Empty queries can update synchronously without a decoder or file-system call.
            if (HasSearch) { searchTimer.Stop(); ApplyBrowserSearch(); return; }
            if (searchCancellation != null) searchCancellation.Cancel(); searchVersion++; searchPending = false;
            browseItems = BrowseItem.Filter(files, "", CancellationToken.None);
            syncingBrowseSelection = true;
            try { fileList.ItemsSource = sidebarVisible ? browseItems : null; fileListPopulated = sidebarVisible; SyncBrowserSelection(true); }
            finally { syncingBrowseSelection = false; }
            UpdateBrowserCounts(); UpdateCommandStates();
            if (selectAfterSearch) { selectAfterSearch = false; SelectFirstSearchResult(); }
        }

        private void ClearBrowserList()
        {
            searchTimer.Stop(); searchVersion++; if (searchCancellation != null) searchCancellation.Cancel();
            searchPending = false; browseItems.Clear(); fileList.ItemsSource = null; fileListPopulated = false; UpdateBrowserCounts();
        }

        private void OnBrowserSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingBrowseSelection) return;
            var item = fileList.SelectedItem as BrowseItem;
            if (item == null) return;
            var index = files.FindIndex(path => string.Equals(path, item.Path, StringComparison.OrdinalIgnoreCase));
            if (index >= 0 && index != currentIndex) ShowImage(index);
        }

        private void SyncBrowserSelection(bool scroll)
        {
            if (!fileListPopulated) return;
            var previous = syncingBrowseSelection; syncingBrowseSelection = true;
            try
            {
                var item = browseItems.FirstOrDefault(row => string.Equals(row.Path, imagePath, StringComparison.OrdinalIgnoreCase));
                fileList.SelectedItem = item;
                if (scroll && sidebarVisible && item != null) fileList.ScrollIntoView(item);
            }
            finally { syncingBrowseSelection = previous; }
        }

        private void SelectFirstSearchResult()
        {
            if (browseItems.Count == 0) return;
            fileList.SelectedItem = browseItems[0]; fileList.ScrollIntoView(browseItems[0]); fileList.Focus();
            var container = fileList.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem; if (container != null) container.Focus();
        }

        private void FocusBrowserSearch()
        {
            if (imageOnlyMode) ToggleImageOnlyMode(); if (fullscreen) ToggleFullScreen();
            if (!sidebarVisible) ToggleSidebar(); searchBox.Focus(); searchBox.SelectAll();
        }

        private int RelativeBrowseIndex(int direction)
        {
            if (!HasSearch) return files.Count == 0 ? -1 : (currentIndex + direction + files.Count) % files.Count;
            if (searchPending || browseItems.Count == 0) return -1;
            var position = browseItems.FindIndex(item => string.Equals(item.Path, imagePath, StringComparison.OrdinalIgnoreCase));
            if (position < 0) position = direction > 0 ? 0 : browseItems.Count - 1;
            else position = (position + direction + browseItems.Count) % browseItems.Count;
            var selected = browseItems[position].Path; return files.FindIndex(path => string.Equals(path, selected, StringComparison.OrdinalIgnoreCase));
        }

        private void BrowseBoundary(bool last)
        {
            if (!HasSearch) { ShowImage(last ? files.Count - 1 : 0); return; }
            if (searchPending || browseItems.Count == 0) return;
            var item = browseItems[last ? browseItems.Count - 1 : 0]; ShowImage(files.FindIndex(path => string.Equals(path, item.Path, StringComparison.OrdinalIgnoreCase)));
        }

        private string BrowsePositionLabel()
        {
            if (!HasSearch) return files.Count > 0 && currentIndex >= 0 ? (currentIndex + 1) + " / " + files.Count : "";
            var index = browseItems.FindIndex(row => string.Equals(row.Path, imagePath, StringComparison.OrdinalIgnoreCase));
            return (index < 0 ? "—" : (index + 1).ToString()) + " / " + browseItems.Count;
        }

        private void UpdateBrowserCounts()
        {
            searchCount.Text = searchPending ? InteractionText("正在筛选…", "Filtering…", "正在篩選…") :
                HasSearch ? string.Format(InteractionText("{0} / {1} 张 · 当前目录", "{0} / {1} images · current folder", "{0} / {1} 張 · 目前資料夾"), browseItems.Count, files.Count) :
                string.Format(InteractionText("{0} 张图片", "{0} images", "{0} 張圖片"), files.Count);
            noSearchResults.Text = InteractionText("没有匹配的图片\n尝试其他文件名，或清除搜索。", "No matching images\nTry another filename or clear the search.", "沒有符合的圖片\n嘗試其他檔名，或清除搜尋。");
            noSearchResults.Visibility = HasSearch && !searchPending && browseItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateBrowserTheme()
        {
            if (thumbnailsButton == null) return;
            searchBox.Style = CreateSettingsTextBoxStyle(); searchHint.Foreground = searchCount.Foreground = noSearchResults.Foreground = referenceLabel.Foreground = ThemeBrush("MutedText");
            foreach (var button in new[] { thumbnailsButton, namesButton, referenceButton, compareButton, clearReferenceButton, infoDisclosureButton, clearSearchButton }) if (button != null) button.Style = CreateToolbarButtonStyle();
            thumbnailsButton.Background = browseState.Thumbnails ? ThemeBrush("Selection") : Brushes.Transparent;
            namesButton.Background = !browseState.Thumbnails ? ThemeBrush("Selection") : Brushes.Transparent;
            fileList.ItemTemplate = CreateBrowserItemTemplate();
        }

        private void UpdateBrowserLanguage()
        {
            if (thumbnailsButton == null) return;
            searchHint.Text = InteractionText("搜索文件名 (Ctrl+F)", "Search filenames (Ctrl+F)", "搜尋檔名 (Ctrl+F)");
            clearSearchButton.ToolTip = InteractionText("清除搜索", "Clear search", "清除搜尋");
            System.Windows.Automation.AutomationProperties.SetName(clearSearchButton, (string)clearSearchButton.ToolTip);
            searchBox.ToolTip = InteractionText("按文件名搜索当前目录；空格分隔多个关键词", "Search filenames in this folder; separate words with spaces", "依檔名搜尋目前資料夾；空格分隔多個關鍵字");
            System.Windows.Automation.AutomationProperties.SetName(searchBox, InteractionText("搜索文件名", "Search filenames", "搜尋檔名"));
            thumbnailsButton.Content = InteractionText("缩略图", "Thumbnails", "縮圖"); namesButton.Content = InteractionText("列表", "List", "清單");
            referenceButton.Content = InteractionText("设为参考 A", "Set reference A", "設為參考 A"); compareButton.Content = InteractionText("双图对比", "Compare", "雙圖比較");
            infoDisclosureButton.Content = InteractionText("图片信息 ▾", "Image details ▾", "圖片資訊 ▾");
            UpdateBrowserCounts(); UpdateBrowserCommands();
        }

        private void UpdateBrowserCommands()
        {
            if (referenceButton == null) return;
            referenceButton.IsEnabled = compareButton.IsEnabled = CanUseDisplayedImage;
            referenceLabel.Text = string.IsNullOrEmpty(referencePath) ? InteractionText("选一张参考图，再浏览候选图", "Set a reference, then browse candidates", "選一張參考圖，再瀏覽候選圖") : "A · " + Path.GetFileName(referencePath);
            referenceLabel.ToolTip = referencePath; clearReferenceButton.Visibility = string.IsNullOrEmpty(referencePath) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void SetComparisonReference(string path)
        {
            if (string.IsNullOrEmpty(path)) return; referencePath = path; UpdateBrowserCommands();
            statusText.Text = InteractionText("参考图 A：", "Reference A: ", "參考圖 A：") + Path.GetFileName(path);
        }

        private void OpenComparison()
        {
            if (!CanUseDisplayedImage) return;
            var candidates = HasSearch ? browseItems.Select(row => row.Path).ToList() : files.ToList();
            var left = string.IsNullOrEmpty(referencePath) ? imagePath : referencePath;
            var right = !string.Equals(left, imagePath, StringComparison.OrdinalIgnoreCase) ? imagePath : candidates.FirstOrDefault(path => !string.Equals(path, left, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrEmpty(right))
            {
                var picker = new Forms.OpenFileDialog { Title = InteractionText("选择对比图 B", "Choose image B", "選擇比較圖 B"), InitialDirectory = currentFolderPath, Filter = "Images|*.jpg;*.jpeg;*.png;*.svg;*.gif;*.bmp;*.webp;*.tif;*.tiff;*.psd;*.psb;*.heic;*.avif|All files|*.*" };
                if (picker.ShowDialog() != Forms.DialogResult.OK) return; right = picker.FileName;
            }
            StopSlideshow();
            var comparison = new ComparisonWindow(left, right, candidates, IsLightTheme(), currentLanguage) { Owner = this };
            comparison.Show();
        }

        private void BeginBrowserFolder(string folder)
        {
            browserOpenVersion++; selectAfterSearch = false;
            if (!string.Equals(currentFolderPath, folder, StringComparison.OrdinalIgnoreCase)) { searchBox.Clear(); thumbnails.Clear(); }
        }

        private void InitializeBrowserMemory()
        {
            if (browseState.Exists)
            {
                Width = browseState.Width; Height = browseState.Height;
                if (!double.IsNaN(browseState.Left) && !double.IsNaN(browseState.Top)) { WindowStartupLocation = WindowStartupLocation.Manual; Left = browseState.Left; Top = browseState.Top; }
                if (sidebarVisible != browseState.Sidebar) ToggleSidebar();
                if (browseState.Maximized) WindowState = WindowState.Maximized;
            }
            browseSaveTimer.Interval = TimeSpan.FromMilliseconds(750);
            browseSaveTimer.Tick += (s, e) => { browseSaveTimer.Stop(); SaveBrowserMemory(); };
            LocationChanged += (s, e) => CaptureBrowserLayout(); SizeChanged += (s, e) => CaptureBrowserLayout();
            Loaded += (s, e) => { RepairBrowserPlacement(); browserMemoryReady = true; CaptureBrowserLayout(); };
            Closed += (s, e) => { searchTimer.Stop(); browseSaveTimer.Stop(); if (searchCancellation != null) searchCancellation.Cancel(); thumbnails.Clear(); };
            UpdateBrowserLanguage(); UpdateBrowserTheme();
        }

        private void RepairBrowserPlacement()
        {
            NativeMethods.NativeRect bounds;
            var visible = NativeMethods.TryGetWindowRect(new WindowInteropHelper(this).Handle, out bounds) && Forms.Screen.AllScreens.Any(screen => {
                var area = screen.WorkingArea;
                return Math.Min(bounds.Right, area.Right) - Math.Max(bounds.Left, area.Left) >= 80 && Math.Min(bounds.Bottom, area.Bottom) - Math.Max(bounds.Top, area.Top) >= 80;
            });
            if (visible) return;
            var areaDip = SystemParameters.WorkArea;
            var restored = BrowseStateStore.ClampToWorkArea(new Rect(areaDip.Left, areaDip.Top, Width, Height), areaDip);
            WindowState = WindowState.Normal; Left = restored.Left; Top = restored.Top; Width = Math.Max(MinWidth, restored.Width); Height = Math.Max(MinHeight, restored.Height);
        }

        private void CaptureBrowserLayout()
        {
            if (!browserMemoryReady || fullscreen || imageOnlyMode || WindowState == WindowState.Minimized) return;
            browseState.Maximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal) { browseState.Left = Left; browseState.Top = Top; browseState.Width = Width; browseState.Height = Height; }
            QueueBrowseSave();
        }

        private void QueueBrowseSave() { if (!browserMemoryReady || windowClosed) return; browseSaveTimer.Stop(); browseSaveTimer.Start(); }
        private void SaveBrowserMemory()
        {
            if (!browserMemoryReady) return;
            browseState.Sidebar = sidebarVisible;
            if (sidebarVisible && !fullscreen && sidebarColumn.ActualWidth >= 220) browseState.SidebarWidth = Math.Min(480, sidebarColumn.ActualWidth);
            BrowseStateStore.Save(BrowseStatePath, browseState);
        }
        private void RecordBrowserLocation()
        {
            if (string.IsNullOrEmpty(imagePath)) return;
            browseState.Record(Path.GetDirectoryName(imagePath), imagePath, folderSortMode); QueueBrowseSave();
        }
        private void SetRememberBrowsing(bool remember)
        {
            browseState.Remember = remember;
            if (!remember) browseState.Recent.Clear(); else RecordBrowserLocation();
            SaveBrowserMemory();
        }
        private void ClearBrowserHistory() { browseState.Recent.Clear(); SaveBrowserMemory(); statusText.Text = InteractionText("浏览记录已清空。", "Browsing history cleared.", "瀏覽記錄已清空。"); }

        private async void OpenRecentLocation(RecentLocation location)
        {
            var version = ++browserOpenVersion;
            var check = Task.Run(() => new[] { Directory.Exists(location.Folder), !string.IsNullOrEmpty(location.Image) && File.Exists(location.Image) });
            var completed = await Task.WhenAny(check, Task.Delay(3000));
            if (windowClosed || version != browserOpenVersion) return;
            if (completed != check || !(await check)[0]) { statusText.Text = InteractionText("上次位置暂不可用，可从最近浏览重试。", "This location is unavailable. Retry from Recent folders.", "上次位置暫時無法使用，可從最近瀏覽重試。"); return; }
            folderSortMode = location.Sort; UpdateFolderSortBoxSelection();
            LoadFolder(location.Folder, (await check)[1] && IsImageFile(location.Image) ? location.Image : null);
        }

        private void RestoreBrowserSession()
        {
            if (browseState.Remember && browseState.Recent.Count > 0 && folderScanVersion == 0 && string.IsNullOrEmpty(imagePath)) OpenRecentLocation(browseState.Recent[0]);
        }

        private void AddBrowserMenuItems(ContextMenu menu)
        {
            AddMenuItem(menu, InteractionText("搜索当前目录", "Search this folder", "搜尋目前資料夾"), "列表侧边栏", "Ctrl+F", (s, e) => FocusBrowserSearch());
            var compare = AddMenuItem(menu, InteractionText("双图对比", "Compare images", "雙圖比較"), "", "Ctrl+D", (s, e) => OpenComparison()); compare.IsEnabled = CanUseDisplayedImage;
            var recent = CreateContextMenuItem(InteractionText("最近浏览", "Recent folders", "最近瀏覽"), "打开文件夹", "");
            foreach (var location in browseState.Recent.ToArray())
            {
                var saved = location; var item = AddMenuItem(recent, location.Folder, "", "", (s, e) => OpenRecentLocation(saved)); item.ToolTip = location.Image;
            }
            recent.IsEnabled = recent.Items.Count > 0; menu.Items.Add(recent);
            var remember = AddMenuItem(menu, InteractionText("记忆浏览位置", "Remember browsing location", "記憶瀏覽位置"), "", "", (s, e) => SetRememberBrowsing(!browseState.Remember)); remember.IsCheckable = true; remember.IsChecked = browseState.Remember;
            var clear = AddMenuItem(menu, InteractionText("清空浏览记录", "Clear browsing history", "清空瀏覽記錄"), "", "", (s, e) => ClearBrowserHistory()); clear.IsEnabled = browseState.Recent.Count > 0;
            AddMenuSeparator(menu);
        }
    }
}
