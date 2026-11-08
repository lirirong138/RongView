using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace RongView
{
    public partial class MainWindow
    {
        private sealed class ActionBinding
        {
            internal Button Button;
            internal string Key;
        }
        private readonly List<ActionBinding> actionBindings = new List<ActionBinding>();
        private readonly Dictionary<DependencyObject, string> textBindings = new Dictionary<DependencyObject, string>();
        private readonly DispatcherTimer watcherRetryTimer = new DispatcherTimer();
        private int watcherRetryAttempt;
        private bool windowClosed;

        private string FindLanguageKey(string text)
        {
            foreach (var language in languages.Values)
                foreach (var pair in language)
                    if (pair.Value == text) return pair.Key;
            return null;
        }

        private void RegisterAction(Button button, string text)
        {
            var key = FindLanguageKey(text);
            if (key != null) actionBindings.Add(new ActionBinding { Button = button, Key = key });
            ToolTipService.SetShowOnDisabled(button, true);
        }

        private void RememberText(DependencyObject element, string text)
        {
            var key = FindLanguageKey(text);
            if (key != null) textBindings[element] = key;
        }

        private bool CanExecuteAction(string key)
        {
            if (key == "CopyPathContext" || key == "CopyPath") return !string.IsNullOrEmpty(imagePath);
            if (key == "PreviousImage" || key == "NextImage") return CanBrowseImages;
            if (key == "Slideshow") return slideshow || (NavigationCount > 1 && !searchPending && CanUseDisplayedImage);
            if (key == "Save" || key == "SaveContext") return CanUseDisplayedImage && CanEncodeCurrentFormat();
            if (key == "UndoDeleteContext") return pendingDelete != null && !imageSaveInProgress;
            return !new[] { "SaveAs", "SaveAsContext", "Print", "PrintContext", "ZoomOut", "ZoomIn", "FitToWindow", "FitContext", "ActualSize", "ActualContext",
                "RotateLeft", "RotateRight", "RotateLeftContext", "RotateRightContext", "Mirror", "MirrorContext", "CopyImage", "ImageOnly", "ResizeImage", "PinImageContext", "DeleteImage" }.Contains(key)
                || CanUseDisplayedImage;
        }

        private bool CanEncodeCurrentFormat()
        {
            return !string.IsNullOrEmpty(imagePath) && new[] { ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".bmp", ".dib", ".gif", ".tif", ".tiff", ".wdp", ".jxr", ".hdp" }
                .Contains(Path.GetExtension(imagePath), StringComparer.OrdinalIgnoreCase);
        }

        private string DisabledReason(string key)
        {
            if (key == "UndoDeleteContext" && pendingDelete == null) return UX("没有可撤销的删除。", "There is no deletion to undo.");
            if (imageSaveInProgress) return UX("正在处理图片，请稍候。", "An image operation is in progress.");
            if (imageLoading) return UX("图片正在加载。", "The image is loading.");
            if (bitmap == null) return UX("请先打开一张图片。", "Open an image first.");
            if (key == "Save" || key == "SaveContext") return T("UnsupportedSave");
            return UX("至少需要两张图片。", "At least two images are required.");
        }

        private string ActionLabel(string key)
        {
            if (key == "ShowImageList") return T(sidebarVisible ? "HideImageList" : "ShowImageList");
            if (key == "Mirror") return T(mirrorHorizontal ? "UndoMirror" : "Mirror");
            if (key == "Slideshow") return SlideshowToolTip();
            if (key == "Screenshot") return T("ScreenshotContext") + " (" + FormatScreenshotHotkey() + ")";
            return T(key);
        }

        private void UpdateCommandStates()
        {
            UpdateBrowserCommands();
            foreach (var binding in actionBindings)
            {
                var label = ActionLabel(binding.Key);
                binding.Button.IsEnabled = CanExecuteAction(binding.Key);
                binding.Button.ToolTip = binding.Button.IsEnabled ? label : label + "\n" + DisabledReason(binding.Key);
                System.Windows.Automation.AutomationProperties.SetName(binding.Button, label);
            }
        }

        private void RefreshLanguageUi()
        {
            UiText.Language = currentLanguage;
            Title = string.IsNullOrEmpty(imagePath) ? GetAppDisplayName() : GetAppDisplayName() + "  |  " + Path.GetFileName(imagePath);
            foreach (var pair in textBindings)
            {
                var text = pair.Key as TextBlock;
                if (text != null) text.Text = T(pair.Value);
                var button = pair.Key as Button;
                if (button != null) button.Content = T(pair.Value);
            }
            folderText.Text = string.IsNullOrEmpty(currentFolderPath) ? T("NoFolderLoaded") : currentFolderPath;
            if (bitmap == null) infoText.Text = T("OpenImageToBegin");
            UpdateFolderSortBoxSelection();
            UpdateTrayIcon();
            UpdateInteractionLanguage();
            UpdateBrowserLanguage();
            UpdateCommandStates();
        }

        private string LocalizedText(string value)
        {
            var key = FindLanguageKey(value);
            return key == null ? UiText.Translate(value, currentLanguage) : T(key);
        }

        private void RefreshDialogLanguage(DependencyObject root)
        {
            var text = root as TextBlock;
            if (text != null) text.Text = LocalizedText(text.Text);
            var content = root as ContentControl;
            if (content != null && content.Content is string) content.Content = LocalizedText((string)content.Content);
            var combo = root as ComboBox;
            if (combo != null && combo.ItemsSource == null)
            {
                var selected = combo.SelectedIndex;
                for (var i = 0; i < combo.Items.Count; i++)
                    if (combo.Items[i] is string) combo.Items[i] = LocalizedText((string)combo.Items[i]);
                combo.SelectedIndex = selected;
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) RefreshDialogLanguage(VisualTreeHelper.GetChild(root, i));
        }

        private void ShowFolderScanFailure(int version)
        {
            if (windowClosed || version != folderScanVersion) return;
            DisposeFolderWatcher();
            ScheduleWatcherRecovery();
        }

        private void ApplyMenuCommandStates(ItemsControl menu)
        {
            foreach (var item in menu.Items.OfType<MenuItem>())
            {
                var key = System.Windows.Automation.AutomationProperties.GetAutomationId(item);
                if (string.IsNullOrEmpty(key)) key = FindLanguageKey(item.Header as string);
                if (key != null && item.Items.Count == 0)
                {
                    item.IsEnabled = CanExecuteAction(key);
                    if (!item.IsEnabled) { item.ToolTip = DisabledReason(key); ToolTipService.SetShowOnDisabled(item, true); }
                }
                ApplyMenuCommandStates(item);
            }
        }

        private void InitializeWatcherRecovery()
        {
            watcherRetryTimer.Tick += (s, e) =>
            {
                watcherRetryTimer.Stop();
                if (windowClosed || string.IsNullOrEmpty(currentFolderPath)) return;
                ConfigureFolderWatcher(currentFolderPath);
                RefreshCurrentFolderKeepingSelection();
            };
        }

        private void ScheduleWatcherRecovery()
        {
            if (windowClosed || appLifetimeCancellation.IsCancellationRequested || string.IsNullOrEmpty(currentFolderPath)) return;
            watcherRetryTimer.Interval = TimeSpan.FromSeconds(Math.Min(30, 1 << Math.Min(watcherRetryAttempt++, 5)));
            watcherRetryTimer.Start();
            statusText.Text = UX("目录暂时无法监视，正在重试。可按 F5 刷新。", "Folder monitoring is unavailable; retrying. Press F5 to refresh.");
        }

        private void ShowImageLoadFailure(string path, Exception exception)
        {
            bitmap = null;
            image.Source = null;
            image.Visibility = Visibility.Collapsed;
            imageLoading = false;
            imageOperationMessage.Foreground = ThemeBrush("Text");
            imageOperationMessage.Text = FormatImageOpenError(path, exception) + "\n" + UX("可继续切图，或按 F5 重试。", "Continue browsing, or press F5 to retry.");
            imageOperationMessage.Visibility = Visibility.Visible;
            emptyState.Visibility = Visibility.Collapsed;
            ApplyBackgroundMode();
            UpdateStatusText();
            UpdateImageNavigationVisibility();
            UpdateCommandStates();
            RongViewDiagnostics.LogException("Image.Open", exception);
        }

        private void RefreshFolderManually()
        {
            if (string.IsNullOrEmpty(currentFolderPath)) return;
            reloadCurrentImageAfterFolderRefresh = true;
            ConfigureFolderWatcher(currentFolderPath);
            RefreshCurrentFolderKeepingSelection();
        }
    }
}
