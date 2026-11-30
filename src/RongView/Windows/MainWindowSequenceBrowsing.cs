using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace RongView
{
    public partial class MainWindow
    {
        private int browseDirection = 1;
        private string preloadingPath;
        private long preloadingFileLength;
        private DateTime preloadingLastWriteUtc;
        private Task<ImageDecodeResult> preloadingTask;
        private bool retainNavigationView;
        private int viewChangeVersion;

        private void RestoreNavigationView(double horizontalOffset, double verticalOffset)
        {
            fitToWindow = false;
            RefreshTransform();
            // Do not refit or resize the window, including in image-only mode.
            var version = imageLoadVersion;
            var revision = viewChangeVersion;
            if (!imageOnlyMode)
            {
                viewer.UpdateLayout();
                viewer.ScrollToHorizontalOffset(horizontalOffset);
                viewer.ScrollToVerticalOffset(verticalOffset);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (version != imageLoadVersion || revision != viewChangeVersion || !retainNavigationView || imageLoading) return;
                    viewer.UpdateLayout();
                    viewer.ScrollToHorizontalOffset(horizontalOffset);
                    viewer.ScrollToVerticalOffset(verticalOffset);
                }), DispatcherPriority.Loaded);
            }
            UpgradePreviewIfNeeded();
        }

        private async void ShowDelayedImageLoading(string path, int version, CancellationToken token)
        {
            try { await Task.Delay(180, token); }
            catch (OperationCanceledException) { return; }
            if (version != imageLoadVersion || !imageLoading || windowClosed) return;
            imageOperationMessage.Foreground = ThemeBrush("Text");
            imageOperationMessage.Text = UX("正在打开：", "Opening: ") + Path.GetFileName(path) +
                (image.Source == null ? "" : UX("（暂时显示上一帧）", " (showing previous frame)"));
            imageOperationMessage.Visibility = Visibility.Visible;
        }
    }
}
