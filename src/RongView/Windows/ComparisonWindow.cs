using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace RongView
{
    internal sealed class ComparisonWindow : Window
    {
        private readonly ComparisonPane leftPane, rightPane;
        private readonly List<string> candidates;
        private readonly Button previous, next, synchronize;
        private readonly TextBlock candidatePosition = new TextBlock();
        private readonly string language;
        private bool synchronized = true;
        private string L(string cn, string en, string tw) { return language == "en-US" ? en : language == "zh-TW" ? tw : cn; }

        internal ComparisonWindow(string left, string right, IEnumerable<string> paths, bool light, string language)
        {
            this.language = language;
            candidates = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Title = L("双图对比", "Compare images", "雙圖比較");
            Width = Math.Min(1240, SystemParameters.WorkArea.Width - 40); Height = Math.Min(780, SystemParameters.WorkArea.Height - 40);
            MinWidth = 780; MinHeight = 480; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ViewerUiTheme.Apply(this, light); UseLayoutRounding = true;
            var theme = new ViewerUiTheme(light);
            SourceInitialized += (s, e) => NativeMethods.ApplyWindowChrome(new WindowInteropHelper(this).Handle, !light,
                ViewerUiTheme.Hex(light, "Surface"), ViewerUiTheme.Hex(light, "Border"), ViewerUiTheme.Hex(light, "Text"));
            var dock = new DockPanel(); Content = dock;
            var toolbar = new WrapPanel { Orientation = Orientation.Horizontal };
            var toolbarFrame = new Border { Child = toolbar, Padding = new Thickness(12, 8, 12, 8), Background = theme.ThemeBrush("Surface"), BorderBrush = theme.ThemeBrush("Border"), BorderThickness = new Thickness(0, 0, 0, 1) };
            DockPanel.SetDock(toolbarFrame, Dock.Top); dock.Children.Add(toolbarFrame);
            AddButton(toolbar, L("交换 A / B", "Swap A / B", "交換 A / B"), () => Swap());
            AddButton(toolbar, L("适应窗口", "Fit both", "適應視窗"), () => { leftPane.Fit(); rightPane.Fit(); });
            AddButton(toolbar, "100%", () => { leftPane.ActualSize(); rightPane.ActualSize(); });
            synchronize = AddButton(toolbar, "", () => {
                synchronized = !synchronized; UpdateSyncLabel();
                if (synchronized) { leftPane.Fit(); rightPane.Fit(); }
            });
            previous = AddButton(toolbar, "← B", () => NavigateCandidate(-1)); previous.ToolTip = L("上一张候选图", "Previous candidate", "上一張候選圖");
            next = AddButton(toolbar, "B →", () => NavigateCandidate(1)); next.ToolTip = L("下一张候选图", "Next candidate", "下一張候選圖");
            candidatePosition.VerticalAlignment = VerticalAlignment.Center; candidatePosition.Margin = new Thickness(8, 0, 0, 0); candidatePosition.Foreground = theme.ThemeBrush("MutedText"); toolbar.Children.Add(candidatePosition);
            var note = new TextBlock { Text = L("滚轮缩放 · 拖动平移 · 双击适应 · ← / → 切换 B · 静态预览，最长边 4096 像素", "Wheel: zoom · Drag: pan · Double-click: fit · ← / →: change B · Static previews, up to 4096 px", "滾輪縮放 · 拖動平移 · 按兩下適應 · ← / → 切換 B · 靜態預覽，最長邊 4096 像素"),
                FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = theme.ThemeBrush("MutedText"), Margin = new Thickness(14, 8, 14, 8) };
            DockPanel.SetDock(note, Dock.Bottom); dock.Children.Add(note);
            var panes = new Grid(); panes.ColumnDefinitions.Add(new ColumnDefinition()); panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) }); panes.ColumnDefinitions.Add(new ColumnDefinition()); dock.Children.Add(panes);
            leftPane = new ComparisonPane("A", light, language); rightPane = new ComparisonPane("B", light, language);
            panes.Children.Add(leftPane); Grid.SetColumn(rightPane, 2); panes.Children.Add(rightPane);
            var splitter = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, Background = theme.ThemeBrush("Border"), ResizeBehavior = GridResizeBehavior.PreviousAndNext, ResizeDirection = GridResizeDirection.Columns };
            Grid.SetColumn(splitter, 1); panes.Children.Add(splitter);
            leftPane.ChooseRequested += () => ChooseImage(leftPane); rightPane.ChooseRequested += () => ChooseImage(rightPane);
            leftPane.ViewChanged += (pane, factor) => LinkView(pane, factor); rightPane.ViewChanged += (pane, factor) => LinkView(pane, factor);
            leftPane.Activated += pane => SetActive(pane); rightPane.Activated += pane => SetActive(pane);
            leftPane.PathChanged += UpdateCandidates; rightPane.PathChanged += UpdateCandidates;
            SetActive(leftPane); UpdateSyncLabel();
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; return; }
                if (Keyboard.Modifiers != ModifierKeys.None || Keyboard.FocusedElement is Button) return;
                if (e.Key == Key.Left) { NavigateCandidate(-1); e.Handled = true; }
                else if (e.Key == Key.Right) { NavigateCandidate(1); e.Handled = true; }
                else if (e.Key == Key.F) { leftPane.Fit(); rightPane.Fit(); e.Handled = true; }
            };
            Closed += (s, e) => { leftPane.Dispose(); rightPane.Dispose(); };
            leftPane.Load(left); rightPane.Load(right);
        }

        private Button AddButton(Panel parent, string text, Action action)
        {
            var button = new Button { Content = text, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0), FontSize = 12 };
            button.Click += (s, e) => action(); parent.Children.Add(button); return button;
        }
        private void UpdateSyncLabel() { synchronize.Content = synchronized ? L("同步视图：开", "Linked views: on", "同步視圖：開") : L("同步视图：关", "Linked views: off", "同步視圖：關"); }
        private void SetActive(ComparisonPane pane) { leftPane.SetActive(pane == leftPane); rightPane.SetActive(pane == rightPane); }
        private void LinkView(ComparisonPane pane, double factor)
        {
            SetActive(pane);
            if (!synchronized) return;
            var other = pane == leftPane ? rightPane : leftPane;
            other.ApplyLinked(factor, pane.CenterX, pane.CenterY);
        }
        private void Swap()
        {
            var path = leftPane.ImagePath; leftPane.Load(rightPane.ImagePath); rightPane.Load(path);
        }
        private void ChooseImage(ComparisonPane pane)
        {
            var picker = new Forms.OpenFileDialog { Title = L("选择对比图片", "Choose comparison image", "選擇比較圖片"), Filter = "Images|*.jpg;*.jpeg;*.png;*.svg;*.gif;*.bmp;*.webp;*.tif;*.tiff;*.psd;*.psb;*.heic;*.avif|All files|*.*" };
            if (!string.IsNullOrEmpty(pane.ImagePath)) picker.InitialDirectory = Path.GetDirectoryName(pane.ImagePath);
            if (picker.ShowDialog() == Forms.DialogResult.OK) { pane.Load(picker.FileName); if (synchronized) (pane == leftPane ? rightPane : leftPane).Fit(); }
        }
        private void NavigateCandidate(int direction)
        {
            var available = CandidatePaths(); if (available.Count == 0) return;
            var index = available.FindIndex(path => string.Equals(path, rightPane.ImagePath, StringComparison.OrdinalIgnoreCase));
            index = index < 0 ? (direction > 0 ? 0 : available.Count - 1) : (index + direction + available.Count) % available.Count;
            rightPane.Load(available[index]); if (synchronized) leftPane.Fit();
        }
        private List<string> CandidatePaths() { return candidates.Where(path => !string.Equals(path, leftPane.ImagePath, StringComparison.OrdinalIgnoreCase)).ToList(); }
        private void UpdateCandidates()
        {
            if (previous == null || rightPane == null) return;
            var available = CandidatePaths();
            var index = available.FindIndex(path => string.Equals(path, rightPane.ImagePath, StringComparison.OrdinalIgnoreCase));
            previous.IsEnabled = next.IsEnabled = available.Count > 1 || (available.Count == 1 && index < 0);
            candidatePosition.Text = index >= 0 ? "B  " + (index + 1) + " / " + available.Count : "B";
        }
    }

    internal sealed class ComparisonPane : Border, IDisposable
    {
        internal event Action ChooseRequested, PathChanged;
        internal event Action<ComparisonPane, double> ViewChanged;
        internal event Action<ComparisonPane> Activated;
        private readonly Canvas viewport = new Canvas { ClipToBounds = true, Focusable = true };
        private readonly Image image = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
        private readonly Border checker = new Border { IsHitTestVisible = false };
        private readonly TextBlock title = new TextBlock(), details = new TextBlock(), message = new TextBlock();
        private readonly ViewerUiTheme theme;
        private readonly string language;
        private CancellationTokenSource request;
        private int version;
        private bool closed, fit = true, dragging, fullResolution;
        private Point lastMouse;
        private BitmapSource bitmap;
        private int displayWidth, displayHeight;
        internal string ImagePath { get; private set; }
        internal double Zoom { get; private set; }
        internal double CenterX { get; private set; }
        internal double CenterY { get; private set; }
        private string L(string cn, string en, string tw) { return language == "en-US" ? en : language == "zh-TW" ? tw : cn; }

        internal ComparisonPane(string label, bool light, string language)
        {
            this.language = language; theme = new ViewerUiTheme(light);
            BorderThickness = new Thickness(1); BorderBrush = theme.ThemeBrush("Border"); Background = theme.ThemeBrush("Window");
            var dock = new DockPanel(); Child = dock;
            var header = new DockPanel { Margin = new Thickness(12, 8, 12, 8) };
            DockPanel.SetDock(header, Dock.Top); dock.Children.Add(header);
            var choose = new Button { Content = label + "  " + L("选择图片", "Choose image", "選擇圖片"), FontSize = 12, Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 10, 0) };
            choose.Click += (s, e) => { if (ChooseRequested != null) ChooseRequested(); }; DockPanel.SetDock(choose, Dock.Left); header.Children.Add(choose);
            title.TextTrimming = TextTrimming.CharacterEllipsis; title.VerticalAlignment = VerticalAlignment.Center; title.FontSize = 12; header.Children.Add(title);
            details.Margin = new Thickness(12, 7, 12, 7); details.Foreground = theme.ThemeBrush("MutedText"); details.FontSize = 11;
            DockPanel.SetDock(details, Dock.Bottom); dock.Children.Add(details);
            var frame = new Grid(); dock.Children.Add(frame); frame.Children.Add(viewport);
            viewport.Background = theme.ThemeBrush("SurfaceAlt"); viewport.Children.Add(checker); viewport.Children.Add(image);
            checker.Background = CheckerBrush();
            message.Margin = new Thickness(22); message.TextWrapping = TextWrapping.Wrap; message.TextAlignment = TextAlignment.Center; message.VerticalAlignment = VerticalAlignment.Center; message.Foreground = theme.ThemeBrush("MutedText"); message.IsHitTestVisible = false; frame.Children.Add(message);
            viewport.SizeChanged += (s, e) => { if (fit) Fit(); else RenderView(); };
            viewport.MouseWheel += (s, e) => { ZoomAt(Math.Pow(1.15, e.Delta / 120.0), e.GetPosition(viewport)); e.Handled = true; };
            viewport.MouseLeftButtonDown += (s, e) => {
                viewport.Focus(); if (Activated != null) Activated(this);
                if (e.ClickCount == 2) { var old = Zoom; Fit(); RaiseView(old > 0 ? Zoom / old : 1); e.Handled = true; return; }
                if (bitmap == null) return; dragging = true; lastMouse = e.GetPosition(viewport); viewport.CaptureMouse(); viewport.Cursor = Cursors.SizeAll; e.Handled = true;
            };
            viewport.MouseMove += (s, e) => {
                if (!dragging || bitmap == null) return; var point = e.GetPosition(viewport);
                Pan(point.X - lastMouse.X, point.Y - lastMouse.Y); lastMouse = point;
            };
            viewport.MouseLeftButtonUp += (s, e) => { dragging = false; viewport.ReleaseMouseCapture(); viewport.Cursor = Cursors.Arrow; };
            viewport.LostMouseCapture += (s, e) => { dragging = false; viewport.Cursor = Cursors.Arrow; };
        }

        private Brush CheckerBrush()
        {
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(theme.ThemeBrush("CheckerBase"), null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
            drawing.Children.Add(new GeometryDrawing(theme.ThemeBrush("CheckerCell"), null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
            drawing.Children.Add(new GeometryDrawing(theme.ThemeBrush("CheckerCell"), null, new RectangleGeometry(new Rect(8, 8, 8, 8))));
            var brush = new DrawingBrush(drawing) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 16, 16), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None }; brush.Freeze(); return brush;
        }

        internal async void Load(string path)
        {
            var generation = ++version; var old = request; if (old != null) old.Cancel();
            var owner = new CancellationTokenSource(); request = owner; var token = owner.Token;
            ImagePath = path; bitmap = null; image.Source = null; checker.Visibility = Visibility.Collapsed; details.Text = "";
            title.Text = string.IsNullOrEmpty(path) ? "—" : Path.GetFileName(path); title.ToolTip = path;
            message.Text = L("正在加载…", "Loading…", "正在載入…"); message.Visibility = Visibility.Visible;
            if (PathChanged != null) PathChanged();
            try
            {
                var svg = string.Equals(Path.GetExtension(path), SvgImageDecoder.Extension, StringComparison.OrdinalIgnoreCase);
                var previewSize = svg ? Math.Min(4096, Math.Max(1200, (int)Math.Max(viewport.ActualWidth, viewport.ActualHeight))) : 4096;
                var decoded = await ImageProcessingService.DecodeResultAsync(path, previewSize, token, upscaleSvg: svg);
                if (closed || token.IsCancellationRequested || version != generation) return;
                bitmap = decoded.Bitmap; fullResolution = decoded.IsFullResolution;
                displayWidth = svg ? Math.Min(decoded.OriginalWidth, bitmap.PixelWidth) : bitmap.PixelWidth;
                displayHeight = svg ? Math.Min(decoded.OriginalHeight, bitmap.PixelHeight) : bitmap.PixelHeight;
                image.Source = bitmap; checker.Visibility = Visibility.Visible; message.Visibility = Visibility.Collapsed; Fit();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (closed || generation != version) return;
                RongViewDiagnostics.LogException("Comparison.Decode", ex);
                message.Text = L("无法打开此图片\n可重新选择图片，或继续切换候选图。", "Cannot open this image\nChoose another image or continue browsing candidates.", "無法開啟此圖片\n可重新選擇圖片，或繼續切換候選圖。");
            }
            finally { if (ReferenceEquals(request, owner)) request = null; owner.Dispose(); }
        }

        internal void SetActive(bool active) { BorderBrush = theme.ThemeBrush(active ? "Accent" : "Border"); }
        internal void Fit()
        {
            fit = true; CenterX = CenterY = 0.5;
            if (bitmap != null) Zoom = Math.Max(0.001, Math.Min(Math.Max(1, viewport.ActualWidth - 24) / displayWidth, Math.Max(1, viewport.ActualHeight - 24) / displayHeight));
            RenderView();
        }
        internal void ActualSize() { fit = false; Zoom = 1; CenterX = CenterY = 0.5; RenderView(); }
        internal void ZoomAt(double factor, Point point)
        {
            if (bitmap == null || Zoom <= 0) return;
            var old = Zoom;
            var x = CenterX + (point.X - viewport.ActualWidth / 2) / (displayWidth * Zoom);
            var y = CenterY + (point.Y - viewport.ActualHeight / 2) / (displayHeight * Zoom);
            Zoom = Math.Max(0.001, Math.Min(32, Zoom * factor)); fit = false;
            CenterX = x - (point.X - viewport.ActualWidth / 2) / (displayWidth * Zoom);
            CenterY = y - (point.Y - viewport.ActualHeight / 2) / (displayHeight * Zoom);
            RenderView(); RaiseView(Zoom / old);
        }
        internal void Pan(double x, double y)
        {
            if (bitmap == null || Zoom <= 0) return;
            fit = false; CenterX -= x / (displayWidth * Zoom); CenterY -= y / (displayHeight * Zoom); RenderView(); RaiseView(1);
        }
        internal void ApplyLinked(double factor, double centerX, double centerY)
        {
            if (bitmap == null) return;
            fit = false; Zoom = Math.Max(0.001, Math.Min(32, Zoom * factor)); CenterX = centerX; CenterY = centerY; RenderView();
        }
        private void RaiseView(double factor) { if (ViewChanged != null) ViewChanged(this, factor); }
        private void RenderView()
        {
            if (bitmap == null) return;
            image.Width = checker.Width = displayWidth * Zoom; image.Height = checker.Height = displayHeight * Zoom;
            var left = viewport.ActualWidth / 2 - CenterX * image.Width; var top = viewport.ActualHeight / 2 - CenterY * image.Height;
            Canvas.SetLeft(image, left); Canvas.SetLeft(checker, left); Canvas.SetTop(image, top); Canvas.SetTop(checker, top);
            details.Text = displayWidth + " × " + displayHeight + "  ·  " + Math.Round(Zoom * 100) + "%" +
                (fullResolution ? "" : L("  ·  缩小预览", "  ·  Reduced preview", "  ·  縮小預覽"));
        }
        public void Dispose() { closed = true; version++; if (request != null) request.Cancel(); image.Source = null; bitmap = null; }
    }
}
