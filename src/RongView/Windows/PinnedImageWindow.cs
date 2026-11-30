using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace RongView
{
    internal class PinnedImageWindow : Window
    {
        private static readonly List<PinnedImageWindow> OpenPins = new List<PinnedImageWindow>();

        private readonly Grid root = new Grid();
        private readonly Border imageFrame = new Border();
        private readonly Image image = new Image();
        private readonly StackPanel toolbar = new StackPanel();
        private BitmapSource originalSource;
        private double originalDisplayWidth;
        private double originalDisplayHeight;
        private BitmapSource source;
        private double displayBaseWidth;
        private double displayBaseHeight;
        private double scale = 1.0;
        private bool dragCandidate;
        private bool isDragging;
        private bool locked;
        private bool toolbarVisible;
        private bool shadowVisible = true;
        private double imageOpacity = 1.0;
        private Point dragStartScreen;
        private double dragWindowLeft;
        private double dragWindowTop;
        private string savedPath;

        public PinnedImageWindow(BitmapSource source)
            : this(source, source.PixelWidth, source.PixelHeight)
        {
        }

        public PinnedImageWindow(BitmapSource source, double displayWidth, double displayHeight)
        {
            this.originalSource = source;
            this.source = source;
            displayBaseWidth = Math.Max(1, displayWidth);
            displayBaseHeight = Math.Max(1, displayHeight);
            originalDisplayWidth = displayBaseWidth;
            originalDisplayHeight = displayBaseHeight;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            SizeToContent = SizeToContent.Manual;
            Width = displayBaseWidth;
            Height = displayBaseHeight;
            Cursor = Cursors.SizeAll;

            image.Source = source;
            image.Stretch = Stretch.Fill;
            imageFrame.Child = image;
            imageFrame.Background = Brushes.Transparent;
            root.Children.Add(imageFrame);
            BuildToolbar();
            root.Children.Add(toolbar);
            Content = root;
            ApplyShadow();
            UpdateSize();

            MouseLeftButtonDown += (s, e) =>
            {
                if (locked) return;
                dragCandidate = true;
                isDragging = false;
                dragStartScreen = GetCursorScreenPoint();
                dragWindowLeft = Left;
                dragWindowTop = Top;
                CaptureMouse();
                e.Handled = true;
            };
            MouseMove += (s, e) =>
            {
                if (locked) return;
                if (!dragCandidate || !IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
                var point = GetCursorScreenPoint();
                var deltaX = point.X - dragStartScreen.X;
                var deltaY = point.Y - dragStartScreen.Y;
                if (!isDragging && Math.Abs(deltaX) < 4 && Math.Abs(deltaY) < 4) return;

                isDragging = true;
                MoveInsideScreen(dragWindowLeft + deltaX, dragWindowTop + deltaY);
                e.Handled = true;
            };
            MouseLeftButtonUp += (s, e) =>
            {
                if (IsMouseCaptured) ReleaseMouseCapture();
                dragCandidate = false;
                isDragging = false;
                e.Handled = true;
            };
            MouseWheel += (s, e) =>
            {
                if (locked) return;
                scale = Math.Max(0.1, Math.Min(8.0, scale * (e.Delta > 0 ? 1.1 : 1 / 1.1)));
                UpdateSize();
                e.Handled = true;
            };
            MouseRightButtonUp += (s, e) =>
            {
                ShowContextMenu();
                e.Handled = true;
            };
            PreviewKeyDown += (s, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.None) return;
                if (e.Key == Key.Escape) Close();
                else if (e.Key == Key.OemOpenBrackets) RotateImage(-90);
                else if (e.Key == Key.OemCloseBrackets) RotateImage(90);
                else if (e.Key == Key.M) MirrorImage();
                else return;
                e.Handled = true;
            };
            Loaded += (s, e) =>
            {
                RegisterPin(this);
                MoveInsideScreen(Left, Top);
            };
            Closed += (s, e) => UnregisterPin(this);
        }

        private void BuildToolbar()
        {
            toolbar.Orientation = Orientation.Horizontal;
            toolbar.HorizontalAlignment = HorizontalAlignment.Right;
            toolbar.VerticalAlignment = VerticalAlignment.Top;
            toolbar.Margin = new Thickness(8);
            toolbar.Background = new SolidColorBrush(Color.FromArgb(185, 24, 28, 36));
            toolbar.Visibility = Visibility.Collapsed;
            AddToolbarButton("复制", (s, e) => CopySourceToClipboard());
            AddToolbarButton("保存", (s, e) => SaveAsPng());
            AddToolbarButton("关闭", (s, e) => Close());
        }

        private void AddToolbarButton(string text, RoutedEventHandler handler)
        {
            var button = new Button
            {
                Content = text,
                Height = 26,
                MinWidth = 44,
                Margin = new Thickness(2),
                Padding = new Thickness(6, 2, 6, 2),
                Style = new ViewerUiTheme(false).ToolbarButtonStyle(radius: 5),
                Cursor = Cursors.Hand,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255))
            };
            button.Click += handler;
            toolbar.Children.Add(button);
        }

        private void UpdateSize()
        {
            Width = Math.Max(1, displayBaseWidth * scale);
            Height = Math.Max(1, displayBaseHeight * scale);
            image.Width = Width;
            image.Height = Height;
            imageFrame.Width = Width;
            imageFrame.Height = Height;
            MoveInsideScreen(Left, Top);
        }

        private void SetSource(BitmapSource newSource, bool resetScale)
        {
            if (newSource == null) return;
            if (newSource.CanFreeze) newSource.Freeze();
            source = newSource;
            image.Source = source;
            if (resetScale)
            {
                scale = 1.0;
                displayBaseWidth = Math.Max(1, source.PixelWidth);
                displayBaseHeight = Math.Max(1, source.PixelHeight);
                originalSource = source;
                originalDisplayWidth = displayBaseWidth;
                originalDisplayHeight = displayBaseHeight;
            }
            UpdateSize();
        }

        private void SetScale(double value)
        {
            scale = Math.Max(0.1, Math.Min(8.0, value));
            UpdateSize();
        }

        private void RotateImage(int angle)
        {
            TransformImage(new RotateTransform(angle), true);
        }

        private void MirrorImage()
        {
            // Mirror the image as currently displayed, including previous rotations.
            TransformImage(new ScaleTransform(-1, 1), false);
        }

        private void TransformImage(Transform transform, bool swapDimensions)
        {
            // Materialize once: repeated operations must not retain a bitmap chain.
            // Copy/save already use source, so exported pixels match the displayed image.
            var transformed = new WriteableBitmap(new TransformedBitmap(source, transform));
            transformed.Freeze();
            double centerX = Left + Width / 2, centerY = Top + Height / 2;
            if (swapDimensions)
            {
                double width = displayBaseWidth;
                displayBaseWidth = displayBaseHeight;
                displayBaseHeight = width;
            }
            SetSource(transformed, false);
            MoveInsideScreen(centerX - Width / 2, centerY - Height / 2);
        }

        private void RestoreOriginal()
        {
            double centerX = Left + Width / 2, centerY = Top + Height / 2;
            displayBaseWidth = originalDisplayWidth;
            displayBaseHeight = originalDisplayHeight;
            SetSource(originalSource, false);
            MoveInsideScreen(centerX - Width / 2, centerY - Height / 2);
        }

        private void FitToScreen()
        {
            var bounds = GetVirtualScreenBounds();
            var ratio = Math.Min(bounds.Width / Math.Max(displayBaseWidth, 1), bounds.Height / Math.Max(displayBaseHeight, 1));
            SetScale(Math.Max(0.1, Math.Min(1.0, ratio)));
        }

        private void ToggleToolbar()
        {
            toolbarVisible = !toolbarVisible;
            toolbar.Visibility = toolbarVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ToggleShadow()
        {
            shadowVisible = !shadowVisible;
            ApplyShadow();
        }

        private void SetImageOpacity(double value)
        {
            imageOpacity = Math.Max(0.2, Math.Min(1.0, value));
            imageFrame.Opacity = imageOpacity;
        }

        private void ApplyShadow()
        {
            imageFrame.Effect = shadowVisible
                ? new DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Opacity = 0.45, Color = Colors.Black }
                : null;
        }

        private Point GetCursorScreenPoint()
        {
            NativeMethods.Win32Point point;
            NativeMethods.GetCursorPos(out point);
            var screenPoint = new Point(point.X, point.Y);
            var source = PresentationSource.FromVisual(this);
            if (source != null && source.CompositionTarget != null)
            {
                return source.CompositionTarget.TransformFromDevice.Transform(screenPoint);
            }
            return screenPoint;
        }

        private Rect GetVirtualScreenBounds()
        {
            var bounds = Forms.SystemInformation.VirtualScreen;
            var topLeft = new Point(bounds.Left, bounds.Top);
            var bottomRight = new Point(bounds.Right, bounds.Bottom);
            var source = PresentationSource.FromVisual(this);
            if (source != null && source.CompositionTarget != null)
            {
                topLeft = source.CompositionTarget.TransformFromDevice.Transform(topLeft);
                bottomRight = source.CompositionTarget.TransformFromDevice.Transform(bottomRight);
            }
            return new Rect(topLeft, bottomRight);
        }

        private void MoveInsideScreen(double desiredLeft, double desiredTop)
        {
            var bounds = GetVirtualScreenBounds();
            // Width/Height are updated before WPF lays out a rotated window.
            var width = Math.Max(Width, 1);
            var height = Math.Max(Height, 1);

            var minLeft = bounds.Left;
            var minTop = bounds.Top;
            var maxLeft = bounds.Right - width;
            var maxTop = bounds.Bottom - height;

            Left = width >= bounds.Width ? minLeft : Math.Max(minLeft, Math.Min(desiredLeft, maxLeft));
            Top = height >= bounds.Height ? minTop : Math.Max(minTop, Math.Min(desiredTop, maxTop));
        }

        private void ShowContextMenu()
        {
            var menu = CreateContextMenu();
            menu.PlacementTarget = this;
            menu.IsOpen = true;
        }

        private ContextMenu CreateContextMenu()
        {
            var menu = new ContextMenu();
            var tip = new MenuItem { Header = "滚轮缩放 · 拖拽移动 · Esc 关闭", IsEnabled = false };
            menu.Items.Add(tip);
            menu.Items.Add(new Separator());

            AddMenuItem(menu, "复制图像", (s, e) => CopySourceToClipboard());
            AddMenuItem(menu, "图像另存为...", (s, e) => SaveAsPng());
            menu.Items.Add(new Separator());

            AddMenuItem(menu, "向左旋转 90°", (s, e) => RotateImage(-90)).InputGestureText = "[";
            AddMenuItem(menu, "向右旋转 90°", (s, e) => RotateImage(90)).InputGestureText = "]";
            AddMenuItem(menu, "水平镜像", (s, e) => MirrorImage()).InputGestureText = "M";
            menu.Items.Add(new Separator());

            var toolbarItem = AddMenuItem(menu, "显示工具条", (s, e) => ToggleToolbar());
            toolbarItem.IsCheckable = true;
            toolbarItem.IsChecked = toolbarVisible;

            var shadowItem = AddMenuItem(menu, "窗口阴影", (s, e) => ToggleShadow());
            shadowItem.IsCheckable = true;
            shadowItem.IsChecked = shadowVisible;
            menu.Items.Add(new Separator());

            menu.Items.Add(CreateZoomMenu());
            menu.Items.Add(CreateOpacityMenu());
            menu.Items.Add(CreateProcessingMenu());
            menu.Items.Add(new Separator());

            AddMenuItem(menu, "粘贴", (s, e) => PasteClipboardAsPin()).IsEnabled = Clipboard.ContainsImage();
            AddMenuItem(menu, "替换为文件...", (s, e) => ReplaceFromFile());
            var groupMenu = new MenuItem { Header = "移动到分组" };
            AddMenuItem(groupMenu, "默认分组", (s, e) => { });
            AddMenuItem(groupMenu, "新建分组...", (s, e) => { }).IsEnabled = false;
            menu.Items.Add(groupMenu);
            menu.Items.Add(CreatePinManagementMenu());
            var folderItem = AddMenuItem(menu, "在文件夹中查看", (s, e) => ShowSavedFileInFolder());
            folderItem.IsEnabled = !string.IsNullOrEmpty(savedPath) && File.Exists(savedPath);
            menu.Items.Add(new Separator());

            AddMenuItem(menu, "关闭", (s, e) => Close());
            var lockItem = AddMenuItem(menu, "锁定", (s, e) => ToggleLock());
            lockItem.IsCheckable = true;
            lockItem.IsChecked = locked;
            menu.Items.Add(new Separator());

            menu.Items.Add(CreateSizeMenu());
            return menu;
        }

        private MenuItem CreateZoomMenu()
        {
            var menu = new MenuItem { Header = "缩放" };
            AddMenuItem(menu, "适合屏幕", (s, e) => FitToScreen());
            AddMenuItem(menu, "50%", (s, e) => SetScale(0.5));
            AddMenuItem(menu, "100%", (s, e) => SetScale(1.0));
            AddMenuItem(menu, "200%", (s, e) => SetScale(2.0));
            AddMenuItem(menu, "400%", (s, e) => SetScale(4.0));
            return menu;
        }

        private MenuItem CreateOpacityMenu()
        {
            var menu = new MenuItem { Header = "透明度" };
            AddOpacityMenuItem(menu, "100%", 1.0);
            AddOpacityMenuItem(menu, "85%", 0.85);
            AddOpacityMenuItem(menu, "70%", 0.7);
            AddOpacityMenuItem(menu, "50%", 0.5);
            AddOpacityMenuItem(menu, "35%", 0.35);
            return menu;
        }

        private void AddOpacityMenuItem(MenuItem menu, string label, double value)
        {
            var item = AddMenuItem(menu, label, (s, e) => SetImageOpacity(value));
            item.IsCheckable = true;
            item.IsChecked = Math.Abs(imageOpacity - value) < 0.01;
        }

        private MenuItem CreateProcessingMenu()
        {
            var menu = new MenuItem { Header = "图像处理" };
            AddMenuItem(menu, "原图", (s, e) => RestoreOriginal());
            AddMenuItem(menu, "灰度", (s, e) => SetSource(CreateGrayscaleBitmap(source), false));
            AddMenuItem(menu, "反色", (s, e) => SetSource(CreateInvertedBitmap(source), false));
            return menu;
        }

        private MenuItem CreateSizeMenu()
        {
            var menu = new MenuItem { Header = string.Format("{0} × {1}", source.PixelWidth, source.PixelHeight) };
            AddMenuItem(menu, "100%", (s, e) => SetScale(1.0));
            AddMenuItem(menu, "复制尺寸", (s, e) => ClipboardHelper.SetTextAsync(string.Format("{0} × {1}", source.PixelWidth, source.PixelHeight), this, null));
            return menu;
        }

        private MenuItem CreatePinManagementMenu()
        {
            var menu = new MenuItem { Header = "贴图管理" };
            AddMenuItem(menu, "显示全部工具条", (s, e) => SetAllToolbars(true));
            AddMenuItem(menu, "隐藏全部工具条", (s, e) => SetAllToolbars(false));
            AddMenuItem(menu, "全部恢复不透明", (s, e) => SetAllOpacity(1.0));
            AddMenuItem(menu, "关闭其它贴图", (s, e) => CloseOtherPins(this));
            AddMenuItem(menu, "关闭全部贴图", (s, e) => CloseAllPins());
            return menu;
        }

        private void CopySourceToClipboard()
        {
            ClipboardHelper.TrySetImage(source, this);
        }

        private MenuItem AddMenuItem(ItemsControl menu, string header, RoutedEventHandler handler)
        {
            var item = new MenuItem { Header = header };
            item.Click += handler;
            menu.Items.Add(item);
            return item;
        }

        private void ToggleLock()
        {
            locked = !locked;
            Cursor = locked ? Cursors.Arrow : Cursors.SizeAll;
        }

        private void SetToolbarVisible(bool visible)
        {
            toolbarVisible = visible;
            toolbar.Visibility = toolbarVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        private void PasteClipboardAsPin()
        {
            if (!Clipboard.ContainsImage()) return;
            var clipboardImage = Clipboard.GetImage();
            if (clipboardImage == null) return;
            if (clipboardImage.CanFreeze) clipboardImage.Freeze();
            var pinned = new PinnedImageWindow(clipboardImage)
            {
                Left = Left + 24,
                Top = Top + 24
            };
            pinned.Show();
        }

        private void ReplaceFromFile()
        {
            var dialog = new Forms.OpenFileDialog
            {
                Title = "替换为文件",
                Filter = "Image files|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.ico|All files|*.*"
            };
            if (dialog.ShowDialog() != Forms.DialogResult.OK) return;

            using (var stream = File.Open(dialog.FileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var loaded = new BitmapImage();
                loaded.BeginInit();
                loaded.CacheOption = BitmapCacheOption.OnLoad;
                loaded.StreamSource = stream;
                loaded.EndInit();
                loaded.Freeze();
                SetSource(loaded, true);
                savedPath = dialog.FileName;
            }
        }

        private void ShowSavedFileInFolder()
        {
            if (string.IsNullOrEmpty(savedPath) || !File.Exists(savedPath)) return;
            System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + savedPath + "\"");
        }

        private BitmapSource CreateGrayscaleBitmap(BitmapSource input)
        {
            var formatted = new FormatConvertedBitmap(input, PixelFormats.Gray8, null, 0);
            formatted.Freeze();
            return formatted;
        }

        private BitmapSource CreateInvertedBitmap(BitmapSource input)
        {
            var formatted = new FormatConvertedBitmap(input, PixelFormats.Bgra32, null, 0);
            var stride = formatted.PixelWidth * 4;
            var pixels = new byte[stride * formatted.PixelHeight];
            formatted.CopyPixels(pixels, stride, 0);
            for (var i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = (byte)(255 - pixels[i]);
                pixels[i + 1] = (byte)(255 - pixels[i + 1]);
                pixels[i + 2] = (byte)(255 - pixels[i + 2]);
            }
            var result = BitmapSource.Create(formatted.PixelWidth, formatted.PixelHeight, formatted.DpiX, formatted.DpiY, PixelFormats.Bgra32, null, pixels, stride);
            result.Freeze();
            return result;
        }

        private void SaveAsPng()
        {
            var dialog = new Forms.SaveFileDialog
            {
                Title = "保存贴图",
                FileName = "RongView-Snip-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png",
                Filter = "PNG image|*.png",
                FilterIndex = 1
            };
            var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (!string.IsNullOrEmpty(pictures) && Directory.Exists(pictures)) dialog.InitialDirectory = pictures;
            if (dialog.ShowDialog() != Forms.DialogResult.OK) return;

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var stream = File.Create(dialog.FileName))
            {
                encoder.Save(stream);
            }
            savedPath = dialog.FileName;
        }

        private static void RegisterPin(PinnedImageWindow pin)
        {
            if (pin == null || OpenPins.Contains(pin)) return;
            OpenPins.Add(pin);
        }

        private static void UnregisterPin(PinnedImageWindow pin)
        {
            OpenPins.Remove(pin);
        }

        private static List<PinnedImageWindow> GetOpenPins()
        {
            return OpenPins.Where(pin => pin != null && pin.IsLoaded).ToList();
        }

        private static void SetAllToolbars(bool visible)
        {
            foreach (var pin in GetOpenPins())
            {
                pin.SetToolbarVisible(visible);
            }
        }

        private static void SetAllOpacity(double value)
        {
            foreach (var pin in GetOpenPins())
            {
                pin.SetImageOpacity(value);
            }
        }

        private static void CloseOtherPins(PinnedImageWindow current)
        {
            foreach (var pin in GetOpenPins())
            {
                if (!ReferenceEquals(pin, current))
                {
                    pin.Close();
                }
            }
        }

        private static void CloseAllPins()
        {
            foreach (var pin in GetOpenPins())
            {
                pin.Close();
            }
        }
    }

}
