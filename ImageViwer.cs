using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ImageViwer
{
    public class AppEntry
    {
        [STAThread]
        public static void Main(string[] args)
        {
            var app = new Application();
            app.Run(new MainWindow(args));
        }
    }

    public class MainWindow : Window
    {
        private static readonly HashSet<string> SupportedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".3fr", ".ari", ".arw", ".avif", ".avifs", ".bay", ".bmp", ".cap", ".cr2", ".cr3", ".crw", ".dcr",
            ".dcs", ".dib", ".dng", ".drf", ".eip", ".erf", ".fff", ".gif", ".hdp", ".heic", ".heics", ".heif",
            ".heifs", ".ico", ".iiq", ".j2c", ".j2k", ".jfif", ".jif", ".jng", ".jp2", ".jpe", ".jpeg", ".jpf",
            ".jpg", ".jpm", ".jpx", ".jxr", ".k25", ".kdc", ".mdc", ".mef", ".mos", ".mrw", ".nef", ".nrw",
            ".orf", ".pef", ".png", ".ptx", ".pxn", ".r3d", ".raf", ".raw", ".rw2", ".rwl", ".rwz", ".sr2",
            ".srf", ".srw", ".tif", ".tiff", ".webp", ".wdp", ".x3f"
        };

        private readonly List<string> files = new List<string>();
        private readonly ListBox fileList = new ListBox();
        private readonly TextBlock folderText = new TextBlock();
        private readonly TextBlock infoText = new TextBlock();
        private readonly TextBlock statusText = new TextBlock();
        private readonly Border toolbarBorder = new Border();
        private readonly Border statusBorder = new Border();
        private readonly DockPanel rootPanel = new DockPanel();
        private readonly Grid mainGrid = new Grid();
        private readonly ScrollViewer viewer = new ScrollViewer();
        private readonly Image image = new Image();
        private readonly Grid imageHost = new Grid();
        private readonly ColumnDefinition sidebarColumn = new ColumnDefinition();
        private readonly Border sidebar = new Border();
        private Button sidebarToggleButton;
        private readonly RotateTransform rotate = new RotateTransform(0);
        private readonly TranslateTransform translate = new TranslateTransform(0, 0);
        private readonly System.Windows.Threading.DispatcherTimer slideTimer = new System.Windows.Threading.DispatcherTimer();

        private int currentIndex = -1;
        private string imagePath;
        private BitmapImage bitmap;
        private double zoom = 1.0;
        private bool fitToWindow = true;
        private bool slideshow;
        private bool isPanning;
        private bool sidebarVisible;
        private bool fullscreen;
        private bool imageOnlyMode;
        private bool alwaysOnTop;
        private WindowState previousWindowState;
        private WindowStyle previousWindowStyle;
        private ResizeMode previousResizeMode;
        private bool previousTopmost;
        private double previousMinWidth;
        private double previousMinHeight;
        private bool isWindowDragging;
        private bool isRightButtonPanning;
        private bool hasDraggedRightButton;
        private Point windowDragStart;
        private double windowDragLeft;
        private double windowDragTop;
        private HorizontalAlignment previousImageHostHorizontalAlignment;
        private VerticalAlignment previousImageHostVerticalAlignment;
        private Point panStart;

        public MainWindow(string[] args)
        {
            Title = "ImageViwer";
            Width = 1180;
            Height = 760;
            MinWidth = 780;
            MinHeight = 500;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brush("#111318");
            Focusable = true;

            BuildUi();
            BindEvents();

            slideTimer.Interval = TimeSpan.FromSeconds(3);
            slideTimer.Tick += (sender, e) => NextImage();

            if (args.Length > 0 && (File.Exists(args[0]) || Directory.Exists(args[0])))
            {
                OpenPath(Path.GetFullPath(args[0]));
            }
        }

        private void BuildUi()
        {
            Content = rootPanel;

            toolbarBorder.Background = Brush("#20242D");
            toolbarBorder.Padding = new Thickness(4);
            DockPanel.SetDock(toolbarBorder, Dock.Top);
            rootPanel.Children.Add(toolbarBorder);

            var toolbarGrid = new Grid();
            toolbarBorder.Child = toolbarGrid;

            var leftTools = new StackPanel { Orientation = Orientation.Horizontal };
            toolbarGrid.Children.Add(leftTools);

            sidebarToggleButton = AddIconButton(leftTools, "\uE8A5", "Show image list", (s, e) => ToggleSidebar());
            AddIconButton(leftTools, "\uE8E5", "Open image (Ctrl+O)", (s, e) => ChooseImage());
            AddIconButton(leftTools, "\uED43", "Open folder (Ctrl+Shift+O)", (s, e) => ChooseFolder());
            AddIconButton(leftTools, "\uE72B", "Previous image (Left)", (s, e) => PreviousImage());
            AddIconButton(leftTools, "\uE72A", "Next image (Right)", (s, e) => NextImage());
            AddIconButton(leftTools, "\uE740", "Fit to window (Ctrl+0)", (s, e) => FitImage());
            AddTextButton(leftTools, "1:1", "Actual size (Ctrl+1)", (s, e) => ActualSize());
            AddIconButton(leftTools, "\uE71F", "Zoom out (-)", (s, e) => SetZoom(zoom / 1.15));
            AddIconButton(leftTools, "\uE710", "Zoom in (+)", (s, e) => SetZoom(zoom * 1.15));
            AddIconButton(leftTools, "\uE7AD", "Rotate left ([)", (s, e) => RotateLeft());
            AddIconButton(leftTools, "\uE7AD", "Rotate right (])", (s, e) => RotateRight(), 180);
            AddIconButton(leftTools, "\uE74E", "Save (Ctrl+S)", (s, e) => SaveCurrent());
            AddIconButton(leftTools, "\uE792", "Save as (Ctrl+Shift+S)", (s, e) => SaveAs());
            AddIconButton(leftTools, "\uE768", "Slideshow (Space)", (s, e) => ToggleSlideshow());
            AddIconButton(leftTools, "\uE74D", "Delete image (Delete)", (s, e) => DeleteCurrent());

            var rightTools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            toolbarGrid.Children.Add(rightTools);
            AddIconButton(rightTools, "\uE8C8", "Copy path", (s, e) => CopyPath());
            AddIconButton(rightTools, "\uE73F", "Image-only mode (B)", (s, e) => ToggleImageOnlyMode());
            AddIconButton(rightTools, "\uE718", "Always on top (T)", (s, e) => ToggleAlwaysOnTop());
            AddIconButton(rightTools, "\uE740", "Fullscreen (F11)", (s, e) => ToggleFullScreen());

            statusBorder.Background = Brush("#20242D");
            statusBorder.Padding = new Thickness(10, 6, 10, 6);
            DockPanel.SetDock(statusBorder, Dock.Bottom);
            rootPanel.Children.Add(statusBorder);
            statusText.Text = "Ready";
            statusText.Foreground = Brush("#DDE5F4");
            statusText.FontFamily = new FontFamily("Segoe UI");
            statusBorder.Child = statusText;

            sidebarColumn.Width = new GridLength(0);
            mainGrid.ColumnDefinitions.Add(sidebarColumn);
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rootPanel.Children.Add(mainGrid);

            sidebar.Background = Brush("#20242D");
            sidebar.BorderBrush = Brush("#303642");
            sidebar.BorderThickness = new Thickness(0, 0, 1, 0);
            sidebar.Visibility = Visibility.Collapsed;
            Grid.SetColumn(sidebar, 0);
            mainGrid.Children.Add(sidebar);

            var sideDock = new DockPanel();
            sidebar.Child = sideDock;

            ConfigureText(folderText, "No folder loaded", "#8D98AB");
            folderText.Padding = new Thickness(12, 12, 12, 8);
            folderText.TextTrimming = TextTrimming.CharacterEllipsis;
            DockPanel.SetDock(folderText, Dock.Top);
            sideDock.Children.Add(folderText);

            ConfigureText(infoText, "Open an image to begin", "#8D98AB");
            infoText.Padding = new Thickness(12);
            infoText.LineHeight = 21;
            DockPanel.SetDock(infoText, Dock.Bottom);
            sideDock.Children.Add(infoText);

            fileList.Background = Brush("#181B22");
            fileList.Foreground = Brush("#DDE5F4");
            fileList.BorderThickness = new Thickness(0);
            fileList.FontFamily = new FontFamily("Segoe UI");
            fileList.FontSize = 13;
            fileList.Margin = new Thickness(10, 0, 10, 6);
            sideDock.Children.Add(fileList);

            viewer.Background = Brush("#111318");
            viewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            viewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Grid.SetColumn(viewer, 1);
            mainGrid.Children.Add(viewer);

            imageHost.MinWidth = 1;
            imageHost.MinHeight = 1;
            imageHost.HorizontalAlignment = HorizontalAlignment.Center;
            imageHost.VerticalAlignment = VerticalAlignment.Center;
            viewer.Content = imageHost;

            image.Stretch = Stretch.Fill;
            image.SnapsToDevicePixels = true;
            image.HorizontalAlignment = HorizontalAlignment.Center;
            image.VerticalAlignment = VerticalAlignment.Center;
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            image.LayoutTransform = rotate;
            image.RenderTransform = translate;
            image.RenderTransformOrigin = new Point(0.5, 0.5);
            imageHost.Children.Add(image);
        }

        private void BindEvents()
        {
            fileList.SelectionChanged += (sender, e) =>
            {
                if (fileList.SelectedIndex >= 0 && fileList.SelectedIndex != currentIndex)
                {
                    ShowImage(fileList.SelectedIndex);
                }
            };

            viewer.SizeChanged += (sender, e) =>
            {
                if (fitToWindow) FitImage();
            };

            viewer.PreviewMouseWheel += OnPreviewMouseWheelZoom;
            imageHost.PreviewMouseWheel += OnPreviewMouseWheelZoom;
            image.PreviewMouseWheel += OnPreviewMouseWheelZoom;

            image.MouseLeftButtonDown += (sender, e) => StartPan(e, false);
            image.MouseRightButtonDown += (sender, e) => StartPan(e, true);
            image.MouseMove += (sender, e) =>
            {
                if (isWindowDragging)
                {
                    var screenPoint = PointToScreen(e.GetPosition(this));
                    if (Math.Abs(screenPoint.X - windowDragStart.X) > 3 || Math.Abs(screenPoint.Y - windowDragStart.Y) > 3)
                    {
                        hasDraggedRightButton = hasDraggedRightButton || isRightButtonPanning;
                    }
                    Left = windowDragLeft + screenPoint.X - windowDragStart.X;
                    Top = windowDragTop + screenPoint.Y - windowDragStart.Y;
                    return;
                }

                if (!isPanning) return;
                var point = e.GetPosition(viewer);
                translate.X += point.X - panStart.X;
                translate.Y += point.Y - panStart.Y;
                if (Math.Abs(e.GetPosition(viewer).X - panStart.X) > 3 || Math.Abs(e.GetPosition(viewer).Y - panStart.Y) > 3)
                {
                    hasDraggedRightButton = hasDraggedRightButton || isRightButtonPanning;
                }
                panStart = point;
                fitToWindow = false;
            };
            image.MouseLeftButtonUp += (sender, e) => StopPan();
            image.MouseRightButtonUp += (sender, e) => StopPan(e);

            PreviewKeyDown += OnPreviewKeyDown;
            Loaded += (sender, e) => FocusMainWindow();
        }

        private void StartPan(MouseButtonEventArgs e, bool rightButton)
        {
            isRightButtonPanning = rightButton;
            hasDraggedRightButton = false;
            if (imageOnlyMode)
            {
                isWindowDragging = true;
                windowDragStart = PointToScreen(e.GetPosition(this));
                windowDragLeft = Left;
                windowDragTop = Top;
                image.CaptureMouse();
                e.Handled = true;
                return;
            }

            isPanning = true;
            panStart = e.GetPosition(viewer);
            image.CaptureMouse();
            e.Handled = true;
        }

        private void StopPan()
        {
            isPanning = false;
            isWindowDragging = false;
            isRightButtonPanning = false;
            image.ReleaseMouseCapture();
        }

        private void StopPan(MouseButtonEventArgs e)
        {
            var shouldShowMenu = isRightButtonPanning && !hasDraggedRightButton;
            StopPan();
            if (shouldShowMenu)
            {
                ShowImageContextMenu();
                e.Handled = true;
            }
        }

        private void OnPreviewMouseWheelZoom(object sender, MouseWheelEventArgs e)
        {
            SetZoom(e.Delta > 0 ? zoom * 1.15 : zoom / 1.15);
            e.Handled = true;
        }

        private Button AddIconButton(Panel parent, string glyph, string tooltip, RoutedEventHandler handler, double rotation = 0)
        {
            var button = new Button
            {
                ToolTip = tooltip,
                Width = 32,
                Height = 30,
                Margin = new Thickness(2),
                Padding = new Thickness(0),
                Foreground = Brush("#EEF3FF"),
                Background = Brush("#2A2F3A"),
                BorderBrush = Brush("#3A4150"),
                Cursor = Cursors.Hand
            };
            var icon = new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            if (rotation != 0)
            {
                icon.RenderTransform = new RotateTransform(rotation);
            }
            button.Content = icon;
            button.Click += handler;
            parent.Children.Add(button);
            return button;
        }

        private Button AddTextButton(Panel parent, string text, string tooltip, RoutedEventHandler handler)
        {
            var button = AddIconButton(parent, "", tooltip, handler);
            button.Content = new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            return button;
        }

        private void ToggleSidebar()
        {
            sidebarVisible = !sidebarVisible;
            sidebar.Visibility = sidebarVisible ? Visibility.Visible : Visibility.Collapsed;
            sidebarColumn.Width = sidebarVisible ? new GridLength(260) : new GridLength(0);
            if (sidebarToggleButton != null)
            {
                sidebarToggleButton.ToolTip = sidebarVisible ? "Hide image list" : "Show image list";
            }
            if (fitToWindow)
            {
                FitImage();
            }
        }

        private void FocusMainWindow()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                Focus();
                Keyboard.Focus(this);
            }), DispatcherPriority.Input);
        }

        private void ConfigureText(TextBlock textBlock, string text, string color)
        {
            textBlock.Text = text;
            textBlock.Foreground = Brush(color);
            textBlock.FontFamily = new FontFamily("Segoe UI");
        }

        private Brush Brush(string hex)
        {
            return (Brush)new BrushConverter().ConvertFromString(hex);
        }

        private bool IsImageFile(string path)
        {
            return SupportedExtensions.Contains(Path.GetExtension(path));
        }

        private void ChooseImage()
        {
            var dialog = new Forms.OpenFileDialog
            {
                Title = "Open image",
                Filter = "Image files|*.jpg;*.jpeg;*.png;*.gif;*.bmp;*.webp;*.tif;*.tiff;*.ico;*.heic;*.heif;*.avif;*.raw;*.dng;*.cr2;*.cr3;*.nef;*.arw;*.orf;*.rw2|All files|*.*"
            };
            if (dialog.ShowDialog() == Forms.DialogResult.OK)
            {
                OpenPath(dialog.FileName);
            }
        }

        private void ChooseFolder()
        {
            var dialog = new Forms.FolderBrowserDialog { Description = "Choose image folder" };
            if (dialog.ShowDialog() == Forms.DialogResult.OK)
            {
                LoadFolder(dialog.SelectedPath, null);
            }
        }

        private void OpenPath(string path)
        {
            if (Directory.Exists(path))
            {
                LoadFolder(path, null);
                return;
            }

            if (!IsImageFile(path))
            {
                MessageBox.Show("This image format is not supported yet.", "ImageViwer");
                return;
            }

            LoadFolder(Path.GetDirectoryName(path), path);
        }

        private void LoadFolder(string folder, string selectedPath)
        {
            var items = Directory.EnumerateFiles(folder)
                .Where(IsImageFile)
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (items.Count == 0)
            {
                MessageBox.Show("No supported images were found in this folder.", "ImageViwer");
                return;
            }

            files.Clear();
            files.AddRange(items);
            fileList.Items.Clear();
            foreach (var item in files)
            {
                fileList.Items.Add(Path.GetFileName(item));
            }

            folderText.Text = folder;
            var index = selectedPath == null ? 0 : files.FindIndex(x => string.Equals(x, selectedPath, StringComparison.OrdinalIgnoreCase));
            ShowImage(index >= 0 ? index : 0);
        }

        private void ShowImage(int index)
        {
            if (files.Count == 0 || index < 0 || index >= files.Count) return;

            var path = files[index];
            try
            {
                using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var loaded = new BitmapImage();
                    loaded.BeginInit();
                    loaded.CacheOption = BitmapCacheOption.OnLoad;
                    loaded.StreamSource = stream;
                    loaded.EndInit();
                    loaded.Freeze();
                    bitmap = loaded;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not open image:\n" + path + "\n\n" + ex.Message, "ImageViwer");
                return;
            }

            currentIndex = index;
            imagePath = path;
            fitToWindow = true;
            rotate.Angle = 0;
            translate.X = 0;
            translate.Y = 0;
            image.Source = bitmap;
            Title = Path.GetFileName(path) + " - ImageViwer";

            fileList.SelectedIndex = index;
            fileList.ScrollIntoView(fileList.Items[index]);

            var fileInfo = new FileInfo(path);
            infoText.Text = string.Format(
                "{0} / {1}\n{2} x {3}px\n{4}",
                index + 1,
                files.Count,
                bitmap.PixelWidth,
                bitmap.PixelHeight,
                FormatBytes(fileInfo.Length));

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (imageOnlyMode) FitImageOnlyWindow(); else FitImage();
            }), DispatcherPriority.Loaded);
            FocusMainWindow();
        }

        private void FitImage()
        {
            if (bitmap == null) return;

            fitToWindow = true;
            var availableWidth = GetViewerWidth();
            var availableHeight = GetViewerHeight();
            var imageWidth = GetNaturalImageWidth();
            var imageHeight = GetNaturalImageHeight();
            if (((int)Math.Abs(rotate.Angle) % 180) == 90)
            {
                var swapped = imageWidth;
                imageWidth = imageHeight;
                imageHeight = swapped;
            }

            var ratioX = availableWidth / imageWidth;
            var ratioY = availableHeight / imageHeight;
            zoom = Math.Min(ratioX, ratioY);
            translate.X = 0;
            translate.Y = 0;
            RefreshTransform();
            CenterImage();
        }

        private void ActualSize()
        {
            fitToWindow = false;
            zoom = 1.0;
            translate.X = 0;
            translate.Y = 0;
            RefreshTransform();
            CenterImage();
        }

        private void SetZoom(double value)
        {
            if (bitmap == null) return;
            fitToWindow = false;
            zoom = Math.Max(0.05, Math.Min(value, 12.0));
            RefreshTransform();
            if (imageOnlyMode)
            {
                ResizeImageOnlyWindow(false);
            }
        }

        private void RefreshTransform()
        {
            if (bitmap != null)
            {
                image.Width = Math.Max(1, GetNaturalImageWidth() * zoom);
                image.Height = Math.Max(1, GetNaturalImageHeight() * zoom);
                var layoutWidth = image.Width;
                var layoutHeight = image.Height;
                if (((int)Math.Abs(rotate.Angle) % 180) == 90)
                {
                    var swapped = layoutWidth;
                    layoutWidth = layoutHeight;
                    layoutHeight = swapped;
                }
                if (imageOnlyMode)
                {
                    imageHost.Width = Math.Max(1, layoutWidth);
                    imageHost.Height = Math.Max(1, layoutHeight);
                }
                else
                {
                    imageHost.Width = Math.Max(viewer.ViewportWidth > 0 ? viewer.ViewportWidth : viewer.ActualWidth, layoutWidth);
                    imageHost.Height = Math.Max(viewer.ViewportHeight > 0 ? viewer.ViewportHeight : viewer.ActualHeight, layoutHeight);
                }
            }
            statusText.Text = string.Format("{0}  |  {1}%", Path.GetFileName(imagePath), Math.Round(zoom * 100));
        }

        private double GetViewerWidth()
        {
            if (viewer.ViewportWidth > 1) return Math.Max(viewer.ViewportWidth - 24, 1);
            if (viewer.ActualWidth > 1) return Math.Max(viewer.ActualWidth - 24, 1);
            return Math.Max(ActualWidth - (sidebarVisible ? 260 : 0) - 24, 1);
        }

        private double GetViewerHeight()
        {
            if (viewer.ViewportHeight > 1) return Math.Max(viewer.ViewportHeight - 24, 1);
            if (viewer.ActualHeight > 1) return Math.Max(viewer.ActualHeight - 24, 1);
            return Math.Max(ActualHeight - 86, 1);
        }

        private double GetNaturalImageWidth()
        {
            return bitmap == null ? 1 : Math.Max(bitmap.Width, 1);
        }

        private double GetNaturalImageHeight()
        {
            return bitmap == null ? 1 : Math.Max(bitmap.Height, 1);
        }

        private void CenterImage()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                viewer.UpdateLayout();
                viewer.ScrollToHorizontalOffset(Math.Max(0, (viewer.ExtentWidth - viewer.ViewportWidth) / 2));
                viewer.ScrollToVerticalOffset(Math.Max(0, (viewer.ExtentHeight - viewer.ViewportHeight) / 2));
            }), DispatcherPriority.Background);
        }

        private void RotateLeft()
        {
            rotate.Angle = (rotate.Angle - 90) % 360;
            if (imageOnlyMode) FitImageOnlyWindow(); else RefreshTransform();
        }

        private void RotateRight()
        {
            rotate.Angle = (rotate.Angle + 90) % 360;
            if (imageOnlyMode) FitImageOnlyWindow(); else RefreshTransform();
        }

        private void PreviousImage()
        {
            if (files.Count > 0) ShowImage((currentIndex - 1 + files.Count) % files.Count);
        }

        private void NextImage()
        {
            if (files.Count > 0) ShowImage((currentIndex + 1) % files.Count);
        }

        private void ToggleSlideshow()
        {
            slideshow = !slideshow;
            if (slideshow)
            {
                statusText.Text = "Slideshow running";
                slideTimer.Start();
            }
            else
            {
                slideTimer.Stop();
                RefreshTransform();
            }
        }

        private void SaveCurrent()
        {
            if (string.IsNullOrEmpty(imagePath) || bitmap == null) return;

            try
            {
                SaveBitmapToPath(imagePath);
                statusText.Text = "Saved";
            }
            catch (NotSupportedException)
            {
                SaveAs();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Save failed:\n" + ex.Message, "ImageViwer", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SaveAs()
        {
            if (bitmap == null) return;

            var dialog = new Forms.SaveFileDialog
            {
                Title = "Save image as",
                FileName = string.IsNullOrEmpty(imagePath) ? "image" : Path.GetFileNameWithoutExtension(imagePath),
                Filter = "PNG image|*.png|JPEG image|*.jpg|Bitmap image|*.bmp|GIF image|*.gif|TIFF image|*.tif|Windows Media Photo|*.wdp"
            };

            if (!string.IsNullOrEmpty(imagePath))
            {
                var extension = Path.GetExtension(imagePath).ToLowerInvariant();
                if (extension == ".jpg" || extension == ".jpeg") dialog.FilterIndex = 2;
                else if (extension == ".bmp" || extension == ".dib") dialog.FilterIndex = 3;
                else if (extension == ".gif") dialog.FilterIndex = 4;
                else if (extension == ".tif" || extension == ".tiff") dialog.FilterIndex = 5;
                else if (extension == ".wdp" || extension == ".jxr" || extension == ".hdp") dialog.FilterIndex = 6;
                else dialog.FilterIndex = 1;
            }

            if (dialog.ShowDialog() != Forms.DialogResult.OK) return;

            try
            {
                SaveBitmapToPath(dialog.FileName);
                statusText.Text = "Saved as " + Path.GetFileName(dialog.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Save as failed:\n" + ex.Message, "ImageViwer", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SaveBitmapToPath(string targetPath)
        {
            var encoder = CreateEncoder(targetPath);
            encoder.Frames.Add(BitmapFrame.Create(GetBitmapForSave()));

            var tempPath = Path.GetTempFileName();
            try
            {
                using (var stream = File.Create(tempPath))
                {
                    encoder.Save(stream);
                }
                File.Copy(tempPath, targetPath, true);
            }
            finally
            {
                try { File.Delete(tempPath); } catch { }
            }
        }

        private BitmapSource GetBitmapForSave()
        {
            BitmapSource source = bitmap;
            var normalizedAngle = ((int)rotate.Angle % 360 + 360) % 360;
            if (normalizedAngle == 0) return source;

            var transform = new RotateTransform(normalizedAngle);
            var transformed = new TransformedBitmap(source, transform);
            transformed.Freeze();
            return transformed;
        }

        private BitmapEncoder CreateEncoder(string targetPath)
        {
            var extension = Path.GetExtension(targetPath).ToLowerInvariant();
            switch (extension)
            {
                case ".png":
                    return new PngBitmapEncoder();
                case ".jpg":
                case ".jpeg":
                case ".jpe":
                case ".jfif":
                    return new JpegBitmapEncoder { QualityLevel = 95 };
                case ".bmp":
                case ".dib":
                    return new BmpBitmapEncoder();
                case ".gif":
                    return new GifBitmapEncoder();
                case ".tif":
                case ".tiff":
                    return new TiffBitmapEncoder();
                case ".wdp":
                case ".jxr":
                case ".hdp":
                    return new WmpBitmapEncoder();
                default:
                    throw new NotSupportedException("This format cannot be saved directly. Use Save As and choose PNG, JPEG, BMP, GIF, TIFF, or WDP.");
            }
        }

        private void CopyPath()
        {
            if (string.IsNullOrEmpty(imagePath)) return;
            Clipboard.SetText(imagePath);
            statusText.Text = "Path copied";
        }

        private void ShowImageContextMenu()
        {
            var menu = new ContextMenu();

            if (imageOnlyMode)
            {
                AddMenuItem(menu, "Exit image-only mode", (s, e) => ToggleImageOnlyMode());
                menu.Items.Add(new Separator());
            }

            AddMenuItem(menu, "Previous image", (s, e) => PreviousImage());
            AddMenuItem(menu, "Next image", (s, e) => NextImage());
            menu.Items.Add(new Separator());
            AddMenuItem(menu, "Fit to window", (s, e) => FitImage());
            AddMenuItem(menu, "Actual size", (s, e) => ActualSize());
            AddMenuItem(menu, "Rotate left", (s, e) => RotateLeft());
            AddMenuItem(menu, "Rotate right", (s, e) => RotateRight());
            menu.Items.Add(new Separator());
            AddMenuItem(menu, "Save", (s, e) => SaveCurrent());
            AddMenuItem(menu, "Save as...", (s, e) => SaveAs());
            AddMenuItem(menu, "Copy path", (s, e) => CopyPath());
            menu.Items.Add(new Separator());

            var topItem = AddMenuItem(menu, "Always on top", (s, e) => ToggleAlwaysOnTop());
            topItem.IsCheckable = true;
            topItem.IsChecked = alwaysOnTop;
            AddMenuItem(menu, fullscreen ? "Exit fullscreen" : "Fullscreen", (s, e) => ToggleFullScreen());
            menu.Items.Add(new Separator());
            AddMenuItem(menu, "Close", (s, e) => Close());

            menu.PlacementTarget = image;
            menu.IsOpen = true;
        }

        private MenuItem AddMenuItem(ContextMenu menu, string header, RoutedEventHandler handler)
        {
            var item = new MenuItem { Header = header };
            item.Click += handler;
            menu.Items.Add(item);
            return item;
        }

        private void ToggleFullScreen()
        {
            if (!fullscreen)
            {
                previousWindowState = WindowState;
                previousWindowStyle = WindowStyle;
                previousResizeMode = ResizeMode;
                previousTopmost = Topmost;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Maximized;
                Topmost = true;
                fullscreen = true;
            }
            else
            {
                WindowStyle = previousWindowStyle;
                ResizeMode = previousResizeMode;
                WindowState = previousWindowState;
                Topmost = alwaysOnTop || previousTopmost;
                fullscreen = false;
            }
            if (fitToWindow) FitImage();
        }

        private void ToggleImageOnlyMode()
        {
            if (fullscreen)
            {
                ToggleFullScreen();
            }

            imageOnlyMode = !imageOnlyMode;
            if (imageOnlyMode)
            {
                previousWindowState = WindowState;
                previousWindowStyle = WindowStyle;
                previousResizeMode = ResizeMode;
                previousMinWidth = MinWidth;
                previousMinHeight = MinHeight;
                previousImageHostHorizontalAlignment = imageHost.HorizontalAlignment;
                previousImageHostVerticalAlignment = imageHost.VerticalAlignment;
                viewer.Content = null;
                Content = imageHost;
                imageHost.HorizontalAlignment = HorizontalAlignment.Left;
                imageHost.VerticalAlignment = VerticalAlignment.Top;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Normal;
                MinWidth = 1;
                MinHeight = 1;
                Background = Brushes.Transparent;
                FitImageOnlyWindow();
                statusText.Text = "Image-only mode on";
            }
            else
            {
                Content = rootPanel;
                imageHost.HorizontalAlignment = previousImageHostHorizontalAlignment;
                imageHost.VerticalAlignment = previousImageHostVerticalAlignment;
                viewer.Content = imageHost;
                WindowStyle = previousWindowStyle;
                ResizeMode = previousResizeMode;
                MinWidth = previousMinWidth;
                MinHeight = previousMinHeight;
                WindowState = previousWindowState;
                Background = Brush("#111318");
                statusText.Text = "Image-only mode off";
            }
            if (imageOnlyMode)
            {
                FitImageOnlyWindow();
            }
            else if (fitToWindow)
            {
                FitImage();
            }
        }

        private void FitImageOnlyWindow()
        {
            if (bitmap == null) return;

            var workArea = SystemParameters.WorkArea;
            var maxWidth = Math.Max(workArea.Width - 40, 1);
            var maxHeight = Math.Max(workArea.Height - 40, 1);
            var imageWidth = GetNaturalImageWidth();
            var imageHeight = GetNaturalImageHeight();
            if (((int)Math.Abs(rotate.Angle) % 180) == 90)
            {
                var swapped = imageWidth;
                imageWidth = imageHeight;
                imageHeight = swapped;
            }

            zoom = Math.Min(maxWidth / imageWidth, maxHeight / imageHeight);
            translate.X = 0;
            translate.Y = 0;
            RefreshTransform();
            ResizeImageOnlyWindow(true);
            CenterImage();
        }

        private void ResizeImageOnlyWindow(bool centerOnScreen)
        {
            if (!imageOnlyMode || bitmap == null) return;

            var workArea = SystemParameters.WorkArea;
            var oldCenterX = Left + Width / 2;
            var oldCenterY = Top + Height / 2;
            Width = Math.Max(1, imageHost.Width);
            Height = Math.Max(1, imageHost.Height);
            if (centerOnScreen)
            {
                Left = workArea.Left + (workArea.Width - Width) / 2;
                Top = workArea.Top + (workArea.Height - Height) / 2;
            }
            else
            {
                Left = oldCenterX - Width / 2;
                Top = oldCenterY - Height / 2;
            }
        }

        private void ToggleAlwaysOnTop()
        {
            alwaysOnTop = !alwaysOnTop;
            Topmost = alwaysOnTop || fullscreen;
            statusText.Text = alwaysOnTop ? "Always on top" : "Always on top off";
        }

        private void DeleteCurrent()
        {
            if (string.IsNullOrEmpty(imagePath)) return;

            var result = MessageBox.Show("Delete this image?\n\n" + Path.GetFileName(imagePath), "ImageViwer", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result != MessageBoxResult.Yes) return;

            try
            {
                FileSystem.DeleteFile(imagePath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Delete failed:\n" + ex.Message, "ImageViwer");
                return;
            }

            var removed = currentIndex;
            files.RemoveAt(removed);
            fileList.Items.RemoveAt(removed);
            if (files.Count > 0)
            {
                ShowImage(Math.Min(removed, files.Count - 1));
            }
            else
            {
                image.Source = null;
                bitmap = null;
                imagePath = null;
                currentIndex = -1;
                infoText.Text = "No images";
                statusText.Text = "No images";
            }
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var modifiers = Keyboard.Modifiers;

            if (modifiers.HasFlag(ModifierKeys.Control) && key == Key.O)
            {
                if (modifiers.HasFlag(ModifierKeys.Shift)) ChooseFolder(); else ChooseImage();
                e.Handled = true;
                return;
            }

            if (modifiers.HasFlag(ModifierKeys.Control) && (key == Key.D0 || key == Key.NumPad0))
            {
                FitImage();
                e.Handled = true;
                return;
            }

            if (modifiers.HasFlag(ModifierKeys.Control) && (key == Key.D1 || key == Key.NumPad1))
            {
                ActualSize();
                e.Handled = true;
                return;
            }

            if (modifiers.HasFlag(ModifierKeys.Control) && key == Key.C)
            {
                CopyPath();
                e.Handled = true;
                return;
            }

            if (modifiers.HasFlag(ModifierKeys.Control) && key == Key.S)
            {
                if (modifiers.HasFlag(ModifierKeys.Shift)) SaveAs(); else SaveCurrent();
                e.Handled = true;
                return;
            }

            var handled = true;
            switch (key)
            {
                case Key.Left:
                case Key.Up:
                case Key.PageUp:
                case Key.Back:
                case Key.P:
                    PreviousImage();
                    break;
                case Key.Right:
                case Key.Down:
                case Key.PageDown:
                case Key.N:
                    NextImage();
                    break;
                case Key.Home:
                    ShowImage(0);
                    break;
                case Key.End:
                    ShowImage(files.Count - 1);
                    break;
                case Key.Add:
                case Key.OemPlus:
                    SetZoom(zoom * 1.15);
                    break;
                case Key.Subtract:
                case Key.OemMinus:
                    SetZoom(zoom / 1.15);
                    break;
                case Key.OemOpenBrackets:
                    RotateLeft();
                    break;
                case Key.OemCloseBrackets:
                    RotateRight();
                    break;
                case Key.F:
                    FitImage();
                    break;
                case Key.L:
                    ToggleSidebar();
                    break;
                case Key.B:
                    ToggleImageOnlyMode();
                    break;
                case Key.T:
                    ToggleAlwaysOnTop();
                    break;
                case Key.R:
                    if (modifiers.HasFlag(ModifierKeys.Shift)) RotateLeft(); else RotateRight();
                    break;
                case Key.Space:
                    ToggleSlideshow();
                    break;
                case Key.Enter:
                case Key.F11:
                    ToggleFullScreen();
                    break;
                case Key.Delete:
                    DeleteCurrent();
                    break;
                case Key.Escape:
                    if (fullscreen) ToggleFullScreen(); else Close();
                    break;
                default:
                    handled = false;
                    break;
            }

            e.Handled = handled;
        }

        private string FormatBytes(long bytes)
        {
            if (bytes >= 1024L * 1024L * 1024L) return string.Format("{0:N2} GB", bytes / 1024d / 1024d / 1024d);
            if (bytes >= 1024L * 1024L) return string.Format("{0:N2} MB", bytes / 1024d / 1024d);
            if (bytes >= 1024L) return string.Format("{0:N2} KB", bytes / 1024d);
            return bytes + " B";
        }
    }
}
