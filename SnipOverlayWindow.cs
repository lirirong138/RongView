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
    internal class SnipOverlayWindow : Window
    {
        private enum SnipTool
        {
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

        private readonly Grid root = new Grid();
        private readonly Canvas overlayCanvas = new Canvas();
        private readonly Canvas annotationCanvas = new Canvas();
        private readonly Border toolBarHost = new Border();
        private readonly StackPanel toolBar = new StackPanel();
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
        private readonly Stack<UIElement> undoStack = new Stack<UIElement>();
        private readonly Stack<UIElement> redoStack = new Stack<UIElement>();
        private readonly DispatcherTimer strokePreviewTimer = new DispatcherTimer();
        private readonly BitmapSource desktopImage;
        private readonly BitmapSource colorSampleImage;
        private readonly Drawing.Rectangle virtualBounds;
        private readonly Rect virtualBoundsDip;
        private readonly double dpiScaleX;
        private readonly double dpiScaleY;
        private Point startPoint;
        private Point editStartPoint;
        private Point moveStartPoint;
        private Rect moveStartSelection;
        private Rect resizeStartSelection;
        private Rect annotationStartBounds;
        private Rect currentSelection;
        private Rect hoverSelection;
        private bool dragging;
        private bool editing;
        private bool movingSelection;
        private bool resizingSelection;
        private ResizeHandle activeResizeHandle = ResizeHandle.None;
        private ResizeHandle activeAnnotationResizeHandle = ResizeHandle.None;
        private bool hasHoverSelection;
        private bool annotationToolSelected;
        private InteractionMode interactionMode = InteractionMode.Selecting;
        private SnipTool activeTool = SnipTool.Rectangle;
        private UIElement activeElement;
        private UIElement selectedAnnotation;
        private double annotationStrokeThickness = 3;
        private double annotationTextFontSize = 20;
        private IntPtr overlayHandle;
        private readonly bool lightTheme;

        public SnipOverlayWindow()
            : this(false)
        {
        }

        public SnipOverlayWindow(bool lightTheme)
        {
            this.lightTheme = lightTheme;
            virtualBounds = Forms.SystemInformation.VirtualScreen;
            var dpiScale = ScreenCaptureHelper.GetSystemDpiScale();
            dpiScaleX = dpiScale.Width;
            dpiScaleY = dpiScale.Height;
            virtualBoundsDip = new Rect(
                virtualBounds.Left / dpiScaleX,
                virtualBounds.Top / dpiScaleY,
                virtualBounds.Width / dpiScaleX,
                virtualBounds.Height / dpiScaleY);
            desktopImage = ScreenCaptureHelper.CaptureVirtualScreen(virtualBounds);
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

            Content = root;

            var image = new Image
            {
                Source = desktopImage,
                Stretch = Stretch.Fill,
                Width = virtualBoundsDip.Width,
                Height = virtualBoundsDip.Height,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            };
            root.Children.Add(image);

            dimPath = new System.Windows.Shapes.Path
            {
                Fill = new SolidColorBrush(Color.FromArgb(115, 0, 0, 0)),
                Data = new CombinedGeometry(
                    GeometryCombineMode.Exclude,
                    new RectangleGeometry(new Rect(0, 0, virtualBoundsDip.Width, virtualBoundsDip.Height)),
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

            hintText.Text = "拖拽选择截图区域；鼠标旁显示 RGB。W/A/S/D 微移鼠标 1 像素，方向键移动截图区域 1 像素，Ctrl+滚轮调笔触/字号，Delete 删除选中标记，Esc 取消";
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
            BuildSnipToolbar();
            overlayCanvas.Children.Add(toolBarHost);

            SourceInitialized += (s, e) => overlayHandle = new WindowInteropHelper(this).Handle;
            Loaded += (s, e) => Activate();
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
            MouseRightButtonDown += (s, e) => Close();
            PreviewKeyDown += OnPreviewKeyDown;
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

            AddAnnotationToolButton("rectangle", "矩形", SnipTool.Rectangle);
            AddAnnotationToolButton("ellipse", "椭圆", SnipTool.Ellipse);
            AddAnnotationToolButton("brush", "画笔", SnipTool.Pen);
            AddAnnotationToolButton("arrow", "箭头", SnipTool.Arrow);
            AddAnnotationToolButton("mosaic", "马赛克", SnipTool.Mosaic);
            AddAnnotationToolButton("type", "文字", SnipTool.Text);
            AddToolButton("A-", "缩小字号", () => ChangeTextFontSize(-2));
            AddToolButton("A+", "放大字号", () => ChangeTextFontSize(2));
            AddAnnotationToolButton("eraser", "橡皮擦", SnipTool.Eraser);
            AddSeparator();
            AddToolButton("undo", "后退一步", UndoAnnotation);
            AddToolButton("redo", "前进一步", RedoAnnotation);
            AddSeparator();
            AddToolButton("pin", "贴到屏幕", PinSelectionToScreen);
            AddToolButton("save", "保存截图", SaveSelectionAsPng);
            AddToolButton("copy", "复制截图", CopySelectionToClipboard);
            AddToolButton("close", "退出截图", Close, true);
            UpdateToolButtonStates();
        }

        private void SelectAnnotationTool(SnipTool tool)
        {
            activeTool = tool;
            annotationToolSelected = true;
            Cursor = tool == SnipTool.Eraser ? Cursors.Hand : Cursors.Cross;
            UpdateToolButtonStates();
        }

        private void OnSnipMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
            if (selectedAnnotation as TextBox != null)
            {
                ChangeTextFontSize(e.Delta > 0 ? 2 : -2);
                e.Handled = true;
                return;
            }
            annotationStrokeThickness = Math.Max(1, Math.Min(30, annotationStrokeThickness + (e.Delta > 0 ? 1 : -1)));
            ApplyStrokeThickness(activeElement, annotationStrokeThickness);
            ShowStrokePreview(Mouse.GetPosition(this));
            e.Handled = true;
        }

        private void ChangeTextFontSize(double delta)
        {
            annotationTextFontSize = Math.Max(8, Math.Min(96, annotationTextFontSize + delta));
            var text = selectedAnnotation as TextBox;
            if (text != null)
            {
                text.FontSize = annotationTextFontSize;
                text.Width = Math.Max(text.MinWidth, text.ActualWidth + Math.Abs(delta) * 2);
                text.Height = double.NaN;
                UpdateAnnotationSelectionVisual();
            }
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
                Width = 34,
                Height = 30,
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
                Width = 19,
                Height = 19,
                Stretch = Stretch.Uniform,
                Child = canvas
            };
        }

        private IEnumerable<string> GetSnipIconPaths(string iconKey)
        {
            switch (iconKey)
            {
                case "rectangle":
                    return new[] { "M4 6 H20 V18 H4 Z" };
                case "ellipse":
                    return new[] { "M4 12 C4 8.7 7.6 6 12 6 C16.4 6 20 8.7 20 12 C20 15.3 16.4 18 12 18 C7.6 18 4 15.3 4 12 Z" };
                case "brush":
                    return new[] { "M14 4 L20 10", "M13 5 L19 11 L10 20 H5 V15 Z", "M5 20 C5 17.8 6.8 16 9 16" };
                case "arrow":
                    return new[] { "M5 19 L19 5", "M11 5 H19 V13" };
                case "mosaic":
                    return new[] { "M4 4 H10 V10 H4 Z", "M14 4 H20 V10 H14 Z", "M4 14 H10 V20 H4 Z", "M14 14 H20 V20 H14 Z" };
                case "type":
                    return new[] { "M4 6 V4 H20 V6", "M12 4 V20", "M8 20 H16" };
                case "eraser":
                    return new[] { "M7 21 H20", "M3 15 L15 3 L21 9 L13 17 H7 Z" };
                case "undo":
                    return new[] { "M9 14 L4 9 L9 4", "M4 9 H14 C17.3 9 20 11.7 20 15 C20 18.3 17.3 21 14 21 H12" };
                case "redo":
                    return new[] { "M15 14 L20 9 L15 4", "M20 9 H10 C6.7 9 4 11.7 4 15 C4 18.3 6.7 21 10 21 H12" };
                case "pin":
                    return new[] { "M12 17 V22", "M5 17 H19", "M8 3 H16 L17 10 L20 13 V17 H4 V13 L7 10 Z" };
                case "save":
                    return new[] { "M5 3 H16 L21 8 V19 C21 20.1 20.1 21 19 21 H5 C3.9 21 3 20.1 3 19 V5 C3 3.9 3.9 3 5 3 Z", "M7 3 V8 H15", "M7 21 V13 H17 V21" };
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
            startPoint = e.GetPosition(this);
            if (interactionMode != InteractionMode.Selecting)
            {
                var annotationHandle = GetAnnotationResizeHandle(startPoint);
                if (annotationHandle != ResizeHandle.None)
                {
                    BeginResizeAnnotation(startPoint, annotationHandle);
                }
                else
                {
                    var hitAnnotation = HitTestAnnotation(startPoint);
                    if (hitAnnotation != null)
                    {
                        if (activeTool == SnipTool.Eraser)
                        {
                            DeleteAnnotation(hitAnnotation);
                            e.Handled = true;
                            return;
                        }
                        SelectAnnotation(hitAnnotation);
                        var hitText = hitAnnotation as TextBox;
                        if (hitText != null && e.ClickCount > 1)
                        {
                            hitText.Focus();
                            hitText.SelectAll();
                            e.Handled = true;
                            return;
                        }
                        BeginMoveAnnotation(startPoint);
                    }
                    else
                    {
                        ClearSelectedAnnotation();
                        var resizeHandle = GetResizeHandle(startPoint);
                        if (resizeHandle != ResizeHandle.None)
                        {
                            BeginResizeSelection(startPoint, resizeHandle);
                        }
                        else if (IsInSelection(startPoint) && !IsPointOverAnnotation(startPoint) &&
                            (!annotationToolSelected || IsNearSelectionBorder(startPoint)))
                        {
                            BeginMoveSelection(startPoint);
                        }
                        else
                        {
                            BeginEdit(startPoint);
                        }
                    }
                }
                e.Handled = true;
                return;
            }

            dragging = false;
            SetInteractionMode(InteractionMode.Selecting);
            currentSelection = hasHoverSelection ? hoverSelection : new Rect(startPoint, startPoint);
            CaptureMouse();
            UpdateSelectionVisual(currentSelection);
            e.Handled = true;
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            var point = e.GetPosition(this);
            UpdateColorInfo(point);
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
                }
                if (dragging)
                {
                    currentSelection = NormalizeRect(new Rect(startPoint, point));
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
            if (Keyboard.FocusedElement is TextBox)
            {
                if (e.Key != Key.Escape) return;
            }

            if (e.Key == Key.Escape)
            {
                if (selectedAnnotation != null) ClearSelectedAnnotation(); else Close();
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
                PinSelectionToScreen();
                Close();
                e.Handled = true;
            }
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

            MoveSelectionByDelta(new Vector(deltaX, deltaY));
            return true;
        }

        private void UpdateHoverWindow(Point point)
        {
            var screenPoint = new NativeMethods.Win32Point
            {
                X = (int)Math.Round(virtualBounds.Left + point.X * dpiScaleX),
                Y = (int)Math.Round(virtualBounds.Top + point.Y * dpiScaleY)
            };
            var windowRect = NativeMethods.FindVisibleWindowRectAtPoint(screenPoint, overlayHandle);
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
            SetInteractionMode(InteractionMode.ResizingSelection);
            activeResizeHandle = handle;
            moveStartPoint = point;
            resizeStartSelection = currentSelection;
            CaptureMouse();
            UpdateResizeCursor(point);
        }

        private void UpdateResizeSelection(Point point)
        {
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
            if (IsMouseCaptured) ReleaseMouseCapture();
            activeResizeHandle = ResizeHandle.None;
            SetInteractionMode(InteractionMode.Ready);
            Cursor = annotationToolSelected ? Cursors.Cross : Cursors.SizeAll;
        }

        private void BeginMoveSelection(Point point)
        {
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

        private void EndMoveSelection()
        {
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
                if (bounds.Contains(point)) return element;
            }
            return null;
        }

        private void SelectAnnotation(UIElement element)
        {
            selectedAnnotation = element;
            var text = selectedAnnotation as TextBox;
            if (text != null) annotationTextFontSize = text.FontSize;
            UpdateAnnotationSelectionVisual();
        }

        private void ClearSelectedAnnotation()
        {
            selectedAnnotation = null;
            annotationSelectionRectangle.Visibility = Visibility.Collapsed;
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
            if (IsMouseCaptured) ReleaseMouseCapture();
            SetInteractionMode(InteractionMode.Ready);
            Cursor = Cursors.SizeAll;
            UpdateAnnotationSelectionVisual();
        }

        private void BeginResizeAnnotation(Point point, ResizeHandle handle)
        {
            if (selectedAnnotation == null) return;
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
            if (element == null) return;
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
                    Stroke = Brushes.Red,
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
                    Stroke = Brushes.Red,
                    StrokeThickness = annotationStrokeThickness,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Fill = Brushes.Red,
                    Data = CreateArrowGeometry(point, point, annotationStrokeThickness)
                };
            }
            else if (activeTool == SnipTool.Ellipse)
            {
                activeElement = new System.Windows.Shapes.Ellipse
                {
                    Stroke = Brushes.Red,
                    StrokeThickness = annotationStrokeThickness,
                    Fill = Brushes.Transparent
                };
            }
            else
            {
                activeElement = new System.Windows.Shapes.Rectangle
                {
                    Stroke = activeTool == SnipTool.Mosaic ? Brushes.Transparent : Brushes.Red,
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

            var cropped = new CroppedBitmap(desktopImage, crop);
            var formatted = new FormatConvertedBitmap(cropped, PixelFormats.Bgra32, null, 0);
            var stride = formatted.PixelWidth * 4;
            var pixels = new byte[stride * formatted.PixelHeight];
            formatted.CopyPixels(pixels, stride, 0);
            var block = Math.Max(6, (int)Math.Round(annotationStrokeThickness * 3));

            for (var y = 0; y < formatted.PixelHeight; y += block)
            {
                for (var x = 0; x < formatted.PixelWidth; x += block)
                {
                    long b = 0, g = 0, r = 0, a = 0, count = 0;
                    var yMax = Math.Min(y + block, formatted.PixelHeight);
                    var xMax = Math.Min(x + block, formatted.PixelWidth);
                    for (var yy = y; yy < yMax; yy++)
                    {
                        var row = yy * stride;
                        for (var xx = x; xx < xMax; xx++)
                        {
                            var index = row + xx * 4;
                            b += pixels[index];
                            g += pixels[index + 1];
                            r += pixels[index + 2];
                            a += pixels[index + 3];
                            count++;
                        }
                    }
                    if (count == 0) continue;
                    var bb = (byte)(b / count);
                    var gg = (byte)(g / count);
                    var rr = (byte)(r / count);
                    var aa = (byte)(a / count);
                    for (var yy = y; yy < yMax; yy++)
                    {
                        var row = yy * stride;
                        for (var xx = x; xx < xMax; xx++)
                        {
                            var index = row + xx * 4;
                            pixels[index] = bb;
                            pixels[index + 1] = gg;
                            pixels[index + 2] = rr;
                            pixels[index + 3] = aa;
                        }
                    }
                }
            }

            var result = BitmapSource.Create(formatted.PixelWidth, formatted.PixelHeight, formatted.DpiX, formatted.DpiY, PixelFormats.Bgra32, null, pixels, stride);
            result.Freeze();
            return result;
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
                    undoStack.Push(activeElement);
                    redoStack.Clear();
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
                Foreground = Brushes.Red,
                Background = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)),
                BorderBrush = Brushes.Red,
                FontSize = annotationTextFontSize,
                MinWidth = 80,
                MinHeight = 30
            };
            Canvas.SetLeft(text, point.X);
            Canvas.SetTop(text, point.Y);
            annotationCanvas.Children.Add(text);
            SelectAnnotation(text);
            undoStack.Push(text);
            redoStack.Clear();
            text.Focus();
            text.SelectAll();
        }

        private void EraseAt(Point point)
        {
            for (var i = annotationCanvas.Children.Count - 1; i >= 0; i--)
            {
                var element = annotationCanvas.Children[i];
                var bounds = GetElementBounds(element);
                if (bounds.Contains(point))
                {
                    annotationCanvas.Children.RemoveAt(i);
                    redoStack.Push(element);
                    break;
                }
            }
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

        private void UndoAnnotation()
        {
            if (undoStack.Count == 0) return;
            var element = undoStack.Pop();
            annotationCanvas.Children.Remove(element);
            redoStack.Push(element);
        }

        private void RedoAnnotation()
        {
            if (redoStack.Count == 0) return;
            var element = redoStack.Pop();
            annotationCanvas.Children.Add(element);
            undoStack.Push(element);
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

        private void CopySelectionToClipboard()
        {
            var captured = CaptureSelectionBitmap(currentSelection);
            if (captured == null) return;
            Close();
            ClipboardHelper.TrySetImage(captured, null);
        }

        private void SaveSelectionAsPng()
        {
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

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(captured));
            using (var stream = File.Create(dialog.FileName))
            {
                encoder.Save(stream);
            }
            Close();
        }

        private BitmapSource CaptureSelectionBitmap(Rect selection)
        {
            selection = ClampSelection(selection);
            if (selection.Width < 1 || selection.Height < 1) return null;

            var pixelWidth = Math.Max(1, (int)Math.Round(selection.Width * dpiScaleX));
            var pixelHeight = Math.Max(1, (int)Math.Round(selection.Height * dpiScaleY));
            var oldToolbarVisibility = toolBarHost.Visibility;
            var oldHintVisibility = hintText.Visibility;
            var oldColorInfoVisibility = colorInfoHost.Visibility;
            var oldSelectionVisibility = selectionRectangle.Visibility;
            var oldAnnotationSelectionVisibility = annotationSelectionRectangle.Visibility;
            var oldHoverVisibility = hoverRectangle.Visibility;
            var oldDimVisibility = dimPath.Visibility;
            try
            {
                toolBarHost.Visibility = Visibility.Collapsed;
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
