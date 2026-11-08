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
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace RongView
{
    internal partial class SnipOverlayWindow : Window
    {
        private enum SnipTool
        {
            Select,
            Rectangle,
            Ellipse,
            Pen,
            Arrow,
            Mosaic,
            Text,
            Eraser
        }

        private enum ResizeHandle
        {
            None,
            Left,
            Top,
            Right,
            Bottom,
            TopLeft,
            TopRight,
            BottomLeft,
            BottomRight
        }

        private enum InteractionMode
        {
            Selecting,
            Ready,
            MovingSelection,
            ResizingSelection,
            MovingAnnotation,
            ResizingAnnotation,
            DrawingAnnotation
        }

        private sealed class AspectRatioPreset
        {
            public string Label;
            public double Ratio;

            public AspectRatioPreset(string label, double ratio)
            {
                Label = label;
                Ratio = ratio;
            }
        }

        private readonly Grid root = new Grid();
        private readonly Canvas overlayCanvas = new Canvas();
        private readonly Canvas annotationCanvas = new Canvas();
        private readonly Border toolBarHost = new Border();
        private readonly WrapPanel toolBar = new WrapPanel();
        private Brush annotationBrush = Brushes.Red;
        private bool exportInProgress;
        private readonly Border aspectRatioHost = new Border();
        private readonly Dictionary<Button, AspectRatioPreset> aspectRatioButtons = new Dictionary<Button, AspectRatioPreset>();
        private readonly RectangleGeometry selectionGeometry = new RectangleGeometry();
        private readonly System.Windows.Shapes.Path dimPath;
        private readonly System.Windows.Shapes.Rectangle hoverRectangle = new System.Windows.Shapes.Rectangle();
        private readonly System.Windows.Shapes.Rectangle selectionRectangle = new System.Windows.Shapes.Rectangle();
        private readonly System.Windows.Shapes.Rectangle annotationSelectionRectangle = new System.Windows.Shapes.Rectangle();
        private readonly System.Windows.Shapes.Ellipse strokePreviewCircle = new System.Windows.Shapes.Ellipse();
        private readonly TextBlock hintText = new TextBlock();
        private readonly Border colorInfoHost = new Border();
        private readonly Image magnifierImage = new Image();
        private readonly System.Windows.Shapes.Rectangle colorSwatch = new System.Windows.Shapes.Rectangle();
        private readonly TextBlock colorInfoText = new TextBlock();
        private readonly Dictionary<SnipTool, Button> annotationToolButtons = new Dictionary<SnipTool, Button>();
        private readonly List<Button> snipToolButtons = new List<Button>();
        private string currentColorValue = "#000000";
        private string currentRgbValue = "RGB 0, 0, 0";
        private sealed class AnnotationHistoryEntry
        {
            public AnnotationSnapshot Before;
            public AnnotationSnapshot After;
        }

        private readonly Stack<AnnotationHistoryEntry> undoStack = new Stack<AnnotationHistoryEntry>();
        private readonly Stack<AnnotationHistoryEntry> redoStack = new Stack<AnnotationHistoryEntry>();
        private Button undoButton;
        private Button redoButton;
        private readonly DispatcherTimer strokePreviewTimer = new DispatcherTimer();
        private readonly DispatcherTimer overlayStabilizationTimer = new DispatcherTimer();
        private readonly BitmapSource desktopImage;
        private readonly BitmapSource colorSampleImage;
        private readonly Image desktopImageView;
        private readonly RectangleGeometry desktopBoundsGeometry = new RectangleGeometry();
        private readonly Drawing.Rectangle virtualBounds;
        private readonly NativeMethods.WindowCaptureTarget preferredWindowTarget;
        private Rect virtualBoundsDip;
        private double dpiScaleX;
        private double dpiScaleY;
        private Point startPoint;
        private Point editStartPoint;
        private Point moveStartPoint;
        private Rect moveStartSelection;
        private Rect resizeStartSelection;
        private Rect annotationStartBounds;
        private Rect currentSelection;
        private Rect hoverSelection;
        private NativeMethods.WindowCaptureTarget hoverWindowTarget;
        private readonly List<NativeMethods.WindowCaptureTarget> hoverWindowCandidates = new List<NativeMethods.WindowCaptureTarget>();
        private int hoverWindowCandidateIndex = -1;
        private int hoverWindowCandidateIndexBeforeAlt = -1;
        private bool wholeWindowModifierApplied;
        private bool dragging;
        private bool editing;
        private bool movingSelection;
        private bool resizingSelection;
        private ResizeHandle activeResizeHandle = ResizeHandle.None;
        private ResizeHandle activeAnnotationResizeHandle = ResizeHandle.None;
        private bool hasHoverSelection;
        private bool annotationToolSelected;
        private Button smallerTextButton;
        private Button largerTextButton;
        private InteractionMode interactionMode = InteractionMode.Selecting;
        private SnipTool activeTool = SnipTool.Select;
        private UIElement activeElement;
        private UIElement selectedAnnotation;
        private double annotationStrokeThickness = 3;
        private double annotationTextFontSize = 20;
        private IntPtr overlayHandle;
        private HwndSource overlaySource;
        private readonly bool lightTheme;
        private double selectedAspectRatio;
        private DateTime overlayRevealDeadlineUtc;
        private double previousRenderScaleX;
        private double previousRenderScaleY;
        private int stableOverlayLayoutPasses;
        private string overlayStabilizationReason = "initial";
        private bool overlayRevealed;
        private bool preferredWindowSelectionInitialized;
        private bool preferredWindowSelectionPinned;
        private bool hasPreferredPointerPosition;
        private NativeMethods.Win32Point preferredPointerPosition;
        private const int RequiredStableOverlayLayoutPasses = 3;
        private static readonly TimeSpan OverlayRevealTimeout = TimeSpan.FromMilliseconds(650);

        public SnipOverlayWindow()
            : this(false)
        {
        }

        public SnipOverlayWindow(bool lightTheme)
            : this(lightTheme, ScreenCaptureHelper.CaptureVirtualScreenSnapshot())
        {
        }

        public SnipOverlayWindow(bool lightTheme, Drawing.Rectangle currentVirtualBounds, Size currentDpiScale)
            : this(
                lightTheme,
                new ScreenCaptureSnapshot(
                    new ScreenCaptureGeometry(currentVirtualBounds, currentDpiScale),
                    ScreenCaptureHelper.CaptureVirtualScreen(currentVirtualBounds)))
        {
        }

        internal SnipOverlayWindow(
            bool lightTheme,
            Drawing.Rectangle currentVirtualBounds,
            Size currentDpiScale,
            NativeMethods.WindowCaptureTarget preferredWindowTarget)
            : this(
                lightTheme,
                new ScreenCaptureSnapshot(
                    new ScreenCaptureGeometry(currentVirtualBounds, currentDpiScale),
                    ScreenCaptureHelper.CaptureVirtualScreen(currentVirtualBounds)),
                preferredWindowTarget)
        {
        }

        public SnipOverlayWindow(bool lightTheme, ScreenCaptureSnapshot snapshot)
            : this(lightTheme, snapshot, null)
        {
        }

        public SnipOverlayWindow(bool lightTheme, ScreenCaptureSnapshot snapshot, NativeMethods.WindowCaptureTarget preferredWindowTarget)
        {
            if (snapshot == null) throw new ArgumentNullException("snapshot");
            this.lightTheme = lightTheme;
            this.preferredWindowTarget = preferredWindowTarget;
            virtualBounds = snapshot.Geometry.PixelBounds;
            dpiScaleX = snapshot.Geometry.DpiScaleX;
            dpiScaleY = snapshot.Geometry.DpiScaleY;
            virtualBoundsDip = snapshot.Geometry.DipBounds;
            desktopImage = snapshot.Image;
            colorSampleImage = desktopImage.Format == PixelFormats.Bgra32
                ? desktopImage
                : new FormatConvertedBitmap(desktopImage, PixelFormats.Bgra32, null, 0);

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = false;
            ShowInTaskbar = false;
            Topmost = true;
            Left = virtualBoundsDip.Left;
            Top = virtualBoundsDip.Top;
            Width = virtualBoundsDip.Width;
            Height = virtualBoundsDip.Height;
            Background = Brushes.Black;
            Cursor = Cursors.Cross;
            Focusable = true;
            // Creating a WPF HWND after the owner has spent a long time minimized can
            // briefly expose the owner's stale render-DPI transform. Keep the overlay
            // invisible until its HWND, WPF render target and captured bitmap all agree.
            Opacity = 0;

            Content = root;

            desktopImageView = new Image
            {
                Source = desktopImage,
                Stretch = Stretch.Fill,
                Width = virtualBoundsDip.Width,
                Height = virtualBoundsDip.Height,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            };
            root.Children.Add(desktopImageView);

            desktopBoundsGeometry.Rect = new Rect(0, 0, virtualBoundsDip.Width, virtualBoundsDip.Height);
            dimPath = new System.Windows.Shapes.Path
            {
                Fill = new SolidColorBrush(Color.FromArgb(115, 0, 0, 0)),
                Data = new CombinedGeometry(
                    GeometryCombineMode.Exclude,
                    desktopBoundsGeometry,
                    selectionGeometry)
            };
            root.Children.Add(dimPath);

            root.Children.Add(annotationCanvas);
            root.Children.Add(overlayCanvas);
            ConfigureRectangle(hoverRectangle, Color.FromRgb(255, 214, 80), 1.5, new DoubleCollection { 4, 3 });
            ConfigureRectangle(selectionRectangle, Color.FromRgb(46, 168, 255), 2.0, null);
            ConfigureRectangle(annotationSelectionRectangle, Color.FromRgb(80, 220, 255), 1.5, new DoubleCollection { 4, 2 });
            overlayCanvas.Children.Add(hoverRectangle);
            overlayCanvas.Children.Add(selectionRectangle);
            overlayCanvas.Children.Add(annotationSelectionRectangle);
            overlayCanvas.Children.Add(strokePreviewCircle);
            hoverRectangle.Visibility = Visibility.Collapsed;
            selectionRectangle.Visibility = Visibility.Collapsed;
            annotationSelectionRectangle.Visibility = Visibility.Collapsed;
            strokePreviewCircle.Visibility = Visibility.Collapsed;
            strokePreviewCircle.Fill = new SolidColorBrush(Color.FromArgb(150, 255, 0, 0));
            strokePreviewCircle.Stroke = Brushes.White;
            strokePreviewCircle.StrokeThickness = 1;
            strokePreviewCircle.IsHitTestVisible = false;

            hintText.Text = "移动鼠标识别窗口或应用内面板，单击截取；滚轮切换父/子区域，按住 Alt 选择整个应用窗口，也可拖拽选择。Esc 取消";
            hintText.Foreground = Brushes.White;
            hintText.Background = new SolidColorBrush(Color.FromArgb(170, 20, 24, 32));
            hintText.Padding = new Thickness(10, 6, 10, 6);
            hintText.FontFamily = new FontFamily("Segoe UI");
            hintText.FontSize = 13;
            Canvas.SetLeft(hintText, 16);
            Canvas.SetTop(hintText, 16);
            overlayCanvas.Children.Add(hintText);
            BuildColorInfo();
            overlayCanvas.Children.Add(colorInfoHost);
            BuildAspectRatioPanel();
            overlayCanvas.Children.Add(aspectRatioHost);
            BuildSnipToolbar();
            overlayCanvas.Children.Add(toolBarHost);

            SourceInitialized += (s, e) =>
            {
                overlayHandle = new WindowInteropHelper(this).Handle;
                overlaySource = HwndSource.FromHwnd(overlayHandle);
                if (overlaySource != null) overlaySource.AddHook(OnOverlayWindowMessage);
                SynchronizeOverlayToRenderDpi();
                EnforcePixelBounds();
            };
            Loaded += (s, e) =>
            {
                Activate();
                BeginOverlayStabilization("initial");
            };
            Closing += (s, e) => textResultOwnerClosing = true;
            Closed += (s, e) =>
            {
                if (textResultWindow != null) textResultWindow.Close();
                overlayStabilizationTimer.Stop();
                if (overlaySource != null)
                {
                    overlaySource.RemoveHook(OnOverlayWindowMessage);
                    overlaySource = null;
                }
            };
            overlayStabilizationTimer.Interval = TimeSpan.FromMilliseconds(16);
            overlayStabilizationTimer.Tick += StabilizeOverlayLayout;
            strokePreviewTimer.Interval = TimeSpan.FromMilliseconds(850);
            strokePreviewTimer.Tick += (s, e) =>
            {
                strokePreviewTimer.Stop();
                strokePreviewCircle.Visibility = Visibility.Collapsed;
            };
            MouseMove += OnMouseMove;
            MouseLeftButtonDown += OnMouseLeftButtonDown;
            MouseLeftButtonUp += OnMouseLeftButtonUp;
            MouseWheel += OnSnipMouseWheel;
            MouseRightButtonDown += (s, e) =>
            {
                if (exportInProgress) { e.Handled = true; return; }
                if (interactionMode == InteractionMode.Selecting) Close();
                else { CancelCurrentAnnotationAction(); SelectAnnotationTool(SnipTool.Select); }
                e.Handled = true;
            };
            PreviewKeyDown += OnPreviewKeyDown;
            PreviewKeyUp += OnPreviewKeyUp;
        }

        private IntPtr OnOverlayWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WmDpiChanged = 0x02E0;
            if (message == WmDpiChanged && IsLoaded)
            {
                Dispatcher.BeginInvoke(
                    new Action(() => BeginOverlayStabilization("dpi-change")),
                    DispatcherPriority.Send);
            }
            return IntPtr.Zero;
        }

        private void BeginOverlayStabilization(string reason)
        {
            if (overlayHandle == IntPtr.Zero || !IsLoaded || !IsVisible) return;

            overlayStabilizationReason = string.IsNullOrWhiteSpace(reason) ? "unknown" : reason;
            overlayRevealDeadlineUtc = DateTime.UtcNow + OverlayRevealTimeout;
            stableOverlayLayoutPasses = 0;
            previousRenderScaleX = 0;
            previousRenderScaleY = 0;
            overlayRevealed = false;
            Opacity = 0;
            if (!overlayStabilizationTimer.IsEnabled) overlayStabilizationTimer.Start();
            StabilizeOverlayLayout(null, EventArgs.Empty);
        }

        private void StabilizeOverlayLayout(object sender, EventArgs e)
        {
            if (overlayHandle == IntPtr.Zero || !IsLoaded || !IsVisible)
            {
                overlayStabilizationTimer.Stop();
                return;
            }

            var renderScale = SynchronizeOverlayToRenderDpi();
            EnforcePixelBounds();
            UpdateLayout();

            NativeMethods.NativeRect actualBounds;
            var exactWindowBounds = NativeMethods.TryGetWindowRect(overlayHandle, out actualBounds) &&
                                    actualBounds.Left == virtualBounds.Left &&
                                    actualBounds.Top == virtualBounds.Top &&
                                    actualBounds.Width == virtualBounds.Width &&
                                    actualBounds.Height == virtualBounds.Height;
            var renderedPixelWidth = desktopImageView.ActualWidth * renderScale.Width;
            var renderedPixelHeight = desktopImageView.ActualHeight * renderScale.Height;
            var exactContentBounds = Math.Abs(renderedPixelWidth - virtualBounds.Width) <= 1.5 &&
                                     Math.Abs(renderedPixelHeight - virtualBounds.Height) <= 1.5;
            var stableRenderScale = Math.Abs(renderScale.Width - previousRenderScaleX) < 0.001 &&
                                    Math.Abs(renderScale.Height - previousRenderScaleY) < 0.001;

            stableOverlayLayoutPasses = exactWindowBounds && exactContentBounds && stableRenderScale
                ? stableOverlayLayoutPasses + 1
                : 0;
            previousRenderScaleX = renderScale.Width;
            previousRenderScaleY = renderScale.Height;

            var timedOut = DateTime.UtcNow >= overlayRevealDeadlineUtc;
            if (stableOverlayLayoutPasses < RequiredStableOverlayLayoutPasses && !timedOut) return;

            overlayStabilizationTimer.Stop();
            EnforcePixelBounds();
            UpdateLayout();
            renderedPixelWidth = desktopImageView.ActualWidth * renderScale.Width;
            renderedPixelHeight = desktopImageView.ActualHeight * renderScale.Height;
            Opacity = 1;
            overlayRevealed = true;
            InitializePreferredWindowSelection();
            UpdateAspectRatioPanelPosition(Mouse.GetPosition(this), true);
            WriteOverlayDiagnostics(renderScale, timedOut, renderedPixelWidth, renderedPixelHeight);
        }

        private Size SynchronizeOverlayToRenderDpi()
        {
            Size liveScale;
            if (!ScreenCaptureHelper.TryGetVisualDpiScale(this, out liveScale))
            {
                liveScale = ScreenCaptureHelper.GetDpiScaleForWindow(
                    overlayHandle,
                    new Size(dpiScaleX, dpiScaleY));
            }
            liveScale = new Size(
                ScreenCaptureHelper.NormalizeScale(liveScale.Width),
                ScreenCaptureHelper.NormalizeScale(liveScale.Height));
            if (Math.Abs(liveScale.Width - dpiScaleX) < 0.001 &&
                Math.Abs(liveScale.Height - dpiScaleY) < 0.001) return liveScale;

            dpiScaleX = liveScale.Width;
            dpiScaleY = liveScale.Height;
            virtualBoundsDip = new Rect(
                virtualBounds.Left / dpiScaleX,
                virtualBounds.Top / dpiScaleY,
                virtualBounds.Width / dpiScaleX,
                virtualBounds.Height / dpiScaleY);
            Left = virtualBoundsDip.Left;
            Top = virtualBoundsDip.Top;
            Width = virtualBoundsDip.Width;
            Height = virtualBoundsDip.Height;
            desktopImageView.Width = virtualBoundsDip.Width;
            desktopImageView.Height = virtualBoundsDip.Height;
            desktopBoundsGeometry.Rect = new Rect(0, 0, virtualBoundsDip.Width, virtualBoundsDip.Height);
            return liveScale;
        }

        private void EnforcePixelBounds()
        {
            NativeMethods.SetWindowPixelBounds(overlayHandle, virtualBounds);
        }

        private void WriteOverlayDiagnostics(Size renderScale, bool timedOut, double renderedPixelWidth, double renderedPixelHeight)
        {
            if (overlayHandle == IntPtr.Zero) return;

            NativeMethods.NativeRect actual;
            var actualText = NativeMethods.TryGetWindowRect(overlayHandle, out actual)
                ? actual.Left + "," + actual.Top + " " + actual.Width + "x" + actual.Height
                : "unavailable";
            RongViewDiagnostics.LogInfo(
                "Screenshot.Overlay",
                "requested=" + virtualBounds.Left + "," + virtualBounds.Top + " " + virtualBounds.Width + "x" + virtualBounds.Height +
                "; actual=" + actualText +
                "; scale=" + dpiScaleX.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "x" +
                dpiScaleY.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) +
                "; renderScale=" + renderScale.Width.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "x" +
                renderScale.Height.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) +
                "; contentPixels=" + Math.Round(renderedPixelWidth).ToString(System.Globalization.CultureInfo.InvariantCulture) + "x" +
                Math.Round(renderedPixelHeight).ToString(System.Globalization.CultureInfo.InvariantCulture) +
                "; bitmap=" + desktopImage.PixelWidth + "x" + desktopImage.PixelHeight +
                "; reveal=" + (timedOut ? "timeout" : "stable") +
                "; reason=" + overlayStabilizationReason +
                "; opacity=" + Opacity.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) +
                "; revealed=" + overlayRevealed);
        }

        private void ConfigureRectangle(System.Windows.Shapes.Rectangle rectangle, Color strokeColor, double thickness, DoubleCollection dash)
        {
            rectangle.Stroke = new SolidColorBrush(strokeColor);
            rectangle.StrokeThickness = thickness;
            rectangle.Fill = Brushes.Transparent;
            if (dash != null) rectangle.StrokeDashArray = dash;
            rectangle.IsHitTestVisible = false;
        }

        private void BuildColorInfo()
        {
            colorInfoHost.Background = new SolidColorBrush(Color.FromArgb(225, 18, 22, 30));
            colorInfoHost.BorderBrush = new SolidColorBrush(Color.FromArgb(130, 255, 255, 255));
            colorInfoHost.BorderThickness = new Thickness(1);
            colorInfoHost.CornerRadius = new CornerRadius(4);
            colorInfoHost.Padding = new Thickness(8, 5, 8, 5);
            colorInfoHost.IsHitTestVisible = false;
            colorInfoHost.Visibility = Visibility.Collapsed;

            var rootPanel = new StackPanel();
            colorInfoHost.Child = rootPanel;

            var magnifierFrame = new Grid
            {
                Width = 132,
                Height = 132,
                Background = Brushes.Black,
                ClipToBounds = true
            };
            rootPanel.Children.Add(magnifierFrame);

            magnifierImage.Stretch = Stretch.Fill;
            magnifierImage.Width = 132;
            magnifierImage.Height = 132;
            RenderOptions.SetBitmapScalingMode(magnifierImage, BitmapScalingMode.NearestNeighbor);
            magnifierFrame.Children.Add(magnifierImage);

            magnifierFrame.Children.Add(new Border
            {
                Width = 1,
                Background = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            magnifierFrame.Children.Add(new Border
            {
                Height = 1,
                Background = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)),
                VerticalAlignment = VerticalAlignment.Center
            });
            magnifierFrame.Children.Add(new Border
            {
                Width = 10,
                Height = 10,
                BorderBrush = Brushes.Red,
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });

            var colorRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 6, 0, 0)
            };
            rootPanel.Children.Add(colorRow);

            colorSwatch.Width = 22;
            colorSwatch.Height = 22;
            colorSwatch.Stroke = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255));
            colorSwatch.StrokeThickness = 1;
            colorSwatch.Margin = new Thickness(0, 1, 7, 0);
            colorRow.Children.Add(colorSwatch);

            colorInfoText.Foreground = Brushes.White;
            colorInfoText.FontFamily = new FontFamily("Consolas");
            colorInfoText.FontSize = 12;
            colorInfoText.LineHeight = 15;
            colorRow.Children.Add(colorInfoText);
        }

        private void BuildAspectRatioPanel()
        {
            aspectRatioHost.Background = new SolidColorBrush(Color.FromArgb(225, 31, 34, 40));
            aspectRatioHost.BorderBrush = new SolidColorBrush(Color.FromArgb(100, 255, 255, 255));
            aspectRatioHost.BorderThickness = new Thickness(1);
            aspectRatioHost.CornerRadius = new CornerRadius(7);
            aspectRatioHost.Padding = new Thickness(8, 8, 8, 7);
            aspectRatioHost.Width = 376;

            var panel = new StackPanel();
            aspectRatioHost.Child = panel;
            panel.Children.Add(new TextBlock
            {
                Text = "选择宽高比",
                Foreground = Brushes.White,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(1, 0, 0, 5)
            });

            var grid = new UniformGrid { Columns = 6 };
            panel.Children.Add(grid);
            var presets = new[]
            {
                new AspectRatioPreset("自适应", 0),
                new AspectRatioPreset("1:1", 1d),
                new AspectRatioPreset("2:3", 2d / 3d),
                new AspectRatioPreset("3:2", 3d / 2d),
                new AspectRatioPreset("3:4", 3d / 4d),
                new AspectRatioPreset("4:3", 4d / 3d),
                new AspectRatioPreset("4:5", 4d / 5d),
                new AspectRatioPreset("5:4", 5d / 4d),
                new AspectRatioPreset("9:16", 9d / 16d),
                new AspectRatioPreset("16:9", 16d / 9d),
                new AspectRatioPreset("21:9", 21d / 9d),
                new AspectRatioPreset("1:4", 1d / 4d),
                new AspectRatioPreset("4:1", 4d),
                new AspectRatioPreset("1:8", 1d / 8d),
                new AspectRatioPreset("8:1", 8d)
            };
            foreach (var preset in presets)
            {
                var button = CreateAspectRatioButton(preset);
                aspectRatioButtons[button] = preset;
                grid.Children.Add(button);
            }

            Canvas.SetLeft(aspectRatioHost, 16);
            Canvas.SetTop(aspectRatioHost, 52);
            UpdateAspectRatioButtonStates();
        }

        private Button CreateAspectRatioButton(AspectRatioPreset preset)
        {
            var content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var maxWidth = 30d;
            var maxHeight = 22d;
            double iconWidth;
            double iconHeight;
            if (preset.Ratio <= 0)
            {
                iconWidth = 24;
                iconHeight = 24;
            }
            else if (preset.Ratio >= 1)
            {
                iconWidth = maxWidth;
                iconHeight = Math.Max(5, maxWidth / preset.Ratio);
                if (iconHeight > maxHeight)
                {
                    iconHeight = maxHeight;
                    iconWidth = maxHeight * preset.Ratio;
                }
            }
            else
            {
                iconHeight = maxHeight;
                iconWidth = Math.Max(5, maxHeight * preset.Ratio);
            }

            var icon = new System.Windows.Shapes.Rectangle
            {
                Width = iconWidth,
                Height = iconHeight,
                RadiusX = 4,
                RadiusY = 4,
                Stroke = new SolidColorBrush(Color.FromRgb(205, 213, 224)),
                StrokeThickness = 1,
                Fill = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (preset.Ratio <= 0) icon.StrokeDashArray = new DoubleCollection { 3, 2 };
            Grid.SetRow(icon, 0);
            content.Children.Add(icon);

            var label = new TextBlock
            {
                Text = preset.Label,
                Foreground = Brushes.White,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(label, 1);
            content.Children.Add(label);

            var button = new Button
            {
                Content = content,
                Width = 56,
                Height = 59,
                Margin = new Thickness(2),
                Padding = new Thickness(2),
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Style = CreateSnipToolButtonStyle(false),
                Cursor = Cursors.Hand,
                ToolTip = preset.Ratio <= 0 ? "自由选择截图区域" : "锁定截图比例 " + preset.Label
            };
            button.Click += (s, e) =>
            {
                SelectAspectRatio(preset.Ratio);
                e.Handled = true;
            };
            return button;
        }

        private void SelectAspectRatio(double ratio)
        {
            var before = CaptureAnnotationSnapshot();
            selectedAspectRatio = ratio;
            UpdateAspectRatioButtonStates();
            UpdateAspectRatioPanelPosition(Mouse.GetPosition(this), true);
            if (currentSelection.Width < 8 || currentSelection.Height < 8 || ratio <= 0)
            {
                if (interactionMode != InteractionMode.Selecting) PushHistory(before, CaptureAnnotationSnapshot());
                return;
            }

            var oldSelection = currentSelection;
            var newSelection = FitSelectionToAspect(oldSelection, ratio);
            ScaleAnnotations(oldSelection, newSelection);
            UpdateSelectionVisual(newSelection);
            if (interactionMode != InteractionMode.Selecting) ShowToolbarNearSelection();
            if (interactionMode != InteractionMode.Selecting) PushHistory(before, CaptureAnnotationSnapshot());
        }

        private void UpdateAspectRatioButtonStates()
        {
            foreach (var pair in aspectRatioButtons)
            {
                var selected = Math.Abs(pair.Value.Ratio - selectedAspectRatio) < 0.00001;
                pair.Key.Background = selected
                    ? new SolidColorBrush(Color.FromArgb(105, 255, 255, 255))
                    : new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
                pair.Key.BorderBrush = selected ? Brushes.White : Brushes.Transparent;
                pair.Key.BorderThickness = selected ? new Thickness(2) : new Thickness(1);
            }
        }

        private Rect FitSelectionToAspect(Rect selection, double ratio)
        {
            selection = ClampSelection(selection);
            if (ratio <= 0 || selection.Width <= 0 || selection.Height <= 0) return selection;

            var width = selection.Width;
            var height = selection.Height;
            if (width / height > ratio) width = height * ratio; else height = width / ratio;
            var left = selection.Left + (selection.Width - width) / 2;
            var top = selection.Top + (selection.Height - height) / 2;
            return ClampSelection(new Rect(left, top, width, height));
        }

        private void BuildSnipToolbar()
        {
            toolBarHost.Visibility = Visibility.Collapsed;
            toolBarHost.Background = ThemeBrush("ToolbarSurface");
            toolBarHost.BorderBrush = ThemeBrush("Border");
            toolBarHost.BorderThickness = new Thickness(1);
            toolBarHost.CornerRadius = new CornerRadius(6);
            toolBarHost.Padding = new Thickness(6);
            toolBarHost.Child = toolBar;
            toolBar.Orientation = Orientation.Horizontal;
            toolBar.MaxWidth = Math.Max(160, virtualBoundsDip.Width - 32);

            AddAnnotationToolButton("rectangle", "矩形", SnipTool.Rectangle);
            AddAnnotationToolButton("ellipse", "椭圆", SnipTool.Ellipse);
            AddAnnotationToolButton("arrow", "箭头", SnipTool.Arrow);
            AddAnnotationToolButton("brush", "画笔", SnipTool.Pen);
            AddAnnotationToolButton("mosaic", "马赛克", SnipTool.Mosaic);
            AddAnnotationToolButton("type", "文字", SnipTool.Text);
            smallerTextButton = AddToolButton("A-", "缩小字号（Ctrl+滚轮）", () => ChangeTextFontSize(-2));
            largerTextButton = AddToolButton("A+", "放大字号（Ctrl+滚轮）", () => ChangeTextFontSize(2));
            AddAnnotationToolButton("eraser", "橡皮擦", SnipTool.Eraser);
            AddToolButton("color", "标注颜色", ShowAnnotationColorMenu);
            AddToolButton("weight", "笔画粗细（Ctrl+滚轮）", ShowAnnotationWeightMenu);
            AddSeparator();
            AddAnnotationToolButton("select", "选择 / 移动标注（V）；双击文字编辑", SnipTool.Select);
            undoButton = AddToolButton("undo", "撤销（Ctrl+Z）", UndoAnnotation);
            redoButton = AddToolButton("redo", "重做（Ctrl+Y）", RedoAnnotation);
            AddSeparator();
            var extractText = AddToolButton("ocr", UiText.Translate("提取文字"), ExtractSelectionText);
            var extractLabel = new StackPanel { Orientation = Orientation.Horizontal };
            extractLabel.Children.Add(CreateSnipIcon("ocr"));
            extractLabel.Children.Add(new TextBlock { Text = UiText.Translate("提取文字"), Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            extractText.Content = extractLabel;
            extractText.Width = 104;
            System.Windows.Automation.AutomationProperties.SetName(extractText, UiText.Translate("提取文字"));
            var translate = AddToolButton("translate", UiText.Translate("翻译成中文（联网）"), () => ShowSelectionTextResult(true));
            var translateLabel = new StackPanel { Orientation = Orientation.Horizontal };
            translateLabel.Children.Add(CreateSnipIcon("translate"));
            translateLabel.Children.Add(new TextBlock { Text = UiText.Translate("翻译"), Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            translate.Content = translateLabel;
            translate.Width = 78;
            System.Windows.Automation.AutomationProperties.SetName(translate, UiText.Translate("翻译成中文"));
            AddToolButton("save", "保存截图", SaveSelectionAsPng);
            AddToolButton("pin", "贴到屏幕", PinSelectionToScreen);
            AddToolButton("close", "退出截图", RequestCloseScreenshot, true);
            var done = AddToolButton("check", "完成并复制截图（Ctrl+C）", CopySelectionToClipboard);
            done.Foreground = ThemeBrush("Accent");
            UpdateToolButtonStates();
        }

        private void SelectAnnotationTool(SnipTool tool)
        {
            CommitTextHistory();
            activeTool = tool;
            annotationToolSelected = tool != SnipTool.Select;
            ClearSelectedAnnotation();
            Focus();
            foreach (var text in annotationCanvas.Children.OfType<TextBox>()) text.IsHitTestVisible = false;
            Cursor = tool == SnipTool.Select ? Cursors.Arrow : tool == SnipTool.Eraser ? Cursors.Hand : Cursors.Cross;
            UpdateToolButtonStates();
            if (interactionMode != InteractionMode.Selecting) ShowToolbarNearSelection();
        }

        private void OnSnipMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (exportInProgress) { e.Handled = true; return; }
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                if (interactionMode != InteractionMode.Selecting || hoverWindowCandidates.Count < 2) return;
                ApplyWholeWindowModifier(Keyboard.Modifiers.HasFlag(ModifierKeys.Alt));
                if (wholeWindowModifierApplied)
                {
                    e.Handled = true;
                    return;
                }
                var nextIndex = hoverWindowCandidateIndex + (e.Delta > 0 ? -1 : 1);
                nextIndex = Math.Max(0, Math.Min(hoverWindowCandidates.Count - 1, nextIndex));
                if (nextIndex != hoverWindowCandidateIndex)
                {
                    hoverWindowCandidateIndex = nextIndex;
                    ApplyHoverWindowTarget(hoverWindowCandidates[hoverWindowCandidateIndex]);
                }
                e.Handled = true;
                return;
            }
            if (activeTool == SnipTool.Text || selectedAnnotation as TextBox != null)
            {
                ChangeTextFontSize(e.Delta > 0 ? 2 : -2);
                e.Handled = true;
                return;
            }
            ChangeAnnotationWeight(annotationStrokeThickness + (e.Delta > 0 ? 1 : -1));
            ShowStrokePreview(Mouse.GetPosition(this));
            e.Handled = true;
        }

        private void ChangeTextFontSize(double delta)
        {
            CommitTextHistory();
            var before = CaptureAnnotationSnapshot();
            annotationTextFontSize = Math.Max(8, Math.Min(96, annotationTextFontSize + delta));
            var text = selectedAnnotation as TextBox;
            if (text != null)
            {
                text.FontSize = annotationTextFontSize;
                text.Width = Math.Max(text.MinWidth, text.ActualWidth + Math.Abs(delta) * 2);
                text.Height = double.NaN;
                UpdateAnnotationSelectionVisual();
            }
            PushHistory(before, CaptureAnnotationSnapshot());
            if (Keyboard.FocusedElement is TextBox) textBefore = CaptureAnnotationSnapshot();
        }

        private void ShowStrokePreview(Point point)
        {
            var size = Math.Max(4, annotationStrokeThickness);
            strokePreviewCircle.Width = size;
            strokePreviewCircle.Height = size;
            Canvas.SetLeft(strokePreviewCircle, point.X - size / 2);
            Canvas.SetTop(strokePreviewCircle, point.Y - size / 2);
            strokePreviewCircle.Visibility = Visibility.Visible;
            strokePreviewTimer.Stop();
            strokePreviewTimer.Start();
        }

        private void ApplyStrokeThickness(UIElement element, double thickness)
        {
            if (element == null) return;
            var shape = element as System.Windows.Shapes.Shape;
            if (shape != null)
            {
                shape.StrokeThickness = thickness;
            }
            var arrow = element as System.Windows.Shapes.Path;
            if (arrow != null && activeTool == SnipTool.Arrow)
            {
                arrow.Data = CreateArrowGeometry(editStartPoint, ClampPointToSelection(Mouse.GetPosition(this)), thickness);
            }
        }

        private Brush ThemeBrush(string role)
        {
            var hex = ThemeHex(role);
            if (hex.Length == 9 && hex[0] == '#')
            {
                var a = byte.Parse(hex.Substring(1, 2), System.Globalization.NumberStyles.HexNumber);
                var r = byte.Parse(hex.Substring(3, 2), System.Globalization.NumberStyles.HexNumber);
                var g = byte.Parse(hex.Substring(5, 2), System.Globalization.NumberStyles.HexNumber);
                var b = byte.Parse(hex.Substring(7, 2), System.Globalization.NumberStyles.HexNumber);
                return new SolidColorBrush(Color.FromArgb(a, r, g, b));
            }
            return (Brush)new BrushConverter().ConvertFromString(hex);
        }

        private string ThemeHex(string role)
        {
            switch (role)
            {
                case "ToolbarSurface": return lightTheme ? "#F7FFFFFF" : "#EB111820";
                case "Border": return lightTheme ? "#DAD8D2" : "#24313C";
                case "Icon": return lightTheme ? "#4D525A" : "#A8B4C2";
                case "IconHover": return lightTheme ? "#202123" : "#D8E2EE";
                case "IconPressed": return lightTheme ? "#111318" : "#F2F7FF";
                case "Hover": return lightTheme ? "#ECEBE7" : "#1A2631";
                case "Pressed": return lightTheme ? "#E3E1DC" : "#223343";
                case "Selection": return lightTheme ? "#E9E7E1" : "#223343";
                case "Separator": return lightTheme ? "#DAD8D2" : "#25313C";
                case "Accent": return "#10A37F";
                case "AccentSoft": return lightTheme ? "#7CCBB8" : "#2CC6A3";
                case "Danger": return lightTheme ? "#D1242F" : "#FF5C6A";
                default: return lightTheme ? "#202123" : "#EEF3FF";
            }
        }

        private void AddAnnotationToolButton(string iconKey, string tooltip, SnipTool tool)
        {
            var button = AddToolButton(iconKey, tooltip, () => SelectAnnotationTool(tool));
            annotationToolButtons[tool] = button;
        }

        private Button AddToolButton(string iconKey, string tooltip, Action action)
        {
            return AddToolButton(iconKey, tooltip, action, false);
        }

        private Button AddToolButton(string iconKey, string tooltip, Action action, bool danger)
        {
            var button = new Button
            {
                Content = CreateSnipIcon(iconKey),
                ToolTip = tooltip,
                Width = 38,
                Height = 36,
                Focusable = false,
                Margin = new Thickness(2, 0, 2, 0),
                Style = CreateSnipToolButtonStyle(danger),
                Cursor = Cursors.Arrow
            };
            button.Click += (s, e) =>
            {
                action();
                e.Handled = true;
            };
            snipToolButtons.Add(button);
            toolBar.Children.Add(button);
            return button;
        }

        private FrameworkElement CreateSnipIcon(string iconKey)
        {
            if (iconKey == "A-" || iconKey == "A+")
            {
                return new TextBlock
                {
                    Text = iconKey,
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }

            var canvas = new Canvas
            {
                Width = 24,
                Height = 24
            };

            foreach (var pathData in GetSnipIconPaths(iconKey))
            {
                var path = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse(pathData),
                    Fill = Brushes.Transparent,
                    StrokeThickness = 2,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round
                };
                path.SetBinding(System.Windows.Shapes.Path.StrokeProperty, new Binding("Foreground")
                {
                    RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1)
                });
                canvas.Children.Add(path);
            }

            return new Viewbox
            {
                Width = 22,
                Height = 22,
                Stretch = Stretch.Uniform,
                Child = canvas
            };
        }

        private IEnumerable<string> GetSnipIconPaths(string iconKey)
        {
            switch (iconKey)
            {
                case "ocr": return new[] { "M8 3 H3 V8 M16 3 H21 V8 M3 16 V21 H8 M21 16 V21 H16", "M8 8 H16 M12 8 V17 M9 17 H15" };
                case "translate": return new[] { "M3 5 H14 M8 3 V5 M5 5 C6 10 10 13 14 14 M12 5 C11 10 7 14 3 15", "M13 21 L17 11 L21 21 M15 17 H19" };
                case "color": return new[] { "M12 3 C12 3 5 11 5 15 A7 7 0 0 0 19 15 C19 11 12 3 12 3 Z" };
                case "weight": return new[] { "M4 6 H20", "M4 12 H20", "M4 18 H20" };
                case "select":
                    return new[] { "M5 3 L5 20 L10 15 L14 22 L17 20 L13 13 L20 12 Z" };
                case "check":
                    return new[] { "M4 12 L9 17 L20 5" };
                case "rectangle":
                    return new[] { "M4 4 H20 V20 H4 Z" };
                case "ellipse":
                    return new[] { "M3 12 A9 9 0 1 1 21 12 A9 9 0 1 1 3 12 Z" };
                case "brush":
                    return new[] { "M4 20 L5 15 L17 3 Q18 2 20 4 Q22 6 21 7 L9 19 Z", "M15 5 L19 9" };
                case "arrow":
                    return new[] { "M5 19 L19 5", "M11 5 H19 V13" };
                case "mosaic":
                    return new[] { "M4 4 H10 V10 H4 Z", "M14 4 H20 V10 H14 Z", "M4 14 H10 V20 H4 Z", "M14 14 H20 V20 H14 Z" };
                case "type":
                    return new[] { "M3 3 H21 V21 H3 Z", "M7 8 V7 H17 V8", "M12 7 V17", "M9 17 H15" };
                case "eraser":
                    return new[] { "M7 21 H20", "M3 15 L15 3 L21 9 L13 17 H7 Z" };
                case "undo":
                    return new[] { "M9 14 L4 9 L9 4", "M4 9 H14 C17.3 9 20 11.7 20 15 C20 18.3 17.3 21 14 21 H12" };
                case "redo":
                    return new[] { "M15 14 L20 9 L15 4", "M20 9 H10 C6.7 9 4 11.7 4 15 C4 18.3 6.7 21 10 21 H12" };
                case "pin":
                    return new[] { "M12 17 V22", "M5 17 H19", "M8 3 H16 L17 10 L20 13 V17 H4 V13 L7 10 Z" };
                case "save":
                    return new[] { "M5 9 H3 V21 H21 V9 H19", "M12 2 V15", "M7 10 L12 15 L17 10" };
                case "copy":
                    return new[] { "M8 8 H21 V21 H8 Z", "M3 16 V3 H16" };
                case "close":
                    return new[] { "M18 6 L6 18", "M6 6 L18 18" };
                default:
                    return new[] { "M4 4 H20 V20 H4 Z" };
            }
        }

        private void AddSeparator()
        {
            toolBar.Children.Add(new Border
            {
                Width = 1,
                Height = 22,
                Margin = new Thickness(6, 0, 6, 0),
                Background = ThemeBrush("Separator")
            });
        }

        private void UpdateToolButtonStates()
        {
            if (undoButton != null) undoButton.IsEnabled = undoStack.Count > 0;
            if (redoButton != null) redoButton.IsEnabled = redoStack.Count > 0;
            var textVisibility = activeTool == SnipTool.Text || selectedAnnotation is TextBox ? Visibility.Visible : Visibility.Collapsed;
            if (smallerTextButton != null) smallerTextButton.Visibility = textVisibility;
            if (largerTextButton != null) largerTextButton.Visibility = textVisibility;
            foreach (var pair in annotationToolButtons)
            {
                var selected = pair.Key == activeTool;
                if (selected)
                {
                    pair.Value.Background = ThemeBrush("Selection");
                    pair.Value.Foreground = ThemeBrush("Accent");
                    pair.Value.BorderBrush = ThemeBrush("AccentSoft");
                    pair.Value.BorderThickness = new Thickness(1);
                }
                else
                {
                    pair.Value.ClearValue(Control.BackgroundProperty);
                    pair.Value.ClearValue(Control.ForegroundProperty);
                    pair.Value.ClearValue(Control.BorderBrushProperty);
                    pair.Value.ClearValue(Control.BorderThicknessProperty);
                }
            }
        }

        private Style CreateSnipToolButtonStyle(bool danger)
        {
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.ForegroundProperty, danger ? ThemeBrush("Danger") : ThemeBrush("Icon")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.SnapsToDevicePixelsProperty, true));

            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderThicknessProperty, new Binding("BorderThickness") { RelativeSource = RelativeSource.TemplatedParent });

            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(content);

            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            style.Setters.Add(new Setter(Control.TemplateProperty, template));

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.ForegroundProperty, danger ? ThemeBrush("Danger") : ThemeBrush("IconHover")));
            hover.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Hover")));
            style.Triggers.Add(hover);

            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Control.ForegroundProperty, danger ? ThemeBrush("Danger") : ThemeBrush("IconPressed")));
            pressed.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Pressed")));
            style.Triggers.Add(pressed);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.35));
            style.Triggers.Add(disabled);
            return style;
        }

        private void SetInteractionMode(InteractionMode mode)
        {
            interactionMode = mode;
            resizingSelection = mode == InteractionMode.ResizingSelection;
            movingSelection = mode == InteractionMode.MovingSelection;
            editing = mode == InteractionMode.DrawingAnnotation;
            dragging = mode == InteractionMode.Selecting && dragging;
        }

        private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (exportInProgress) { e.Handled = true; return; }
            startPoint = e.GetPosition(this);
            if (IsPointInsideAspectRatioPanel(startPoint)) return;
            UpdateAspectRatioPanelPosition(startPoint, true);
            if (interactionMode != InteractionMode.Selecting)
            {
                HandleReadyPointerDown(startPoint, e.ClickCount);
                e.Handled = true;
                return;
            }

            ApplyWholeWindowModifier(Keyboard.Modifiers.HasFlag(ModifierKeys.Alt));
            dragging = false;
            SetInteractionMode(InteractionMode.Selecting);
            currentSelection = hasHoverSelection ? hoverSelection : new Rect(startPoint, startPoint);
            CaptureMouse();
            UpdateSelectionVisual(currentSelection);
            e.Handled = true;
        }

        private void HandleReadyPointerDown(Point point, int clickCount)
        {
            // Drawing tools always draw, including over existing annotations and crop edges.
            if (annotationToolSelected)
            {
                Focus();
                foreach (var text in annotationCanvas.Children.OfType<TextBox>()) text.IsHitTestVisible = false;
                ClearSelectedAnnotation();
                BeginEdit(point);
                return;
            }
            var annotationHandle = GetAnnotationResizeHandle(point);
            if (annotationHandle != ResizeHandle.None)
            {
                BeginResizeAnnotation(point, annotationHandle);
            }
            else
            {
                var hitAnnotation = HitTestAnnotation(point);
                if (hitAnnotation != null)
                {
                    SelectAnnotation(hitAnnotation);
                    var hitText = hitAnnotation as TextBox;
                    if (hitText != null && clickCount > 1)
                    {
                        hitText.IsHitTestVisible = true;
                        hitText.Focus();
                        hitText.SelectAll();
                        return;
                    }
                    BeginMoveAnnotation(point);
                }
                else
                {
                    ClearSelectedAnnotation();
                    var resizeHandle = GetResizeHandle(point);
                    if (resizeHandle != ResizeHandle.None)
                    {
                        BeginResizeSelection(point, resizeHandle);
                    }
                    else if (IsInSelection(point))
                    {
                        BeginMoveSelection(point);
                    }
                }
            }
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (exportInProgress) return;
            var point = e.GetPosition(this);
            UpdateColorInfo(point);
            if (e.LeftButton == MouseButtonState.Pressed && !IsPointInsideAspectRatioPanel(point))
            {
                UpdateAspectRatioPanelPosition(point, false);
            }
            if (interactionMode != InteractionMode.Selecting)
            {
                if (interactionMode == InteractionMode.ResizingSelection && e.LeftButton == MouseButtonState.Pressed)
                {
                    UpdateResizeSelection(point);
                    return;
                }
                if (interactionMode == InteractionMode.MovingSelection && e.LeftButton == MouseButtonState.Pressed)
                {
                    UpdateMoveSelection(point);
                    return;
                }
                if (interactionMode == InteractionMode.ResizingAnnotation && e.LeftButton == MouseButtonState.Pressed)
                {
                    UpdateResizeAnnotation(point);
                    return;
                }
                if (interactionMode == InteractionMode.MovingAnnotation && e.LeftButton == MouseButtonState.Pressed)
                {
                    UpdateMoveAnnotation(point);
                    return;
                }
                if (interactionMode == InteractionMode.Ready)
                {
                    UpdateResizeCursor(point);
                }
                if (interactionMode == InteractionMode.DrawingAnnotation && e.LeftButton == MouseButtonState.Pressed)
                {
                    UpdateEdit(point);
                }
                return;
            }

            if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
            {
                if ((Math.Abs(point.X - startPoint.X) > 4) || (Math.Abs(point.Y - startPoint.Y) > 4))
                {
                    dragging = true;
                    hoverWindowTarget = null;
                    hoverWindowCandidates.Clear();
                    hoverWindowCandidateIndex = -1;
                    hoverWindowCandidateIndexBeforeAlt = -1;
                    wholeWindowModifierApplied = false;
                }
                if (dragging)
                {
                    currentSelection = selectedAspectRatio > 0
                        ? CreateAspectSelection(startPoint, point, selectedAspectRatio)
                        : NormalizeRect(new Rect(startPoint, point));
                    UpdateSelectionVisual(currentSelection);
                }
                return;
            }

            UpdateHoverWindow(point);
        }

        private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (IsMouseCaptured) ReleaseMouseCapture();
            if (interactionMode != InteractionMode.Selecting)
            {
                if (interactionMode == InteractionMode.ResizingSelection)
                {
                    EndResizeSelection();
                    e.Handled = true;
                    return;
                }
                if (interactionMode == InteractionMode.MovingSelection)
                {
                    EndMoveSelection();
                    e.Handled = true;
                    return;
                }
                if (interactionMode == InteractionMode.ResizingAnnotation)
                {
                    EndResizeAnnotation();
                    e.Handled = true;
                    return;
                }
                if (interactionMode == InteractionMode.MovingAnnotation)
                {
                    EndMoveAnnotation();
                    e.Handled = true;
                    return;
                }
                if (interactionMode == InteractionMode.DrawingAnnotation)
                {
                    EndEdit(e.GetPosition(this));
                }
                e.Handled = true;
                return;
            }

            var selection = dragging ? currentSelection : (hasHoverSelection ? hoverSelection : currentSelection);
            selection = ClampSelection(selection);
            if (selectedAspectRatio > 0) selection = FitSelectionToAspect(selection, selectedAspectRatio);
            if (selection.Width >= 8 && selection.Height >= 8)
            {
                currentSelection = selection;
                UpdateSelectionVisual(currentSelection);
                FinalizeSelection();
            }
            e.Handled = true;
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (exportInProgress) { e.Handled = true; return; }
            if (IsAltKey(e) && interactionMode == InteractionMode.Selecting)
            {
                ApplyWholeWindowModifier(true);
                e.Handled = true;
                return;
            }
            if (Keyboard.FocusedElement is TextBox)
            {
                if (e.Key != Key.Escape) return;
            }

            if (e.Key == Key.Escape)
            {
                if (!CancelCurrentAnnotationAction())
                {
                    if (selectedAnnotation != null || annotationToolSelected) SelectAnnotationTool(SnipTool.Select);
                    else RequestCloseScreenshot();
                }
                e.Handled = true;
            }
            else if (e.Key == Key.V && interactionMode != InteractionMode.Selecting)
            {
                SelectAnnotationTool(SnipTool.Select);
                e.Handled = true;
            }
            else if (e.Key == Key.C && Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && interactionMode != InteractionMode.Selecting)
            {
                CopySelectionToClipboard();
                e.Handled = true;
            }
            else if (e.Key == Key.Z && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                UndoAnnotation();
                e.Handled = true;
            }
            else if (e.Key == Key.Y && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                RedoAnnotation();
                e.Handled = true;
            }
            else if (TryHandleMouseNudgeKey(e.Key))
            {
                e.Handled = true;
            }
            else if (TryHandleSelectionNudgeKey(e.Key))
            {
                e.Handled = true;
            }
            else if (e.Key == Key.C)
            {
                ClipboardHelper.SetTextAsync(
                    Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? currentRgbValue : currentColorValue,
                    this,
                    null);
                e.Handled = true;
            }
            else if ((e.Key == Key.Delete || e.Key == Key.Back) && selectedAnnotation != null)
            {
                DeleteSelectedAnnotation();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && (currentSelection.Width >= 8 && currentSelection.Height >= 8))
            {
                CopySelectionToClipboard();
                e.Handled = true;
            }
        }

        private void OnPreviewKeyUp(object sender, KeyEventArgs e)
        {
            if (!IsAltKey(e) || interactionMode != InteractionMode.Selecting) return;
            if (!IsMouseCaptured) ApplyWholeWindowModifier(false);
            e.Handled = true;
        }

        private static bool IsAltKey(KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            return key == Key.LeftAlt || key == Key.RightAlt;
        }

        private bool TryHandleMouseNudgeKey(Key key)
        {
            var deltaX = 0;
            var deltaY = 0;
            if (key == Key.A) deltaX = -1;
            else if (key == Key.D) deltaX = 1;
            else if (key == Key.W) deltaY = -1;
            else if (key == Key.S) deltaY = 1;
            else return false;

            NativeMethods.Win32Point point;
            if (!NativeMethods.GetCursorPos(out point)) return true;
            var x = Math.Max(virtualBounds.Left, Math.Min(point.X + deltaX, virtualBounds.Right - 1));
            var y = Math.Max(virtualBounds.Top, Math.Min(point.Y + deltaY, virtualBounds.Bottom - 1));
            NativeMethods.SetCursorPos(x, y);
            UpdateColorInfo(new Point((x - virtualBounds.Left) / dpiScaleX, (y - virtualBounds.Top) / dpiScaleY));
            return true;
        }

        private bool TryHandleSelectionNudgeKey(Key key)
        {
            if (currentSelection.Width < 1 || currentSelection.Height < 1) return false;

            var deltaX = 0d;
            var deltaY = 0d;
            if (key == Key.Left) deltaX = -1d / dpiScaleX;
            else if (key == Key.Right) deltaX = 1d / dpiScaleX;
            else if (key == Key.Up) deltaY = -1d / dpiScaleY;
            else if (key == Key.Down) deltaY = 1d / dpiScaleY;
            else return false;

            var before = CaptureAnnotationSnapshot();
            if (selectedAnnotation != null) MoveAnnotationElement(selectedAnnotation, new Vector(deltaX, deltaY));
            else MoveSelectionByDelta(new Vector(deltaX, deltaY));
            PushHistory(before, CaptureAnnotationSnapshot());
            UpdateAnnotationSelectionVisual();
            return true;
        }

        private void UpdateHoverWindow(Point point)
        {
            NativeMethods.Win32Point screenPoint;
            if (!NativeMethods.GetCursorPos(out screenPoint))
            {
                screenPoint = new NativeMethods.Win32Point
                {
                    X = (int)Math.Round(virtualBounds.Left + point.X * dpiScaleX),
                    Y = (int)Math.Round(virtualBounds.Top + point.Y * dpiScaleY)
                };
            }
            if (preferredWindowSelectionPinned && hasPreferredPointerPosition)
            {
                var movedX = Math.Abs(screenPoint.X - preferredPointerPosition.X);
                var movedY = Math.Abs(screenPoint.Y - preferredPointerPosition.Y);
                if (movedX <= 2 && movedY <= 2) return;
                preferredWindowSelectionPinned = false;
            }
            var targets = NativeMethods.FindVisibleWindowTargetsAtPoint(screenPoint, overlayHandle);
            hoverWindowCandidates.Clear();
            hoverWindowCandidates.AddRange(targets);
            if (hoverWindowCandidates.Count == 0)
            {
                hoverWindowCandidateIndex = -1;
                hoverWindowCandidateIndexBeforeAlt = -1;
                wholeWindowModifierApplied = false;
                ApplyHoverWindowTarget(null);
                return;
            }
            hoverWindowCandidateIndex = hoverWindowCandidates.Count - 1;
            hoverWindowCandidateIndexBeforeAlt = -1;
            wholeWindowModifierApplied = false;
            ApplyHoverWindowTarget(hoverWindowCandidates[hoverWindowCandidateIndex]);
            ApplyWholeWindowModifier(Keyboard.Modifiers.HasFlag(ModifierKeys.Alt));
        }

        private void InitializePreferredWindowSelection()
        {
            if (preferredWindowTarget == null) return;
            if (!preferredWindowSelectionInitialized)
            {
                preferredWindowSelectionInitialized = true;
                hasPreferredPointerPosition = NativeMethods.GetCursorPos(out preferredPointerPosition);
                preferredWindowSelectionPinned = hasPreferredPointerPosition;
                RongViewDiagnostics.LogInfo(
                    "Screenshot.Target",
                    "hwnd=0x" + preferredWindowTarget.Handle.ToInt64().ToString("X") +
                    "; bounds=" + preferredWindowTarget.Bounds.Left + "," + preferredWindowTarget.Bounds.Top + " " +
                    preferredWindowTarget.Bounds.Width + "x" + preferredWindowTarget.Bounds.Height);
            }
            if (!preferredWindowSelectionPinned && hasPreferredPointerPosition) return;
            hoverWindowCandidates.Clear();
            hoverWindowCandidates.Add(preferredWindowTarget);
            hoverWindowCandidateIndex = 0;
            hoverWindowCandidateIndexBeforeAlt = -1;
            wholeWindowModifierApplied = false;
            ApplyHoverWindowTarget(preferredWindowTarget);
        }

        private void ApplyWholeWindowModifier(bool useWholeWindow)
        {
            if (hoverWindowCandidates.Count == 0) return;
            if (useWholeWindow)
            {
                if (!wholeWindowModifierApplied)
                {
                    hoverWindowCandidateIndexBeforeAlt = Math.Max(0, Math.Min(
                        hoverWindowCandidates.Count - 1,
                        hoverWindowCandidateIndex));
                    wholeWindowModifierApplied = true;
                }
                hoverWindowCandidateIndex = 0;
            }
            else
            {
                if (!wholeWindowModifierApplied) return;
                hoverWindowCandidateIndex = hoverWindowCandidateIndexBeforeAlt >= 0 &&
                                            hoverWindowCandidateIndexBeforeAlt < hoverWindowCandidates.Count
                    ? hoverWindowCandidateIndexBeforeAlt
                    : hoverWindowCandidates.Count - 1;
                hoverWindowCandidateIndexBeforeAlt = -1;
                wholeWindowModifierApplied = false;
            }
            ApplyHoverWindowTarget(hoverWindowCandidates[hoverWindowCandidateIndex]);
        }

        private void ApplyHoverWindowTarget(NativeMethods.WindowCaptureTarget target)
        {
            hoverWindowTarget = target;
            ApplyHoverWindowRect(target == null ? (NativeMethods.NativeRect?)null : target.Bounds);
        }

        private void ApplyHoverWindowRect(NativeMethods.NativeRect? windowRect)
        {
            if (windowRect.HasValue)
            {
                var rect = windowRect.Value;
                hoverSelection = ClampSelection(new Rect(
                    (rect.Left - virtualBounds.Left) / dpiScaleX,
                    (rect.Top - virtualBounds.Top) / dpiScaleY,
                    rect.Width / dpiScaleX,
                    rect.Height / dpiScaleY));
                hasHoverSelection = hoverSelection.Width >= 8 && hoverSelection.Height >= 8;
                SetRectangle(hoverRectangle, hoverSelection);
                hoverRectangle.Visibility = hasHoverSelection ? Visibility.Visible : Visibility.Collapsed;
                selectionGeometry.Rect = hasHoverSelection ? hoverSelection : Rect.Empty;
            }
            else
            {
                hasHoverSelection = false;
                hoverRectangle.Visibility = Visibility.Collapsed;
                selectionGeometry.Rect = Rect.Empty;
            }
        }

        private void UpdateColorInfo(Point point)
        {
            int pixelX;
            int pixelY;
            var color = GetDesktopPixelColor(point, out pixelX, out pixelY);
            currentColorValue = string.Format("#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
            currentRgbValue = string.Format("RGB {0}, {1}, {2}", color.R, color.G, color.B);
            colorSwatch.Fill = new SolidColorBrush(color);
            colorInfoText.Text = string.Format(
                "{0}\n{1}\nC 复制 HEX · Shift+C 复制 RGB",
                currentRgbValue,
                currentColorValue);
            UpdateMagnifier(pixelX, pixelY);

            colorInfoHost.Visibility = Visibility.Visible;
            colorInfoHost.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var width = Math.Max(colorInfoHost.DesiredSize.Width, 150);
            var height = Math.Max(colorInfoHost.DesiredSize.Height, 178);
            var left = point.X + 16;
            var top = point.Y + 18;
            if (left + width > virtualBoundsDip.Width - 8) left = point.X - width - 16;
            if (top + height > virtualBoundsDip.Height - 8) top = point.Y - height - 16;
            Canvas.SetLeft(colorInfoHost, Math.Max(8, left));
            Canvas.SetTop(colorInfoHost, Math.Max(8, top));
        }

        private Color GetDesktopPixelColor(Point point, out int x, out int y)
        {
            x = Math.Max(0, Math.Min(desktopImage.PixelWidth - 1, (int)Math.Round(point.X * dpiScaleX)));
            y = Math.Max(0, Math.Min(desktopImage.PixelHeight - 1, (int)Math.Round(point.Y * dpiScaleY)));
            var pixel = new byte[4];
            colorSampleImage.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
        }

        private void UpdateMagnifier(int pixelX, int pixelY)
        {
            const int sampleSize = 15;
            var half = sampleSize / 2;
            var cropX = Math.Max(0, Math.Min(pixelX - half, colorSampleImage.PixelWidth - sampleSize));
            var cropY = Math.Max(0, Math.Min(pixelY - half, colorSampleImage.PixelHeight - sampleSize));
            var cropWidth = Math.Min(sampleSize, colorSampleImage.PixelWidth - cropX);
            var cropHeight = Math.Min(sampleSize, colorSampleImage.PixelHeight - cropY);
            if (cropWidth <= 0 || cropHeight <= 0) return;

            var crop = new CroppedBitmap(colorSampleImage, new Int32Rect(cropX, cropY, cropWidth, cropHeight));
            if (crop.CanFreeze) crop.Freeze();
            magnifierImage.Source = crop;
        }

        private Rect NormalizeRect(Rect rect)
        {
            return new Rect(
                Math.Min(rect.Left, rect.Right),
                Math.Min(rect.Top, rect.Bottom),
                Math.Abs(rect.Width),
                Math.Abs(rect.Height));
        }

        private Rect ClampSelection(Rect rect)
        {
            rect = NormalizeRect(rect);
            var left = Math.Max(0, Math.Min(rect.Left, virtualBoundsDip.Width));
            var top = Math.Max(0, Math.Min(rect.Top, virtualBoundsDip.Height));
            var right = Math.Max(0, Math.Min(rect.Right, virtualBoundsDip.Width));
            var bottom = Math.Max(0, Math.Min(rect.Bottom, virtualBoundsDip.Height));
            return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }

        private bool IsPointInsideAspectRatioPanel(Point point)
        {
            if (aspectRatioHost.Visibility != Visibility.Visible) return false;
            var left = Canvas.GetLeft(aspectRatioHost);
            var top = Canvas.GetTop(aspectRatioHost);
            var width = aspectRatioHost.ActualWidth > 0 ? aspectRatioHost.ActualWidth : aspectRatioHost.Width;
            var height = aspectRatioHost.ActualHeight > 0 ? aspectRatioHost.ActualHeight : aspectRatioHost.DesiredSize.Height;
            return new Rect(left, top, width, Math.Max(height, 1)).Contains(point);
        }

        private void UpdateAspectRatioPanelPosition(Point pointer, bool forceMove)
        {
            if (aspectRatioHost.Visibility != Visibility.Visible) return;

            aspectRatioHost.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var panelWidth = aspectRatioHost.ActualWidth > 0 ? aspectRatioHost.ActualWidth :
                (aspectRatioHost.Width > 0 ? aspectRatioHost.Width : aspectRatioHost.DesiredSize.Width);
            var panelHeight = aspectRatioHost.ActualHeight > 0 ? aspectRatioHost.ActualHeight : aspectRatioHost.DesiredSize.Height;
            panelWidth = Math.Max(1, panelWidth);
            panelHeight = Math.Max(1, panelHeight);

            var currentLeft = Canvas.GetLeft(aspectRatioHost);
            var currentTop = Canvas.GetTop(aspectRatioHost);
            if (double.IsNaN(currentLeft)) currentLeft = 16;
            if (double.IsNaN(currentTop)) currentTop = 16;

            const double pointerClearance = 72;
            var currentRect = new Rect(currentLeft, currentTop, panelWidth, panelHeight);
            if (!forceMove && DistanceSquaredToRect(pointer, currentRect) >= pointerClearance * pointerClearance)
            {
                return;
            }

            var position = FindFarthestPanelPosition(pointer, panelWidth, panelHeight, virtualBoundsDip.Width, virtualBoundsDip.Height);
            Canvas.SetLeft(aspectRatioHost, position.X);
            Canvas.SetTop(aspectRatioHost, position.Y);
        }

        private static Point FindFarthestPanelPosition(Point pointer, double panelWidth, double panelHeight, double viewportWidth, double viewportHeight)
        {
            const double edgeMargin = 16;
            var minLeft = viewportWidth >= panelWidth + edgeMargin * 2 ? edgeMargin : 0;
            var minTop = viewportHeight >= panelHeight + edgeMargin * 2 ? edgeMargin : 0;
            var maxLeft = Math.Max(minLeft, viewportWidth - panelWidth - minLeft);
            var maxTop = Math.Max(minTop, viewportHeight - panelHeight - minTop);
            var candidates = new[]
            {
                new Point(minLeft, minTop),
                new Point(maxLeft, minTop),
                new Point(minLeft, maxTop),
                new Point(maxLeft, maxTop)
            };

            var best = candidates[0];
            var bestDistance = double.MinValue;
            foreach (var candidate in candidates)
            {
                var rect = new Rect(candidate.X, candidate.Y, panelWidth, panelHeight);
                var distance = DistanceSquaredToRect(pointer, rect);
                if (distance > bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }
            return best;
        }

        private static double DistanceSquaredToRect(Point point, Rect rect)
        {
            var dx = point.X < rect.Left ? rect.Left - point.X : point.X > rect.Right ? point.X - rect.Right : 0;
            var dy = point.Y < rect.Top ? rect.Top - point.Y : point.Y > rect.Bottom ? point.Y - rect.Bottom : 0;
            return dx * dx + dy * dy;
        }

        private Rect CreateAspectSelection(Point anchor, Point moving, double ratio)
        {
            if (ratio <= 0) return ClampSelection(new Rect(anchor, moving));
            anchor = new Point(
                Math.Max(0, Math.Min(anchor.X, virtualBoundsDip.Width)),
                Math.Max(0, Math.Min(anchor.Y, virtualBoundsDip.Height)));

            var deltaX = moving.X - anchor.X;
            var deltaY = moving.Y - anchor.Y;
            var signX = deltaX < 0 ? -1d : 1d;
            var signY = deltaY < 0 ? -1d : 1d;
            var rawWidth = Math.Abs(deltaX);
            var rawHeight = Math.Abs(deltaY);
            double width;
            double height;
            if (rawHeight < 0.01 || rawWidth / Math.Max(rawHeight, 0.01) >= ratio)
            {
                width = rawWidth;
                height = width / ratio;
            }
            else
            {
                height = rawHeight;
                width = height * ratio;
            }

            var availableWidth = signX > 0 ? virtualBoundsDip.Width - anchor.X : anchor.X;
            var availableHeight = signY > 0 ? virtualBoundsDip.Height - anchor.Y : anchor.Y;
            var scale = 1d;
            if (width > 0) scale = Math.Min(scale, availableWidth / width);
            if (height > 0) scale = Math.Min(scale, availableHeight / height);
            width = Math.Max(0, width * scale);
            height = Math.Max(0, height * scale);
            return ClampSelection(new Rect(
                signX > 0 ? anchor.X : anchor.X - width,
                signY > 0 ? anchor.Y : anchor.Y - height,
                width,
                height));
        }

        private void UpdateSelectionVisual(Rect rect)
        {
            rect = ClampSelection(rect);
            currentSelection = rect;
            hoverRectangle.Visibility = Visibility.Collapsed;
            selectionRectangle.Visibility = Visibility.Visible;
            selectionGeometry.Rect = rect;
            SetRectangle(selectionRectangle, rect);
        }

        private void FinalizeSelection()
        {
            dragging = false;
            SetInteractionMode(InteractionMode.Ready);
            hintText.Visibility = Visibility.Collapsed;
            if (hoverWindowTarget != null)
            {
                RongViewDiagnostics.LogInfo(
                    "Screenshot.Selection",
                    "mode=auto; type=" + (hoverWindowTarget.IsChildWindow ? "child" : "top-level") +
                    "; hwnd=0x" + hoverWindowTarget.Handle.ToInt64().ToString("X") +
                    "; class=" + hoverWindowTarget.ClassName +
                    "; title=" + hoverWindowTarget.Title +
                    "; bounds=" + hoverWindowTarget.Bounds.Left + "," + hoverWindowTarget.Bounds.Top + " " +
                    hoverWindowTarget.Bounds.Width + "x" + hoverWindowTarget.Bounds.Height);
            }
            ShowToolbarNearSelection();
        }

        private void ShowToolbarNearSelection()
        {
            toolBarHost.Visibility = Visibility.Hidden;
            toolBarHost.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var width = toolBarHost.DesiredSize.Width;
            var height = toolBarHost.DesiredSize.Height;
            var left = currentSelection.Left + (currentSelection.Width - width) / 2;
            var top = currentSelection.Bottom + 8;
            if (top + height > virtualBoundsDip.Height - 8)
            {
                top = currentSelection.Top - height - 8;
            }
            left = Math.Max(8, Math.Min(left, virtualBoundsDip.Width - width - 8));
            top = Math.Max(8, Math.Min(top, virtualBoundsDip.Height - height - 8));
            Canvas.SetLeft(toolBarHost, left);
            Canvas.SetTop(toolBarHost, top);
            toolBarHost.Visibility = Visibility.Visible;
        }

        private bool IsInSelection(Point point)
        {
            return currentSelection.Contains(point);
        }

        private bool IsPointOverAnnotation(Point point)
        {
            for (var i = annotationCanvas.Children.Count - 1; i >= 0; i--)
            {
                if (GetElementBounds(annotationCanvas.Children[i]).Contains(point)) return true;
            }
            return false;
        }

        private bool IsNearSelectionBorder(Point point)
        {
            const double threshold = 8;
            return Math.Abs(point.X - currentSelection.Left) <= threshold ||
                   Math.Abs(point.X - currentSelection.Right) <= threshold ||
                   Math.Abs(point.Y - currentSelection.Top) <= threshold ||
                   Math.Abs(point.Y - currentSelection.Bottom) <= threshold;
        }

        private ResizeHandle GetResizeHandle(Point point)
        {
            const double threshold = 8;
            if (!currentSelection.Contains(point)) return ResizeHandle.None;
            var left = Math.Abs(point.X - currentSelection.Left) <= threshold;
            var right = Math.Abs(point.X - currentSelection.Right) <= threshold;
            var top = Math.Abs(point.Y - currentSelection.Top) <= threshold;
            var bottom = Math.Abs(point.Y - currentSelection.Bottom) <= threshold;

            if (left && top) return ResizeHandle.TopLeft;
            if (right && top) return ResizeHandle.TopRight;
            if (left && bottom) return ResizeHandle.BottomLeft;
            if (right && bottom) return ResizeHandle.BottomRight;
            if (left) return ResizeHandle.Left;
            if (right) return ResizeHandle.Right;
            if (top) return ResizeHandle.Top;
            if (bottom) return ResizeHandle.Bottom;
            return ResizeHandle.None;
        }

        private void UpdateResizeCursor(Point point)
        {
            if (annotationToolSelected)
            {
                Cursor = activeTool == SnipTool.Eraser ? Cursors.Hand : Cursors.Cross;
                return;
            }
            var annotationHandle = GetAnnotationResizeHandle(point);
            if (annotationHandle != ResizeHandle.None)
            {
                SetResizeCursor(annotationHandle);
                return;
            }

            if (HitTestAnnotation(point) != null)
            {
                Cursor = Cursors.SizeAll;
                return;
            }

            switch (GetResizeHandle(point))
            {
                case ResizeHandle.Left:
                case ResizeHandle.Right:
                    Cursor = Cursors.SizeWE;
                    break;
                case ResizeHandle.Top:
                case ResizeHandle.Bottom:
                    Cursor = Cursors.SizeNS;
                    break;
                case ResizeHandle.TopLeft:
                case ResizeHandle.BottomRight:
                    Cursor = Cursors.SizeNWSE;
                    break;
                case ResizeHandle.TopRight:
                case ResizeHandle.BottomLeft:
                    Cursor = Cursors.SizeNESW;
                    break;
                default:
                    Cursor = annotationToolSelected ? Cursors.Cross : Cursors.SizeAll;
                    break;
            }
        }

        private void SetResizeCursor(ResizeHandle handle)
        {
            switch (handle)
            {
                case ResizeHandle.Left:
                case ResizeHandle.Right:
                    Cursor = Cursors.SizeWE;
                    break;
                case ResizeHandle.Top:
                case ResizeHandle.Bottom:
                    Cursor = Cursors.SizeNS;
                    break;
                case ResizeHandle.TopLeft:
                case ResizeHandle.BottomRight:
                    Cursor = Cursors.SizeNWSE;
                    break;
                case ResizeHandle.TopRight:
                case ResizeHandle.BottomLeft:
                    Cursor = Cursors.SizeNESW;
                    break;
                default:
                    Cursor = Cursors.Arrow;
                    break;
            }
        }

        private void BeginResizeSelection(Point point, ResizeHandle handle)
        {
            BeginAnnotationGesture();
            SetInteractionMode(InteractionMode.ResizingSelection);
            activeResizeHandle = handle;
            moveStartPoint = point;
            resizeStartSelection = currentSelection;
            CaptureMouse();
            UpdateResizeCursor(point);
        }

        private void UpdateResizeSelection(Point point)
        {
            if (selectedAspectRatio > 0)
            {
                var aspectSelection = CreateAspectResizeSelection(point, selectedAspectRatio);
                if (aspectSelection.Width >= 8 && aspectSelection.Height >= 8)
                {
                    ScaleAnnotations(currentSelection, aspectSelection);
                    currentSelection = aspectSelection;
                    selectionGeometry.Rect = currentSelection;
                    SetRectangle(selectionRectangle, currentSelection);
                    ShowToolbarNearSelection();
                }
                return;
            }

            var delta = point - moveStartPoint;
            var left = resizeStartSelection.Left;
            var top = resizeStartSelection.Top;
            var right = resizeStartSelection.Right;
            var bottom = resizeStartSelection.Bottom;

            if (activeResizeHandle == ResizeHandle.Left || activeResizeHandle == ResizeHandle.TopLeft || activeResizeHandle == ResizeHandle.BottomLeft) left += delta.X;
            if (activeResizeHandle == ResizeHandle.Right || activeResizeHandle == ResizeHandle.TopRight || activeResizeHandle == ResizeHandle.BottomRight) right += delta.X;
            if (activeResizeHandle == ResizeHandle.Top || activeResizeHandle == ResizeHandle.TopLeft || activeResizeHandle == ResizeHandle.TopRight) top += delta.Y;
            if (activeResizeHandle == ResizeHandle.Bottom || activeResizeHandle == ResizeHandle.BottomLeft || activeResizeHandle == ResizeHandle.BottomRight) bottom += delta.Y;

            const double minSize = 24;
            left = Math.Max(0, Math.Min(left, virtualBoundsDip.Width - minSize));
            top = Math.Max(0, Math.Min(top, virtualBoundsDip.Height - minSize));
            right = Math.Max(minSize, Math.Min(right, virtualBoundsDip.Width));
            bottom = Math.Max(minSize, Math.Min(bottom, virtualBoundsDip.Height));
            if (right - left < minSize)
            {
                if (activeResizeHandle == ResizeHandle.Left || activeResizeHandle == ResizeHandle.TopLeft || activeResizeHandle == ResizeHandle.BottomLeft) left = right - minSize;
                else right = left + minSize;
            }
            if (bottom - top < minSize)
            {
                if (activeResizeHandle == ResizeHandle.Top || activeResizeHandle == ResizeHandle.TopLeft || activeResizeHandle == ResizeHandle.TopRight) top = bottom - minSize;
                else bottom = top + minSize;
            }

            var newSelection = ClampSelection(new Rect(left, top, right - left, bottom - top));
            ScaleAnnotations(currentSelection, newSelection);
            currentSelection = newSelection;
            selectionGeometry.Rect = currentSelection;
            SetRectangle(selectionRectangle, currentSelection);
            ShowToolbarNearSelection();
        }

        private void EndResizeSelection()
        {
            CommitAnnotationGesture();
            if (IsMouseCaptured) ReleaseMouseCapture();
            activeResizeHandle = ResizeHandle.None;
            SetInteractionMode(InteractionMode.Ready);
            Cursor = annotationToolSelected ? Cursors.Cross : Cursors.SizeAll;
        }

        private void BeginMoveSelection(Point point)
        {
            BeginAnnotationGesture();
            SetInteractionMode(InteractionMode.MovingSelection);
            moveStartPoint = point;
            moveStartSelection = currentSelection;
            CaptureMouse();
            Cursor = Cursors.SizeAll;
        }

        private void UpdateMoveSelection(Point point)
        {
            var delta = point - moveStartPoint;
            MoveSelectionByDelta(delta);
        }

        private void MoveSelectionByDelta(Vector requestedDelta)
        {
            var maxLeft = Math.Max(0, virtualBoundsDip.Width - moveStartSelection.Width);
            var maxTop = Math.Max(0, virtualBoundsDip.Height - moveStartSelection.Height);
            var baseSelection = interactionMode == InteractionMode.MovingSelection ? moveStartSelection : currentSelection;
            maxLeft = Math.Max(0, virtualBoundsDip.Width - baseSelection.Width);
            maxTop = Math.Max(0, virtualBoundsDip.Height - baseSelection.Height);
            var newLeft = Math.Max(0, Math.Min(baseSelection.Left + requestedDelta.X, maxLeft));
            var newTop = Math.Max(0, Math.Min(baseSelection.Top + requestedDelta.Y, maxTop));
            var actualDelta = new Vector(newLeft - currentSelection.Left, newTop - currentSelection.Top);
            if (Math.Abs(actualDelta.X) < 0.01 && Math.Abs(actualDelta.Y) < 0.01) return;

            currentSelection = new Rect(newLeft, newTop, baseSelection.Width, baseSelection.Height);
            selectionGeometry.Rect = currentSelection;
            SetRectangle(selectionRectangle, currentSelection);
            MoveAnnotations(actualDelta);
            ShowToolbarNearSelection();
        }

        private Rect CreateAspectResizeSelection(Point point, double ratio)
        {
            if (activeResizeHandle == ResizeHandle.TopLeft)
                return CreateAspectSelection(resizeStartSelection.BottomRight, point, ratio);
            if (activeResizeHandle == ResizeHandle.TopRight)
                return CreateAspectSelection(resizeStartSelection.BottomLeft, point, ratio);
            if (activeResizeHandle == ResizeHandle.BottomLeft)
                return CreateAspectSelection(resizeStartSelection.TopRight, point, ratio);
            if (activeResizeHandle == ResizeHandle.BottomRight)
                return CreateAspectSelection(resizeStartSelection.TopLeft, point, ratio);

            if (activeResizeHandle == ResizeHandle.Left || activeResizeHandle == ResizeHandle.Right)
            {
                var fixedX = activeResizeHandle == ResizeHandle.Left ? resizeStartSelection.Right : resizeStartSelection.Left;
                var centerY = resizeStartSelection.Top + resizeStartSelection.Height / 2;
                var maxWidth = activeResizeHandle == ResizeHandle.Left ? fixedX : virtualBoundsDip.Width - fixedX;
                var maxHeight = 2 * Math.Min(centerY, virtualBoundsDip.Height - centerY);
                var width = Math.Min(Math.Abs(point.X - fixedX), Math.Min(maxWidth, maxHeight * ratio));
                var height = width / ratio;
                return ClampSelection(new Rect(
                    activeResizeHandle == ResizeHandle.Left ? fixedX - width : fixedX,
                    centerY - height / 2,
                    width,
                    height));
            }

            var fixedY = activeResizeHandle == ResizeHandle.Top ? resizeStartSelection.Bottom : resizeStartSelection.Top;
            var centerX = resizeStartSelection.Left + resizeStartSelection.Width / 2;
            var maxHeightForSide = activeResizeHandle == ResizeHandle.Top ? fixedY : virtualBoundsDip.Height - fixedY;
            var maxWidthForSide = 2 * Math.Min(centerX, virtualBoundsDip.Width - centerX);
            var sideHeight = Math.Min(Math.Abs(point.Y - fixedY), Math.Min(maxHeightForSide, maxWidthForSide / ratio));
            var sideWidth = sideHeight * ratio;
            return ClampSelection(new Rect(
                centerX - sideWidth / 2,
                activeResizeHandle == ResizeHandle.Top ? fixedY - sideHeight : fixedY,
                sideWidth,
                sideHeight));
        }

        private void EndMoveSelection()
        {
            CommitAnnotationGesture();
            if (IsMouseCaptured) ReleaseMouseCapture();
            SetInteractionMode(InteractionMode.Ready);
            Cursor = Cursors.Cross;
        }

        private UIElement HitTestAnnotation(Point point)
        {
            for (var i = annotationCanvas.Children.Count - 1; i >= 0; i--)
            {
                var element = annotationCanvas.Children[i];
                var bounds = GetElementBounds(element);
                if (bounds.IsEmpty) continue;
                bounds.Inflate(4, 4);
                if (!bounds.Contains(point)) continue;
                var shape = element as System.Windows.Shapes.Shape;
                if (shape != null)
                {
                    var inverse = shape.TransformToAncestor(annotationCanvas).Inverse;
                    if (inverse == null) continue;
                    var local = inverse.Transform(point);
                    var geometry = shape.RenderedGeometry;
                    if (geometry.StrokeContains(new Pen(Brushes.Black, shape.StrokeThickness + 8), local)) return element;
                    // Hollow shapes must not intercept clicks in their empty interior.
                    var fill = shape.Fill as SolidColorBrush;
                    if (fill != null && fill.Color.A > 0 && geometry.FillContains(local)) return element;
                    continue;
                }
                return element;
            }
            return null;
        }

        private void SelectAnnotation(UIElement element)
        {
            selectedAnnotation = element;
            var text = selectedAnnotation as TextBox;
            if (text != null) annotationTextFontSize = text.FontSize;
            UpdateAnnotationSelectionVisual();
            UpdateToolButtonStates();
        }

        private void ClearSelectedAnnotation()
        {
            selectedAnnotation = null;
            annotationSelectionRectangle.Visibility = Visibility.Collapsed;
            UpdateToolButtonStates();
        }

        private void UpdateAnnotationSelectionVisual()
        {
            if (selectedAnnotation == null)
            {
                annotationSelectionRectangle.Visibility = Visibility.Collapsed;
                return;
            }

            var bounds = GetElementBounds(selectedAnnotation);
            if (bounds.IsEmpty)
            {
                annotationSelectionRectangle.Visibility = Visibility.Collapsed;
                return;
            }

            bounds.Inflate(5, 5);
            SetRectangle(annotationSelectionRectangle, bounds);
            annotationSelectionRectangle.Visibility = Visibility.Visible;
        }

        private ResizeHandle GetAnnotationResizeHandle(Point point)
        {
            if (selectedAnnotation == null || annotationSelectionRectangle.Visibility != Visibility.Visible) return ResizeHandle.None;

            var bounds = new Rect(
                Canvas.GetLeft(annotationSelectionRectangle),
                Canvas.GetTop(annotationSelectionRectangle),
                annotationSelectionRectangle.Width,
                annotationSelectionRectangle.Height);
            if (!bounds.Contains(point)) return ResizeHandle.None;

            const double threshold = 8;
            var left = Math.Abs(point.X - bounds.Left) <= threshold;
            var right = Math.Abs(point.X - bounds.Right) <= threshold;
            var top = Math.Abs(point.Y - bounds.Top) <= threshold;
            var bottom = Math.Abs(point.Y - bounds.Bottom) <= threshold;

            if (left && top) return ResizeHandle.TopLeft;
            if (right && top) return ResizeHandle.TopRight;
            if (left && bottom) return ResizeHandle.BottomLeft;
            if (right && bottom) return ResizeHandle.BottomRight;
            if (left) return ResizeHandle.Left;
            if (right) return ResizeHandle.Right;
            if (top) return ResizeHandle.Top;
            if (bottom) return ResizeHandle.Bottom;
            return ResizeHandle.None;
        }

        private void BeginMoveAnnotation(Point point)
        {
            if (selectedAnnotation == null) return;
            BeginAnnotationGesture();
            SetInteractionMode(InteractionMode.MovingAnnotation);
            moveStartPoint = point;
            annotationStartBounds = GetElementBounds(selectedAnnotation);
            CaptureMouse();
            Cursor = Cursors.SizeAll;
        }

        private void UpdateMoveAnnotation(Point point)
        {
            if (selectedAnnotation == null) return;
            var delta = point - moveStartPoint;
            MoveAnnotationElement(selectedAnnotation, delta);
            moveStartPoint = point;
            UpdateAnnotationSelectionVisual();
        }

        private void EndMoveAnnotation()
        {
            CommitAnnotationGesture();
            if (IsMouseCaptured) ReleaseMouseCapture();
            SetInteractionMode(InteractionMode.Ready);
            Cursor = Cursors.SizeAll;
            UpdateAnnotationSelectionVisual();
        }

        private void BeginResizeAnnotation(Point point, ResizeHandle handle)
        {
            if (selectedAnnotation == null) return;
            BeginAnnotationGesture();
            SetInteractionMode(InteractionMode.ResizingAnnotation);
            activeAnnotationResizeHandle = handle;
            moveStartPoint = point;
            annotationStartBounds = GetElementBounds(selectedAnnotation);
            CaptureMouse();
            SetResizeCursor(handle);
        }

        private void UpdateResizeAnnotation(Point point)
        {
            if (selectedAnnotation == null || annotationStartBounds.IsEmpty) return;

            var delta = point - moveStartPoint;
            var left = annotationStartBounds.Left;
            var top = annotationStartBounds.Top;
            var right = annotationStartBounds.Right;
            var bottom = annotationStartBounds.Bottom;

            if (activeAnnotationResizeHandle == ResizeHandle.Left || activeAnnotationResizeHandle == ResizeHandle.TopLeft || activeAnnotationResizeHandle == ResizeHandle.BottomLeft) left += delta.X;
            if (activeAnnotationResizeHandle == ResizeHandle.Right || activeAnnotationResizeHandle == ResizeHandle.TopRight || activeAnnotationResizeHandle == ResizeHandle.BottomRight) right += delta.X;
            if (activeAnnotationResizeHandle == ResizeHandle.Top || activeAnnotationResizeHandle == ResizeHandle.TopLeft || activeAnnotationResizeHandle == ResizeHandle.TopRight) top += delta.Y;
            if (activeAnnotationResizeHandle == ResizeHandle.Bottom || activeAnnotationResizeHandle == ResizeHandle.BottomLeft || activeAnnotationResizeHandle == ResizeHandle.BottomRight) bottom += delta.Y;

            const double minSize = 8;
            if (right - left < minSize)
            {
                if (activeAnnotationResizeHandle == ResizeHandle.Left || activeAnnotationResizeHandle == ResizeHandle.TopLeft || activeAnnotationResizeHandle == ResizeHandle.BottomLeft) left = right - minSize;
                else right = left + minSize;
            }
            if (bottom - top < minSize)
            {
                if (activeAnnotationResizeHandle == ResizeHandle.Top || activeAnnotationResizeHandle == ResizeHandle.TopLeft || activeAnnotationResizeHandle == ResizeHandle.TopRight) top = bottom - minSize;
                else bottom = top + minSize;
            }

            var newBounds = new Rect(left, top, Math.Max(minSize, right - left), Math.Max(minSize, bottom - top));
            ResizeAnnotationElement(selectedAnnotation, annotationStartBounds, newBounds);
            annotationStartBounds = newBounds;
            moveStartPoint = point;
            UpdateAnnotationSelectionVisual();
        }

        private void EndResizeAnnotation()
        {
            CommitAnnotationGesture();
            if (IsMouseCaptured) ReleaseMouseCapture();
            activeAnnotationResizeHandle = ResizeHandle.None;
            SetInteractionMode(InteractionMode.Ready);
            Cursor = Cursors.SizeAll;
            UpdateAnnotationSelectionVisual();
        }

        private void DeleteSelectedAnnotation()
        {
            if (selectedAnnotation == null) return;
            DeleteAnnotation(selectedAnnotation);
        }

        private void DeleteAnnotation(UIElement element)
        {
            if (element == null || !annotationCanvas.Children.Contains(element)) return;
            RecordAnnotationChange(element, false);
            annotationCanvas.Children.Remove(element);
            if (selectedAnnotation == element) ClearSelectedAnnotation();
        }

        private void MoveAnnotationElement(UIElement element, Vector delta)
        {
            var polyline = element as System.Windows.Shapes.Polyline;
            if (polyline != null)
            {
                for (var i = 0; i < polyline.Points.Count; i++)
                {
                    polyline.Points[i] = polyline.Points[i] + delta;
                }
                return;
            }

            var path = element as System.Windows.Shapes.Path;
            if (path != null)
            {
                var existing = path.RenderTransform as MatrixTransform;
                var matrix = existing == null ? Matrix.Identity : existing.Matrix;
                matrix.Translate(delta.X, delta.Y);
                path.RenderTransform = new MatrixTransform(matrix);
                return;
            }

            Canvas.SetLeft(element, Canvas.GetLeft(element) + delta.X);
            Canvas.SetTop(element, Canvas.GetTop(element) + delta.Y);
        }

        private void ResizeAnnotationElement(UIElement element, Rect oldBounds, Rect newBounds)
        {
            if (oldBounds.Width <= 0 || oldBounds.Height <= 0) return;
            var scaleX = newBounds.Width / oldBounds.Width;
            var scaleY = newBounds.Height / oldBounds.Height;

            var polyline = element as System.Windows.Shapes.Polyline;
            if (polyline != null)
            {
                for (var i = 0; i < polyline.Points.Count; i++)
                {
                    var point = polyline.Points[i];
                    polyline.Points[i] = new Point(
                        newBounds.Left + (point.X - oldBounds.Left) * scaleX,
                        newBounds.Top + (point.Y - oldBounds.Top) * scaleY);
                }
                return;
            }

            var path = element as System.Windows.Shapes.Path;
            if (path != null)
            {
                var transform = new TransformGroup();
                if (path.RenderTransform != null && path.RenderTransform != Transform.Identity)
                {
                    transform.Children.Add(path.RenderTransform);
                }
                transform.Children.Add(new TranslateTransform(-oldBounds.Left, -oldBounds.Top));
                transform.Children.Add(new ScaleTransform(scaleX, scaleY));
                transform.Children.Add(new TranslateTransform(newBounds.Left, newBounds.Top));
                path.RenderTransform = transform;
                return;
            }

            var frameworkElement = element as FrameworkElement;
            if (frameworkElement != null)
            {
                frameworkElement.Width = Math.Max(1, newBounds.Width);
                frameworkElement.Height = Math.Max(1, newBounds.Height);
                var text = frameworkElement as TextBox;
                if (text != null)
                {
                    var fontScale = Math.Max(0.2, Math.Min(5, Math.Min(scaleX, scaleY)));
                    text.FontSize = Math.Max(8, Math.Min(96, text.FontSize * fontScale));
                    annotationTextFontSize = text.FontSize;
                }
            }
            Canvas.SetLeft(element, newBounds.Left);
            Canvas.SetTop(element, newBounds.Top);
        }

        private void MoveAnnotations(Vector delta)
        {
            foreach (UIElement element in annotationCanvas.Children)
            {
                var line = element as System.Windows.Shapes.Line;
                if (line != null)
                {
                    line.X1 += delta.X;
                    line.Y1 += delta.Y;
                    line.X2 += delta.X;
                    line.Y2 += delta.Y;
                    continue;
                }

                var polyline = element as System.Windows.Shapes.Polyline;
                if (polyline != null)
                {
                    for (var i = 0; i < polyline.Points.Count; i++)
                    {
                        polyline.Points[i] = polyline.Points[i] + delta;
                    }
                    continue;
                }

                var path = element as System.Windows.Shapes.Path;
                if (path != null)
                {
                    var existing = path.RenderTransform as MatrixTransform;
                    var matrix = existing == null ? Matrix.Identity : existing.Matrix;
                    matrix.Translate(delta.X, delta.Y);
                    path.RenderTransform = new MatrixTransform(matrix);
                    continue;
                }

                Canvas.SetLeft(element, Canvas.GetLeft(element) + delta.X);
                Canvas.SetTop(element, Canvas.GetTop(element) + delta.Y);
            }
            UpdateAnnotationSelectionVisual();
        }

        private void ScaleAnnotations(Rect oldSelection, Rect newSelection)
        {
            if (oldSelection.Width <= 0 || oldSelection.Height <= 0) return;
            var scaleX = newSelection.Width / oldSelection.Width;
            var scaleY = newSelection.Height / oldSelection.Height;

            foreach (UIElement element in annotationCanvas.Children)
            {
                var line = element as System.Windows.Shapes.Line;
                if (line != null)
                {
                    line.X1 = MapX(line.X1, oldSelection, newSelection, scaleX);
                    line.Y1 = MapY(line.Y1, oldSelection, newSelection, scaleY);
                    line.X2 = MapX(line.X2, oldSelection, newSelection, scaleX);
                    line.Y2 = MapY(line.Y2, oldSelection, newSelection, scaleY);
                    continue;
                }

                var polyline = element as System.Windows.Shapes.Polyline;
                if (polyline != null)
                {
                    for (var i = 0; i < polyline.Points.Count; i++)
                    {
                        var point = polyline.Points[i];
                        polyline.Points[i] = new Point(
                            MapX(point.X, oldSelection, newSelection, scaleX),
                            MapY(point.Y, oldSelection, newSelection, scaleY));
                    }
                    continue;
                }

                var path = element as System.Windows.Shapes.Path;
                if (path != null)
                {
                    var transform = new TransformGroup();
                    transform.Children.Add(new TranslateTransform(-oldSelection.Left, -oldSelection.Top));
                    transform.Children.Add(new ScaleTransform(scaleX, scaleY));
                    transform.Children.Add(new TranslateTransform(newSelection.Left, newSelection.Top));
                    if (path.RenderTransform != null && path.RenderTransform != Transform.Identity)
                    {
                        transform.Children.Insert(0, path.RenderTransform);
                    }
                    path.RenderTransform = transform;
                    continue;
                }

                var bounds = GetElementBounds(element);
                if (bounds.IsEmpty) continue;
                var newLeft = MapX(bounds.Left, oldSelection, newSelection, scaleX);
                var newTop = MapY(bounds.Top, oldSelection, newSelection, scaleY);
                var frameworkElement = element as FrameworkElement;
                if (frameworkElement != null)
                {
                    frameworkElement.Width = Math.Max(1, bounds.Width * scaleX);
                    frameworkElement.Height = Math.Max(1, bounds.Height * scaleY);
                }
                Canvas.SetLeft(element, newLeft);
                Canvas.SetTop(element, newTop);
            }
            UpdateAnnotationSelectionVisual();
        }

        private double MapX(double value, Rect oldSelection, Rect newSelection, double scale)
        {
            return newSelection.Left + (value - oldSelection.Left) * scale;
        }

        private double MapY(double value, Rect oldSelection, Rect newSelection, double scale)
        {
            return newSelection.Top + (value - oldSelection.Top) * scale;
        }

        private void BeginEdit(Point point)
        {
            if (!IsInSelection(point) && activeTool != SnipTool.Eraser) return;

            editStartPoint = point;
            SetInteractionMode(InteractionMode.DrawingAnnotation);
            activeElement = null;

            if (activeTool == SnipTool.Eraser)
            {
                EraseAt(point);
                SetInteractionMode(InteractionMode.Ready);
                return;
            }

            if (activeTool == SnipTool.Text)
            {
                AddTextAt(point);
                SetInteractionMode(InteractionMode.Ready);
                return;
            }

            if (activeTool == SnipTool.Pen)
            {
                var line = new System.Windows.Shapes.Polyline
                {
                    Stroke = annotationBrush,
                    StrokeThickness = annotationStrokeThickness,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round
                };
                line.Points.Add(point);
                activeElement = line;
            }
            else if (activeTool == SnipTool.Arrow)
            {
                activeElement = new System.Windows.Shapes.Path
                {
                    Stroke = annotationBrush,
                    StrokeThickness = annotationStrokeThickness,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Fill = annotationBrush,
                    Data = CreateArrowGeometry(point, point, annotationStrokeThickness)
                };
            }
            else if (activeTool == SnipTool.Ellipse)
            {
                activeElement = new System.Windows.Shapes.Ellipse
                {
                    Stroke = annotationBrush,
                    StrokeThickness = annotationStrokeThickness,
                    Fill = Brushes.Transparent
                };
            }
            else
            {
                activeElement = new System.Windows.Shapes.Rectangle
                {
                    Stroke = activeTool == SnipTool.Mosaic ? Brushes.Transparent : annotationBrush,
                    StrokeThickness = annotationStrokeThickness,
                    Fill = activeTool == SnipTool.Mosaic ? new SolidColorBrush(Color.FromArgb(80, 120, 120, 120)) : Brushes.Transparent
                };
            }

            annotationCanvas.Children.Add(activeElement);
            if (activeTool == SnipTool.Rectangle || activeTool == SnipTool.Ellipse || activeTool == SnipTool.Mosaic)
            {
                SetElementRect(activeElement, new Rect(point, point));
            }
            CaptureMouse();
        }

        private void UpdateEdit(Point point)
        {
            if (activeElement == null) return;
            point = ClampPointToSelection(point);

            var polyline = activeElement as System.Windows.Shapes.Polyline;
            if (polyline != null)
            {
                polyline.Points.Add(point);
                return;
            }

            var arrow = activeElement as System.Windows.Shapes.Path;
            if (arrow != null && activeTool == SnipTool.Arrow)
            {
                arrow.Data = CreateArrowGeometry(editStartPoint, point, annotationStrokeThickness);
                return;
            }

            SetElementRect(activeElement, NormalizeRect(new Rect(editStartPoint, point)));
        }

        private Geometry CreateArrowGeometry(Point start, Point end, double thickness)
        {
            var vector = start - end;
            if (vector.Length < 0.1)
            {
                vector = new Vector(1, 0);
            }
            vector.Normalize();
            var headLength = Math.Max(12, thickness * 5);
            var headWidth = Math.Max(8, thickness * 3.2);
            var normal = new Vector(-vector.Y, vector.X);
            var headBase = end + vector * headLength;
            var left = headBase + normal * (headWidth / 2);
            var right = headBase - normal * (headWidth / 2);

            var group = new GeometryGroup();
            group.Children.Add(new LineGeometry(start, end));
            var figure = new PathFigure { StartPoint = end, IsClosed = true, IsFilled = true };
            figure.Segments.Add(new LineSegment(left, true));
            figure.Segments.Add(new LineSegment(right, true));
            var head = new PathGeometry();
            head.Figures.Add(figure);
            group.Children.Add(head);
            return group;
        }

        private UIElement CreateMosaicElement(Rect rect)
        {
            rect = NormalizeRect(rect);
            rect.Intersect(currentSelection);
            if (rect.Width < 2 || rect.Height < 2) return null;

            var mosaic = CreateMosaicBitmap(rect);
            if (mosaic == null) return null;
            var image = new Image
            {
                Source = mosaic,
                Width = rect.Width,
                Height = rect.Height,
                Stretch = Stretch.Fill
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            Canvas.SetLeft(image, rect.Left);
            Canvas.SetTop(image, rect.Top);
            return image;
        }

        private BitmapSource CreateMosaicBitmap(Rect rect)
        {
            var crop = new Int32Rect(
                Math.Max(0, (int)Math.Round(rect.Left * dpiScaleX)),
                Math.Max(0, (int)Math.Round(rect.Top * dpiScaleY)),
                Math.Max(1, (int)Math.Round(rect.Width * dpiScaleX)),
                Math.Max(1, (int)Math.Round(rect.Height * dpiScaleY)));
            if (crop.X + crop.Width > desktopImage.PixelWidth) crop.Width = desktopImage.PixelWidth - crop.X;
            if (crop.Y + crop.Height > desktopImage.PixelHeight) crop.Height = desktopImage.PixelHeight - crop.Y;
            if (crop.Width <= 0 || crop.Height <= 0) return null;

            var block = Math.Max(6, (int)Math.Round(annotationStrokeThickness * 3));
            return ImageProcessingService.CreateMosaicPreview(desktopImage, crop, block);
        }

        private void EndEdit(Point point)
        {
            if (IsMouseCaptured) ReleaseMouseCapture();
            if (!editing) return;
            if (activeElement != null)
            {
                if (activeTool == SnipTool.Mosaic)
                {
                    var rect = GetElementBounds(activeElement);
                    annotationCanvas.Children.Remove(activeElement);
                    activeElement = CreateMosaicElement(rect);
                    if (activeElement != null)
                    {
                        annotationCanvas.Children.Add(activeElement);
                    }
                }
                if (activeElement != null)
                {
                    RecordAnnotationChange(activeElement, true);
                    SelectAnnotation(activeElement);
                }
            }
            activeElement = null;
            SetInteractionMode(InteractionMode.Ready);
        }

        private Point ClampPointToSelection(Point point)
        {
            return new Point(
                Math.Max(currentSelection.Left, Math.Min(point.X, currentSelection.Right)),
                Math.Max(currentSelection.Top, Math.Min(point.Y, currentSelection.Bottom)));
        }

        private void SetElementRect(UIElement element, Rect rect)
        {
            Canvas.SetLeft(element, rect.Left);
            Canvas.SetTop(element, rect.Top);
            var frameworkElement = element as FrameworkElement;
            if (frameworkElement != null)
            {
                frameworkElement.Width = Math.Max(1, rect.Width);
                frameworkElement.Height = Math.Max(1, rect.Height);
            }
        }

        private void AddTextAt(Point point)
        {
            var text = new TextBox
            {
                Text = "文字",
                Foreground = annotationBrush,
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                FontSize = annotationTextFontSize,
                MinWidth = 80,
                MinHeight = 30
            };
            Canvas.SetLeft(text, point.X);
            Canvas.SetTop(text, point.Y);
            annotationCanvas.Children.Add(text);
            text.GotKeyboardFocus += (s, e) =>
            {
                if (!restoringHistory) { textBefore = CaptureAnnotationSnapshot(); editingText = text; }
            };
            text.LostKeyboardFocus += (s, e) => { CommitTextHistory(); text.IsHitTestVisible = false; };
            SelectAnnotation(text);
            RecordAnnotationChange(text, true);
            text.Focus();
            text.SelectAll();
        }

        private void EraseAt(Point point)
        {
            var element = HitTestAnnotation(point);
            if (element != null) DeleteAnnotation(element);
        }

        private Rect GetElementBounds(UIElement element)
        {
            try
            {
                var bounds = VisualTreeHelper.GetDescendantBounds(element);
                var transform = element.TransformToAncestor(annotationCanvas);
                return transform.TransformBounds(bounds);
            }
            catch
            {
                return Rect.Empty;
            }
        }

        private void RecordAnnotationChange(UIElement element, bool added)
        {
            var without = CaptureAnnotationSnapshot(element);
            var withElement = CaptureAnnotationSnapshot();
            PushHistory(added ? without : withElement, added ? withElement : without);
        }

        private void UndoAnnotation()
        {
            if (CancelCurrentAnnotationAction()) return;
            CommitTextHistory();
            Focus();
            if (undoStack.Count == 0) return;
            var entry = undoStack.Pop();
            redoStack.Push(entry);
            ApplyAnnotationSnapshot(entry.Before);
        }

        private void RedoAnnotation()
        {
            if (CancelCurrentAnnotationAction()) return;
            CommitTextHistory();
            Focus();
            if (redoStack.Count == 0) return;
            var entry = redoStack.Pop();
            undoStack.Push(entry);
            ApplyAnnotationSnapshot(entry.After);
        }

        private void SetRectangle(System.Windows.Shapes.Rectangle rectangle, Rect rect)
        {
            Canvas.SetLeft(rectangle, rect.Left);
            Canvas.SetTop(rectangle, rect.Top);
            rectangle.Width = Math.Max(1, rect.Width);
            rectangle.Height = Math.Max(1, rect.Height);
        }

        private void CreatePinnedImage(Rect selection)
        {
            var captured = CaptureSelectionBitmap(selection);
            if (captured == null) return;
            var pinned = new PinnedImageWindow(captured, selection.Width, selection.Height);
            pinned.Left = virtualBoundsDip.Left + selection.Left;
            pinned.Top = virtualBoundsDip.Top + selection.Top;
            pinned.Show();
        }

        private void PinSelectionToScreen()
        {
            CreatePinnedImage(currentSelection);
            Close();
        }

        private void ExtractSelectionText()
        {
            ShowSelectionTextResult(false);
        }

        private bool textResultOwnerClosing;
        private SnipTextExtractionWindow textResultWindow;

        private void ShowSelectionTextResult(bool translate)
        {
            if (exportInProgress) return;
            var captured = CaptureSelectionBitmap(currentSelection);
            if (captured == null) return;
            exportInProgress = true;
            toolBar.IsEnabled = false;
            if (translate)
            {
                var resultWindow = new SnipTextExtractionWindow(captured, lightTheme, true) { Owner = this };
                ShowModelessTextResult(resultWindow);
                return;
            }
            try
            {
                var resultWindow = new SnipTextExtractionWindow(captured, lightTheme, translate) { Owner = this };
                resultWindow.ShowDialog();
            }
            finally
            {
                exportInProgress = false;
                toolBar.IsEnabled = true;
                if (!IsVisible) Show();
                Focus();
            }
        }

        private void CopySelectionToClipboard()
        {
            if (exportInProgress) return;
            var captured = CaptureSelectionBitmap(currentSelection);
            if (captured == null) return;
            exportInProgress = true;
            toolBar.IsEnabled = false;
            ClipboardHelper.SetImageAsync(captured, this, success =>
            {
                exportInProgress = false;
                toolBar.IsEnabled = true;
                if (success) Close();
                else MessageBox.Show(this, "复制失败，当前截图和标注已保留。请重试或保存到文件。", "截图", MessageBoxButton.OK, MessageBoxImage.Warning);
            });
        }

        private void ShowModelessTextResult(SnipTextExtractionWindow resultWindow)
        {
            textResultWindow = resultWindow;
            exportInProgress = true; toolBar.IsEnabled = false; IsEnabled = false;
            resultWindow.Closed += (s, e) => {
                textResultWindow = null;
                if (textResultOwnerClosing) return;
                exportInProgress = false; toolBar.IsEnabled = true; IsEnabled = true;
                if (!IsVisible) Show();
                Activate(); Focus();
            };
            try { resultWindow.Show(); }
            catch { textResultWindow = null; exportInProgress = false; toolBar.IsEnabled = true; IsEnabled = true; throw; }
        }

        private async void SaveSelectionAsPng()
        {
            if (exportInProgress) return;
            var captured = CaptureSelectionBitmap(currentSelection);
            if (captured == null) return;
            var dialog = new Forms.SaveFileDialog
            {
                Title = "保存截图",
                FileName = "RongView-Snip-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png",
                Filter = "PNG image|*.png",
                FilterIndex = 1
            };
            var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (!string.IsNullOrEmpty(pictures) && Directory.Exists(pictures)) dialog.InitialDirectory = pictures;
            if (dialog.ShowDialog() != Forms.DialogResult.OK) return;

            exportInProgress = true;
            toolBar.IsEnabled = false;
            try
            {
                await ImageProcessingService.SaveAsync(dialog.FileName, captured, "PNG", 95, System.Threading.CancellationToken.None);
                Close();
            }
            catch (Exception ex) { MessageBox.Show(this, "保存失败，标注已保留：\n" + ex.Message, "截图", MessageBoxButton.OK, MessageBoxImage.Warning); }
            finally { exportInProgress = false; toolBar.IsEnabled = true; }
        }

        private BitmapSource CaptureSelectionBitmap(Rect selection)
        {
            Focus();
            foreach (var text in annotationCanvas.Children.OfType<TextBox>()) text.SelectionLength = 0;
            selection = ClampSelection(selection);
            if (selection.Width < 1 || selection.Height < 1) return null;

            var pixelWidth = Math.Max(1, (int)Math.Round(selection.Width * dpiScaleX));
            var pixelHeight = Math.Max(1, (int)Math.Round(selection.Height * dpiScaleY));
            var oldToolbarVisibility = toolBarHost.Visibility;
            var oldAspectRatioVisibility = aspectRatioHost.Visibility;
            var oldHintVisibility = hintText.Visibility;
            var oldColorInfoVisibility = colorInfoHost.Visibility;
            var oldSelectionVisibility = selectionRectangle.Visibility;
            var oldAnnotationSelectionVisibility = annotationSelectionRectangle.Visibility;
            var oldHoverVisibility = hoverRectangle.Visibility;
            var oldDimVisibility = dimPath.Visibility;
            try
            {
                toolBarHost.Visibility = Visibility.Collapsed;
                aspectRatioHost.Visibility = Visibility.Collapsed;
                hintText.Visibility = Visibility.Collapsed;
                colorInfoHost.Visibility = Visibility.Collapsed;
                selectionRectangle.Visibility = Visibility.Collapsed;
                annotationSelectionRectangle.Visibility = Visibility.Collapsed;
                hoverRectangle.Visibility = Visibility.Collapsed;
                dimPath.Visibility = Visibility.Collapsed;
                UpdateLayout();

                var visualBrush = new VisualBrush(root)
                {
                    Viewbox = selection,
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewport = new Rect(0, 0, selection.Width, selection.Height),
                    ViewportUnits = BrushMappingMode.Absolute,
                    Stretch = Stretch.Fill
                };
                var drawingVisual = new DrawingVisual();
                using (var context = drawingVisual.RenderOpen())
                {
                    context.DrawRectangle(visualBrush, null, new Rect(0, 0, selection.Width, selection.Height));
                }
                var rendered = new RenderTargetBitmap(pixelWidth, pixelHeight, 96 * dpiScaleX, 96 * dpiScaleY, PixelFormats.Pbgra32);
                rendered.Render(drawingVisual);
                rendered.Freeze();
                return rendered;
            }
            finally
            {
                toolBarHost.Visibility = oldToolbarVisibility;
                aspectRatioHost.Visibility = oldAspectRatioVisibility;
                hintText.Visibility = oldHintVisibility;
                colorInfoHost.Visibility = oldColorInfoVisibility;
                selectionRectangle.Visibility = oldSelectionVisibility;
                annotationSelectionRectangle.Visibility = oldAnnotationSelectionVisibility;
                hoverRectangle.Visibility = oldHoverVisibility;
                dimPath.Visibility = oldDimVisibility;
            }
        }
    }

}
