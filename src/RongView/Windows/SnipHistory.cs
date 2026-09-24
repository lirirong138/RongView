using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;

namespace RongView
{
    internal partial class SnipOverlayWindow
    {
        private sealed class AnnotationSnapshot
        {
            public Rect Selection;
            public double Aspect;
            public List<UIElement> Elements = new List<UIElement>();
            public List<Action> Restore = new List<Action>();
            public string Signature;
        }

        private AnnotationSnapshot gestureBefore;
        private AnnotationSnapshot textBefore;
        private TextBox editingText;
        private bool restoringHistory;

        // Store editable state, not rendered screenshots. Bitmap sources remain shared and immutable.
        private AnnotationSnapshot CaptureAnnotationSnapshot(UIElement excluded = null)
        {
            var state = new AnnotationSnapshot { Selection = currentSelection, Aspect = selectedAspectRatio };
            var signature = new StringBuilder(currentSelection.ToString()).Append('|').Append(selectedAspectRatio);
            foreach (UIElement element in annotationCanvas.Children)
            {
                if (element == excluded) continue;
                state.Elements.Add(element);
                var left = Canvas.GetLeft(element); var top = Canvas.GetTop(element);
                var transform = element.RenderTransform.CloneCurrentValue();
                state.Restore.Add(() => { Canvas.SetLeft(element, left); Canvas.SetTop(element, top); element.RenderTransform = transform.CloneCurrentValue(); });
                signature.Append('|').Append(element.GetHashCode()).Append('|').Append(left).Append('|').Append(top).Append('|').Append(transform.Value);
                var framework = element as FrameworkElement;
                if (framework != null)
                {
                    var width = framework.Width; var height = framework.Height;
                    state.Restore.Add(() => { framework.Width = width; framework.Height = height; });
                    signature.Append('|').Append(width).Append('|').Append(height);
                }
                var shape = element as Shape;
                if (shape != null)
                {
                    var stroke = shape.Stroke; var fill = shape.Fill; var thickness = shape.StrokeThickness;
                    state.Restore.Add(() => { shape.Stroke = stroke; shape.Fill = fill; shape.StrokeThickness = thickness; });
                    signature.Append('|').Append(stroke).Append('|').Append(fill).Append('|').Append(thickness);
                }
                var polyline = element as Polyline;
                if (polyline != null)
                {
                    var points = polyline.Points.Clone();
                    state.Restore.Add(() => polyline.Points = points.Clone());
                    signature.Append('|').Append(points);
                }
                var path = element as Path;
                if (path != null)
                {
                    var geometry = path.Data.CloneCurrentValue();
                    state.Restore.Add(() => path.Data = geometry.CloneCurrentValue());
                    signature.Append('|').Append(geometry);
                }
                var text = element as TextBox;
                if (text != null)
                {
                    var content = text.Text; var fontSize = text.FontSize; var foreground = text.Foreground;
                    state.Restore.Add(() => { text.Text = content; text.FontSize = fontSize; text.Foreground = foreground; text.IsHitTestVisible = false; });
                    signature.Append('|').Append(content.Length).Append(':').Append(content).Append('|').Append(fontSize).Append('|').Append(foreground);
                }
            }
            state.Signature = signature.ToString();
            return state;
        }

        private void PushHistory(AnnotationSnapshot before, AnnotationSnapshot after)
        {
            if (restoringHistory || before == null || before.Signature == after.Signature) return;
            undoStack.Push(new AnnotationHistoryEntry { Before = before, After = after });
            if (undoStack.Count > 100)
            {
                var newest = undoStack.Take(100).Reverse().ToArray();
                undoStack.Clear(); foreach (var item in newest) undoStack.Push(item);
            }
            redoStack.Clear();
            UpdateToolButtonStates();
        }

        private void ApplyAnnotationSnapshot(AnnotationSnapshot snapshot)
        {
            restoringHistory = true;
            try
            {
                editingText = null; textBefore = null;
                Focus(); ClearSelectedAnnotation();
                annotationCanvas.Children.Clear();
                foreach (var restore in snapshot.Restore) restore();
                foreach (var element in snapshot.Elements) annotationCanvas.Children.Add(element);
                selectedAspectRatio = snapshot.Aspect;
                UpdateSelectionVisual(snapshot.Selection);
                UpdateAspectRatioButtonStates();
                ShowToolbarNearSelection();
            }
            finally { restoringHistory = false; }
            UpdateToolButtonStates();
        }

        private void BeginAnnotationGesture()
        {
            CommitTextHistory();
            gestureBefore = CaptureAnnotationSnapshot();
        }

        private void CommitAnnotationGesture()
        {
            var before = gestureBefore; gestureBefore = null;
            PushHistory(before, CaptureAnnotationSnapshot());
        }

        private void CommitTextHistory()
        {
            if (restoringHistory) return;
            var before = textBefore; textBefore = null; editingText = null;
            PushHistory(before, CaptureAnnotationSnapshot());
        }

        private bool CancelCurrentAnnotationAction()
        {
            if (gestureBefore != null)
            {
                var before = gestureBefore; gestureBefore = null;
                ApplyAnnotationSnapshot(before);
            }
            else if (interactionMode == InteractionMode.DrawingAnnotation && activeElement != null)
            {
                annotationCanvas.Children.Remove(activeElement); activeElement = null;
            }
            else return false;
            if (IsMouseCaptured) ReleaseMouseCapture();
            SetInteractionMode(InteractionMode.Ready);
            return true;
        }

        private void RequestCloseScreenshot()
        {
            if (exportInProgress) return;
            CommitTextHistory();
            if (annotationCanvas.Children.Count > 0 && MessageBox.Show(this, "放弃当前截图和标注？", "退出截图", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            Close();
        }

        private void ShowAnnotationColorMenu()
        {
            var menu = new ContextMenu();
            var names = new[] { "红色", "黄色", "蓝色", "绿色", "白色", "黑色" };
            var colors = new[] { Brushes.Red, Brushes.Gold, Brushes.DodgerBlue, Brushes.LimeGreen, Brushes.White, Brushes.Black };
            for (var i = 0; i < colors.Length; i++)
            {
                var color = colors[i];
                var item = new MenuItem { Header = names[i], Icon = new Ellipse { Width = 14, Height = 14, Fill = color, Stroke = Brushes.Gray } };
                item.Click += (s, e) => SetAnnotationColor(color);
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        private void SetAnnotationColor(Brush color)
        {
            CommitTextHistory();
            var before = CaptureAnnotationSnapshot();
            annotationBrush = color;
            var text = selectedAnnotation as TextBox;
            if (text != null) text.Foreground = color;
            var shape = selectedAnnotation as Shape;
            if (shape != null)
            {
                shape.Stroke = color;
                var fill = shape.Fill as SolidColorBrush;
                if (fill != null && fill.Color.A > 0) shape.Fill = color;
            }
            PushHistory(before, CaptureAnnotationSnapshot());
        }

        private void ShowAnnotationWeightMenu()
        {
            var menu = new ContextMenu();
            foreach (var thickness in new[] { 1d, 2d, 3d, 5d, 8d, 12d })
            {
                var value = thickness;
                var item = new MenuItem { Header = thickness + " px", IsChecked = Math.Abs(annotationStrokeThickness - value) < 0.1 };
                item.Click += (s, e) => ChangeAnnotationWeight(value);
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        private void ChangeAnnotationWeight(double value)
        {
            var before = CaptureAnnotationSnapshot();
            annotationStrokeThickness = Math.Max(1, Math.Min(30, value));
            ApplyStrokeThickness(activeElement ?? selectedAnnotation, annotationStrokeThickness);
            if (interactionMode != InteractionMode.DrawingAnnotation) PushHistory(before, CaptureAnnotationSnapshot());
        }
    }
}
