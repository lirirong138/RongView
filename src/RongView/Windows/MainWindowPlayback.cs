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
        private System.Windows.Controls.Button slideshowButton;
        private bool slideshowHotkeyEnabled;
        private string slideshowHotkey = "Space";
        private static readonly string[] SlideshowHotkeys = { "Space", "F5", "F6", "F7", "F8", "F9", "Ctrl+Space", "Shift+Space" };

        private bool HandleSlideshowHotkey(System.Windows.Input.Key key, System.Windows.Input.ModifierKeys modifiers, bool repeated)
        {
            if (!slideshowHotkeyEnabled || IsControlFocusOwner(System.Windows.Input.Keyboard.FocusedElement as DependencyObject, key, modifiers)) return false;
            var gesture = (modifiers == System.Windows.Input.ModifierKeys.Control ? "Ctrl+" :
                modifiers == System.Windows.Input.ModifierKeys.Shift ? "Shift+" :
                modifiers == System.Windows.Input.ModifierKeys.None ? "" : "Unsupported+") + key;
            if (gesture != slideshowHotkey) return false;
            if (!IsActive || !IsVisible || WindowState == WindowState.Minimized) return false;
            var focused = System.Windows.Input.Keyboard.FocusedElement as DependencyObject;
            while (focused != null)
            {
                if (focused is System.Windows.Controls.Primitives.TextBoxBase || focused is System.Windows.Controls.ComboBox ||
                    focused is System.Windows.Controls.PasswordBox) return false;
                var visual = focused as System.Windows.Media.Visual;
                focused = visual == null ? null : System.Windows.Media.VisualTreeHelper.GetParent(visual);
            }
            if (!repeated) ToggleSlideshow();
            return true;
        }

        private string SlideshowToolTip()
        {
            return slideshow ? UX("停止幻灯片", "Stop slideshow") :
                slideshowHotkeyEnabled ? UX("幻灯片", "Slideshow") + " (" + slideshowHotkey + ")" : T("Slideshow");
        }
        private static readonly SemaphoreSlim GifWorkers = new SemaphoreSlim(2, 2);
        private CancellationTokenSource gifCancellation;
        private int gifRenderDimension;
        private bool gifCompleted;
        private Task gifPlaybackTask;

        private void StopGifPlayback()
        {
            CancelAndDispose(ref gifCancellation);
        }

        private void UpdatePlaybackVisibility()
        {
            if (!IsVisible || WindowState == WindowState.Minimized)
            {
                StopSlideshow();
                StopGifPlayback();
            }
            else StartGifPlayback();
        }

        private void StartGifPlayback()
        {
            if (gifCancellation != null || gifCompleted || bitmap == null || imageLoading || !IsVisible ||
                WindowState == WindowState.Minimized || !string.Equals(Path.GetExtension(imagePath), ".gif", StringComparison.OrdinalIgnoreCase)) return;
            gifRenderDimension = Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
            var owner = new CancellationTokenSource();
            gifCancellation = owner;
            var token = owner.Token;
            var path = imagePath;
            var version = imageLoadVersion;
            // All native decoder work stays on a worker. Await each UI update to prevent
            // queued frames from accumulating while the UI is busy or the machine sleeps.
            gifPlaybackTask = Task.Run(async () =>
            {
                var entered = false;
                Exception playbackError = null;
                try
                {
                    await GifWorkers.WaitAsync(token).ConfigureAwait(false);
                    entered = true;
                    using (var reader = new GifFrameReader(path))
                    {
                        if (reader.FrameCount <= 1) return;
                        var play = 0;
                        while (reader.PlayCount == 0 || play < reader.PlayCount)
                        {
                            for (var index = 0; index < reader.FrameCount; index++)
                            {
                                token.ThrowIfCancellationRequested();
                                var frame = reader.RenderFrame(index, Volatile.Read(ref gifRenderDimension));
                                await Dispatcher.InvokeAsync(() =>
                                {
                                    if (!token.IsCancellationRequested && version == imageLoadVersion && gifCancellation == owner)
                                        image.Source = frame;
                                }, DispatcherPriority.Render).Task.ConfigureAwait(false);
                                await Task.Delay(reader.DelayMilliseconds(index), token).ConfigureAwait(false);
                            }
                            play++;
                        }
                    }
                    await Dispatcher.InvokeAsync(() => { if (gifCancellation == owner) gifCompleted = true; }).Task.ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    RongViewDiagnostics.LogException("Image.GifPlayback", ex);
                    playbackError = ex;
                }
                finally { if (entered) GifWorkers.Release(); }
                if (playbackError != null && !token.IsCancellationRequested && !Dispatcher.HasShutdownStarted)
                        await Dispatcher.InvokeAsync(() =>
                        {
                            if (version == imageLoadVersion && gifCancellation == owner)
                                statusText.Text = UX("GIF 动画无法继续播放，可重新打开。", "GIF playback failed. Reopen the image to retry.");
                        }, DispatcherPriority.Background).Task.ConfigureAwait(false);
            });
        }

        private void StopSlideshow()
        {
            slideshow = false;
            slideTimer.Stop();
            if (statusText.Text == T("SlideshowRunning")) statusText.Text = "";
            if (slideshowButton != null)
            {
                slideshowButton.ToolTip = SlideshowToolTip();
                slideshowButton.Opacity = 1;
                UpdateCommandStates();
            }
        }

        private void OnSlideshowTick(object sender, EventArgs e)
        {
            if (!slideshow || !IsVisible || WindowState == WindowState.Minimized)
            {
                StopSlideshow();
                return;
            }
            if (!imageLoading && !imageSaveInProgress) NextImage();
        }
    }
}
