using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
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
using System.Xml;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace RongView
{
    public class AppEntry
    {
        internal static string InstancePipeName { get { return SingleInstanceService.PipeName; } }

        private const string ShowMainWindowCommand = "__RONGVIEW_SHOW__";

        [STAThread]
        public static void Main(string[] args)
        {
            bool verifyOnly = args != null && args.Length == 1 && args[0] == "--verify-package";
            if (verifyOnly)
            {
                try { PackageIntegrity.VerifyCurrentProcess(); }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); Environment.ExitCode = 2; }
                return;
            }
            RongViewDiagnostics.Initialize();
            if (UpdateBootstrap.HandlePendingRecovery()) return;
            try { PackageIntegrity.VerifyCurrentProcess(); }
            catch (Exception ex)
            {
                Environment.ExitCode = 2;
                RongViewDiagnostics.LogException("Package.Integrity", ex);
                MessageBox.Show("程序文件缺失、被修改或名称不正确。请保留 RongView.exe 文件名，重新解压完整的原始分享包后运行。\n可以移动整个文件夹或修改快捷方式名称。\nProgram integrity check failed. Keep the RongView.exe filename and extract the complete original package again.\n\n" + ex.Message,
                    "荣学长看图 / RongView", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
            {
                var exception = e.ExceptionObject as Exception;
                if (exception != null) RongViewDiagnostics.LogException("Application.UnhandledException", exception);
            };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (sender, e) =>
            {
                RongViewDiagnostics.LogException("Application.UnobservedTaskException", e.Exception);
                e.SetObserved();
            };

            bool createdNew;
            using (var mutex = SingleInstanceService.CreateMutex(out createdNew))
            {
                if (!createdNew)
                {
                    SendArgsToExistingInstance(args);
                    return;
                }
                var app = new Application();
                app.DispatcherUnhandledException += (sender, e) =>
                {
                    RongViewDiagnostics.LogException("Application.DispatcherUnhandledException", e.Exception);
                };
                app.Run(new MainWindow(args));
            }
        }

        private static void SendArgsToExistingInstance(string[] args)
        {
            string error;
            if (SingleInstanceService.TryForward(args != null && args.Length > 0 ? args[0] : ShowMainWindowCommand, out error)) return;
            Environment.ExitCode = 1;
            var language = UiText.ReadSavedLanguage();
            MessageBox.Show(UiText.Translate("无法联系已打开的看图窗口。请从任务栏或托盘打开它后重试；若仍无响应，请退出该窗口再重新打开。", language) +
                "\n\n" + error, "RongView", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }


    public partial class MainWindow : Window
    {
        private static readonly HashSet<string> SupportedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".3fr", ".ari", ".arw", ".avif", ".avifs", ".bay", ".bmp", ".cap", ".cr2", ".cr3", ".crw", ".dcr",
            ".dcs", ".dib", ".dng", ".drf", ".eip", ".erf", ".fff", ".gif", ".hdp", ".heic", ".heics", ".heif",
            ".heifs", ".ico", ".iiq", ".j2c", ".j2k", ".jfif", ".jif", ".jng", ".jp2", ".jpe", ".jpeg", ".jpf",
            ".jpg", ".jpm", ".jpx", ".jxr", ".k25", ".kdc", ".mdc", ".mef", ".mos", ".mrw", ".nef", ".nrw",
            ".orf", ".pef", ".png", ".ptx", ".pxn", ".r3d", ".raf", ".raw", ".rw2", ".rwl", ".rwz", ".sr2",
            ".psb", ".psd", ".srf", ".srw", SvgImageDecoder.Extension, ".tif", ".tiff", ".webp", ".wdp", ".x3f"
        };

        private static readonly string[] CommonAssociationExtensions =
        {
            ".jpg", ".jpeg", ".png", ".gif", ".bmp", SvgImageDecoder.Extension, ".psd", ".psb", ".webp", ".tif", ".tiff", ".ico", ".jfif",
            ".heic", ".heif", ".avif", ".jp2", ".jxr", ".wdp", ".raw", ".dng", ".cr2", ".cr3",
            ".nef", ".arw", ".orf", ".rw2", ".raf", ".pef", ".srw"
        };

        private static readonly HashSet<string> DefaultAssociationExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".psd", ".psb", ".webp", ".tif", ".tiff", ".ico", ".jfif"
        };

        private static readonly HashSet<string> CodecDependentExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".3fr", ".ari", ".arw", ".avif", ".avifs", ".bay", ".cap", ".cr2", ".cr3", ".crw", ".dcr",
            ".dcs", ".dng", ".drf", ".eip", ".erf", ".fff", ".heic", ".heics", ".heif", ".heifs",
            ".iiq", ".j2c", ".j2k", ".jng", ".jp2", ".jpf", ".jpm", ".jpx", ".k25", ".kdc", ".mdc",
            ".mef", ".mos", ".mrw", ".nef", ".nrw", ".orf", ".pef", ".ptx", ".pxn", ".r3d", ".raf",
            ".raw", ".rw2", ".rwl", ".rwz", ".sr2", ".srf", ".srw", ".webp", ".x3f"
        };

        private const string AppChineseName = "\u8363\u5B66\u957F\u770B\u56FE";
        private const string AppTraditionalName = "\u69AE\u5B78\u9577\u770B\u5716";
        private const string AppEnglishName = "RongView";
        private const string AppExecutableName = "RongView.exe";
        private const string AppProgId = "RongView.Image";
        private const string AppRegistryName = "RongView";
        private const string AppRegistryRoot = @"Software\RongView";
        private const string AppDescription = "Lightweight image viewer";
        private const string ShowMainWindowCommand = "__RONGVIEW_SHOW__";

        private class ImageCacheEntry
        {
            public int OriginalWidth, OriginalHeight;
            public BitmapSource Bitmap;
            public bool IsFullResolution;
            public long FileLength;
            public DateTime LastWriteTimeUtc;
            public DateTime LastAccessUtc;
            public long EstimatedBytes;
        }

        private class PreloadTarget
        {
            public string Path;
            public int DecodeSize;
        }

        private readonly List<string> files = new List<string>();
        private readonly Dictionary<string, ImageCacheEntry> imageCache = new Dictionary<string, ImageCacheEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly object imageCacheLock = new object();
        private readonly ListBox fileList = new ListBox();
        private readonly ComboBox folderSortBox = new ComboBox();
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
        private readonly Grid imageNavigationOverlay = new Grid();
        private readonly Grid emptyState = new Grid();
        private readonly ColumnDefinition sidebarColumn = new ColumnDefinition();
        private readonly Border sidebar = new Border();
        private Button sidebarToggleButton;
        private Button previousImageOverlayButton;
        private Button nextImageOverlayButton;
        private readonly ScaleTransform mirror = new ScaleTransform(1, 1);
        private readonly RotateTransform rotate = new RotateTransform(0);
        private readonly TransformGroup imageLayoutTransform = new TransformGroup();
        private readonly TranslateTransform translate = new TranslateTransform(0, 0);
        private readonly System.Windows.Threading.DispatcherTimer slideTimer = new System.Windows.Threading.DispatcherTimer();
        private readonly System.Windows.Threading.DispatcherTimer folderRefreshTimer = new System.Windows.Threading.DispatcherTimer();
        private readonly Dictionary<string, Dictionary<string, string>> languages = new Dictionary<string, Dictionary<string, string>>();

        private int currentIndex = -1;
        private int imageLoadVersion;
        private int preloadVersion;
        private string currentLanguage = "zh-CN";
        private string defaultZoomMode = "Fit";
        private string backgroundMode = "Grid";
        private string appTheme = "Dark";
        private string folderSortMode = FolderCatalogService.NameAscending;
        private readonly HashSet<string> selectedAssociationExtensions = new HashSet<string>(CommonAssociationExtensions, StringComparer.OrdinalIgnoreCase);
        private bool startWithImageList;
        private bool startAlwaysOnTop;
        private bool openImageOnlyOnOpen;
        private bool startWithWindows;
        private bool minimizeToTrayOnClose;
        private bool allowExit;
        private Forms.NotifyIcon trayIcon;
        private HwndSource hotkeySource;
        private bool screenshotHotkeyRegistered;
        private bool screenshotHotkeyRegistrationFailed;
        private bool screenshotOverlayOpen;
        private Key screenshotHotkeyKey = Key.C;
        private ModifierKeys screenshotHotkeyModifiers = ModifierKeys.Control | ModifierKeys.Shift;
        private int slideshowDelaySeconds = 3;
        private string imagePath;
        private BitmapSource bitmap;
        private bool imageLoading;
        private bool imageSaveInProgress;
        private readonly TextBlock imageOperationMessage = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, MaxWidth = 520, FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center, Visibility = Visibility.Collapsed, IsHitTestVisible = false
        };
        private bool bitmapIsFullResolution;
        private int originalPixelWidth;
        private int originalPixelHeight;
        private double zoom = 1.0;
        private bool fitToWindow = true;
        private bool slideshow;
        private bool isPanning;
        private bool sidebarVisible;
        private bool fileListPopulated;
        private bool fullscreen;
        private bool imageOnlyMode;
        private bool alwaysOnTop;
        private bool mirrorHorizontal;
        private WindowState previousWindowState;
        private WindowStyle previousWindowStyle;
        private ResizeMode previousResizeMode;
        private bool previousTopmost;
        private Visibility previousToolbarVisibility;
        private Visibility previousStatusVisibility;
        private Visibility previousSidebarVisibility;
        private GridLength previousSidebarWidth;
        private double previousMinWidth;
        private double previousMinHeight;
        private bool isWindowDragging;
        private bool isRightButtonPanning;
        private bool hasDraggedRightButton;
        private Point windowDragStart;
        private double windowDragLeft;
        private double windowDragTop;
        private DeletedImageRecord pendingDelete;
        private HorizontalAlignment previousImageHostHorizontalAlignment;
        private VerticalAlignment previousImageHostVerticalAlignment;
        private int folderScanVersion;
        private string currentFolderPath;
        private FileSystemWatcher folderWatcher;
        private CancellationTokenSource imageLoadCancellation = new CancellationTokenSource();
        private CancellationTokenSource preloadCancellation = new CancellationTokenSource();
        private CancellationTokenSource folderScanCancellation = new CancellationTokenSource();
        private readonly CancellationTokenSource appLifetimeCancellation = new CancellationTokenSource();
        private bool updatingFolderSortBox;
        private bool reloadCurrentImageAfterFolderRefresh;
        private Point panStart;
        private volatile bool singleInstancePipeRunning;
        private string settingsLoadWarning;

        public MainWindow(string[] args)
        {
            Title = AppChineseName;
            TrySetWindowIcon();
            InitializeLanguages();
            LoadSettings();
            browseState = BrowseStateStore.Load(BrowseStatePath);
            UiText.Language = currentLanguage;
            InitializeWatcherRecovery();
            Title = GetAppDisplayName();
            Width = 1180;
            Height = 760;
            MinWidth = 780;
            MinHeight = 500;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
            Background = Brush("#111318");
            Focusable = true;

            FontFamily = new FontFamily("Segoe UI");
            UseLayoutRounding = true;
            BuildUi();
            BindEvents();
            InitializeTrayIcon();
            ApplySettingsToUi(false);
            InitializeBrowserMemory();
            InitializeUpdates();
            pendingDelete = DeletedImageStore.LoadLatest(PendingDeleteFolder);
            UpdateCommandStates();
            if (pendingDelete != null) statusText.Text = UX("检测到可恢复的删除，按 Ctrl+Z 恢复。", "A deleted image can be recovered with Ctrl+Z.");
            if (!string.IsNullOrWhiteSpace(settingsLoadWarning)) statusText.Text = settingsLoadWarning;

            slideTimer.Interval = TimeSpan.FromSeconds(slideshowDelaySeconds);
            slideTimer.Tick += OnSlideshowTick;
            folderRefreshTimer.Interval = TimeSpan.FromMilliseconds(420);
            folderRefreshTimer.Tick += (sender, e) =>
            {
                folderRefreshTimer.Stop();
                RefreshCurrentFolderKeepingSelection();
            };
            StartSingleInstancePipeServer();

            if (args.Length > 0)
            {
                var startupPath = args[0];
                Loaded += (sender, e) =>
                {
                    OpenExternalPath(startupPath);
                };
            }
            else Loaded += (sender, e) => RestoreBrowserSession();
        }

        private void TrySetWindowIcon()
        {
            try
            {
                var iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app-icon.ico");
                if (!File.Exists(iconPath))
                {
                    iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "app-icon.ico");
                }
                if (File.Exists(iconPath))
                {
                    Icon = BitmapFrame.Create(new Uri(iconPath, UriKind.Absolute));
                }
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Window.Icon", ex);
            }
        }

        private void InitializeLanguages()
        {
            languages["zh-CN"] = new Dictionary<string, string>
            {
                {"ShowImageList", "显示图片列表"}, {"HideImageList", "隐藏图片列表"},
                {"OpenImage", "打开图片 (Ctrl+O)"}, {"OpenFolder", "打开文件夹 (Ctrl+Shift+O)"},
                {"PreviousImage", "上一张 (Left)"}, {"NextImage", "下一张 (Right)"},
                {"FitToWindow", "适应窗口 (Ctrl+0)"}, {"ActualSize", "实际大小 (Ctrl+1)"},
                {"ZoomOut", "缩小 (-)"}, {"ZoomIn", "放大 (+)"},
                {"RotateLeft", "左旋 ([)"}, {"RotateRight", "右旋 (])"}, {"Mirror", "水平镜像 (M)"}, {"UndoMirror", "取消水平镜像 (M)"},
                {"Save", "保存 (Ctrl+S)"}, {"SaveAs", "另存为 (Ctrl+Shift+S)"}, {"Print", "打印 (Ctrl+P)"}, {"Screenshot", "截图 (Ctrl+Shift+C)"},
                {"Slideshow", "幻灯片（点击播放）"}, {"DeleteImage", "删除图片 (Delete)"},
                {"CopyPath", "复制路径"}, {"Language", "语言"}, {"ImageOnly", "纯图片模式 (B)"},
                {"AlwaysOnTop", "窗口置顶 (T)"}, {"Fullscreen", "全屏 (F11)"},
                {"Ready", "准备就绪"}, {"NoFolderLoaded", "尚未打开文件夹"},
                {"OpenImageToBegin", "打开一张图片开始"}, {"OpenImageTitle", "打开图片"},
                {"EmptyTitle", "打开图片、截图，或贴一张参考图"},
                {"EmptySubtitle", "为看图、快速标注和设计参考准备的轻量工作台。"},
                {"EmptyOpenImage", "打开图片"},
                {"EmptyOpenFolder", "打开文件夹"},
                {"EmptyScreenshot", "截图"},
                {"ChooseFolder", "选择图片文件夹"}, {"UnsupportedFormat", "暂不支持这个图片格式。"},
                {"NoImagesFound", "这个文件夹里没有支持的图片。"}, {"CouldNotOpen", "无法打开图片："},
                {"SlideshowRunning", "幻灯片播放中"}, {"Saved", "已保存"}, {"SavedAs", "已另存为 "},
                {"SaveOverwritten", "已覆盖保存 {0}"},
                {"SaveFailed", "保存失败："}, {"SaveAsFailed", "另存为失败："},
                {"ScreenshotSaved", "截图已保存为 "}, {"ScreenshotFailed", "截图失败："}, {"ScreenshotDialogTitle", "保存截图"},
                {"SaveDialogTitle", "图片另存为"}, {"PathCopied", "路径已复制"},
                {"PinImageContext", "贴到屏幕"}, {"ImagePinned", "图片已贴到屏幕"},
                {"ExitImageOnly", "退出纯图片模式"}, {"FitContext", "适应窗口"}, {"ActualContext", "实际大小"},
                {"RotateLeftContext", "左旋"}, {"RotateRightContext", "右旋"}, {"MirrorContext", "水平镜像"}, {"SaveContext", "保存"},
                {"SaveAsContext", "另存为..."}, {"PrintContext", "打印..."}, {"ScreenshotContext", "截图..."}, {"CopyPathContext", "复制路径"}, {"AlwaysOnTopContext", "窗口置顶"},
                {"ExitFullscreen", "退出全屏"}, {"Close", "关闭"}, {"ImageOnlyOn", "纯图片模式已开启"},
                {"ImageOnlyOff", "纯图片模式已关闭"}, {"AlwaysOnTopOn", "已置顶"}, {"AlwaysOnTopOff", "已取消置顶"},
                {"DeleteConfirm", "删除这张图片？"}, {"DeleteFailed", "删除失败："}, {"NoImages", "没有图片"},
                {"DeleteMovedToUndo", "已删除 {0}。按 Ctrl+Z 撤销。"},
                {"UndoDeleteContext", "撤销删除 (Ctrl+Z)"}, {"DeleteRestored", "已恢复 {0}"}, {"UndoDeleteFailed", "撤销删除失败："},
                {"LanguageChanged", "语言已切换为简体中文"},
                {"Settings", "设置"}, {"SettingsSaved", "设置已保存"}, {"GeneralSettings", "常规设置"},
                {"Theme", "主题"}, {"DarkTheme", "深色"}, {"LightTheme", "亮色"},
                {"DefaultZoomMode", "默认缩放"}, {"Fit", "适应窗口"}, {"Actual", "实际大小"},
                {"Background", "背景"}, {"Dark", "深色"}, {"Black", "黑色"}, {"Gray", "灰色"}, {"Light", "浅色"}, {"White", "白色"},
                {"Transparent", "透明"}, {"Grid", "网格"}, {"OK", "确定"},
                {"SlideshowDelay", "幻灯片间隔（秒）"}, {"StartWithImageList", "启动时显示图片列表"},
                {"StartAlwaysOnTop", "启动时窗口置顶"}, {"OpenImageOnlyOnOpen", "打开图片后进入纯图片模式"},
                {"StartWithWindows", "跟随系统启动"}, {"MinimizeToTrayOnClose", "关闭窗口时最小化到托盘"},
                {"TrayShow", "显示 荣学长看图"}, {"TrayExit", "退出 荣学长看图"},
                {"TrayMinimizedTitle", "已最小化到托盘"}, {"TrayMinimizedMessage", "双击托盘图标可恢复窗口。"},
                {"ScreenshotHotkey", "截图快捷键"}, {"RecordHotkey", "录制快捷键"},
                {"HotkeyConflict", "截图快捷键注册失败，可能已被其他程序占用。请更换快捷键。"},
                {"Cancel", "取消"}, {"Apply", "应用"}, {"RegisterAssociations", "注册图片文件关联"},
                {"RegisterAssociationsHint", "选择要将荣学长看图注册为“可选打开方式”的图片格式。默认应用仍由 Windows 决定。"},
                {"RegisterStarted", "已启动文件关联注册，请在弹出的管理员窗口中确认。"},
                {"AssociationsApplied", "文件格式关联已应用"},
                {"RegisterFailed", "启动文件关联注册失败："},
                {"SettingsRecovered", "设置文件读取失败，已使用安全默认值；原文件已备份。"},
                {"SettingsSaveFailed", "设置保存失败，请查看诊断日志。"},
                {"CodecMissing", "系统当前缺少 {0} 图片解码器。请安装相应的 Windows 图像扩展，或先转换为 PNG/JPEG。"},
                {"GeneralAndViewing", "常规与浏览"}, {"ImageViewing", "图片浏览"}, {"CaptureAndStartup", "截图与启动"}, {"StartupAndTray", "启动与托盘"}, {"FileAssociations", "文件关联"},
                {"CommonFormats", "常用格式"}, {"SelectAll", "全选"}, {"ClearSelection", "清空"},
                {"OpenDefaultApps", "Windows 默认应用"}, {"AssociationSelectionCount", "已选择 {0} 个格式"},
                {"OpenLogFolder", "打开诊断日志"}, {"CopyDiagnostics", "复制诊断信息"}, {"DiagnosticsCopied", "诊断信息已复制"}, {"Diagnostics", "诊断"},
                {"TransformMenu", "变换"}, {"MoreActionsMenu", "更多操作"}, {"WindowMenu", "窗口"},
                {"PrintingImage", "正在准备打印..."}, {"PrintSubmitted", "图片已发送到打印机"}, {"PrintFailed", "打印失败："},
                {"NoPrinters", "系统未检测到可用打印机。请先在 Windows 中添加打印机，或启用 Microsoft Print to PDF。"},
                {"UnsupportedSave", "此格式不能直接保存。请使用另存为并选择 PNG、JPEG、BMP、GIF、TIFF 或 WDP。"}
            };

            languages["en-US"] = new Dictionary<string, string>
            {
                {"ShowImageList", "Show image list"}, {"HideImageList", "Hide image list"},
                {"OpenImage", "Open image (Ctrl+O)"}, {"OpenFolder", "Open folder (Ctrl+Shift+O)"},
                {"PreviousImage", "Previous image (Left)"}, {"NextImage", "Next image (Right)"},
                {"FitToWindow", "Fit to window (Ctrl+0)"}, {"ActualSize", "Actual size (Ctrl+1)"},
                {"ZoomOut", "Zoom out (-)"}, {"ZoomIn", "Zoom in (+)"},
                {"RotateLeft", "Rotate left ([)"}, {"RotateRight", "Rotate right (])"}, {"Mirror", "Mirror horizontally (M)"}, {"UndoMirror", "Undo horizontal mirror (M)"},
                {"Save", "Save (Ctrl+S)"}, {"SaveAs", "Save as (Ctrl+Shift+S)"}, {"Print", "Print (Ctrl+P)"}, {"Screenshot", "Screenshot (Ctrl+Shift+C)"},
                {"Slideshow", "Slideshow (click to play)"}, {"DeleteImage", "Delete image (Delete)"},
                {"CopyPath", "Copy path"}, {"Language", "Language"}, {"ImageOnly", "Image-only mode (B)"},
                {"AlwaysOnTop", "Always on top (T)"}, {"Fullscreen", "Fullscreen (F11)"},
                {"Ready", "Ready"}, {"NoFolderLoaded", "No folder loaded"},
                {"OpenImageToBegin", "Open an image to begin"}, {"OpenImageTitle", "Open image"},
                {"EmptyTitle", "Open an image, take a screenshot, or pin a reference"},
                {"EmptySubtitle", "A lightweight workspace for viewing, quick markup, and design references."},
                {"EmptyOpenImage", "Open image"},
                {"EmptyOpenFolder", "Open folder"},
                {"EmptyScreenshot", "Screenshot"},
                {"ChooseFolder", "Choose image folder"}, {"UnsupportedFormat", "This image format is not supported yet."},
                {"NoImagesFound", "No supported images were found in this folder."}, {"CouldNotOpen", "Could not open image:"},
                {"SlideshowRunning", "Slideshow running"}, {"Saved", "Saved"}, {"SavedAs", "Saved as "},
                {"SaveOverwritten", "Overwrote {0}"},
                {"SaveFailed", "Save failed:"}, {"SaveAsFailed", "Save as failed:"},
                {"ScreenshotSaved", "Screenshot saved as "}, {"ScreenshotFailed", "Screenshot failed:"}, {"ScreenshotDialogTitle", "Save screenshot"},
                {"SaveDialogTitle", "Save image as"}, {"PathCopied", "Path copied"},
                {"PinImageContext", "Pin image to screen"}, {"ImagePinned", "Image pinned to screen"},
                {"ExitImageOnly", "Exit image-only mode"}, {"FitContext", "Fit to window"}, {"ActualContext", "Actual size"},
                {"RotateLeftContext", "Rotate left"}, {"RotateRightContext", "Rotate right"}, {"MirrorContext", "Mirror horizontally"}, {"SaveContext", "Save"},
                {"SaveAsContext", "Save as..."}, {"PrintContext", "Print..."}, {"ScreenshotContext", "Screenshot..."}, {"CopyPathContext", "Copy path"}, {"AlwaysOnTopContext", "Always on top"},
                {"ExitFullscreen", "Exit fullscreen"}, {"Close", "Close"}, {"ImageOnlyOn", "Image-only mode on"},
                {"ImageOnlyOff", "Image-only mode off"}, {"AlwaysOnTopOn", "Always on top"}, {"AlwaysOnTopOff", "Always on top off"},
                {"DeleteConfirm", "Delete this image?"}, {"DeleteFailed", "Delete failed:"}, {"NoImages", "No images"},
                {"DeleteMovedToUndo", "Deleted {0}. Press Ctrl+Z to undo."},
                {"UndoDeleteContext", "Undo delete (Ctrl+Z)"}, {"DeleteRestored", "Restored {0}"}, {"UndoDeleteFailed", "Undo delete failed:"},
                {"LanguageChanged", "Language changed to English"},
                {"Settings", "Settings"}, {"SettingsSaved", "Settings saved"}, {"GeneralSettings", "General settings"},
                {"Theme", "Theme"}, {"DarkTheme", "Dark"}, {"LightTheme", "Light"},
                {"DefaultZoomMode", "Default zoom"}, {"Fit", "Fit to window"}, {"Actual", "Actual size"},
                {"Background", "Background"}, {"Dark", "Dark"}, {"Black", "Black"}, {"Gray", "Gray"}, {"Light", "Light"}, {"White", "White"},
                {"Transparent", "Transparent"}, {"Grid", "Grid"}, {"OK", "OK"},
                {"SlideshowDelay", "Slideshow interval (seconds)"}, {"StartWithImageList", "Show image list on startup"},
                {"StartAlwaysOnTop", "Always on top on startup"}, {"OpenImageOnlyOnOpen", "Open images in image-only mode"},
                {"StartWithWindows", "Start with Windows"}, {"MinimizeToTrayOnClose", "Minimize to tray when closing"},
                {"TrayShow", "Show RongView"}, {"TrayExit", "Exit RongView"},
                {"TrayMinimizedTitle", "Minimized to tray"}, {"TrayMinimizedMessage", "Double-click the tray icon to restore the window."},
                {"ScreenshotHotkey", "Screenshot hotkey"}, {"RecordHotkey", "Record hotkey"},
                {"HotkeyConflict", "Could not register the screenshot hotkey. It may already be used by another app. Choose a different hotkey."},
                {"Cancel", "Cancel"}, {"Apply", "Apply"}, {"RegisterAssociations", "Register image file associations"},
                {"RegisterAssociationsHint", "Choose formats for which RongView should appear as an available Open with app. Windows still controls the default app."},
                {"RegisterStarted", "Association registration started. Please confirm the administrator prompt."},
                {"AssociationsApplied", "File associations applied"},
                {"RegisterFailed", "Failed to start association registration:"},
                {"SettingsRecovered", "The settings file could not be read. Safe defaults are in use and the original file was backed up."},
                {"SettingsSaveFailed", "Could not save settings. Open the diagnostic log for details."},
                {"CodecMissing", "Windows does not currently have a decoder for {0} images. Install the matching image extension or convert the file to PNG/JPEG."},
                {"GeneralAndViewing", "General & viewing"}, {"ImageViewing", "Image viewing"}, {"CaptureAndStartup", "Capture & startup"}, {"StartupAndTray", "Startup & tray"}, {"FileAssociations", "File associations"},
                {"CommonFormats", "Common"}, {"SelectAll", "Select all"}, {"ClearSelection", "Clear"},
                {"OpenDefaultApps", "Windows default apps"}, {"AssociationSelectionCount", "{0} formats selected"},
                {"OpenLogFolder", "Open diagnostic log"}, {"CopyDiagnostics", "Copy diagnostics"}, {"DiagnosticsCopied", "Diagnostics copied"}, {"Diagnostics", "Diagnostics"},
                {"TransformMenu", "Transform"}, {"MoreActionsMenu", "More actions"}, {"WindowMenu", "Window"},
                {"PrintingImage", "Preparing to print..."}, {"PrintSubmitted", "Image sent to printer"}, {"PrintFailed", "Printing failed:"},
                {"NoPrinters", "No printer is available. Add a printer in Windows or enable Microsoft Print to PDF first."},
                {"UnsupportedSave", "This format cannot be saved directly. Use Save As and choose PNG, JPEG, BMP, GIF, TIFF, or WDP."}
            };

            var zhTw = new Dictionary<string, string>(languages["zh-CN"]);
            zhTw["ShowImageList"] = "顯示圖片列表"; zhTw["HideImageList"] = "隱藏圖片列表";
            zhTw["OpenImage"] = "開啟圖片 (Ctrl+O)"; zhTw["OpenFolder"] = "開啟資料夾 (Ctrl+Shift+O)";
            zhTw["PreviousImage"] = "上一張 (Left)"; zhTw["NextImage"] = "下一張 (Right)";
            zhTw["FitToWindow"] = "適應視窗 (Ctrl+0)"; zhTw["ActualSize"] = "實際大小 (Ctrl+1)";
            zhTw["ZoomOut"] = "縮小 (-)"; zhTw["ZoomIn"] = "放大 (+)";
            zhTw["RotateLeft"] = "左旋 ([)"; zhTw["RotateRight"] = "右旋 (])"; zhTw["Mirror"] = "水平鏡像 (M)"; zhTw["UndoMirror"] = "取消水平鏡像 (M)";
            zhTw["Save"] = "儲存 (Ctrl+S)"; zhTw["SaveAs"] = "另存新檔 (Ctrl+Shift+S)"; zhTw["Print"] = "列印 (Ctrl+P)"; zhTw["Screenshot"] = "截圖 (Ctrl+Shift+C)";
            zhTw["Slideshow"] = "投影片播放（點擊播放）"; zhTw["DeleteImage"] = "刪除圖片 (Delete)";
            zhTw["CopyPath"] = "複製路徑"; zhTw["Language"] = "語言"; zhTw["ImageOnly"] = "純圖片模式 (B)";
            zhTw["AlwaysOnTop"] = "視窗置頂 (T)"; zhTw["Fullscreen"] = "全螢幕 (F11)";
            zhTw["Ready"] = "準備就緒"; zhTw["NoFolderLoaded"] = "尚未開啟資料夾";
            zhTw["OpenImageToBegin"] = "開啟一張圖片開始"; zhTw["OpenImageTitle"] = "開啟圖片";
            zhTw["EmptyTitle"] = "開啟圖片、截圖，或釘選參考圖";
            zhTw["EmptySubtitle"] = "為看圖、快速標註和設計參考準備的輕量工作台。";
            zhTw["EmptyOpenImage"] = "開啟圖片";
            zhTw["EmptyOpenFolder"] = "開啟資料夾";
            zhTw["EmptyScreenshot"] = "截圖";
            zhTw["ChooseFolder"] = "選擇圖片資料夾"; zhTw["UnsupportedFormat"] = "暫不支援這個圖片格式。";
            zhTw["NoImagesFound"] = "這個資料夾裡沒有支援的圖片。"; zhTw["CouldNotOpen"] = "無法開啟圖片：";
            zhTw["SlideshowRunning"] = "投影片播放中"; zhTw["Saved"] = "已儲存"; zhTw["SavedAs"] = "已另存為 ";
            zhTw["SaveOverwritten"] = "已覆蓋儲存 {0}";
            zhTw["SaveFailed"] = "儲存失敗："; zhTw["SaveAsFailed"] = "另存新檔失敗：";
            zhTw["ScreenshotSaved"] = "截圖已儲存為 "; zhTw["ScreenshotFailed"] = "截圖失敗："; zhTw["ScreenshotDialogTitle"] = "儲存截圖";
            zhTw["SaveDialogTitle"] = "圖片另存新檔"; zhTw["PathCopied"] = "路徑已複製";
            zhTw["PinImageContext"] = "釘選到螢幕"; zhTw["ImagePinned"] = "圖片已釘選到螢幕";
            zhTw["ExitImageOnly"] = "退出純圖片模式"; zhTw["FitContext"] = "適應視窗"; zhTw["ActualContext"] = "實際大小";
            zhTw["RotateLeftContext"] = "左旋"; zhTw["RotateRightContext"] = "右旋"; zhTw["MirrorContext"] = "水平鏡像"; zhTw["SaveContext"] = "儲存";
            zhTw["SaveAsContext"] = "另存新檔..."; zhTw["PrintContext"] = "列印..."; zhTw["ScreenshotContext"] = "截圖..."; zhTw["CopyPathContext"] = "複製路徑"; zhTw["AlwaysOnTopContext"] = "視窗置頂";
            zhTw["ExitFullscreen"] = "退出全螢幕"; zhTw["Close"] = "關閉"; zhTw["ImageOnlyOn"] = "純圖片模式已開啟";
            zhTw["ImageOnlyOff"] = "純圖片模式已關閉"; zhTw["AlwaysOnTopOn"] = "已置頂"; zhTw["AlwaysOnTopOff"] = "已取消置頂";
            zhTw["DeleteConfirm"] = "刪除這張圖片？"; zhTw["DeleteFailed"] = "刪除失敗："; zhTw["NoImages"] = "沒有圖片";
            zhTw["DeleteMovedToUndo"] = "已刪除 {0}。按 Ctrl+Z 撤銷。";
            zhTw["UndoDeleteContext"] = "撤銷刪除 (Ctrl+Z)"; zhTw["DeleteRestored"] = "已恢復 {0}"; zhTw["UndoDeleteFailed"] = "撤銷刪除失敗：";
            zhTw["LanguageChanged"] = "語言已切換為繁體中文";
            zhTw["Settings"] = "設定"; zhTw["SettingsSaved"] = "設定已儲存"; zhTw["GeneralSettings"] = "一般設定";
            zhTw["Theme"] = "主題"; zhTw["DarkTheme"] = "深色"; zhTw["LightTheme"] = "亮色";
            zhTw["DefaultZoomMode"] = "預設縮放"; zhTw["Fit"] = "適應視窗"; zhTw["Actual"] = "實際大小";
            zhTw["Background"] = "背景"; zhTw["Dark"] = "深色"; zhTw["Black"] = "黑色"; zhTw["Gray"] = "灰色"; zhTw["Light"] = "淺色"; zhTw["White"] = "白色";
            zhTw["Transparent"] = "透明"; zhTw["Grid"] = "網格"; zhTw["OK"] = "確定";
            zhTw["SlideshowDelay"] = "投影片間隔（秒）"; zhTw["StartWithImageList"] = "啟動時顯示圖片列表";
            zhTw["StartAlwaysOnTop"] = "啟動時視窗置頂"; zhTw["OpenImageOnlyOnOpen"] = "開啟圖片後進入純圖片模式";
            zhTw["StartWithWindows"] = "跟隨系統啟動"; zhTw["MinimizeToTrayOnClose"] = "關閉視窗時最小化到系統匣";
            zhTw["TrayShow"] = "顯示 榮學長看圖"; zhTw["TrayExit"] = "結束 榮學長看圖";
            zhTw["TrayMinimizedTitle"] = "已最小化到系統匣"; zhTw["TrayMinimizedMessage"] = "雙擊系統匣圖示可恢復視窗。";
            zhTw["ScreenshotHotkey"] = "截圖快速鍵"; zhTw["RecordHotkey"] = "錄製快速鍵";
            zhTw["HotkeyConflict"] = "截圖快速鍵註冊失敗，可能已被其他程式占用。請更換快速鍵。";
            zhTw["Cancel"] = "取消"; zhTw["Apply"] = "套用"; zhTw["RegisterAssociations"] = "註冊圖片檔案關聯";
            zhTw["RegisterAssociationsHint"] = "關聯 jpg/png/psd/webp/tif/ico/raw 等常見圖片格式";
            zhTw["RegisterStarted"] = "已啟動檔案關聯註冊，請在彈出的系統管理員視窗中確認。";
            zhTw["AssociationsApplied"] = "檔案格式關聯已套用";
            zhTw["RegisterFailed"] = "啟動檔案關聯註冊失敗：";
            zhTw["RegisterAssociationsHint"] = "選擇要將榮學長看圖註冊為「可選開啟方式」的圖片格式。預設應用程式仍由 Windows 決定。";
            zhTw["SettingsRecovered"] = "設定檔讀取失敗，已使用安全預設值；原檔案已備份。";
            zhTw["SettingsSaveFailed"] = "設定儲存失敗，請查看診斷記錄。";
            zhTw["CodecMissing"] = "系統目前缺少 {0} 圖片解碼器。請安裝對應的 Windows 圖像擴充功能，或先轉換為 PNG/JPEG。";
            zhTw["GeneralAndViewing"] = "一般與瀏覽"; zhTw["ImageViewing"] = "圖片瀏覽"; zhTw["CaptureAndStartup"] = "截圖與啟動"; zhTw["StartupAndTray"] = "啟動與系統匣"; zhTw["FileAssociations"] = "檔案關聯";
            zhTw["CommonFormats"] = "常用格式"; zhTw["SelectAll"] = "全選"; zhTw["ClearSelection"] = "清空";
            zhTw["OpenDefaultApps"] = "Windows 預設應用程式"; zhTw["AssociationSelectionCount"] = "已選擇 {0} 個格式";
            zhTw["OpenLogFolder"] = "開啟診斷記錄"; zhTw["CopyDiagnostics"] = "複製診斷資訊"; zhTw["DiagnosticsCopied"] = "診斷資訊已複製"; zhTw["Diagnostics"] = "診斷";
            zhTw["TransformMenu"] = "變換"; zhTw["MoreActionsMenu"] = "更多操作"; zhTw["WindowMenu"] = "視窗";
            zhTw["PrintingImage"] = "正在準備列印..."; zhTw["PrintSubmitted"] = "圖片已傳送到印表機"; zhTw["PrintFailed"] = "列印失敗：";
            zhTw["NoPrinters"] = "系統未偵測到可用印表機。請先在 Windows 中新增印表機，或啟用 Microsoft Print to PDF。";
            zhTw["UnsupportedSave"] = "此格式不能直接儲存。請使用另存新檔並選擇 PNG、JPEG、BMP、GIF、TIFF 或 WDP。";
            languages["zh-TW"] = zhTw;
            ApplyBrandLanguageOverrides();
        }

        private void ApplyBrandLanguageOverrides()
        {
            languages["zh-CN"]["TrayShow"] = "\u663E\u793A " + AppChineseName;
            languages["zh-CN"]["TrayExit"] = "\u9000\u51FA " + AppChineseName;
            languages["zh-CN"]["CopyImage"] = "\u590D\u5236\u56FE\u7247";
            languages["zh-CN"]["CopyingImage"] = "\u6B63\u5728\u590D\u5236\u56FE\u7247...";
            languages["zh-CN"]["ImageCopied"] = "\u56FE\u7247\u5DF2\u590D\u5236";
            languages["zh-CN"]["CopyImageFailed"] = "\u590D\u5236\u56FE\u7247\u5931\u8D25";
            languages["zh-CN"]["ResizeImage"] = "\u8C03\u6574\u56FE\u50CF\u5927\u5C0F...";
            languages["zh-CN"]["ResizeImageTitle"] = "\u8C03\u6574\u56FE\u50CF\u5927\u5C0F";
            languages["zh-CN"]["ResizeSize"] = "\u5C3A\u5BF8";
            languages["zh-CN"]["ResizeUnit"] = "\u8F93\u5165\u65B9\u5F0F";
            languages["zh-CN"]["ResizePixels"] = "\u50CF\u7D20";
            languages["zh-CN"]["ResizePercent"] = "\u767E\u5206\u6BD4";
            languages["zh-CN"]["ResizeWidth"] = "\u5BBD\u5EA6";
            languages["zh-CN"]["ResizeHeight"] = "\u9AD8\u5EA6";
            languages["zh-CN"]["ResizeKeepAspect"] = "\u9501\u5B9A\u5BBD\u9AD8\u6BD4";
            languages["zh-CN"]["ResizeQuality"] = "\u8D28\u91CF";
            languages["zh-CN"]["ResizeFileType"] = "\u6587\u4EF6\u7C7B\u578B";
            languages["zh-CN"]["ResizeSave"] = "\u4FDD\u5B58";
            languages["zh-CN"]["ResizeSaved"] = "\u5DF2\u4FDD\u5B58\u8C03\u6574\u540E\u7684\u56FE\u50CF\u4E3A ";
            languages["zh-CN"]["ResizeInvalidSize"] = "\u8BF7\u8F93\u5165\u6709\u6548\u7684\u56FE\u50CF\u5C3A\u5BF8\u3002";
            languages["zh-CN"]["ResizeInvalidQuality"] = "\u8BF7\u8F93\u5165 1 \u5230 100 \u4E4B\u95F4\u7684\u8D28\u91CF\u503C\u3002";
            languages["zh-CN"]["ResizeOutputDimensions"] = "\u8F93\u51FA\u5C3A\u5BF8";
            languages["en-US"]["TrayShow"] = "Show " + AppEnglishName;
            languages["en-US"]["TrayExit"] = "Exit " + AppEnglishName;
            languages["en-US"]["CopyImage"] = "Copy image";
            languages["en-US"]["CopyingImage"] = "Copying image...";
            languages["en-US"]["ImageCopied"] = "Image copied";
            languages["en-US"]["CopyImageFailed"] = "Copy image failed";
            languages["en-US"]["ResizeImage"] = "Resize image...";
            languages["en-US"]["ResizeImageTitle"] = "Resize image";
            languages["en-US"]["ResizeSize"] = "Size";
            languages["en-US"]["ResizeUnit"] = "Input";
            languages["en-US"]["ResizePixels"] = "Pixels";
            languages["en-US"]["ResizePercent"] = "Percent";
            languages["en-US"]["ResizeWidth"] = "Width";
            languages["en-US"]["ResizeHeight"] = "Height";
            languages["en-US"]["ResizeKeepAspect"] = "Keep aspect ratio";
            languages["en-US"]["ResizeQuality"] = "Quality";
            languages["en-US"]["ResizeFileType"] = "File type";
            languages["en-US"]["ResizeSave"] = "Save";
            languages["en-US"]["ResizeSaved"] = "Saved resized image as ";
            languages["en-US"]["ResizeInvalidSize"] = "Enter a valid image size.";
            languages["en-US"]["ResizeInvalidQuality"] = "Enter a quality value from 1 to 100.";
            languages["en-US"]["ResizeOutputDimensions"] = "Output size";
            languages["zh-TW"]["TrayShow"] = "\u986F\u793A " + AppTraditionalName;
            languages["zh-TW"]["TrayExit"] = "\u7D50\u675F " + AppTraditionalName;
            languages["zh-TW"]["CopyImage"] = "\u8907\u88FD\u5716\u7247";
            languages["zh-TW"]["CopyingImage"] = "\u6B63\u5728\u8907\u88FD\u5716\u7247...";
            languages["zh-TW"]["ImageCopied"] = "\u5716\u7247\u5DF2\u8907\u88FD";
            languages["zh-TW"]["CopyImageFailed"] = "\u8907\u88FD\u5716\u7247\u5931\u6557";
            languages["zh-TW"]["ResizeImage"] = "\u8ABF\u6574\u5716\u50CF\u5927\u5C0F...";
            languages["zh-TW"]["ResizeImageTitle"] = "\u8ABF\u6574\u5716\u50CF\u5927\u5C0F";
            languages["zh-TW"]["ResizeSize"] = "\u5C3A\u5BF8";
            languages["zh-TW"]["ResizeUnit"] = "\u8F38\u5165\u65B9\u5F0F";
            languages["zh-TW"]["ResizePixels"] = "\u50CF\u7D20";
            languages["zh-TW"]["ResizePercent"] = "\u767E\u5206\u6BD4";
            languages["zh-TW"]["ResizeWidth"] = "\u5BEC\u5EA6";
            languages["zh-TW"]["ResizeHeight"] = "\u9AD8\u5EA6";
            languages["zh-TW"]["ResizeKeepAspect"] = "\u9396\u5B9A\u5BEC\u9AD8\u6BD4";
            languages["zh-TW"]["ResizeQuality"] = "\u54C1\u8CEA";
            languages["zh-TW"]["ResizeFileType"] = "\u6A94\u6848\u985E\u578B";
            languages["zh-TW"]["ResizeSave"] = "\u5132\u5B58";
            languages["zh-TW"]["ResizeSaved"] = "\u5DF2\u5132\u5B58\u8ABF\u6574\u5F8C\u7684\u5716\u50CF\u70BA ";
            languages["zh-TW"]["ResizeInvalidSize"] = "\u8ACB\u8F38\u5165\u6709\u6548\u7684\u5716\u50CF\u5C3A\u5BF8\u3002";
            languages["zh-TW"]["ResizeInvalidQuality"] = "\u8ACB\u8F38\u5165 1 \u5230 100 \u4E4B\u9593\u7684\u54C1\u8CEA\u503C\u3002";
            languages["zh-TW"]["ResizeOutputDimensions"] = "\u8F38\u51FA\u5C3A\u5BF8";
            languages["zh-CN"]["FolderSort"] = "文件排序";
            languages["zh-CN"]["SortNameAscending"] = "名称（1 到 10）";
            languages["zh-CN"]["SortNameDescending"] = "名称（10 到 1）";
            languages["zh-CN"]["SortNewestFirst"] = "修改时间（最新）";
            languages["zh-CN"]["SortOldestFirst"] = "修改时间（最早）";
            languages["zh-CN"]["LoadingFullImage"] = "正在读取全尺寸图片...";
            languages["zh-CN"]["SavingImage"] = "正在后台保存图片...";
            languages["zh-CN"]["ResizingImage"] = "正在后台调整图片大小...";
            languages["zh-CN"]["PinningImage"] = "正在准备贴图...";
            languages["en-US"]["FolderSort"] = "File sorting";
            languages["en-US"]["SortNameAscending"] = "Name (1 to 10)";
            languages["en-US"]["SortNameDescending"] = "Name (10 to 1)";
            languages["en-US"]["SortNewestFirst"] = "Modified (newest)";
            languages["en-US"]["SortOldestFirst"] = "Modified (oldest)";
            languages["en-US"]["LoadingFullImage"] = "Loading full-resolution image...";
            languages["en-US"]["SavingImage"] = "Saving image in the background...";
            languages["en-US"]["ResizingImage"] = "Resizing image in the background...";
            languages["en-US"]["PinningImage"] = "Preparing pinned image...";
            languages["zh-TW"]["FolderSort"] = "檔案排序";
            languages["zh-TW"]["SortNameAscending"] = "名稱（1 到 10）";
            languages["zh-TW"]["SortNameDescending"] = "名稱（10 到 1）";
            languages["zh-TW"]["SortNewestFirst"] = "修改時間（最新）";
            languages["zh-TW"]["SortOldestFirst"] = "修改時間（最早）";
            languages["zh-TW"]["LoadingFullImage"] = "正在讀取完整尺寸圖片...";
            languages["zh-TW"]["SavingImage"] = "正在背景儲存圖片...";
            languages["zh-TW"]["ResizingImage"] = "正在背景調整圖片大小...";
            languages["zh-TW"]["PinningImage"] = "正在準備貼圖...";
            languages["zh-CN"]["About"] = "关于";
            languages["zh-CN"]["Version"] = "版本";
            languages["zh-CN"]["AboutDescription"] = "轻量、专注的 Windows 本地看图、截图标注与贴图工具。";
            languages["en-US"]["About"] = "About";
            languages["en-US"]["Version"] = "Version";
            languages["en-US"]["AboutDescription"] = "A lightweight, focused local Windows viewer for images, screenshot annotation, and pinned references.";
            languages["zh-TW"]["About"] = "關於";
            languages["zh-TW"]["Version"] = "版本";
            languages["zh-TW"]["AboutDescription"] = "輕量、專注的 Windows 本機看圖、截圖標註與貼圖工具。";
        }

        private string T(string key)
        {
            Dictionary<string, string> table;
            if (languages.TryGetValue(currentLanguage, out table) && table.ContainsKey(key)) return table[key];
            if (languages.TryGetValue("en-US", out table) && table.ContainsKey(key)) return table[key];
            return key;
        }

        private string GetAppDisplayName()
        {
            if (currentLanguage == "en-US") return AppEnglishName;
            if (currentLanguage == "zh-TW") return AppTraditionalName;
            return AppChineseName;
        }

        private string GetRegisteredDisplayName()
        {
            return AppChineseName + " (" + AppEnglishName + ")";
        }

        private string UX(string chinese, string english)
        {
            return currentLanguage == "en-US" ? english : UiText.Translate(chinese, currentLanguage);
        }

        private async void ShowFormatSupportWindow()
        {
            var panel = new StackPanel { Margin = new Thickness(20) };
            var description = new TextBlock
            {
                Text = UX("检测在本机执行，不上传图片。样本成功不代表同格式的所有编码变体均支持。GIF 支持动画播放，其他多页格式当前仅预览第一页。", "Tests run locally without uploading images. A successful sample does not guarantee every encoding variant. GIF animations play automatically; other multi-page formats preview the first page only."),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14), Foreground = ThemeBrush("Text")
            };
            panel.Children.Add(description);
            var results = new TextBlock { Text = UX("正在检测…", "Checking…"), TextWrapping = TextWrapping.Wrap, Foreground = ThemeBrush("Text"), LineHeight = 26 };
            panel.Children.Add(results);
            var inspect = CreateSettingsButton(UX("检测一个实际文件…", "Test an image file…"));
            inspect.Margin = new Thickness(0, 14, 0, 0);
            var dialog = new Window { Owner = this, Title = UX("图片格式支持", "Image format support"), Width = 650, Height = 570, Background = ThemeBrush("Window"), Content = new ScrollViewer { Content = panel }, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            inspect.Click += async (s, e) =>
            {
                var file = new Forms.OpenFileDialog { Filter = "Image file|*.*" };
                if (file.ShowDialog() != Forms.DialogResult.OK) return;
                inspect.IsEnabled = false;
                try
                {
                    var info = await Task.Run(() =>
                    {
                        var decoded = ImageProcessingService.Decode(file.FileName, 256, appLifetimeCancellation.Token);
                        return Path.GetFileName(file.FileName) + "\n" + UX("预览解码成功；帧/页数：", "Preview decoded; frames/pages: ") + ImageProcessingService.ReadFrameCount(file.FileName);
                    });
                    if (dialog.IsVisible) MessageBox.Show(dialog, info, dialog.Title);
                }
                catch (Exception ex) { if (dialog.IsVisible) MessageBox.Show(dialog, FormatImageOpenError(file.FileName, ex), dialog.Title); }
                finally { inspect.IsEnabled = true; }
            };
            panel.Children.Add(inspect);
            dialog.Show();
            try
            {
                var formats = await Task.Run(() => FormatSupportService.Inspect(currentLanguage == "en-US"));
                if (dialog.IsVisible) results.Text = string.Join("\n", formats);
            }
            catch (Exception ex) { if (dialog.IsVisible) results.Text = ex.Message; }
        }

        private bool CanUseDisplayedImage { get { return bitmap != null && !imageLoading && !imageSaveInProgress; } }

        private string GetApplicationVersion()
        {
            var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            if (version == null) return "1.0.0";
            return string.Format("{0}.{1}.{2}", version.Major, version.Minor, version.Build);
        }

        private string SettingsPath
        {
            get { return Path.Combine(RongViewDiagnostics.AppDataFolder, "settings.ini"); }
        }

        private void LoadSettings()
        {
            TryMigrateLegacySettings();
            var path = SettingsPath;
            if (!File.Exists(path)) return;

            try
            {
                foreach (var line in File.ReadAllLines(path))
                {
                    var index = line.IndexOf('=');
                    if (index <= 0) continue;
                    var key = line.Substring(0, index).Trim();
                    var value = line.Substring(index + 1).Trim();
                    if (key == "Language" && languages.ContainsKey(value)) currentLanguage = value;
                    else if (key == "DefaultZoomMode") defaultZoomMode = value == "Actual" ? "Actual" : "Fit";
                    else if (key == "BackgroundMode") backgroundMode = value;
                    else if (key == "AppTheme") appTheme = value == "Light" ? "Light" : "Dark";
                    else if (key == "FolderSortMode" && FolderCatalogService.IsValidSortMode(value)) folderSortMode = value;
                    else if (key == "AssociationExtensions")
                    {
                        selectedAssociationExtensions.Clear();
                        foreach (var ext in value.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            if (CommonAssociationExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                            {
                                selectedAssociationExtensions.Add(ext.Trim());
                            }
                        }
                    }
                    else if (key == "StartWithImageList") startWithImageList = value == "true";
                    else if (key == "AlwaysShowNavigation") alwaysShowNavigation = value == "true";
                    else if (key == "StartAlwaysOnTop") startAlwaysOnTop = value == "true";
                    else if (key == "OpenImageOnlyOnOpen") openImageOnlyOnOpen = value == "true";
                    else if (key == "StartWithWindows") startWithWindows = value == "true";
                    else if (key == "MinimizeToTrayOnClose") minimizeToTrayOnClose = value == "true";
                    else if (key == "ScreenshotHotkey") SetScreenshotHotkeyFromText(value);
                    else if (key == "SlideshowHotkeyEnabled") slideshowHotkeyEnabled = value == "true";
                    else if (key == "SlideshowHotkey" && SlideshowHotkeys.Contains(value)) slideshowHotkey = value;
                    else if (key == "SlideshowDelaySeconds")
                    {
                        int seconds;
                        if (int.TryParse(value, out seconds)) slideshowDelaySeconds = Math.Max(1, Math.Min(seconds, 60));
                    }
                }
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Settings.Load", ex);
                settingsLoadWarning = T("SettingsRecovered");
                try
                {
                    var backup = path + ".invalid-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bak";
                    File.Copy(path, backup, false);
                }
                catch (Exception backupException)
                {
                    RongViewDiagnostics.LogException("Settings.BackupInvalid", backupException);
                }
            }
        }

        private void TryMigrateLegacySettings()
        {
            if (File.Exists(SettingsPath) || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RONGVIEW_APPDATA"))) return;

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var legacyPaths = new[]
            {
                Path.Combine(localAppData, AppChineseName, "settings.ini"),
                Path.Combine(localAppData, AppTraditionalName, "settings.ini")
            };

            foreach (var legacyPath in legacyPaths)
            {
                if (!File.Exists(legacyPath) || string.Equals(legacyPath, SettingsPath, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                    File.Copy(legacyPath, SettingsPath, false);
                    RongViewDiagnostics.LogInfo("Settings.Migrate", "Migrated settings from " + legacyPath);
                    return;
                }
                catch (Exception ex)
                {
                    RongViewDiagnostics.LogException("Settings.Migrate", ex);
                }
            }
        }

        private bool SaveSettings()
        {
            var path = SettingsPath;
            var tempPath = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllLines(tempPath, new[]
                {
                    "Language=" + currentLanguage,
                    "DefaultZoomMode=" + defaultZoomMode,
                    "BackgroundMode=" + backgroundMode,
                    "AlwaysShowNavigation=" + alwaysShowNavigation.ToString().ToLowerInvariant(),
                    "AppTheme=" + appTheme,
                    "FolderSortMode=" + folderSortMode,
                    "AssociationExtensions=" + string.Join(";", selectedAssociationExtensions.OrderBy(ext => ext, StringComparer.OrdinalIgnoreCase).ToArray()),
                    "StartWithImageList=" + (startWithImageList ? "true" : "false"),
                    "StartAlwaysOnTop=" + (startAlwaysOnTop ? "true" : "false"),
                    "OpenImageOnlyOnOpen=" + (openImageOnlyOnOpen ? "true" : "false"),
                    "StartWithWindows=" + (startWithWindows ? "true" : "false"),
                    "MinimizeToTrayOnClose=" + (minimizeToTrayOnClose ? "true" : "false"),
                    "ScreenshotHotkey=" + FormatScreenshotHotkey(),
                    "SlideshowHotkeyEnabled=" + slideshowHotkeyEnabled.ToString().ToLowerInvariant(),
                    "SlideshowHotkey=" + slideshowHotkey,
                    "SlideshowDelaySeconds=" + slideshowDelaySeconds
                });

                if (File.Exists(path))
                {
                    var backupPath = path + ".bak";
                    try
                    {
                        File.Replace(tempPath, path, backupPath, true);
                    }
                    catch
                    {
                        File.Copy(tempPath, path, true);
                        File.Delete(tempPath);
                    }
                }
                else
                {
                    File.Move(tempPath, path);
                }
                return true;
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Settings.Save", ex);
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                return false;
            }
        }

        private void ApplySettingsToUi(bool updateStatus)
        {
            RefreshLanguageUi();
            ApplyThemeToUi();
            ApplyBackgroundMode();
            alwaysOnTop = startAlwaysOnTop;
            Topmost = alwaysOnTop || fullscreen;
            Title = string.IsNullOrEmpty(imagePath) ? GetAppDisplayName() : Path.GetFileName(imagePath) + " - " + GetAppDisplayName();
            slideTimer.Interval = TimeSpan.FromSeconds(slideshowDelaySeconds);
            ApplyWindowsStartupSetting();
            UpdateTrayIcon();
            var hotkeyOk = ReRegisterScreenshotHotkey();
            if (startWithImageList && !sidebarVisible)
            {
                ToggleSidebar();
            }
            else if (!startWithImageList && sidebarVisible)
            {
                ToggleSidebar();
            }
            if (bitmap != null && !imageOnlyMode)
            {
                if (defaultZoomMode == "Actual") ActualSize(); else FitImage();
            }
            if (bitmap != null && openImageOnlyOnOpen && !imageOnlyMode)
            {
                ToggleImageOnlyMode();
            }
            if (updateStatus)
            {
                statusText.Text = hotkeyOk ? T("SettingsSaved") : T("HotkeyConflict");
            }
        }

        private void ApplyWindowsStartupSetting()
        {
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RONGVIEW_APPDATA"))) return;
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (startWithWindows)
                    {
                        var exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                        key.SetValue(AppRegistryName, "\"" + exe + "\"");
                    }
                    else
                    {
                        key.DeleteValue(AppRegistryName, false);
                    }
                }
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Settings.WindowsStartup", ex);
            }
        }

        private string FormatScreenshotHotkey()
        {
            var parts = new List<string>();
            if (screenshotHotkeyModifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (screenshotHotkeyModifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (screenshotHotkeyModifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (screenshotHotkeyModifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            parts.Add(KeyToDisplayText(screenshotHotkeyKey));
            return string.Join("+", parts.ToArray());
        }

        private string KeyToDisplayText(Key key)
        {
            if (key >= Key.D0 && key <= Key.D9) return ((int)(key - Key.D0)).ToString();
            if (key >= Key.NumPad0 && key <= Key.NumPad9) return "Num" + ((int)(key - Key.NumPad0));
            if (key == Key.OemPlus) return "+";
            if (key == Key.OemMinus) return "-";
            if (key == Key.OemComma) return ",";
            if (key == Key.OemPeriod) return ".";
            return key.ToString();
        }

        private void SetScreenshotHotkeyFromText(string value)
        {
            Key key;
            ModifierKeys modifiers;
            if (TryParseHotkey(value, out key, out modifiers))
            {
                screenshotHotkeyKey = key;
                screenshotHotkeyModifiers = modifiers;
            }
        }

        private bool TryParseHotkey(string value, out Key key, out ModifierKeys modifiers)
        {
            key = Key.None;
            modifiers = ModifierKeys.None;
            if (string.IsNullOrWhiteSpace(value)) return false;

            foreach (var rawPart in value.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var part = rawPart.Trim();
                if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || part.Equals("Control", StringComparison.OrdinalIgnoreCase))
                {
                    modifiers |= ModifierKeys.Control;
                }
                else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                {
                    modifiers |= ModifierKeys.Alt;
                }
                else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                {
                    modifiers |= ModifierKeys.Shift;
                }
                else if (part.Equals("Win", StringComparison.OrdinalIgnoreCase) || part.Equals("Windows", StringComparison.OrdinalIgnoreCase))
                {
                    modifiers |= ModifierKeys.Windows;
                }
                else
                {
                    Key parsedKey;
                    if (part.Length == 1 && char.IsDigit(part[0]))
                    {
                        parsedKey = (Key)Enum.Parse(typeof(Key), "D" + part);
                    }
                    else if (!Enum.TryParse<Key>(part, true, out parsedKey))
                    {
                        return false;
                    }
                    key = parsedKey;
                }
            }

            return key != Key.None && modifiers != ModifierKeys.None && !IsModifierKey(key);
        }

        private bool IsModifierKey(Key key)
        {
            return key == Key.LeftCtrl || key == Key.RightCtrl ||
                   key == Key.LeftAlt || key == Key.RightAlt ||
                   key == Key.LeftShift || key == Key.RightShift ||
                   key == Key.LWin || key == Key.RWin ||
                   key == Key.System;
        }

        private string BuildHotkeyTextFromKeyEvent(KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.ImeProcessed) key = e.ImeProcessedKey;
            if (IsModifierKey(key) || key == Key.None) return FormatScreenshotHotkey();

            var modifiers = Keyboard.Modifiers;
            if (modifiers == ModifierKeys.None) modifiers = ModifierKeys.Control;

            var previousKey = screenshotHotkeyKey;
            var previousModifiers = screenshotHotkeyModifiers;
            screenshotHotkeyKey = key;
            screenshotHotkeyModifiers = modifiers;
            var text = FormatScreenshotHotkey();
            screenshotHotkeyKey = previousKey;
            screenshotHotkeyModifiers = previousModifiers;
            return text;
        }

        private bool IsLightTheme()
        {
            return appTheme == "Light";
        }

        private string ThemeHex(string role) { return ViewerUiTheme.Hex(IsLightTheme(), role); }

        private Brush ThemeBrush(string role)
        {
            return Brush(ThemeHex(role));
        }

        private void ApplyThemeToUi()
        {
            if (!imageOnlyMode)
            {
                Background = ThemeBrush("Window");
                rootPanel.Background = ThemeBrush("Window");
            }

            toolbarBorder.Background = ThemeBrush("Surface");
            toolbarBorder.BorderBrush = ThemeBrush("Border");
            statusBorder.Background = ThemeBrush("SurfaceAlt");
            statusBorder.BorderBrush = ThemeBrush("Border");
            sidebar.Background = ThemeBrush("Panel");
            sidebar.BorderBrush = ThemeBrush("Border");

            folderText.Foreground = ThemeBrush("MutedText");
            infoText.Foreground = ThemeBrush("MutedText");
            statusText.Foreground = ThemeBrush("MutedText");
            fileList.Background = ThemeBrush("PanelAlt");
            fileList.Foreground = ThemeBrush("Text");
            fileList.ItemContainerStyle = CreateFileListItemStyle();
            folderSortBox.Foreground = ThemeBrush("Text");
            folderSortBox.Background = ThemeBrush("Input");
            folderSortBox.BorderBrush = ThemeBrush("ButtonBorder");
            folderSortBox.Style = CreateSettingsComboBoxStyle();

            ApplyModernScrollBarStyle(viewer);
            ApplyToolbarTheme(toolbarBorder);
            UpdateMirrorButtonState();
            ApplyEmptyStateTheme(emptyState);
            ApplyImageNavigationTheme();
            UpdateInteractionTheme();
            UpdateBrowserTheme();
            ApplyWindowChrome();
        }

        private void ApplyToolbarTheme(DependencyObject root)
        {
            if (root == null) return;

            var button = root as Button;
            if (button != null)
            {
                button.Style = CreateToolbarButtonStyle();
            }

            var border = root as Border;
            if (border != null && Equals(border.Tag, "ToolbarSeparator"))
            {
                border.Background = ThemeBrush("Separator");
            }

            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                ApplyToolbarTheme(VisualTreeHelper.GetChild(root, i));
            }
        }

        private void ApplyEmptyStateTheme(DependencyObject root)
        {
            if (root == null) return;

            var text = root as TextBlock;
            if (text != null)
            {
                var role = text.Tag as string;
                if (role == "Text" || role == "MutedText")
                {
                    text.Foreground = ThemeBrush(role);
                }
            }

            var button = root as Button;
            if (button != null) button.Style = CreateSettingsButtonStyle();

            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                ApplyEmptyStateTheme(VisualTreeHelper.GetChild(root, i));
            }
        }

        private Style CreateFileListItemStyle()
        {
            var style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Text")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(7, 5, 7, 5)));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));

            var frame = new FrameworkElementFactory(typeof(Border));
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            frame.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            frame.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });
            frame.SetBinding(Border.PaddingProperty, new Binding("Padding") { RelativeSource = RelativeSource.TemplatedParent });
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetBinding(ContentPresenter.ContentProperty, new Binding("Content") { RelativeSource = RelativeSource.TemplatedParent });
            presenter.SetBinding(ContentPresenter.ContentTemplateProperty, new Binding("ContentTemplate") { RelativeSource = RelativeSource.TemplatedParent });
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            frame.AppendChild(presenter); style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = frame }));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("SelectionHover")));
            style.Triggers.Add(hover);

            var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
            selected.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Selection")));
            selected.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Text")));
            style.Triggers.Add(selected);
            var focused = new Trigger { Property = UIElement.IsKeyboardFocusWithinProperty, Value = true };
            focused.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("Focus"))); style.Triggers.Add(focused);
            return style;
        }

        private void ApplyWindowChrome()
        {
            ApplyWindowChrome(this);
        }

        private void ApplyWindowChrome(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle != IntPtr.Zero)
            {
                NativeMethods.ApplyWindowChrome(handle, !IsLightTheme(), ThemeHex("Surface"), ThemeHex("Border"), ThemeHex("Text"));
            }
        }

        private void ApplyBackgroundMode()
        {
            var color = IsLightTheme() ? "#ECEFF1" : "#101318";
            if (backgroundMode == "Black") color = "#000000";
            else if (backgroundMode == "White") color = "#FFFFFF";
            else if (backgroundMode == "Light") color = "#EEF2F7";
            else if (backgroundMode == "Gray") color = "#24282F";
            else if (backgroundMode == "Dark") color = "#13161B";
            var checker = backgroundMode == "Grid" || backgroundMode == "CanvasGrid";
            imageMat.Background = checker ? CreateCheckerBrush() : null;
            imageMat.Visibility = checker && image.Source != null && !imageOnlyMode ? Visibility.Visible : Visibility.Collapsed;
            if (imageOnlyMode) return;
            var brush = backgroundMode == "Transparent" ? Brushes.Transparent :
                backgroundMode == "CanvasGrid" && image.Source != null ? CreateCheckerBrush() : Brush(color);
            Background = brush; rootPanel.Background = brush; mainGrid.Background = brush;
            viewer.Background = brush; imageHost.Background = brush;
        }

        private Brush CreateCheckerBrush()
        {
            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(ThemeBrush("CheckerBase"), null, new RectangleGeometry(new Rect(0, 0, 24, 24))));
            group.Children.Add(new GeometryDrawing(ThemeBrush("CheckerCell"), null, new RectangleGeometry(new Rect(0, 0, 12, 12))));
            group.Children.Add(new GeometryDrawing(ThemeBrush("CheckerCell"), null, new RectangleGeometry(new Rect(12, 12, 12, 12))));
            var brush = new DrawingBrush(group)
            {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, 24, 24),
                ViewportUnits = BrushMappingMode.Absolute,
                Stretch = Stretch.None
            };
            brush.Freeze();
            return brush;
        }

        private void BuildUi()
        {
            Content = rootPanel;

            Background = ThemeBrush("Window");
            rootPanel.Background = ThemeBrush("Window");

            toolbarBorder.Background = ThemeBrush("Surface");
            toolbarBorder.BorderBrush = ThemeBrush("Border");
            toolbarBorder.BorderThickness = new Thickness(0, 0, 0, 1);
            toolbarBorder.CornerRadius = new CornerRadius(0);
            toolbarBorder.Padding = new Thickness(12, 5, 12, 6);
            toolbarBorder.Margin = new Thickness(0);
            toolbarBorder.Effect = null;
            DockPanel.SetDock(toolbarBorder, Dock.Top);
            rootPanel.Children.Add(toolbarBorder);

            BuildCompactToolbar();
            BuildStatusAndFeedback();

            sidebarColumn.Width = new GridLength(0);
            mainGrid.ColumnDefinitions.Add(sidebarColumn);
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rootPanel.Children.Add(mainGrid);

            sidebar.Background = ThemeBrush("Panel");
            sidebar.BorderBrush = ThemeBrush("Border");
            sidebar.BorderThickness = new Thickness(0, 0, 1, 0);
            sidebar.Visibility = Visibility.Collapsed;
            Grid.SetColumn(sidebar, 0);
            mainGrid.Children.Add(sidebar);

            var sideDock = new DockPanel();
            sidebar.Child = sideDock;

            ConfigureText(folderText, T("NoFolderLoaded"), ThemeHex("MutedText"));
            folderText.Padding = new Thickness(12, 12, 12, 8);
            folderText.TextTrimming = TextTrimming.CharacterEllipsis;
            DockPanel.SetDock(folderText, Dock.Top);
            sideDock.Children.Add(folderText);
            BuildBrowserSearch(sideDock);

            folderSortBox.Height = 30;
            folderSortBox.Margin = new Thickness(10, 0, 10, 8);
            folderSortBox.Padding = new Thickness(8, 0, 8, 0);
            folderSortBox.FontFamily = new FontFamily("Segoe UI");
            folderSortBox.FontSize = 12;
            folderSortBox.ToolTip = T("FolderSort");
            folderSortBox.Items.Add(T("SortNameAscending"));
            folderSortBox.Items.Add(T("SortNameDescending"));
            folderSortBox.Items.Add(T("SortNewestFirst"));
            folderSortBox.Items.Add(T("SortOldestFirst"));
            folderSortBox.SelectionChanged += OnFolderSortSelectionChanged;
            DockPanel.SetDock(folderSortBox, Dock.Top);
            sideDock.Children.Add(folderSortBox);
            UpdateFolderSortBoxSelection();

            ConfigureText(infoText, T("OpenImageToBegin"), ThemeHex("MutedText"));
            BuildBrowserFooter(sideDock);

            fileList.Background = ThemeBrush("PanelAlt");
            fileList.Foreground = ThemeBrush("Text");
            fileList.BorderThickness = new Thickness(0);
            fileList.FontFamily = new FontFamily("Segoe UI");
            fileList.FontSize = 13;
            fileList.Margin = new Thickness(8, 0, 8, 6);
            VirtualizingPanel.SetIsVirtualizing(fileList, true);
            VirtualizingPanel.SetVirtualizationMode(fileList, VirtualizationMode.Recycling);
            ScrollViewer.SetCanContentScroll(fileList, true);
            ScrollViewer.SetIsDeferredScrollingEnabled(fileList, true);
            ConfigureBrowserList(sideDock);

            viewer.Background = CreateCheckerBrush();
            viewer.Margin = new Thickness(0);
            viewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            viewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            ApplyModernScrollBarStyle(viewer);
            Grid.SetColumn(viewer, 1);
            mainGrid.Children.Add(viewer);

            imageNavigationOverlay.HorizontalAlignment = HorizontalAlignment.Stretch;
            imageNavigationOverlay.VerticalAlignment = VerticalAlignment.Stretch;
            imageNavigationOverlay.Background = null;
            imageNavigationOverlay.Visibility = Visibility.Collapsed;
            Grid.SetColumn(imageNavigationOverlay, 1);
            Panel.SetZIndex(imageNavigationOverlay, 20);
            mainGrid.Children.Add(imageNavigationOverlay);
            Grid.SetColumn(imageOperationMessage, 1);
            Panel.SetZIndex(imageOperationMessage, 21);
            mainGrid.Children.Add(imageOperationMessage);

            previousImageOverlayButton = CreateImageNavigationButton("上一个", T("PreviousImage"), HorizontalAlignment.Left, (s, e) => PreviousImage());
            nextImageOverlayButton = CreateImageNavigationButton("下一个", T("NextImage"), HorizontalAlignment.Right, (s, e) => NextImage());
            imageNavigationOverlay.Children.Add(previousImageOverlayButton);
            imageNavigationOverlay.Children.Add(nextImageOverlayButton);

            imageHost.MinWidth = 1;
            imageHost.MinHeight = 1;
            imageHost.HorizontalAlignment = HorizontalAlignment.Center;
            imageHost.VerticalAlignment = VerticalAlignment.Center;
            viewer.Content = imageHost;
            BuildEmptyState();
            imageHost.Children.Add(emptyState);

            image.Stretch = Stretch.Fill;
            image.SnapsToDevicePixels = true;
            image.HorizontalAlignment = HorizontalAlignment.Center;
            image.VerticalAlignment = VerticalAlignment.Center;
            image.Opacity = 1.0;
            image.Visibility = Visibility.Collapsed;
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            imageLayoutTransform.Children.Add(mirror);
            imageLayoutTransform.Children.Add(rotate);
            image.LayoutTransform = imageLayoutTransform;
            image.RenderTransform = translate;
            image.RenderTransformOrigin = new Point(0.5, 0.5);
            Panel.SetZIndex(image, 1);
            imageHost.Children.Add(image);
            InitializeImageMat();
            Panel.SetZIndex(emptyState, 2);
            UpdateEmptyStateVisibility();
        }

        private Button CreateImageNavigationButton(string iconName, string tooltip, HorizontalAlignment alignment, RoutedEventHandler handler)
        {
            var button = new Button
            {
                Width = 68,
                Height = 68,
                Margin = new Thickness(12, 0, 12, 0),
                HorizontalAlignment = alignment,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = tooltip,
                Cursor = Cursors.Hand,
                Focusable = false,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            var icon = CreateSvgIcon(iconName);
            if (icon != null)
            {
                icon.Width = 24;
                icon.Height = 24;
                button.Content = icon;
            }
            button.Click += handler;
            RegisterAction(button, tooltip);
            return button;
        }

        private void ApplyImageNavigationTheme()
        {
            foreach (var button in new[] { previousImageOverlayButton, nextImageOverlayButton })
            {
                if (button == null) continue;
                button.Style = CreateImageNavigationButtonStyle();
            }
        }

        private Style CreateImageNavigationButtonStyle()
        {
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("NavigationGlyph")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("NavigationSurface")));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("NavigationBorder")));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
            style.Setters.Add(new Setter(UIElement.OpacityProperty, 1d));
            style.Setters.Add(new Setter(FrameworkElement.UseLayoutRoundingProperty, true));
            style.Setters.Add(new Setter(UIElement.RenderTransformProperty, new ScaleTransform(1, 1)));

            var shadowSpace = new FrameworkElementFactory(typeof(Grid));
            shadowSpace.Name = "ShadowSpace";
            shadowSpace.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            shadowSpace.SetValue(UIElement.ClipToBoundsProperty, false);

            var circle = new FrameworkElementFactory(typeof(Border));
            circle.Name = "Circle";
            circle.SetValue(FrameworkElement.WidthProperty, 52d);
            circle.SetValue(FrameworkElement.HeightProperty, 52d);
            circle.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            circle.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            circle.SetValue(Border.CornerRadiusProperty, new CornerRadius(999));
            circle.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            circle.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });
            circle.SetBinding(Border.BorderThicknessProperty, new Binding("BorderThickness") { RelativeSource = RelativeSource.TemplatedParent });
            circle.SetValue(Border.EffectProperty, new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = IsLightTheme() ? 9 : 10,
                Direction = 270,
                ShadowDepth = IsLightTheme() ? 1 : 2,
                Opacity = IsLightTheme() ? 0.18 : 0.34
            });

            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            circle.AppendChild(content);
            shadowSpace.AppendChild(circle);
            style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Button)) { VisualTree = shadowSpace }));

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("NavigationSurfaceHover")));
            hover.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("NavigationBorderHover")));
            hover.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("NavigationGlyphHover")));
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 1d));
            hover.Setters.Add(new Setter(UIElement.RenderTransformProperty, new ScaleTransform(1.035, 1.035)));
            style.Triggers.Add(hover);

            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Pressed")));
            pressed.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("Focus")));
            pressed.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("NavigationGlyphHover")));
            pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.88));
            pressed.Setters.Add(new Setter(UIElement.RenderTransformProperty, new ScaleTransform(0.94, 0.94)));
            style.Triggers.Add(pressed);
            return style;
        }

        private void UpdateImageNavigationVisibility()
        {
            if (imageNavigationOverlay == null) return;
            var show = image.Source != null && CanBrowseImages && !fullscreen && !imageOnlyMode;
            imageNavigationOverlay.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            UpdateCommandStates();
        }

        private void BuildEmptyState()
        {
            emptyState.HorizontalAlignment = HorizontalAlignment.Stretch;
            emptyState.VerticalAlignment = VerticalAlignment.Stretch;
            emptyState.Background = Brushes.Transparent;

            var panel = new StackPanel
            {
                Width = 520,
                MaxWidth = 520,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            emptyState.Children.Add(panel);

            var title = new TextBlock
            {
                Tag = "Text",
                Text = T("EmptyTitle"),
                Foreground = ThemeBrush("Text"),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 24,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            panel.Children.Add(title);
            RememberText(title, title.Text);

            var subtitle = new TextBlock
            {
                Tag = "MutedText",
                Text = T("EmptySubtitle"),
                Foreground = ThemeBrush("MutedText"),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 13,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 22)
            };
            panel.Children.Add(subtitle);
            RememberText(subtitle, subtitle.Text);

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            panel.Children.Add(actions);

            actions.Children.Add(CreateEmptyStateButton(T("EmptyOpenImage"), true, (s, e) => ChooseImage()));
            actions.Children.Add(CreateEmptyStateButton(T("EmptyOpenFolder"), false, (s, e) => ChooseFolder()));
            actions.Children.Add(CreateEmptyStateButton(T("EmptyScreenshot"), false, (s, e) => CaptureScreenshot()));
        }

        private Button CreateEmptyStateButton(string text, bool primary, RoutedEventHandler handler)
        {
            var button = new Button
            {
                Tag = primary ? "PrimarySettingsButton" : null,
                Content = text,
                MinWidth = 104,
                Height = 34,
                Margin = new Thickness(4, 0, 4, 0),
                Padding = new Thickness(14, 0, 14, 0),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 13,
                Cursor = Cursors.Hand,
                Style = CreateSettingsButtonStyle()
            };
            button.Click += handler;
            RememberText(button, text);
            return button;
        }

        private void BindEvents()
        {
            fileList.SelectionChanged += OnBrowserSelectionChanged;

            viewer.SizeChanged += (sender, e) =>
            {
                if (bitmap == null) UpdateEmptyStateVisibility();
                else if (fitToWindow) FitImage();
            };

            viewer.PreviewMouseWheel += OnPreviewMouseWheelZoom;
            imageHost.PreviewMouseWheel += OnPreviewMouseWheelZoom;
            image.PreviewMouseWheel += OnPreviewMouseWheelZoom;

            image.MouseLeftButtonDown += (sender, e) => StartPan(e, false);
            image.MouseRightButtonDown += (sender, e) => StartPan(e, true);
            imageHost.MouseRightButtonUp += OnImageSurfaceRightButtonUp;
            viewer.MouseRightButtonUp += OnImageSurfaceRightButtonUp;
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
                retainNavigationView = true;
                viewChangeVersion++;
            };
            image.MouseLeftButtonUp += (sender, e) => StopPan();
            image.MouseRightButtonUp += (sender, e) => StopPan(e);

            PreviewKeyDown += OnPreviewKeyDown;
            SourceInitialized += (sender, e) =>
            {
                ApplyWindowChrome();
                RegisterScreenshotHotkey();
            };
            Loaded += (sender, e) => EnsureMainWindowVisible();
            StateChanged += OnWindowStateChanged;
            IsVisibleChanged += (sender, e) => UpdatePlaybackVisibility();
            Closing += OnWindowClosing;
            Closed += (sender, e) =>
            {
                windowClosed = true;
                watcherRetryTimer.Stop();
                StopInstancePipe();
                StopSlideshow();
                StopGifPlayback();
                appLifetimeCancellation.Cancel();
                CancelAndDispose(ref imageLoadCancellation);
                CancelAndDispose(ref preloadCancellation);
                CancelAndDispose(ref folderScanCancellation);
                DisposeFolderWatcher();
                CommitPendingDelete();
                UnregisterScreenshotHotkey();
                DisposeTrayIcon();
            };
        }

        private bool RegisterScreenshotHotkey()
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return false;
            hotkeySource = HwndSource.FromHwnd(handle);
            if (hotkeySource != null)
            {
                hotkeySource.AddHook(OnHotkeyMessage);
            }

            screenshotHotkeyRegistered = NativeMethods.RegisterHotKey(
                handle,
                NativeMethods.ScreenshotHotkeyId,
                GetNativeModifierFlags(screenshotHotkeyModifiers),
                (uint)KeyInterop.VirtualKeyFromKey(screenshotHotkeyKey));
            screenshotHotkeyRegistrationFailed = !screenshotHotkeyRegistered;
            return screenshotHotkeyRegistered;
        }

        private void UnregisterScreenshotHotkey()
        {
            if (screenshotHotkeyRegistered)
            {
                NativeMethods.UnregisterHotKey(new WindowInteropHelper(this).Handle, NativeMethods.ScreenshotHotkeyId);
                screenshotHotkeyRegistered = false;
            }
            if (hotkeySource != null)
            {
                hotkeySource.RemoveHook(OnHotkeyMessage);
                hotkeySource = null;
            }
        }

        private bool ReRegisterScreenshotHotkey()
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return false;
            UnregisterScreenshotHotkey();
            return RegisterScreenshotHotkey();
        }

        private int GetNativeModifierFlags(ModifierKeys modifiers)
        {
            var flags = 0;
            if (modifiers.HasFlag(ModifierKeys.Alt)) flags |= 0x0001;
            if (modifiers.HasFlag(ModifierKeys.Control)) flags |= 0x0002;
            if (modifiers.HasFlag(ModifierKeys.Shift)) flags |= 0x0004;
            if (modifiers.HasFlag(ModifierKeys.Windows)) flags |= 0x0008;
            return flags;
        }

        private IntPtr OnHotkeyMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == NativeMethods.WM_HOTKEY && wParam.ToInt32() == NativeMethods.ScreenshotHotkeyId)
            {
                CaptureScreenshot();
                handled = true;
            }
            return IntPtr.Zero;
        }

        private bool IsScreenshotHotkey(Key key, ModifierKeys modifiers)
        {
            return key == screenshotHotkeyKey && modifiers == screenshotHotkeyModifiers;
        }

        private static bool IsPrintShortcut(Key key, ModifierKeys modifiers)
        {
            return key == Key.P && modifiers == ModifierKeys.Control;
        }

        private void InitializeTrayIcon()
        {
            if (trayIcon != null) return;

            trayIcon = new Forms.NotifyIcon();
            trayIcon.Text = GetAppDisplayName();
            trayIcon.Icon = Drawing.Icon.ExtractAssociatedIcon(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName);
            trayIcon.DoubleClick += (sender, e) => RestoreFromTrayAsync();
            trayIcon.MouseDoubleClick += (sender, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left) RestoreFromTrayAsync();
            };
            trayIcon.MouseClick += (sender, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left) RestoreFromTrayAsync();
            };
            UpdateTrayIcon();
        }

        private void UpdateTrayIcon()
        {
            if (trayIcon == null) return;
            trayIcon.Text = GetAppDisplayName();
            trayIcon.Visible = minimizeToTrayOnClose;
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add(T("TrayShow"), null, (sender, e) => ShowFromTray());
            menu.Items.Add(T("Settings"), null, (sender, e) => ShowSettingsFromTray());
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(UX("全屏截图", "Full-screen screenshot"), null, (sender, e) => CaptureFullScreenToPin());
            menu.Items.Add(UX("自定义截图", "Capture region"), null, (sender, e) => CaptureScreenshot());
            var hotkeyItem = menu.Items.Add(UX("当前截图快捷键：", "Screenshot shortcut: ") + FormatScreenshotHotkey());
            hotkeyItem.Enabled = false;
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(T("TrayExit"), null, (sender, e) => ExitFromTray());
            var oldMenu = trayIcon.ContextMenuStrip;
            trayIcon.ContextMenuStrip = menu;
            if (oldMenu != null) oldMenu.Dispose();
        }

        private void ShowFromTray()
        {
            EnsureMainWindowVisible();
            UpdateTrayIcon();
        }

        private void RestoreFromTrayAsync()
        {
            Dispatcher.BeginInvoke(new Action(ShowFromTray), DispatcherPriority.Send);
        }

        private void EnsureMainWindowVisible()
        {
            ShowInTaskbar = true;
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            if (!IsVisible)
            {
                Show();
            }
            var handle = new WindowInteropHelper(this).Handle;
            // A hide triggered during minimization can leave the native window
            // iconic even when WPF reports Normal. Restore its actual state too.
            if (NativeMethods.IsIconic(handle))
                NativeMethods.ShowWindow(handle, 9); // SW_RESTORE
            Activate();
            NativeMethods.SetForegroundWindow(handle);
            FocusMainWindow();
        }

        private void ShowSettingsFromTray()
        {
            ShowFromTray();
            ShowSettingsWindow();
        }

        private void StartSingleInstancePipeServer()
        {
            if (singleInstancePipeRunning) return;
            singleInstancePipeRunning = true;
            System.Threading.ThreadPool.QueueUserWorkItem(_ => ListenForSingleInstanceMessages());
        }

        private readonly object instancePipeLock = new object();
        private NamedPipeServerStream activeInstancePipe;

        private void StopInstancePipe()
        {
            singleInstancePipeRunning = false;
            lock (instancePipeLock)
            {
                if (activeInstancePipe != null) activeInstancePipe.Dispose();
                activeInstancePipe = null;
            }
        }

        private void ListenForSingleInstanceMessages()
        {
            while (singleInstancePipeRunning)
            {
                try
                {
                    using (var server = SingleInstanceService.CreateServer())
                    {
                        lock (instancePipeLock)
                        {
                            if (!singleInstancePipeRunning) return;
                            activeInstancePipe = server;
                        }
                        server.WaitForConnection();
                        var path = SingleInstanceService.ReadMessage(server, 2000);
                        if (Dispatcher.HasShutdownStarted) return;
                        Dispatcher.BeginInvoke(new Action(() => OpenExternalPath(path)), DispatcherPriority.Send);
                        SingleInstanceService.WriteMessage(server, "ACCEPTED", 1000);
                    }
                }
                catch (Exception ex)
                {
                    if (!singleInstancePipeRunning) return;
                    RongViewDiagnostics.LogException("SingleInstance.Pipe", ex);
                    Thread.Sleep(100);
                }
                finally { lock (instancePipeLock) activeInstancePipe = null; }
            }
        }

        private void OpenExternalPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            if (string.Equals(path, ShowMainWindowCommand, StringComparison.Ordinal)) { ShowFromTray(); return; }
            ShowFromTray();
            try
            {
                var fullPath = Path.GetFullPath(path);
                if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
                    throw new FileNotFoundException(UX("文件或目录不存在，或暂时无法访问。", "The file or folder is missing or inaccessible."), fullPath);
                OpenPath(fullPath);
            }
            catch (Exception ex)
            {
                if (!(ex is IOException) && !(ex is UnauthorizedAccessException) && !(ex is ArgumentException) && !(ex is NotSupportedException)) throw;
                RongViewDiagnostics.LogException("Image.ExternalOpen", ex);
                MessageBox.Show(this, FormatImageOpenError(path, ex), GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void CaptureFullScreenToPin()
        {
            try
            {
                var snapshot = ScreenCaptureHelper.CaptureVirtualScreenSnapshot();
                var geometry = snapshot.Geometry;
                var bounds = geometry.PixelBounds;
                var dipBounds = geometry.DipBounds;
                var pinned = new PinnedImageWindow(snapshot.Image, dipBounds.Width, dipBounds.Height);
                pinned.Left = dipBounds.Left;
                pinned.Top = dipBounds.Top;
                pinned.Show();
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Screenshot.FullScreenPin", ex);
                MessageBox.Show(T("ScreenshotFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExitFromTray()
        {
            if (updateApplying) return;
            allowExit = true;
            singleInstancePipeRunning = false;
            DisposeTrayIcon();
            Close();
            Application.Current.Shutdown();
        }

        private void DisposeTrayIcon()
        {
            if (trayIcon == null) return;
            trayIcon.Visible = false;
            trayIcon.Dispose();
            trayIcon = null;
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (updateApplying) { e.Cancel = true; return; }
            CaptureBrowserLayout(); SaveBrowserMemory();
            if (allowExit || !minimizeToTrayOnClose)
            {
                singleInstancePipeRunning = false;
                return;
            }

            e.Cancel = true;
            Hide();
            UpdateTrayIcon();
            if (trayIcon != null)
            {
                trayIcon.ShowBalloonTip(1800, T("TrayMinimizedTitle"), T("TrayMinimizedMessage"), Forms.ToolTipIcon.Info);
            }
        }

        private void OnWindowStateChanged(object sender, EventArgs e)
        {
            UpdatePlaybackVisibility();
            if (allowExit || imageOnlyMode || !minimizeToTrayOnClose || WindowState != WindowState.Minimized) return;

            Hide();
            UpdateTrayIcon();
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

        private void OnImageSurfaceRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (bitmap == null || IsEventFromImage(e)) return;

            ShowImageContextMenu();
            e.Handled = true;
        }

        private bool IsEventFromImage(RoutedEventArgs e)
        {
            var current = e.OriginalSource as DependencyObject;
            while (current != null)
            {
                if (ReferenceEquals(current, image)) return true;
                current = VisualTreeHelper.GetParent(current);
            }
            return false;
        }

        private void OnPreviewMouseWheelZoom(object sender, MouseWheelEventArgs e)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                viewer.ScrollToVerticalOffset(viewer.VerticalOffset - e.Delta);
            else ZoomAt(e.Delta > 0 ? zoom * 1.15 : zoom / 1.15, e.GetPosition(viewer));
            e.Handled = true;
        }

        private Button AddIconButton(Panel parent, string glyph, string tooltip, RoutedEventHandler handler, double rotation = 0)
        {
            var button = new Button
            {
                ToolTip = tooltip,
                Tag = "ToolbarButton",
                Width = 34,
                Height = 32,
                Margin = new Thickness(1, 0, 1, 0),
                Padding = new Thickness(0),
                Cursor = Cursors.Hand
            };
            button.Style = CreateToolbarButtonStyle();
            RegisterAction(button, tooltip);
            System.Windows.Automation.AutomationProperties.SetName(button, tooltip);
            var icon = new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 16.5,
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

        private Button AddLineIconButton(Panel parent, string pathData, string tooltip, RoutedEventHandler handler)
        {
            var button = AddIconButton(parent, "", tooltip, handler);
            var icon = new Viewbox
            {
                Width = 19,
                Height = 19,
                Stretch = Stretch.Uniform
            };
            var path = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(pathData),
                StrokeThickness = 1.55,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = Brushes.Transparent
            };
            path.SetBinding(System.Windows.Shapes.Path.StrokeProperty, new Binding("Foreground")
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1)
            });
            icon.Child = path;
            button.Content = icon;
            return button;
        }

        private Button AddSvgIconButton(Panel parent, string iconName, string tooltip, RoutedEventHandler handler)
        {
            var button = AddIconButton(parent, "", tooltip, handler);
            var icon = CreateSvgIcon(iconName);
            if (icon != null)
            {
                button.Content = icon;
            }
            return button;
        }

        private Viewbox CreateSvgIcon(string iconName)
        {
            return CreateSvgIcon(iconName, typeof(Button));
        }

        private Viewbox CreateSvgIcon(string iconName, Type foregroundAncestorType)
        {
            try
            {
                var svgPath = ResolveSvgIconPath(iconName);
                if (string.IsNullOrEmpty(svgPath)) return null;

                var document = new XmlDocument();
                document.Load(svgPath);
                var root = document.DocumentElement;
                if (root == null) return null;

                var width = ParseSvgDouble(root.GetAttribute("width"), 16);
                var height = ParseSvgDouble(root.GetAttribute("height"), 16);
                var viewBox = root.GetAttribute("viewBox");
                if (!string.IsNullOrWhiteSpace(viewBox))
                {
                    var parts = viewBox.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 4)
                    {
                        width = ParseSvgDouble(parts[2], width);
                        height = ParseSvgDouble(parts[3], height);
                    }
                }

                var canvas = new Canvas { Width = width, Height = height };
                Func<Binding> foregroundBinding = () => new Binding("Foreground")
                {
                    RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, foregroundAncestorType, 1)
                };

                foreach (XmlNode pathNode in root.SelectNodes("//*[local-name()='path']"))
                {
                    var d = GetXmlAttribute(pathNode, "d");
                    if (string.IsNullOrWhiteSpace(d)) continue;

                    var shape = new System.Windows.Shapes.Path
                    {
                        Data = Geometry.Parse(d),
                        StrokeThickness = ParseSvgDouble(GetXmlAttribute(pathNode, "stroke-width"), 1),
                        StrokeStartLineCap = ParseLineCap(GetXmlAttribute(pathNode, "stroke-linecap")),
                        StrokeEndLineCap = ParseLineCap(GetXmlAttribute(pathNode, "stroke-linecap")),
                        StrokeLineJoin = ParseLineJoin(GetXmlAttribute(pathNode, "stroke-linejoin"))
                    };

                    if (HasPaint(GetXmlAttribute(pathNode, "fill")))
                    {
                        shape.SetBinding(System.Windows.Shapes.Path.FillProperty, foregroundBinding());
                    }
                    else
                    {
                        shape.Fill = Brushes.Transparent;
                    }

                    if (HasPaint(GetXmlAttribute(pathNode, "stroke")))
                    {
                        shape.SetBinding(System.Windows.Shapes.Path.StrokeProperty, foregroundBinding());
                    }

                    canvas.Children.Add(shape);
                }

                foreach (XmlNode circleNode in root.SelectNodes("//*[local-name()='circle']"))
                {
                    var radius = ParseSvgDouble(GetXmlAttribute(circleNode, "r"), 0);
                    if (radius <= 0) continue;

                    var ellipse = new System.Windows.Shapes.Ellipse
                    {
                        Width = radius * 2,
                        Height = radius * 2,
                        StrokeThickness = ParseSvgDouble(GetXmlAttribute(circleNode, "stroke-width"), 1)
                    };
                    Canvas.SetLeft(ellipse, ParseSvgDouble(GetXmlAttribute(circleNode, "cx"), 0) - radius);
                    Canvas.SetTop(ellipse, ParseSvgDouble(GetXmlAttribute(circleNode, "cy"), 0) - radius);

                    if (HasPaint(GetXmlAttribute(circleNode, "fill")))
                    {
                        ellipse.SetBinding(System.Windows.Shapes.Ellipse.FillProperty, foregroundBinding());
                    }
                    if (HasPaint(GetXmlAttribute(circleNode, "stroke")))
                    {
                        ellipse.SetBinding(System.Windows.Shapes.Ellipse.StrokeProperty, foregroundBinding());
                    }

                    canvas.Children.Add(ellipse);
                }

                return new Viewbox
                {
                    Width = 19,
                    Height = 19,
                    Stretch = Stretch.Uniform,
                    Child = canvas
                };
            }
            catch
            {
                return null;
            }
        }

        private string ResolveSvgIconPath(string iconName)
        {
            var fileName = iconName + ".svg";
            var baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            var candidates = new[]
            {
                System.IO.Path.Combine(baseDirectory, "icons", fileName),
                System.IO.Path.Combine(Directory.GetCurrentDirectory(), "icons", fileName),
                System.IO.Path.Combine(System.IO.Path.GetFullPath(System.IO.Path.Combine(baseDirectory, "..")), "icons", fileName)
            };

            return candidates.FirstOrDefault(File.Exists);
        }

        private string GetXmlAttribute(XmlNode node, string attributeName)
        {
            if (node == null || node.Attributes == null) return "";
            var attribute = node.Attributes[attributeName];
            return attribute == null ? "" : attribute.Value;
        }

        private bool HasPaint(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && !string.Equals(value, "none", StringComparison.OrdinalIgnoreCase);
        }

        private double ParseSvgDouble(string value, double fallback)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            value = value.Trim().Replace("px", "");
            double result;
            return double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out result)
                ? result
                : fallback;
        }

        private PenLineCap ParseLineCap(string value)
        {
            if (string.Equals(value, "round", StringComparison.OrdinalIgnoreCase)) return PenLineCap.Round;
            if (string.Equals(value, "square", StringComparison.OrdinalIgnoreCase)) return PenLineCap.Square;
            return PenLineCap.Flat;
        }

        private PenLineJoin ParseLineJoin(string value)
        {
            if (string.Equals(value, "round", StringComparison.OrdinalIgnoreCase)) return PenLineJoin.Round;
            if (string.Equals(value, "bevel", StringComparison.OrdinalIgnoreCase)) return PenLineJoin.Bevel;
            return PenLineJoin.Miter;
        }

        private Style CreateToolbarButtonStyle()
        {
            return new ViewerUiTheme(IsLightTheme()).ToolbarButtonStyle();
        }

        private void AddToolbarSeparator(Panel parent)
        {
            parent.Children.Add(new Border
            {
                Tag = "ToolbarSeparator",
                Width = 1,
                Height = 22,
                Margin = new Thickness(10, 5, 10, 5),
                Background = ThemeBrush("Separator"),
                Opacity = 0.8
            });
        }

        private Button AddTextButton(Panel parent, string text, string tooltip, RoutedEventHandler handler)
        {
            var button = AddIconButton(parent, "", tooltip, handler);
            button.Width = text.Length > 3 ? 44 : 38;
            button.Content = new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            return button;
        }

        private void ToggleSidebar()
        {
            if (fullscreen) return;
            sidebarVisible = !sidebarVisible;
            sidebar.Visibility = sidebarVisible ? Visibility.Visible : Visibility.Collapsed;
            sidebarColumn.MinWidth = sidebarVisible ? 220 : 0;
            sidebarColumn.MaxWidth = sidebarVisible ? 480 : double.PositiveInfinity;
            sidebarColumn.Width = sidebarVisible ? new GridLength(browseState.SidebarWidth) : new GridLength(0);
            sidebarSplitter.Visibility = sidebar.Visibility;
            QueueBrowseSave();
            if (sidebarToggleButton != null)
            {
                sidebarToggleButton.ToolTip = sidebarVisible ? T("HideImageList") : T("ShowImageList");
                UpdateCommandStates();
            }
            PopulateFileList();
            if (fitToWindow)
            {
                FitImage();
            }
        }

        private void ShowLanguageMenu()
        {
            var menu = new ContextMenu();
            AddLanguageMenuItem(menu, "简体中文", "zh-CN");
            AddLanguageMenuItem(menu, "English", "en-US");
            AddLanguageMenuItem(menu, "繁體中文", "zh-TW");
            ApplyMenuTheme(menu);
            menu.PlacementTarget = this;
            menu.IsOpen = true;
        }

        private void AddLanguageMenuItem(ContextMenu menu, string label, string language)
        {
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = currentLanguage == language };
            item.Click += (s, e) => SetLanguage(language);
            menu.Items.Add(item);
        }

        private void SetLanguage(string language)
        {
            if (!languages.ContainsKey(language)) return;
            currentLanguage = language;
            RefreshLanguageUi();
            statusText.Text = SaveSettings() ? T("LanguageChanged") : T("SettingsSaveFailed");
        }

        private void ShowSettingsWindow()
        {
            var initialAssociationExtensions = GetRegisteredAssociationExtensions();
            selectedAssociationExtensions.Clear();
            foreach (var extension in initialAssociationExtensions) selectedAssociationExtensions.Add(extension);

            var dialog = new Window
            {
                Title = T("Settings"),
                Owner = this,
                Width = 650,
                Height = 680,
                MinWidth = 540,
                MinHeight = 520,
                ResizeMode = ResizeMode.CanResizeWithGrip,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = ThemeBrush("Window")
            };
            dialog.SourceInitialized += (s, e) => ApplyWindowChrome(dialog);
            ApplySettingsControlStyles(dialog);

            var dialogRoot = new DockPanel();
            dialog.Content = dialogRoot;

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            var actionsFooter = new Border
            {
                Tag = "SettingsFooter",
                Background = ThemeBrush("SurfaceAlt"),
                BorderBrush = ThemeBrush("Border"),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(18, 12, 18, 16),
                Child = actions
            };
            DockPanel.SetDock(actionsFooter, Dock.Bottom);
            dialogRoot.Children.Add(actionsFooter);

            var settingsBody = new Grid();
            settingsBody.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(156) });
            settingsBody.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dialogRoot.Children.Add(settingsBody);

            var navigationPanel = new StackPanel { Margin = new Thickness(12, 18, 10, 12) };
            var navigationBorder = new Border
            {
                Tag = "SettingsNavigation",
                Background = ThemeBrush("SurfaceAlt"),
                BorderBrush = ThemeBrush("Border"),
                BorderThickness = new Thickness(0, 0, 1, 0),
                Child = navigationPanel
            };
            Grid.SetColumn(navigationBorder, 0);
            settingsBody.Children.Add(navigationBorder);

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(0)
            };
            ApplyModernScrollBarStyle(scroll);
            Grid.SetColumn(scroll, 1);
            settingsBody.Children.Add(scroll);

            var root = new StackPanel { Margin = new Thickness(20, 18, 20, 10) };
            scroll.Content = root;

            var title = new TextBlock
            {
                Text = T("GeneralSettings"),
                Foreground = ThemeBrush("Text"),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Tag = "SectionText",
                Margin = new Thickness(0, 0, 0, 14)
            };
            root.Children.Add(title);

            var generalGroup = AddSettingsGroup(root, T("GeneralSettings"));
            var viewerGroup = AddSettingsGroup(root, T("ImageViewing"));
            var screenshotGroup = AddSettingsGroup(root, T("ScreenshotHotkey"));
            var startupGroup = AddSettingsGroup(root, T("StartupAndTray"));
            var associationGroup = AddSettingsGroup(root, T("FileAssociations"));
            var aboutGroup = AddSettingsGroup(root, T("About"));
            var updateSettingsButton = CreateSettingsButton(UpdateText("软件更新…", "Software update…", "軟體更新…"));
            updateSettingsButton.Margin = new Thickness(0, 8, 0, 12);
            updateSettingsButton.Click += (s, e) => { dialog.Close(); ShowUpdateWindow(); };
            aboutGroup.Children.Add(updateSettingsButton);

            AddSettingsNavigationButton(navigationPanel, T("GeneralSettings"), generalGroup);
            AddSettingsNavigationButton(navigationPanel, T("ImageViewing"), viewerGroup);
            AddSettingsNavigationButton(navigationPanel, T("ScreenshotHotkey"), screenshotGroup);
            AddSettingsNavigationButton(navigationPanel, T("StartupAndTray"), startupGroup);
            AddSettingsNavigationButton(navigationPanel, T("FileAssociations"), associationGroup);
            AddSettingsNavigationButton(navigationPanel, T("About"), aboutGroup);

            aboutGroup.Children.Add(new TextBlock
            {
                Text = GetAppDisplayName(),
                Foreground = ThemeBrush("Text"),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Tag = "SectionText",
                Margin = new Thickness(0, 2, 0, 6)
            });
            aboutGroup.Children.Add(new TextBlock
            {
                Text = T("Version") + " " + GetApplicationVersion(),
                Foreground = ThemeBrush("Accent"),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Tag = "SectionText",
                Margin = new Thickness(0, 0, 0, 10)
            });
            aboutGroup.Children.Add(new TextBlock
            {
                Text = T("AboutDescription"),
                Foreground = ThemeBrush("MutedText"),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Tag = "MutedText",
                Margin = new Thickness(0, 0, 0, 4)
            });

            var languageBox = AddSettingsCombo(generalGroup, T("Language"), new[] { "\u7b80\u4f53\u4e2d\u6587", "English", "\u7e41\u9ad4\u4e2d\u6587" });
            languageBox.SelectedIndex = currentLanguage == "en-US" ? 1 : currentLanguage == "zh-TW" ? 2 : 0;

            var themeBox = AddSettingsCombo(generalGroup, T("Theme"), new[] { T("DarkTheme"), T("LightTheme") });
            themeBox.SelectedIndex = appTheme == "Light" ? 1 : 0;

            var diagnosticsActions = new WrapPanel { Margin = new Thickness(0, 8, 0, 2) };
            var diagnosticsButton = CreateSettingsButton(T("OpenLogFolder"));
            diagnosticsButton.Margin = new Thickness(0, 0, 8, 6);
            diagnosticsButton.Click += (s, e) => RongViewDiagnostics.TryOpenLogFolder();
            diagnosticsActions.Children.Add(diagnosticsButton);
            var copyDiagnosticsButton = CreateSettingsButton(T("CopyDiagnostics"));
            copyDiagnosticsButton.Margin = new Thickness(0, 0, 0, 6);
            copyDiagnosticsButton.Click += (s, e) => CopyDiagnosticInformation();
            diagnosticsActions.Children.Add(copyDiagnosticsButton);
            generalGroup.Children.Add(diagnosticsActions);
            var formatButton = CreateSettingsButton(UX("图片格式支持", "Image format support"));
            formatButton.Margin = new Thickness(0, 0, 8, 6);
            formatButton.Click += (s, e) => ShowFormatSupportWindow();
            diagnosticsActions.Children.Add(formatButton);

            var zoomBox = AddSettingsCombo(viewerGroup, T("DefaultZoomMode"), new[] { T("Fit"), T("Actual") });
            zoomBox.SelectedIndex = defaultZoomMode == "Actual" ? 1 : 0;

            var backgroundBox = AddSettingsCombo(viewerGroup, T("Background"), new[] { T("Dark"), T("Black"), T("Gray"), T("Light"), T("White"), T("Transparent"), InteractionText("图片区域棋盘格", "Checkerboard behind image", "圖片區域棋盤格"), InteractionText("全画布棋盘格", "Full canvas checkerboard", "全畫布棋盤格") });
            backgroundBox.SelectedIndex = backgroundMode == "Black" ? 1 : backgroundMode == "Gray" ? 2 : backgroundMode == "Light" ? 3 : backgroundMode == "White" ? 4 : backgroundMode == "Transparent" ? 5 : backgroundMode == "Grid" ? 6 : backgroundMode == "CanvasGrid" ? 7 : 0;

            var folderSortSettingsBox = AddSettingsCombo(viewerGroup, T("FolderSort"), new[] { T("SortNameAscending"), T("SortNameDescending"), T("SortNewestFirst"), T("SortOldestFirst") });
            folderSortSettingsBox.SelectedIndex = GetFolderSortModeIndex();

            var delayBox = AddSettingsCombo(viewerGroup, T("SlideshowDelay"), new[] { "1", "2", "3", "5", "8", "10", "15", "30", "60" });
            delayBox.SelectedItem = slideshowDelaySeconds.ToString();
            if (delayBox.SelectedIndex < 0) delayBox.SelectedIndex = 2;
            var slideshowHotkeyCheck = AddSettingsCheckBox(viewerGroup, UX("启用幻灯片快捷键（默认关闭）", "Enable slideshow shortcut (off by default)"), slideshowHotkeyEnabled);
            var slideshowHotkeyBox = AddSettingsCombo(viewerGroup, UX("幻灯片快捷键", "Slideshow shortcut"), SlideshowHotkeys);
            slideshowHotkeyBox.SelectedItem = slideshowHotkey;
            slideshowHotkeyBox.IsEnabled = slideshowHotkeyEnabled;
            slideshowHotkeyCheck.Checked += (s, e) => slideshowHotkeyBox.IsEnabled = true;
            slideshowHotkeyCheck.Unchecked += (s, e) => slideshowHotkeyBox.IsEnabled = false;
            viewerGroup.Children.Add(new TextBlock
            {
                Text = UX("开启后仅在看图窗口使用；默认 Space（空格）开始/停止。启用快捷键不会立即开始播放。", "When enabled, the shortcut works in the viewer only. Space starts/stops by default. Enabling the shortcut does not start playback."),
                Foreground = ThemeBrush("MutedText"), TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10), Tag = "MutedText"
            });

            var hotkeyPanel = new StackPanel { Margin = new Thickness(0, 6, 0, 8) };
            screenshotGroup.Children.Add(hotkeyPanel);
            var hotkeyLabel = new TextBlock
            {
                Text = T("ScreenshotHotkey"),
                Foreground = ThemeBrush("Text"),
                FontFamily = new FontFamily("Segoe UI"),
                Margin = new Thickness(0, 0, 0, 4)
            };
            hotkeyPanel.Children.Add(hotkeyLabel);
            var hotkeyRow = new StackPanel { Orientation = Orientation.Horizontal };
            hotkeyPanel.Children.Add(hotkeyRow);
            var hotkeyBox = new TextBox
            {
                Text = FormatScreenshotHotkey(),
                Width = 190,
                Height = 28,
                IsReadOnly = true,
                FontFamily = new FontFamily("Segoe UI"),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            ApplySettingsTextBoxStyle(hotkeyBox);
            hotkeyRow.Children.Add(hotkeyBox);
            var recordHotkeyButton = CreateSettingsButton(T("RecordHotkey"));
            recordHotkeyButton.Margin = new Thickness(8, 0, 0, 0);
            hotkeyRow.Children.Add(recordHotkeyButton);
            var recordingHotkey = false;
            recordHotkeyButton.Click += (s, e) =>
            {
                recordingHotkey = true;
                hotkeyBox.Text = "...";
                hotkeyBox.Focus();
            };
            dialog.PreviewKeyDown += (s, e) =>
            {
                if (!recordingHotkey) return;
                hotkeyBox.Text = BuildHotkeyTextFromKeyEvent(e);
                recordingHotkey = false;
                e.Handled = true;
            };

            var listCheck = AddSettingsCheckBox(viewerGroup, T("StartWithImageList"), startWithImageList);
            var topCheck = AddSettingsCheckBox(startupGroup, T("StartAlwaysOnTop"), startAlwaysOnTop);
            var imageOnlyCheck = AddSettingsCheckBox(viewerGroup, T("OpenImageOnlyOnOpen"), openImageOnlyOnOpen);
            var startWindowsCheck = AddSettingsCheckBox(startupGroup, T("StartWithWindows"), startWithWindows);
            var trayCheck = AddSettingsCheckBox(startupGroup, T("MinimizeToTrayOnClose"), minimizeToTrayOnClose);

            var associationHint = new TextBlock
            {
                Text = T("RegisterAssociationsHint"),
                Foreground = ThemeBrush("MutedText"),
                FontFamily = new FontFamily("Segoe UI"),
                TextWrapping = TextWrapping.Wrap,
                Tag = "MutedText",
                Margin = new Thickness(0, 14, 0, 6)
            };
            associationGroup.Children.Add(associationHint);

            var associationChecks = new List<CheckBox>();
            var associationPanel = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            associationGroup.Children.Add(associationPanel);
            foreach (var ext in CommonAssociationExtensions)
            {
                var check = new CheckBox
                {
                    Content = ext,
                    Tag = ext,
                    IsChecked = selectedAssociationExtensions.Contains(ext),
                    Style = CreateSettingsCheckBoxStyle(),
                    FontFamily = new FontFamily("Consolas"),
                    Margin = new Thickness(0, 2, 8, 4),
                    MinWidth = 62
                };
                associationChecks.Add(check);
                associationPanel.Children.Add(check);
            }

            var associationCount = new TextBlock
            {
                Foreground = ThemeBrush("MutedText"),
                FontFamily = new FontFamily("Segoe UI"),
                Tag = "MutedText",
                Margin = new Thickness(0, 2, 0, 8)
            };
            associationGroup.Children.Add(associationCount);

            Action updateAssociationCount = () =>
            {
                associationCount.Text = string.Format(T("AssociationSelectionCount"), associationChecks.Count(check => check.IsChecked == true));
            };
            foreach (var check in associationChecks)
            {
                check.Checked += (s, e) => updateAssociationCount();
                check.Unchecked += (s, e) => updateAssociationCount();
            }
            updateAssociationCount();

            var associationActions = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            associationGroup.Children.Add(associationActions);

            var commonButton = CreateSettingsButton(T("CommonFormats"));
            commonButton.Margin = new Thickness(0, 0, 8, 8);
            commonButton.Click += (s, e) =>
            {
                foreach (var check in associationChecks) check.IsChecked = DefaultAssociationExtensions.Contains((string)check.Tag);
            };
            associationActions.Children.Add(commonButton);

            var allButton = CreateSettingsButton(T("SelectAll"));
            allButton.Margin = new Thickness(0, 0, 8, 8);
            allButton.Click += (s, e) => { foreach (var check in associationChecks) check.IsChecked = true; };
            associationActions.Children.Add(allButton);

            var clearButton = CreateSettingsButton(T("ClearSelection"));
            clearButton.Margin = new Thickness(0, 0, 8, 8);
            clearButton.Click += (s, e) => { foreach (var check in associationChecks) check.IsChecked = false; };
            associationActions.Children.Add(clearButton);

            var defaultAppsButton = CreateSettingsButton(T("OpenDefaultApps"));
            defaultAppsButton.Margin = new Thickness(0, 0, 0, 8);
            defaultAppsButton.Click += (s, e) => OpenWindowsDefaultApps();
            associationActions.Children.Add(defaultAppsButton);

            Func<bool> applySettings = () =>
            {
                Key captureKey; ModifierKeys captureModifiers;
                if (slideshowHotkeyCheck.IsChecked == true && TryParseHotkey(hotkeyBox.Text, out captureKey, out captureModifiers) &&
                    captureKey == Key.Space && ((captureModifiers == ModifierKeys.Control && (string)slideshowHotkeyBox.SelectedItem == "Ctrl+Space") ||
                    (captureModifiers == ModifierKeys.Shift && (string)slideshowHotkeyBox.SelectedItem == "Shift+Space")))
                {
                    MessageBox.Show(dialog, UX("幻灯片快捷键与截图快捷键相同，请更换一个。", "The slideshow and screenshot shortcuts conflict. Choose another shortcut."), GetAppDisplayName());
                    return false;
                }
                currentLanguage = languageBox.SelectedIndex == 1 ? "en-US" : languageBox.SelectedIndex == 2 ? "zh-TW" : "zh-CN";
                appTheme = themeBox.SelectedIndex == 1 ? "Light" : "Dark";
                defaultZoomMode = zoomBox.SelectedIndex == 1 ? "Actual" : "Fit";
                backgroundMode = backgroundBox.SelectedIndex == 1 ? "Black" : backgroundBox.SelectedIndex == 2 ? "Gray" : backgroundBox.SelectedIndex == 3 ? "Light" : backgroundBox.SelectedIndex == 4 ? "White" : backgroundBox.SelectedIndex == 5 ? "Transparent" : backgroundBox.SelectedIndex == 6 ? "Grid" : backgroundBox.SelectedIndex == 7 ? "CanvasGrid" : "Dark";
                var previousFolderSortMode = folderSortMode;
                folderSortMode = GetFolderSortMode(folderSortSettingsBox.SelectedIndex);
                int seconds;
                if (int.TryParse((string)delayBox.SelectedItem, out seconds)) slideshowDelaySeconds = Math.Max(1, Math.Min(seconds, 60));
                SetScreenshotHotkeyFromText(hotkeyBox.Text);
                slideshowHotkeyEnabled = slideshowHotkeyCheck.IsChecked == true;
                slideshowHotkey = (string)slideshowHotkeyBox.SelectedItem ?? "Space";
                startWithImageList = listCheck.IsChecked == true;
                startAlwaysOnTop = topCheck.IsChecked == true;
                openImageOnlyOnOpen = imageOnlyCheck.IsChecked == true;
                startWithWindows = startWindowsCheck.IsChecked == true;
                minimizeToTrayOnClose = trayCheck.IsChecked == true;
                selectedAssociationExtensions.Clear();
                foreach (var check in associationChecks)
                {
                    if (check.IsChecked == true)
                    {
                        selectedAssociationExtensions.Add((string)check.Tag);
                    }
                }
                var settingsSaved = SaveSettings();
                ApplySettingsToUi(true);
                ApplySettingsDialogTheme(dialog);
                dialog.Title = T("Settings");
                RefreshDialogLanguage(dialog);
                if (!string.Equals(previousFolderSortMode, folderSortMode, StringComparison.Ordinal)) RefreshCurrentFolderKeepingSelection();
                if (screenshotHotkeyRegistrationFailed)
                {
                    MessageBox.Show(T("HotkeyConflict"), GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                if (!initialAssociationExtensions.SetEquals(selectedAssociationExtensions))
                {
                    if (SynchronizeImageAssociations(selectedAssociationExtensions))
                    {
                        initialAssociationExtensions = new HashSet<string>(selectedAssociationExtensions, StringComparer.OrdinalIgnoreCase);
                    }
                }
                if (!settingsSaved)
                {
                    MessageBox.Show(T("SettingsSaveFailed"), GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                return settingsSaved;
            };

            var cancelButton = CreateSettingsButton(T("Cancel"));
            cancelButton.Click += (s, e) => dialog.Close();
            actions.Children.Add(cancelButton);

            var applyButton = CreateSettingsButton(T("Apply"));
            applyButton.Margin = new Thickness(8, 0, 0, 0);
            applyButton.Click += (s, e) => applySettings();
            actions.Children.Add(applyButton);

            var okButton = CreateSettingsButton(T("OK"));
            okButton.Tag = "PrimarySettingsButton";
            okButton.Margin = new Thickness(8, 0, 0, 0);
            okButton.Click += (s, e) =>
            {
                if (applySettings()) dialog.Close();
            };
            actions.Children.Add(okButton);

            dialog.ShowDialog();
        }

        private void ApplySettingsControlStyles(FrameworkElement owner)
        {
            if (owner == null) return;
            owner.Resources[typeof(TextBox)] = CreateSettingsTextBoxStyle();
            owner.Resources[typeof(Button)] = CreateSettingsButtonStyle();
            owner.Resources[typeof(ComboBox)] = CreateSettingsComboBoxStyle();
            owner.Resources[typeof(ComboBoxItem)] = CreateSettingsComboBoxItemStyle();
            owner.Resources[typeof(CheckBox)] = CreateSettingsCheckBoxStyle();
            ApplyModernScrollBarStyle(owner);
        }

        private Style CreateSettingsTextBoxStyle() { return new ViewerUiTheme(IsLightTheme()).TextBoxStyle(); }

        private Style CreateSettingsButtonStyle() { return new ViewerUiTheme(IsLightTheme()).ButtonStyle(); }

        private Style CreateSettingsComboBoxStyle()
        {
            var style = new Style(typeof(ComboBox));
            style.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Text")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Input")));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("ButtonBorder")));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 0, 8, 0)));
            style.Setters.Add(new Setter(Control.SnapsToDevicePixelsProperty, true));
            style.Setters.Add(new Setter(ComboBox.ItemContainerStyleProperty, CreateSettingsComboBoxItemStyle()));

            var grid = new FrameworkElementFactory(typeof(Grid));

            var border = new FrameworkElementFactory(typeof(Border), "Chrome");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            border.SetValue(FrameworkElement.MarginProperty, new Thickness(1));
            border.SetValue(FrameworkElement.UseLayoutRoundingProperty, false);
            border.SetValue(UIElement.SnapsToDevicePixelsProperty, false);
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderThicknessProperty, new Binding("BorderThickness") { RelativeSource = RelativeSource.TemplatedParent });
            grid.AppendChild(border);

            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            content.SetValue(ContentPresenter.MarginProperty, new Thickness(9, 0, 30, 0));
            content.SetBinding(ContentPresenter.ContentProperty, new Binding("SelectionBoxItem") { RelativeSource = RelativeSource.TemplatedParent });
            content.SetBinding(ContentPresenter.ContentTemplateProperty, new Binding("SelectionBoxItemTemplate") { RelativeSource = RelativeSource.TemplatedParent });
            content.SetBinding(ContentPresenter.ContentStringFormatProperty, new Binding("SelectionBoxItemStringFormat") { RelativeSource = RelativeSource.TemplatedParent });
            grid.AppendChild(content);

            var arrow = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
            arrow.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 0 0 L 4 4 L 8 0 Z"));
            arrow.SetValue(System.Windows.Shapes.Path.FillProperty, ThemeBrush("MutedText"));
            arrow.SetValue(FrameworkElement.WidthProperty, 8.0);
            arrow.SetValue(FrameworkElement.HeightProperty, 4.0);
            arrow.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0));
            grid.AppendChild(arrow);

            var toggle = new FrameworkElementFactory(typeof(ToggleButton));
            toggle.SetValue(FrameworkElement.FocusableProperty, false);
            toggle.SetValue(ButtonBase.ClickModeProperty, ClickMode.Press);
            toggle.SetValue(Control.BackgroundProperty, Brushes.Transparent);
            toggle.SetValue(Control.BorderBrushProperty, Brushes.Transparent);
            toggle.SetValue(Control.BorderThicknessProperty, new Thickness(0));
            toggle.SetValue(Control.TemplateProperty, CreateTransparentToggleButtonTemplate());
            toggle.SetBinding(ToggleButton.IsCheckedProperty, new Binding("IsDropDownOpen")
            {
                RelativeSource = RelativeSource.TemplatedParent,
                Mode = BindingMode.TwoWay
            });
            grid.AppendChild(toggle);

            var popup = new FrameworkElementFactory(typeof(Popup), "PART_Popup");
            popup.SetValue(Popup.AllowsTransparencyProperty, true);
            popup.SetValue(Popup.FocusableProperty, false);
            popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
            popup.SetBinding(Popup.IsOpenProperty, new Binding("IsDropDownOpen") { RelativeSource = RelativeSource.TemplatedParent });

            var popupBorder = new FrameworkElementFactory(typeof(Border));
            popupBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            popupBorder.SetValue(Border.BackgroundProperty, ThemeBrush("Surface"));
            popupBorder.SetValue(Border.BorderBrushProperty, ThemeBrush("Border"));
            popupBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            popupBorder.SetValue(FrameworkElement.MinWidthProperty, 120.0);

            var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
            scroll.SetValue(ScrollViewer.CanContentScrollProperty, true);
            scroll.SetValue(ScrollViewer.MaxHeightProperty, 260.0);

            var items = new FrameworkElementFactory(typeof(ItemsPresenter));
            scroll.AppendChild(items);
            popupBorder.AppendChild(scroll);
            popup.AppendChild(popupBorder);
            grid.AppendChild(popup);

            var template = new ControlTemplate(typeof(ComboBox)) { VisualTree = grid };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush("Hover"), "Chrome"));
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, ThemeBrush("ButtonHoverBorder"), "Chrome"));
            template.Triggers.Add(hover);
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusWithinProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, ThemeBrush("Focus"), "Chrome"));
            template.Triggers.Add(focus);
            var open = new Trigger { Property = ComboBox.IsDropDownOpenProperty, Value = true };
            open.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush("Pressed"), "Chrome"));
            open.Setters.Add(new Setter(Border.BorderBrushProperty, ThemeBrush("Focus"), "Chrome"));
            template.Triggers.Add(open);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.55));
            template.Triggers.Add(disabled);

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private ControlTemplate CreateTransparentToggleButtonTemplate()
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            var template = new ControlTemplate(typeof(ToggleButton)) { VisualTree = border };
            return template;
        }

        private Style CreateSettingsComboBoxItemStyle()
        {
            var style = new Style(typeof(ComboBoxItem));
            style.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Text")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Surface")));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Hover")));
            style.Triggers.Add(hover);

            var selected = new Trigger { Property = ComboBoxItem.IsSelectedProperty, Value = true };
            selected.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Selection")));
            selected.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Text")));
            style.Triggers.Add(selected);
            return style;
        }

        private Style CreateSettingsCheckBoxStyle()
        {
            var style = new Style(typeof(CheckBox));
            style.Setters.Add(new Setter(Control.OverridesDefaultStyleProperty, true));
            style.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Text")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("CheckBoxBorder")));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, new FontFamily("Segoe UI")));
            style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 20.0));
            style.Setters.Add(new Setter(UIElement.SnapsToDevicePixelsProperty, true));
            style.Setters.Add(new Setter(FrameworkElement.UseLayoutRoundingProperty, true));

            var grid = new FrameworkElementFactory(typeof(Grid));
            grid.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
            grid.SetValue(FrameworkElement.UseLayoutRoundingProperty, true);

            var box = new FrameworkElementFactory(typeof(Border), "CheckBoxChrome");
            box.SetValue(FrameworkElement.WidthProperty, 17.0);
            box.SetValue(FrameworkElement.HeightProperty, 17.0);
            box.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            box.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            box.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            box.SetValue(FrameworkElement.UseLayoutRoundingProperty, false);
            box.SetValue(UIElement.SnapsToDevicePixelsProperty, false);
            box.SetValue(Border.BackgroundProperty, ThemeBrush("CheckBoxSurface"));
            box.SetValue(Border.BorderBrushProperty, ThemeBrush("CheckBoxBorder"));
            box.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            grid.AppendChild(box);

            var checkMark = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path), "CheckMark");
            checkMark.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 1 5 L 4 8 L 10 1"));
            checkMark.SetValue(System.Windows.Shapes.Path.StrokeProperty, ThemeBrush("CheckMark"));
            checkMark.SetValue(System.Windows.Shapes.Path.StrokeThicknessProperty, 2.1);
            checkMark.SetValue(System.Windows.Shapes.Path.StrokeStartLineCapProperty, PenLineCap.Round);
            checkMark.SetValue(System.Windows.Shapes.Path.StrokeEndLineCapProperty, PenLineCap.Round);
            checkMark.SetValue(System.Windows.Shapes.Path.StrokeLineJoinProperty, PenLineJoin.Round);
            checkMark.SetValue(System.Windows.Shapes.Path.FillProperty, Brushes.Transparent);
            checkMark.SetValue(System.Windows.Shapes.Path.StretchProperty, Stretch.Uniform);
            checkMark.SetValue(FrameworkElement.WidthProperty, 11.0);
            checkMark.SetValue(FrameworkElement.HeightProperty, 9.0);
            checkMark.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            checkMark.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            checkMark.SetValue(FrameworkElement.MarginProperty, new Thickness(3, 0, 0, 0));
            checkMark.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            grid.AppendChild(checkMark);

            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            content.SetValue(FrameworkElement.MarginProperty, new Thickness(25, 0, 0, 0));
            content.SetBinding(ContentPresenter.ContentProperty, new Binding("Content") { RelativeSource = RelativeSource.TemplatedParent });
            content.SetBinding(ContentPresenter.ContentTemplateProperty, new Binding("ContentTemplate") { RelativeSource = RelativeSource.TemplatedParent });
            grid.AppendChild(content);

            var template = new ControlTemplate(typeof(CheckBox)) { VisualTree = grid };

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush("CheckBoxHoverSurface"), "CheckBoxChrome"));
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, ThemeBrush("CheckBoxHoverBorder"), "CheckBoxChrome"));
            template.Triggers.Add(hover);

            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush("Pressed"), "CheckBoxChrome"));
            pressed.Setters.Add(new Setter(Border.BorderBrushProperty, ThemeBrush("Focus"), "CheckBoxChrome"));
            template.Triggers.Add(pressed);

            var checkedState = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            checkedState.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush("Accent"), "CheckBoxChrome"));
            checkedState.Setters.Add(new Setter(Border.BorderBrushProperty, ThemeBrush("Accent"), "CheckBoxChrome"));
            checkedState.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "CheckMark"));
            template.Triggers.Add(checkedState);

            var checkedHover = new MultiTrigger();
            checkedHover.Conditions.Add(new Condition { Property = ToggleButton.IsCheckedProperty, Value = true });
            checkedHover.Conditions.Add(new Condition { Property = UIElement.IsMouseOverProperty, Value = true });
            checkedHover.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush("AccentHover"), "CheckBoxChrome"));
            checkedHover.Setters.Add(new Setter(Border.BorderBrushProperty, ThemeBrush("AccentHover"), "CheckBoxChrome"));
            template.Triggers.Add(checkedHover);

            var checkedPressed = new MultiTrigger();
            checkedPressed.Conditions.Add(new Condition { Property = ToggleButton.IsCheckedProperty, Value = true });
            checkedPressed.Conditions.Add(new Condition { Property = ButtonBase.IsPressedProperty, Value = true });
            checkedPressed.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush("AccentPressed"), "CheckBoxChrome"));
            checkedPressed.Setters.Add(new Setter(Border.BorderBrushProperty, ThemeBrush("AccentPressed"), "CheckBoxChrome"));
            template.Triggers.Add(checkedPressed);

            var focused = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focused.Setters.Add(new Setter(Border.BorderBrushProperty, ThemeBrush("Focus"), "CheckBoxChrome"));
            template.Triggers.Add(focused);

            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            template.Triggers.Add(disabled);

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private ComboBox AddSettingsCombo(Panel root, string label, string[] values)
        {
            var text = new TextBlock
            {
                Text = label,
                Foreground = ThemeBrush("Text"),
                FontFamily = new FontFamily("Segoe UI"),
                Margin = new Thickness(0, 6, 0, 4)
            };
            root.Children.Add(text);
            var combo = new ComboBox
            {
                Height = 28,
                FontFamily = new FontFamily("Segoe UI"),
                Style = CreateSettingsComboBoxStyle(),
                Margin = new Thickness(0, 0, 0, 8)
            };
            foreach (var value in values) combo.Items.Add(value);
            root.Children.Add(combo);
            return combo;
        }

        private StackPanel AddSettingsGroup(Panel root, string title)
        {
            var group = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            var header = new TextBlock
            {
                Text = title,
                Foreground = ThemeBrush("Text"),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Tag = "SectionText",
                Margin = new Thickness(0, 4, 0, 8)
            };
            group.Children.Add(header);
            root.Children.Add(group);
            return group;
        }

        private CheckBox AddSettingsCheckBox(Panel root, string label, bool value)
        {
            var check = new CheckBox
            {
                Content = label,
                IsChecked = value,
                Style = CreateSettingsCheckBoxStyle(),
                FontFamily = new FontFamily("Segoe UI"),
                Margin = new Thickness(0, 6, 0, 2)
            };
            root.Children.Add(check);
            return check;
        }

        private void ApplySettingsTextBoxStyle(TextBox textBox)
        {
            textBox.Style = CreateSettingsTextBoxStyle();
            textBox.ClearValue(Control.ForegroundProperty);
            textBox.ClearValue(Control.BackgroundProperty);
            textBox.ClearValue(Control.BorderBrushProperty);
        }

        private void ApplySettingsDialogTheme(Window dialog)
        {
            if (dialog == null) return;
            dialog.Background = ThemeBrush("Window");
            ApplySettingsControlStyles(dialog);
            ApplyWindowChrome(dialog);
            ApplySettingsElementTheme(dialog.Content as DependencyObject);
        }

        private void ApplySettingsElementTheme(DependencyObject root)
        {
            if (root == null) return;

            var textBlock = root as TextBlock;
            if (textBlock != null)
            {
                var textRole = textBlock.Tag as string;
                textBlock.Foreground = textRole == "MutedText"
                    ? ThemeBrush("MutedText")
                    : textRole == "SectionText" || textBlock.FontWeight == FontWeights.SemiBold
                        ? ThemeBrush("SectionText")
                        : ThemeBrush("Text");
            }

            var themedBorder = root as Border;
            if (themedBorder != null && (Equals(themedBorder.Tag, "SettingsFooter") || Equals(themedBorder.Tag, "SettingsNavigation")))
            {
                themedBorder.Background = ThemeBrush("SurfaceAlt");
                themedBorder.BorderBrush = ThemeBrush("Border");
            }

            var checkBox = root as CheckBox;
            if (checkBox != null)
            {
                checkBox.Style = CreateSettingsCheckBoxStyle();
                checkBox.ClearValue(Control.ForegroundProperty);
            }

            var comboBox = root as ComboBox;
            if (comboBox != null)
            {
                comboBox.Style = CreateSettingsComboBoxStyle();
                comboBox.ItemContainerStyle = CreateSettingsComboBoxItemStyle();
                comboBox.ClearValue(Control.ForegroundProperty);
                comboBox.ClearValue(Control.BackgroundProperty);
                comboBox.ClearValue(Control.BorderBrushProperty);
            }

            var textBox = root as TextBox;
            if (textBox != null)
            {
                ApplySettingsTextBoxStyle(textBox);
            }

            var button = root as Button;
            if (button != null)
            {
                button.Style = CreateSettingsButtonStyle();
                button.ClearValue(Control.ForegroundProperty);
                button.ClearValue(Control.BackgroundProperty);
                button.ClearValue(Control.BorderBrushProperty);
            }

            var scrollViewer = root as ScrollViewer;
            if (scrollViewer != null)
            {
                ApplyModernScrollBarStyle(scrollViewer);
            }

            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                ApplySettingsElementTheme(VisualTreeHelper.GetChild(root, i));
            }
        }

        private Button CreateSettingsButton(string text)
        {
            return new Button
            {
                Content = text,
                MinWidth = 76,
                Height = 32,
                Style = CreateSettingsButtonStyle(),
                Padding = new Thickness(12, 4, 12, 4),
                FontFamily = new FontFamily("Segoe UI")
            };
        }

        private void AddSettingsNavigationButton(Panel panel, string text, FrameworkElement target)
        {
            var button = CreateSettingsButton(text);
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Margin = new Thickness(0, 0, 0, 8);
            button.Click += (sender, e) => target.BringIntoView();
            panel.Children.Add(button);
        }

        private HashSet<string> GetRegisteredAssociationExtensions()
        {
            var registered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var appExeName = Path.GetFileName(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName);
            foreach (var extension in CommonAssociationExtensions)
            {
                try
                {
                    if (RegistryValueExists(@"Software\Classes\Applications\" + appExeName + @"\SupportedTypes", extension) ||
                        RegistryValueExists(AppRegistryRoot + @"\Capabilities\FileAssociations", extension) ||
                        RegistryValueExists(@"Software\Classes\" + extension + @"\OpenWithProgids", AppProgId) ||
                        RegistryValueExists(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + extension + @"\OpenWithProgids", AppProgId))
                    {
                        registered.Add(extension);
                    }
                }
                catch (Exception ex)
                {
                    RongViewDiagnostics.LogException("Associations.Read." + extension, ex);
                }
            }
            return registered;
        }

        private bool RegistryValueExists(string keyPath, string valueName)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
            {
                return key != null && key.GetValueNames().Any(name => string.Equals(name, valueName, StringComparison.OrdinalIgnoreCase));
            }
        }

        private bool SynchronizeImageAssociations(IEnumerable<string> extensions)
        {
            try
            {
                var selected = new HashSet<string>(
                    extensions.Where(ext => !string.IsNullOrWhiteSpace(ext)),
                    StringComparer.OrdinalIgnoreCase);
                var exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                var command = "\"" + exe + "\" \"%1\"";
                var appExeName = Path.GetFileName(exe);
                var registeredDisplayName = GetRegisteredDisplayName();

                RegisterAssociationApplication(exe, command, appExeName, registeredDisplayName);
                foreach (var extension in CommonAssociationExtensions)
                {
                    if (selected.Contains(extension))
                    {
                        RegisterAssociationExtension(extension, command, appExeName, registeredDisplayName);
                    }
                    else
                    {
                        UnregisterAssociationExtension(extension, appExeName);
                    }
                }

                NativeMethods.SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
                statusText.Text = T("AssociationsApplied");
                RongViewDiagnostics.LogInfo("Associations.Sync", "Registered " + selected.Count + " common extensions.");
                return true;
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Associations.Sync", ex);
                MessageBox.Show(T("RegisterFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private void RegisterAssociationApplication(string exe, string command, string appExeName, string registeredDisplayName)
        {
            using (var progKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + AppProgId))
            {
                progKey.SetValue("", registeredDisplayName + " Image");
            }
            using (var iconKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + AppProgId + @"\DefaultIcon"))
            {
                iconKey.SetValue("", "\"" + exe + "\",0");
            }
            using (var commandKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + AppProgId + @"\shell\open\command"))
            {
                commandKey.SetValue("", command);
            }
            using (var appKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\" + appExeName))
            {
                appKey.SetValue("", registeredDisplayName);
                appKey.SetValue("FriendlyAppName", registeredDisplayName);
                appKey.SetValue("ApplicationCompany", AppEnglishName);
                appKey.SetValue("ApplicationDescription", AppDescription);
                appKey.SetValue("ApplicationIcon", "\"" + exe + "\",0");
            }
            using (var appCommandKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\" + appExeName + @"\shell\open\command"))
            {
                appCommandKey.SetValue("", command);
            }
            using (var appCapabilitiesKey = Registry.CurrentUser.CreateSubKey(AppRegistryRoot + @"\Capabilities"))
            {
                appCapabilitiesKey.SetValue("ApplicationName", registeredDisplayName);
                appCapabilitiesKey.SetValue("ApplicationDescription", AppDescription);
                appCapabilitiesKey.SetValue("ApplicationIcon", "\"" + exe + "\",0");
            }
            using (var classesCapabilitiesKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\" + appExeName + @"\Capabilities"))
            {
                classesCapabilitiesKey.SetValue("ApplicationName", registeredDisplayName);
                classesCapabilitiesKey.SetValue("ApplicationDescription", AppDescription);
                classesCapabilitiesKey.SetValue("ApplicationIcon", "\"" + exe + "\",0");
            }
            using (var registeredApps = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
            {
                registeredApps.SetValue(AppRegistryName, AppRegistryRoot + @"\Capabilities");
                registeredApps.SetValue(appExeName, @"Software\Classes\Applications\" + appExeName + @"\Capabilities");
            }
        }

        private void RegisterAssociationExtension(string extension, string command, string appExeName, string registeredDisplayName)
        {
            using (var appTypesKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\" + appExeName + @"\SupportedTypes"))
            {
                appTypesKey.SetValue(extension, "");
            }
            using (var appAssocKey = Registry.CurrentUser.CreateSubKey(AppRegistryRoot + @"\Capabilities\FileAssociations"))
            {
                appAssocKey.SetValue(extension, AppProgId);
            }
            using (var classesAssocKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\" + appExeName + @"\Capabilities\FileAssociations"))
            {
                classesAssocKey.SetValue(extension, AppProgId);
            }
            using (var openWithProgIds = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + extension + @"\OpenWithProgids"))
            {
                openWithProgIds.SetValue(AppProgId, new byte[0], RegistryValueKind.Binary);
            }
            using (var explorerProgIds = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + extension + @"\OpenWithProgids"))
            {
                explorerProgIds.SetValue(AppProgId, new byte[0], RegistryValueKind.Binary);
            }
            using (var openWithList = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + extension + @"\OpenWithList"))
            {
                var valueName = FindOpenWithListValueName(openWithList, appExeName) ?? FindAvailableOpenWithListValueName(openWithList);
                openWithList.SetValue(valueName, appExeName);
                var mru = Convert.ToString(openWithList.GetValue("MRUList", ""));
                openWithList.SetValue("MRUList", valueName + new string(mru.Where(ch => ch.ToString() != valueName).ToArray()));
            }
            using (var shellKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\SystemFileAssociations\" + extension + @"\shell\RongView"))
            {
                shellKey.SetValue("MUIVerb", "Open with " + registeredDisplayName);
                shellKey.SetValue("Icon", "\"" + System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName + "\",0");
            }
            using (var shellCommandKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\SystemFileAssociations\" + extension + @"\shell\RongView\command"))
            {
                shellCommandKey.SetValue("", command);
            }
        }

        private void UnregisterAssociationExtension(string extension, string appExeName)
        {
            DeleteRegistryValue(@"Software\Classes\Applications\" + appExeName + @"\SupportedTypes", extension);
            DeleteRegistryValue(AppRegistryRoot + @"\Capabilities\FileAssociations", extension);
            DeleteRegistryValue(@"Software\Classes\Applications\" + appExeName + @"\Capabilities\FileAssociations", extension);
            DeleteRegistryValue(@"Software\Classes\" + extension + @"\OpenWithProgids", AppProgId);
            DeleteRegistryValue(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + extension + @"\OpenWithProgids", AppProgId);
            RemoveFromOpenWithList(extension, appExeName);
            DeleteRegistrySubKeyTree(@"Software\Classes\SystemFileAssociations\" + extension + @"\shell\RongView");

            using (var extensionKey = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + extension, true))
            {
                if (extensionKey != null && string.Equals(Convert.ToString(extensionKey.GetValue("", "")), AppProgId, StringComparison.OrdinalIgnoreCase))
                {
                    extensionKey.DeleteValue("", false);
                }
            }
        }

        private string FindOpenWithListValueName(RegistryKey key, string appExeName)
        {
            return key.GetValueNames().FirstOrDefault(name =>
                !string.Equals(name, "MRUList", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Convert.ToString(key.GetValue(name, "")), appExeName, StringComparison.OrdinalIgnoreCase));
        }

        private string FindAvailableOpenWithListValueName(RegistryKey key)
        {
            for (var ch = 'a'; ch <= 'z'; ch++)
            {
                var name = ch.ToString();
                if (!key.GetValueNames().Any(valueName => string.Equals(valueName, name, StringComparison.OrdinalIgnoreCase))) return name;
            }
            return "z";
        }

        private void RemoveFromOpenWithList(string extension, string appExeName)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + extension + @"\OpenWithList", true))
            {
                if (key == null) return;
                var names = key.GetValueNames()
                    .Where(name => !string.Equals(name, "MRUList", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(Convert.ToString(key.GetValue(name, "")), appExeName, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                foreach (var name in names) key.DeleteValue(name, false);
                var mru = Convert.ToString(key.GetValue("MRUList", ""));
                foreach (var name in names) mru = mru.Replace(name, "");
                if (string.IsNullOrEmpty(mru)) key.DeleteValue("MRUList", false); else key.SetValue("MRUList", mru);
            }
        }

        private void DeleteRegistryValue(string keyPath, string valueName)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(keyPath, true))
            {
                if (key != null) key.DeleteValue(valueName, false);
            }
        }

        private void DeleteRegistrySubKeyTree(string keyPath)
        {
            var separator = keyPath.LastIndexOf('\\');
            if (separator <= 0) return;
            var parentPath = keyPath.Substring(0, separator);
            var childName = keyPath.Substring(separator + 1);
            using (var parent = Registry.CurrentUser.OpenSubKey(parentPath, true))
            {
                if (parent != null) parent.DeleteSubKeyTree(childName, false);
            }
        }

        private void OpenWindowsDefaultApps()
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "ms-settings:defaultapps",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Associations.OpenDefaultApps", ex);
                MessageBox.Show(T("RegisterFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void CopyDiagnosticInformation()
        {
            try
            {
                var dpi = ScreenCaptureHelper.GetDpiScale(this);
                var version = typeof(MainWindow).Assembly.GetName().Version;
                var lines = new[]
                {
                    "RongView diagnostics",
                    "Version: " + (version == null ? "unknown" : version.ToString()),
                    "OS: " + Environment.OSVersion,
                    "CLR: " + Environment.Version,
                    "Process: " + (Environment.Is64BitProcess ? "64-bit" : "32-bit"),
                    "Language: " + currentLanguage,
                    "Theme: " + appTheme,
                    "DPI scale: " + dpi.Width.ToString("0.##") + " x " + dpi.Height.ToString("0.##"),
                    "Current format: " + (string.IsNullOrWhiteSpace(imagePath) ? "none" : Path.GetExtension(imagePath).ToLowerInvariant()),
                    "Settings: " + SettingsPath,
                    "Log: " + RongViewDiagnostics.LogPath
                };
                ClipboardHelper.SetTextAsync(string.Join(Environment.NewLine, lines), this, success =>
                {
                    if (success) statusText.Text = T("DiagnosticsCopied");
                });
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Diagnostics.Copy", ex);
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

        private void ApplyModernScrollBarStyle(FrameworkElement owner)
        {
            var scrollBarStyle = new Style(typeof(ScrollBar));
            scrollBarStyle.Setters.Add(new Setter(ScrollBar.WidthProperty, 8.0));
            scrollBarStyle.Setters.Add(new Setter(ScrollBar.HeightProperty, 8.0));
            scrollBarStyle.Setters.Add(new Setter(ScrollBar.OpacityProperty, 0.58));
            scrollBarStyle.Setters.Add(new Setter(ScrollBar.BackgroundProperty, Brushes.Transparent));
            scrollBarStyle.Setters.Add(new Setter(ScrollBar.BorderThicknessProperty, new Thickness(0)));
            scrollBarStyle.Setters.Add(new Setter(ScrollBar.ForegroundProperty, ThemeBrush("MutedText")));

            var thumbStyle = new Style(typeof(Thumb));
            thumbStyle.Setters.Add(new Setter(Thumb.BackgroundProperty, ThemeBrush("ScrollThumb")));
            thumbStyle.Setters.Add(new Setter(Thumb.BorderBrushProperty, Brushes.Transparent));
            thumbStyle.Setters.Add(new Setter(Thumb.BorderThicknessProperty, new Thickness(0)));
            thumbStyle.Setters.Add(new Setter(Thumb.OpacityProperty, 0.68));

            var thumbHover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            thumbHover.Setters.Add(new Setter(Thumb.BackgroundProperty, ThemeBrush("ScrollThumbHover")));
            thumbHover.Setters.Add(new Setter(Thumb.OpacityProperty, 0.9));
            thumbStyle.Triggers.Add(thumbHover);

            owner.Resources[typeof(ScrollBar)] = scrollBarStyle;
            owner.Resources[typeof(Thumb)] = thumbStyle;
        }

        private Brush Brush(string hex)
        {
            return (Brush)new BrushConverter().ConvertFromString(hex);
        }

        private bool IsImageFile(string path)
        {
            return SupportedExtensions.Contains(Path.GetExtension(path));
        }

        private int GetFolderSortModeIndex()
        {
            if (folderSortMode == FolderCatalogService.NameDescending) return 1;
            if (folderSortMode == FolderCatalogService.NewestFirst) return 2;
            if (folderSortMode == FolderCatalogService.OldestFirst) return 3;
            return 0;
        }

        private string GetFolderSortMode(int index)
        {
            if (index == 1) return FolderCatalogService.NameDescending;
            if (index == 2) return FolderCatalogService.NewestFirst;
            if (index == 3) return FolderCatalogService.OldestFirst;
            return FolderCatalogService.NameAscending;
        }

        private void UpdateFolderSortBoxSelection()
        {
            if (folderSortBox == null) return;
            updatingFolderSortBox = true;
            folderSortBox.Items.Clear();
            folderSortBox.Items.Add(T("SortNameAscending"));
            folderSortBox.Items.Add(T("SortNameDescending"));
            folderSortBox.Items.Add(T("SortNewestFirst"));
            folderSortBox.Items.Add(T("SortOldestFirst"));
            folderSortBox.ToolTip = T("FolderSort");
            folderSortBox.SelectedIndex = GetFolderSortModeIndex();
            updatingFolderSortBox = false;
        }

        private void OnFolderSortSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (updatingFolderSortBox || folderSortBox.SelectedIndex < 0) return;
            var selectedMode = GetFolderSortMode(folderSortBox.SelectedIndex);
            if (string.Equals(selectedMode, folderSortMode, StringComparison.Ordinal)) return;
            folderSortMode = selectedMode;
            RecordBrowserLocation();
            SaveSettings();
            RefreshCurrentFolderKeepingSelection();
        }

        private CancellationTokenSource ReplaceCancellation(ref CancellationTokenSource source)
        {
            var previous = source;
            source = CancellationTokenSource.CreateLinkedTokenSource(appLifetimeCancellation.Token);
            if (previous != null)
            {
                try { previous.Cancel(); } catch { }
                previous.Dispose();
            }
            return source;
        }

        private void CancelAndReplaceWithoutReturn(ref CancellationTokenSource source)
        {
            ReplaceCancellation(ref source);
        }

        private void CancelAndDispose(ref CancellationTokenSource source)
        {
            var current = source;
            source = null;
            if (current == null) return;
            try { current.Cancel(); } catch { }
            current.Dispose();
        }

        private int GetInitialDecodeSize(string path)
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension == ".gif" || extension == ".ico") return 0;

            var width = GetViewerWidth();
            var height = GetViewerHeight();
            var longest = Math.Max(width, height);
            if (longest < 1) longest = Math.Max(ActualWidth, ActualHeight);
            // Decode for the actual screen density, with a small zoom headroom.
            // Full-resolution decoding remains available for actual size and export.
            var presentation = PresentationSource.FromVisual(this);
            var density = presentation != null && presentation.CompositionTarget != null
                ? Math.Max(presentation.CompositionTarget.TransformToDevice.M11, presentation.CompositionTarget.TransformToDevice.M22)
                : 1.0;
            return (int)Math.Min(Math.Max(longest * density * 1.15, 1200), 4096);
        }

        private BitmapSource DecodeBitmap(string path, int decodeWidth)
        {
            return ImageProcessingService.Decode(path, decodeWidth, CancellationToken.None);
        }

        private BitmapSource ApplyExifOrientation(BitmapSource source, string path)
        {
            if (source == null || string.IsNullOrWhiteSpace(path)) return source;
            var extension = Path.GetExtension(path);
            if (!new[] { ".jpg", ".jpeg", ".jpe", ".jfif", ".tif", ".tiff" }.Contains(extension, StringComparer.OrdinalIgnoreCase)) return source;

            ushort orientation;
            if (!TryReadExifOrientation(path, out orientation) || orientation <= 1 || orientation > 8) return source;

            var transforms = new TransformGroup();
            switch (orientation)
            {
                case 2:
                    transforms.Children.Add(new ScaleTransform(-1, 1));
                    break;
                case 3:
                    transforms.Children.Add(new RotateTransform(180));
                    break;
                case 4:
                    transforms.Children.Add(new ScaleTransform(1, -1));
                    break;
                case 5:
                    transforms.Children.Add(new ScaleTransform(-1, 1));
                    transforms.Children.Add(new RotateTransform(-90));
                    break;
                case 6:
                    transforms.Children.Add(new RotateTransform(90));
                    break;
                case 7:
                    transforms.Children.Add(new ScaleTransform(-1, 1));
                    transforms.Children.Add(new RotateTransform(90));
                    break;
                case 8:
                    transforms.Children.Add(new RotateTransform(-90));
                    break;
            }

            if (transforms.Children.Count == 0) return source;
            var transformed = new TransformedBitmap(source, transforms);
            transformed.Freeze();
            return transformed;
        }

        private bool TryReadExifOrientation(string path, out ushort orientation)
        {
            return ImageProcessingService.TryReadExifOrientation(path, out orientation);
        }

        private string FormatImageOpenError(string path, Exception exception)
        {
            string extension;
            try { extension = Path.GetExtension(path); } catch (ArgumentException) { extension = ""; }
            if (CodecDependentExtensions.Contains(extension) && IsCodecUnavailableException(exception))
            {
                return string.Format(T("CodecMissing"), string.IsNullOrWhiteSpace(extension) ? T("UnsupportedFormat") : extension.ToUpperInvariant());
            }
            return T("CouldNotOpen") + "\n" + path + "\n\n" + exception.Message;
        }

        private bool IsCodecUnavailableException(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current.HResult == unchecked((int)0x88982F50)) return true;
                var message = current.Message ?? "";
                if (message.IndexOf("no imaging component", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    message.IndexOf("no codec", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    message.IndexOf("decoder", StringComparison.OrdinalIgnoreCase) >= 0 && current is NotSupportedException ||
                    message.IndexOf("找不到适合", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    message.IndexOf("没有适合", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private bool TryGetCachedBitmap(string path, out ImageCacheEntry cached)
        {
            cached = null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            var fileInfo = new FileInfo(path);
            lock (imageCacheLock)
            {
                ImageCacheEntry entry;
                if (!imageCache.TryGetValue(path, out entry)) return false;
                if (entry.FileLength != fileInfo.Length || entry.LastWriteTimeUtc != fileInfo.LastWriteTimeUtc)
                {
                    imageCache.Remove(path);
                    return false;
                }
                entry.LastAccessUtc = DateTime.UtcNow;
                cached = entry;
                return true;
            }
        }

        private void AddBitmapToCache(string path, BitmapSource loaded, bool isFullResolution, FileInfo fileInfo, int originalWidth = 0, int originalHeight = 0)
        {
            if (loaded == null || string.IsNullOrEmpty(path) || fileInfo == null) return;
            lock (imageCacheLock)
            {
                imageCache[path] = new ImageCacheEntry
                {
                    OriginalWidth = originalWidth > 0 ? originalWidth : loaded.PixelWidth,
                    OriginalHeight = originalHeight > 0 ? originalHeight : loaded.PixelHeight,
                    Bitmap = loaded,
                    IsFullResolution = isFullResolution,
                    FileLength = fileInfo.Length,
                    LastWriteTimeUtc = fileInfo.LastWriteTimeUtc,
                    LastAccessUtc = DateTime.UtcNow,
                    EstimatedBytes = EstimateBitmapBytes(loaded)
                };
                TrimImageCache();
            }
        }

        private long EstimateBitmapBytes(BitmapSource source)
        {
            if (source == null) return 0;
            var bitsPerPixel = source.Format.BitsPerPixel > 0 ? source.Format.BitsPerPixel : 32;
            return Math.Max(1L, (long)source.PixelWidth * Math.Max(source.PixelHeight, 1) * bitsPerPixel / 8);
        }

        private void TrimImageCache()
        {
            const int maxCacheItems = 12;
            const long maxCacheBytes = 384L * 1024L * 1024L;

            var totalBytes = imageCache.Values.Sum(entry => entry.EstimatedBytes);
            if (imageCache.Count <= maxCacheItems && totalBytes <= maxCacheBytes) return;

            foreach (var pair in imageCache.OrderBy(pair => pair.Value.LastAccessUtc).ToList())
            {
                if (imageCache.Count <= maxCacheItems && totalBytes <= maxCacheBytes) break;
                if (string.Equals(pair.Key, imagePath, StringComparison.OrdinalIgnoreCase)) continue;
                if (imageCache.Remove(pair.Key))
                {
                    totalBytes -= pair.Value.EstimatedBytes;
                }
            }

            foreach (var pair in imageCache.OrderBy(pair => pair.Value.LastAccessUtc).ToList())
            {
                if (imageCache.Count <= maxCacheItems && totalBytes <= maxCacheBytes) break;
                if (imageCache.Remove(pair.Key))
                {
                    totalBytes -= pair.Value.EstimatedBytes;
                }
            }
        }

        private void RemoveImageCache(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            lock (imageCacheLock)
            {
                imageCache.Remove(path);
            }
        }

        private async void PreloadAdjacentImages()
        {
            if (NavigationCount <= 1 || searchPending || currentIndex < 0) return;
            var version = Volatile.Read(ref preloadVersion);
            var cancellation = ReplaceCancellation(ref preloadCancellation);
            var targets = new List<PreloadTarget>();
            // Prioritize the direction of travel, then keep one frame behind for reversals.
            for (int offset = 1; offset <= Math.Min(4, NavigationCount - 1); offset++)
                AddPreloadTarget(targets, RelativeBrowseIndex(browseDirection * offset));
            AddPreloadTarget(targets, RelativeBrowseIndex(-browseDirection));
            if (targets.Count == 0) return;

            foreach (var target in targets)
            {
                if (version != Volatile.Read(ref preloadVersion) || cancellation.IsCancellationRequested) return;
                try
                {
                    await TryPreloadImageAsync(target, version, cancellation.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        private void AddPreloadTarget(List<PreloadTarget> targets, int index)
        {
            if (index < 0 || index >= files.Count) return;
            var path = files[index];
            if (targets.Any(target => string.Equals(target.Path, path, StringComparison.OrdinalIgnoreCase))) return;
            if (!File.Exists(path)) return;
            ImageCacheEntry existing;
            if (TryGetCachedBitmap(path, out existing)) return;
            targets.Add(new PreloadTarget
            {
                Path = path,
                DecodeSize = GetInitialDecodeSize(path)
            });
        }

        private async Task TryPreloadImageAsync(PreloadTarget target, int version, CancellationToken cancellationToken)
        {
            try
            {
                if (target == null || string.IsNullOrEmpty(target.Path) || !File.Exists(target.Path)) return;
                ImageCacheEntry ignored;
                if (TryGetCachedBitmap(target.Path, out ignored)) return;
                if (version != Volatile.Read(ref preloadVersion) || cancellationToken.IsCancellationRequested) return;

                var fileInfo = new FileInfo(target.Path);
                preloadingPath = target.Path;
                preloadingFileLength = fileInfo.Length;
                preloadingLastWriteUtc = fileInfo.LastWriteTimeUtc;
                var task = ImageProcessingService.DecodeResultAsync(target.Path, target.DecodeSize, cancellationToken, upscaleSvg: true);
                preloadingTask = task;
                ImageDecodeResult decoded;
                try { decoded = await task; }
                finally
                {
                    if (ReferenceEquals(preloadingTask, task)) { preloadingTask = null; preloadingPath = null; }
                }
                if (version != Volatile.Read(ref preloadVersion) || cancellationToken.IsCancellationRequested) return;
                AddBitmapToCache(target.Path, decoded.Bitmap, decoded.IsFullResolution, fileInfo, decoded.OriginalWidth, decoded.OriginalHeight);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
            }
        }

        private void ChooseImage()
        {
            var dialog = new Forms.OpenFileDialog
            {
                Title = T("OpenImageTitle"),
                Filter = "Image files|*.jpg;*.jpeg;*.png;*.svg;*.gif;*.bmp;*.psd;*.psb;*.webp;*.tif;*.tiff;*.ico;*.heic;*.heif;*.avif;*.raw;*.dng;*.cr2;*.cr3;*.nef;*.arw;*.orf;*.rw2|All files|*.*"
            };
            if (dialog.ShowDialog() == Forms.DialogResult.OK)
            {
                OpenPath(dialog.FileName);
            }
        }

        private void ChooseFolder()
        {
            var dialog = new Forms.FolderBrowserDialog { Description = T("ChooseFolder") };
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
                MessageBox.Show(T("UnsupportedFormat"), GetAppDisplayName());
                return;
            }

            LoadFolder(Path.GetDirectoryName(path), path);
        }

        private void LoadFolder(string folder, string selectedPath)
        {
            StopSlideshow();
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
            if (!string.Equals(currentFolderPath, Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase))
            {
                retainNavigationView = false;
                fitToWindow = true;
                viewChangeVersion++;
            }
            BeginBrowserFolder(Path.GetFullPath(folder));
            currentFolderPath = Path.GetFullPath(folder);
            watcherRetryAttempt = 0;
            ConfigureFolderWatcher(currentFolderPath);
            if (!string.IsNullOrEmpty(selectedPath) && File.Exists(selectedPath))
            {
                folderText.Text = folder;
                files.Clear();
                files.Add(selectedPath);
                fileListPopulated = false;
                ClearFileList();
                ShowImage(0);
                StartBackgroundFolderScan(folder, selectedPath);
                return;
            }

            StartProgressiveFolderLoad(folder);
        }

        private async void StartProgressiveFolderLoad(string folder)
        {
            StopGifPlayback();
            gifCompleted = false;
            var version = ++folderScanVersion;
            var cancellation = ReplaceCancellation(ref folderScanCancellation);
            folderText.Text = folder;
            files.Clear();
            currentIndex = -1;
            imagePath = null;
            bitmap = null;
            Interlocked.Increment(ref imageLoadVersion);
            Interlocked.Increment(ref preloadVersion);
            image.Source = null;
            image.Visibility = Visibility.Collapsed;
            infoText.Text = T("OpenImageToBegin");
            statusText.Text = folder;
            fileListPopulated = false;
            ClearFileList();
            UpdateEmptyStateVisibility();

            List<string> sortedItems;
            try
            {
                sortedItems = await Task.Run(() => FolderCatalogService.Scan(
                    folder,
                    IsImageFile,
                    folderSortMode,
                    cancellation.Token,
                    firstPath => Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (version != folderScanVersion || cancellation.IsCancellationRequested || files.Count > 0) return;
                        files.Add(firstPath);
                        ShowImage(0);
                    }), DispatcherPriority.Background)), cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Folder.Scan", ex);
                ShowFolderScanFailure(version);
                return;
            }

            if (version != folderScanVersion || cancellation.IsCancellationRequested) return;
            if (sortedItems.Count == 0)
            {
                MessageBox.Show(T("NoImagesFound"), GetAppDisplayName());
                return;
            }

            var currentPath = imagePath;
            var index = currentPath == null ? 0 : sortedItems.FindIndex(x => string.Equals(x, currentPath, StringComparison.OrdinalIgnoreCase));
            if (index < 0) index = 0;

            files.Clear();
            files.AddRange(sortedItems);
            currentIndex = index;
            fileListPopulated = false;
            PopulateFileList();

            if (currentPath == null)
            {
                ShowImage(index);
            }
            else
            {
                UpdateInfoText(currentPath);
            }
            UpdateImageNavigationVisibility();
        }

        private async void StartBackgroundFolderScan(string folder, string selectedPath)
        {
            var version = ++folderScanVersion;
            var cancellation = ReplaceCancellation(ref folderScanCancellation);
            List<string> items;
            try
            {
                items = await Task.Run(() => FolderCatalogService.Scan(
                    folder,
                    IsImageFile,
                    folderSortMode,
                    cancellation.Token,
                    null), cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Folder.BackgroundScan", ex);
                ShowFolderScanFailure(version);
                return;
            }

            if (version != folderScanVersion || cancellation.IsCancellationRequested) return;
            if (items.Count == 0)
            {
                ClearLoadedFolder();
                return;
            }

            var currentPath = imagePath;
            var reloadCurrent = reloadCurrentImageAfterFolderRefresh;
            reloadCurrentImageAfterFolderRefresh = false;
            var index = items.FindIndex(x => string.Equals(x, currentPath, StringComparison.OrdinalIgnoreCase));
            if (index < 0) index = items.FindIndex(x => string.Equals(x, selectedPath, StringComparison.OrdinalIgnoreCase));
            var selectedStillExists = index >= 0;
            if (index < 0) index = 0;

            files.Clear();
            files.AddRange(items);
            currentIndex = index;
            fileListPopulated = false;
            PopulateFileList();

            if (reloadCurrent && !string.IsNullOrEmpty(currentPath)) RemoveImageCache(currentPath);
            if (reloadCurrent || !selectedStillExists || string.IsNullOrEmpty(currentPath))
            {
                ShowImage(index);
            }
            else
            {
                UpdateInfoText(currentPath);
            }
            UpdateImageNavigationVisibility();
        }

        private void PopulateFileList()
        {
            PopulateBrowserList();
        }

        private void ClearFileList()
        {
            ClearBrowserList();
        }

        private void ClearLoadedFolder()
        {
            StopSlideshow();
            StopGifPlayback();
            gifCompleted = false;
            Interlocked.Increment(ref imageLoadVersion);
            CancelAndReplaceWithoutReturn(ref imageLoadCancellation);
            imageLoading = false;
            imageOperationMessage.Visibility = Visibility.Collapsed;
            files.Clear();
            currentIndex = -1;
            imagePath = null;
            bitmap = null;
            image.Source = null;
            image.Visibility = Visibility.Collapsed;
            ClearFileList();
            infoText.Text = T("NoImages");
            statusText.Text = T("NoImages");
            UpdateEmptyStateVisibility();
        }

        private void RefreshCurrentFolderKeepingSelection()
        {
            if (string.IsNullOrWhiteSpace(currentFolderPath)) return;
            if (!Directory.Exists(currentFolderPath))
            {
                DisposeFolderWatcher();
                ClearLoadedFolder();
                ScheduleWatcherRecovery();
                return;
            }
            StartBackgroundFolderScan(currentFolderPath, imagePath);
        }

        private void ConfigureFolderWatcher(string folder)
        {
            DisposeFolderWatcher();
            try
            {
                folderWatcher = new FileSystemWatcher(folder)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    IncludeSubdirectories = false,
                    EnableRaisingEvents = false
                };
                folderWatcher.Created += OnWatchedFolderChanged;
                folderWatcher.Deleted += OnWatchedFolderChanged;
                folderWatcher.Changed += OnWatchedFolderChanged;
                folderWatcher.Renamed += OnWatchedFolderRenamed;
                folderWatcher.Error += OnWatchedFolderError;
                folderWatcher.EnableRaisingEvents = true;
                watcherRetryAttempt = 0;
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Folder.Watcher", ex);
                DisposeFolderWatcher();
                ScheduleWatcherRecovery();
            }
        }

        private void OnWatchedFolderChanged(object sender, FileSystemEventArgs e)
        {
            if (!ReferenceEquals(sender, folderWatcher) || !IsImageFile(e.FullPath)) return;
            QueueFolderRefresh(e.ChangeType == WatcherChangeTypes.Changed ? e.FullPath : null);
        }

        private void OnWatchedFolderRenamed(object sender, RenamedEventArgs e)
        {
            if (!ReferenceEquals(sender, folderWatcher) || (!IsImageFile(e.FullPath) && !IsImageFile(e.OldFullPath))) return;
            QueueFolderRefresh();
        }

        private void OnWatchedFolderError(object sender, ErrorEventArgs e)
        {
            if (!ReferenceEquals(sender, folderWatcher) || Dispatcher.HasShutdownStarted) return;
            RongViewDiagnostics.LogException("Folder.Watcher", e.GetException());
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (windowClosed || !ReferenceEquals(sender, folderWatcher)) return;
                reloadCurrentImageAfterFolderRefresh = true;
                DisposeFolderWatcher();
                ScheduleWatcherRecovery();
            }), DispatcherPriority.Background);
        }

        private void QueueFolderRefresh()
        {
            QueueFolderRefresh(null);
        }

        private void QueueFolderRefresh(string changedPath)
        {
            if (windowClosed || Dispatcher.HasShutdownStarted) return;
            var folder = currentFolderPath;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (windowClosed || folder != currentFolderPath) return;
                if (!string.IsNullOrEmpty(changedPath) && string.Equals(changedPath, imagePath, StringComparison.OrdinalIgnoreCase))
                {
                    reloadCurrentImageAfterFolderRefresh = true;
                }
                folderRefreshTimer.Stop();
                folderRefreshTimer.Start();
            }), DispatcherPriority.Background);
        }

        private void DisposeFolderWatcher()
        {
            watcherRetryTimer.Stop();
            folderRefreshTimer.Stop();
            if (folderWatcher == null) return;
            try
            {
                folderWatcher.EnableRaisingEvents = false;
                folderWatcher.Dispose();
            }
            catch { }
            folderWatcher = null;
        }

        private async void ShowImage(int index)
        {
            if (files.Count == 0 || index < 0 || index >= files.Count) return;
            var path = files[index];
            if (index != currentIndex)
            {
                if (index == RelativeBrowseIndex(1)) browseDirection = 1;
                else if (index == RelativeBrowseIndex(-1)) browseDirection = -1;
            }
            // Promote the already-running next-frame decode instead of cancelling and restarting it.
            var prefetched = preloadCancellation != null && !preloadCancellation.IsCancellationRequested &&
                string.Equals(path, preloadingPath, StringComparison.OrdinalIgnoreCase) ? preloadingTask : null;
            var prefetchedLength = preloadingFileLength;
            var prefetchedWriteUtc = preloadingLastWriteUtc;
            var loadVersion = Interlocked.Increment(ref imageLoadVersion);
            StopGifPlayback();
            gifCompleted = false;
            Interlocked.Increment(ref preloadVersion);
            var cancellation = ReplaceCancellation(ref imageLoadCancellation);
            if (prefetched == null) CancelAndReplaceWithoutReturn(ref preloadCancellation);
            currentIndex = index;
            imagePath = path;
            imageLoading = true;
            bitmap = null;
            // Keep only the rendered surface. All image commands still require a loaded bitmap.
            // Do not reset its geometry until the replacement is ready in this dispatcher turn.
            emptyState.Visibility = Visibility.Collapsed;
            imageOperationMessage.Visibility = Visibility.Collapsed;
            ShowDelayedImageLoading(path, loadVersion, cancellation.Token);
            bitmapIsFullResolution = false;
            UpdateCommandStates();
            Title = GetAppDisplayName() + "  |  " + Path.GetFileName(path);
            originalPixelWidth = originalPixelHeight = 0;
            statusFileLength = 0;
            statusText.Text = "";
            UpdateStatusText();
            UpdateImageNavigationVisibility();
            try
            {
                SyncBrowserSelection(true);
                // File metadata and cache validation share the same failure boundary as decoding.
                var fileInfo = new FileInfo(path);
                var length = fileInfo.Length;
                infoText.Text = string.Format("{0} / {1}\n...\n{2}", index + 1, files.Count, FormatBytes(length));
                var initialDecodeSize = GetInitialDecodeSize(path);
                ImageCacheEntry cached;
                if (TryGetCachedBitmap(path, out cached))
                {
                    bitmap = cached.Bitmap;
                    bitmapIsFullResolution = cached.IsFullResolution;
                    originalPixelWidth = cached.OriginalWidth;
                    originalPixelHeight = cached.OriginalHeight;
                }
                else
                {
                    ImageDecodeResult decoded;
                    if (prefetched != null && prefetchedLength == length && prefetchedWriteUtc == fileInfo.LastWriteTimeUtc &&
                        !prefetched.IsCanceled && !prefetched.IsFaulted)
                        decoded = await prefetched;
                    else decoded = await ImageProcessingService.DecodeResultAsync(path, initialDecodeSize, cancellation.Token, upscaleSvg: true);
                    if (loadVersion != imageLoadVersion || cancellation.IsCancellationRequested) return;
                    bitmap = decoded.Bitmap;
                    bitmapIsFullResolution = decoded.IsFullResolution;
                    originalPixelWidth = decoded.OriginalWidth;
                    originalPixelHeight = decoded.OriginalHeight;
                    AddBitmapToCache(path, bitmap, bitmapIsFullResolution, fileInfo, originalPixelWidth, originalPixelHeight);
                }
                var horizontalOffset = viewer.HorizontalOffset;
                var verticalOffset = viewer.VerticalOffset;
                if (!retainNavigationView) fitToWindow = true;
                rotate.Angle = 0;
                mirrorHorizontal = false;
                mirror.ScaleX = 1;
                if (!retainNavigationView) translate.X = translate.Y = 0;
                SetDisplayedBitmap(bitmap);
                UpdateMirrorButtonState();
                UpdateInfoText(path, length);
                if (retainNavigationView) RestoreNavigationView(horizontalOffset, verticalOffset);
                else ApplyDefaultViewAfterImageLoaded();
                RecordBrowserLocation();
                ScheduleDeferredImageWork(path, length, loadVersion);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (loadVersion == imageLoadVersion) ShowImageLoadFailure(path, ex);
            }
        }

        private async void ScheduleDeferredImageWork(string path, long fileLength, int loadVersion)
        {
            StartGifPlayback();
            PreloadAdjacentImages();
            // Metadata is not needed to play a sequence; wait until navigation settles.
            try { await Task.Delay(180, imageLoadCancellation.Token); }
            catch (OperationCanceledException) { return; }
            if (loadVersion != imageLoadVersion || !string.Equals(imagePath, path, StringComparison.OrdinalIgnoreCase)) return;
            BeginLoadOriginalImageSize(path, fileLength);
        }

        private void ApplyDefaultViewAfterImageLoaded()
        {
            var loadVersion = imageLoadVersion;
            if (openImageOnlyOnOpen && !imageOnlyMode)
            {
                ToggleImageOnlyMode();
                return;
            }

            if (imageOnlyMode)
            {
                FitImageOnlyWindow();
            }
            else if (defaultZoomMode == "Actual")
            {
                ActualSize();
            }
            else
            {
                FitImage();
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (loadVersion != imageLoadVersion || bitmap == null || imageLoading || retainNavigationView) return;
                if (imageOnlyMode)
                {
                    FitImageOnlyWindow();
                }
                else if (fitToWindow)
                {
                    FitImage();
                }
            }), DispatcherPriority.Loaded);
        }

        private void SetDisplayedBitmap(BitmapSource source)
        {
            imageLoading = false;
            imageOperationMessage.Visibility = Visibility.Collapsed;
            // A resolution upgrade changes layout fidelity, not the animation position.
            if (gifCancellation == null || image.Source == null) image.Source = source;
            image.Visibility = Visibility.Visible;
            image.Opacity = 1.0;
            imageHost.Visibility = Visibility.Visible;
            imageHost.Opacity = 1.0;
            UpdateEmptyStateVisibility();
            image.InvalidateMeasure();
            image.InvalidateVisual();
            imageHost.InvalidateMeasure();
        }

        private void UpdateEmptyStateVisibility()
        {
            ApplyBackgroundMode();
            UpdateStatusText();
            var show = bitmap == null && !imageLoading && imageOperationMessage.Visibility != Visibility.Visible && !imageOnlyMode;
            emptyState.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                imageHost.Width = Math.Max(viewer.ViewportWidth > 0 ? viewer.ViewportWidth : viewer.ActualWidth, 1);
                imageHost.Height = Math.Max(viewer.ViewportHeight > 0 ? viewer.ViewportHeight : viewer.ActualHeight, 1);
            }
            UpdateImageNavigationVisibility();
        }

        private void UpdateInfoText(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { UpdateInfoText(path, new FileInfo(path).Length); }
            catch (IOException ex) { RongViewDiagnostics.LogException("Image.Info", ex); }
            catch (UnauthorizedAccessException ex) { RongViewDiagnostics.LogException("Image.Info", ex); }
        }

        private void UpdateInfoText(string path, long fileLength)
        {
            UpdateInfoText(path, fileLength, null);
        }

        private void UpdateInfoText(string path, long fileLength, IEnumerable<string> metadataLines)
        {
            statusFileLength = fileLength;
            UpdateStatusText();
            var lines = new List<string>
            {
                string.Format("{0} / {1}", currentIndex + 1, files.Count),
                Path.GetFileName(path),
                string.Format("{0} x {1}px", originalPixelWidth, originalPixelHeight)
            };

            var extension = Path.GetExtension(path);
            var format = string.IsNullOrWhiteSpace(extension) ? "" : extension.TrimStart('.').ToUpperInvariant();
            lines.Add(string.IsNullOrEmpty(format) ? FormatBytes(fileLength) : format + " · " + FormatBytes(fileLength));

            try
            {
                var modified = File.GetLastWriteTime(path);
                lines.Add(modified.ToString("yyyy-MM-dd HH:mm"));
            }
            catch
            {
            }

            if (metadataLines != null)
            {
                foreach (var line in metadataLines)
                {
                    if (!string.IsNullOrWhiteSpace(line)) lines.Add(line);
                }
            }

            infoText.Text = string.Join("\n", lines);
        }

        private void BeginLoadOriginalImageSize(string path, long fileLength)
        {
            var version = imageLoadVersion;
            var extension = Path.GetExtension(path);
            if (string.Equals(extension, SvgImageDecoder.Extension, StringComparison.OrdinalIgnoreCase)) return;
            if (string.Equals(extension, ".psd", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(extension, ".psb", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    PsdDecoder.ReadDimensions(path, out originalPixelWidth, out originalPixelHeight);
                }
                catch
                {
                    return;
                }
                UpdateInfoText(path, fileLength);
                return;
            }

            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                int width = originalPixelWidth;
                int height = originalPixelHeight;
                List<string> metadataLines = null;
                try
                {
                    using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                        var frame = decoder.Frames[0];
                        width = frame.PixelWidth;
                        height = frame.PixelHeight;
                        metadataLines = ReadImageMetadataLines(frame);
                        if (decoder.Frames.Count > 1) metadataLines.Insert(0, string.Equals(Path.GetExtension(path), ".gif", StringComparison.OrdinalIgnoreCase)
                            ? "GIF · " + decoder.Frames.Count + UX(" 帧（动画预览）", " frames (animated preview)")
                            : UX("包含 ", "Contains ") + decoder.Frames.Count + UX(" 页；当前仅显示第一页", " pages; showing the first only"));
                    }
                    ushort orientation;
                    if (TryReadExifOrientation(path, out orientation) && orientation >= 5 && orientation <= 8)
                    {
                        var swapped = width;
                        width = height;
                        height = swapped;
                    }
                }
                catch (Exception ex)
                {
                    RongViewDiagnostics.LogException("Image.Metadata", ex);
                    return;
                }

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (version != imageLoadVersion || imageLoading || !string.Equals(imagePath, path, StringComparison.OrdinalIgnoreCase)) return;
                    originalPixelWidth = width;
                    originalPixelHeight = height;
                    UpdateInfoText(path, fileLength, metadataLines);
                }), DispatcherPriority.Background);
            });
        }

        private List<string> ReadImageMetadataLines(BitmapFrame frame)
        {
            var lines = new List<string>();
            try
            {
                var metadata = frame.Metadata as BitmapMetadata;
                if (metadata == null) return lines;

                var camera = string.Join(" ", new[] { metadata.CameraManufacturer, metadata.CameraModel }
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Select(value => value.Trim())
                    .ToArray());
                if (!string.IsNullOrWhiteSpace(camera)) lines.Add(camera);

                if (!string.IsNullOrWhiteSpace(metadata.DateTaken)) lines.Add(metadata.DateTaken.Trim());
            }
            catch
            {
            }
            return lines;
        }

        private void FitImage()
        {
            if (bitmap == null) return;

            retainNavigationView = false;
            viewChangeVersion++;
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

        private async void ActualSize()
        {
            if (bitmap == null) return;
            retainNavigationView = true;
            fitToWindow = false;
            var revision = ++viewChangeVersion;
            if (!await EnsureFullResolutionBitmapAsync()) return;
            if (revision != viewChangeVersion) return;
            fitToWindow = false;
            zoom = 1.0;
            translate.X = 0;
            translate.Y = 0;
            RefreshTransform();
            if (imageOnlyMode)
            {
                ResizeImageOnlyWindow(false);
            }
            else
            {
                CenterImage();
            }
        }

        private async Task<bool> EnsureFullResolutionBitmapAsync()
        {
            if (bitmap == null || string.IsNullOrEmpty(imagePath) || !File.Exists(imagePath)) return false;
            if (bitmapIsFullResolution && originalPixelWidth > 0 && originalPixelHeight > 0 &&
                bitmap.PixelWidth >= originalPixelWidth && bitmap.PixelHeight >= originalPixelHeight)
            {
                return true;
            }

            var path = imagePath;
            var version = imageLoadVersion;
            var cancellationToken = imageLoadCancellation.Token;
            statusText.Text = T("LoadingFullImage");
            try
            {
                var fileInfo = new FileInfo(path);
                var loaded = await ImageProcessingService.DecodeAsync(path, 0, cancellationToken);
                if (version != imageLoadVersion || !string.Equals(path, imagePath, StringComparison.OrdinalIgnoreCase)) return false;
                // Layout uses original dimensions, so upgrading preview pixels never changes zoom.
                bitmap = loaded;
                bitmapIsFullResolution = true;
                SetDisplayedBitmap(bitmap);
                originalPixelWidth = bitmap.PixelWidth;
                originalPixelHeight = bitmap.PixelHeight;
                Volatile.Write(ref gifRenderDimension, Math.Max(bitmap.PixelWidth, bitmap.PixelHeight));
                AddBitmapToCache(path, loaded, true, fileInfo);
                UpdateInfoText(path);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Image.FullResolution", ex);
                MessageBox.Show(FormatImageOpenError(path, ex), GetAppDisplayName());
                return false;
            }
        }

        private int resolutionUpgradeVersion = -1;

        private async void UpgradePreviewIfNeeded()
        {
            if (bitmap == null || bitmapIsFullResolution || resolutionUpgradeVersion == imageLoadVersion) return;
            var presentation = PresentationSource.FromVisual(this);
            var density = presentation != null && presentation.CompositionTarget != null
                ? Math.Max(presentation.CompositionTarget.TransformToDevice.M11, presentation.CompositionTarget.TransformToDevice.M22) : 1.0;
            if (GetNaturalImageWidth() * zoom * density <= bitmap.PixelWidth &&
                GetNaturalImageHeight() * zoom * density <= bitmap.PixelHeight) return;
            var version = imageLoadVersion;
            resolutionUpgradeVersion = version;
            try
            {
                if (await EnsureFullResolutionBitmapAsync()) RefreshTransform();
            }
            finally
            {
                if (resolutionUpgradeVersion == version) resolutionUpgradeVersion = -1;
            }
        }

        private void SetZoom(double value)
        {
            ZoomAt(value, new Point(viewer.ActualWidth / 2, viewer.ActualHeight / 2));
        }

        private void ZoomAt(double value, Point anchor)
        {
            if (bitmap == null) return;
            retainNavigationView = true;
            viewChangeVersion++;
            viewer.UpdateLayout();
            var local = viewer.TranslatePoint(anchor, image);
            var fraction = new Point(local.X / Math.Max(1, image.ActualWidth), local.Y / Math.Max(1, image.ActualHeight));
            fitToWindow = false;
            zoom = Math.Max(0.05, Math.Min(value, 12.0));
            RefreshTransform();
            if (imageOnlyMode)
            {
                ResizeImageOnlyWindow(false);
            }
            else
            {
                viewer.UpdateLayout();
                var target = new Point(fraction.X * image.ActualWidth, fraction.Y * image.ActualHeight);
                var after = image.TranslatePoint(target, viewer);
                // Measure the translation basis so rotated/mirrored images use the same viewport anchor.
                translate.X += 1;
                var basisX = image.TranslatePoint(target, viewer) - after;
                translate.X -= 1;
                translate.Y += 1;
                var basisY = image.TranslatePoint(target, viewer) - after;
                translate.Y -= 1;
                var basis = new Matrix(basisX.X, basisX.Y, basisY.X, basisY.Y, 0, 0);
                if (basis.HasInverse)
                {
                    basis.Invert();
                    var correction = basis.Transform(anchor - after);
                    translate.X += correction.X;
                    translate.Y += correction.Y;
                }
            }
            UpgradePreviewIfNeeded();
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
            UpdateStatusText();
        }

        private void UpdateStatusText()
        {
            var loaded = bitmap != null && !imageLoading;
            zoomLabel.Text = loaded ? string.Format("{0}%", Math.Round(zoom * 100)) : "—";
            statusIndex.Text = BrowsePositionLabel();
            statusIndex.Visibility = statusIndex.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            statusFile.Text = string.IsNullOrEmpty(imagePath) ? T("Ready") : Path.GetFileName(imagePath);
            statusFile.ToolTip = imagePath;
            var details = new List<string>();
            if (loaded && originalPixelWidth > 0) details.Add(originalPixelWidth + " × " + originalPixelHeight);
            if (loaded && !string.IsNullOrEmpty(imagePath)) details.Add(Path.GetExtension(imagePath).TrimStart('.').ToUpperInvariant());
            if (loaded && statusFileLength > 0) details.Add(FormatBytes(statusFileLength));
            statusDetails.Text = string.Join("  ·  ", details);
            if (resetPreviewButton != null)
            {
                resetPreviewButton.Content = ResetPreviewLabel();
                resetPreviewButton.ToolTip = InteractionText("旋转和镜像只影响预览，保存后才会写入文件。点击还原。", "Rotation and mirroring affect the preview until saved. Click to reset.", "旋轉和鏡像只影響預覽，儲存後才會寫入檔案。點擊還原。");
                resetPreviewButton.Visibility = loaded && HasPreviewTransform ? Visibility.Visible : Visibility.Collapsed;
            }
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
            return bitmap == null ? 1 : Math.Max(originalPixelWidth > 0 ? originalPixelWidth : bitmap.PixelWidth, 1);
        }

        private double GetNaturalImageHeight()
        {
            return bitmap == null ? 1 : Math.Max(originalPixelHeight > 0 ? originalPixelHeight : bitmap.PixelHeight, 1);
        }

        private void CenterImage()
        {
            var version = imageLoadVersion;
            var revision = viewChangeVersion;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (version != imageLoadVersion || revision != viewChangeVersion || imageLoading) return;
                viewer.UpdateLayout();
                viewer.ScrollToHorizontalOffset(Math.Max(0, (viewer.ExtentWidth - viewer.ViewportWidth) / 2));
                viewer.ScrollToVerticalOffset(Math.Max(0, (viewer.ExtentHeight - viewer.ViewportHeight) / 2));
            }), DispatcherPriority.Background);
        }

        private void RotateLeft()
        {
            if (!CanUseDisplayedImage) return;
            rotate.Angle = (rotate.Angle - 90) % 360;
            if (imageOnlyMode) FitImageOnlyWindow(); else RefreshTransform();
        }

        private void RotateRight()
        {
            if (!CanUseDisplayedImage) return;
            rotate.Angle = (rotate.Angle + 90) % 360;
            if (imageOnlyMode) FitImageOnlyWindow(); else RefreshTransform();
        }

        private void ToggleMirror()
        {
            if (!CanUseDisplayedImage) return;
            if (bitmap == null) return;
            mirrorHorizontal = !mirrorHorizontal;
            mirror.ScaleX = mirrorHorizontal ? -1 : 1;
            UpdateMirrorButtonState();
            if (imageOnlyMode) FitImageOnlyWindow(); else RefreshTransform();
        }

        private void UpdateMirrorButtonState()
        {
            UpdateCommandStates();
        }

        private void PreviousImage()
        {
            ShowImage(RelativeBrowseIndex(-1));
        }

        private void NextImage()
        {
            ShowImage(RelativeBrowseIndex(1));
        }

        private void ToggleSlideshow()
        {
            if (!slideshow && IsVisible && WindowState != WindowState.Minimized && NavigationCount > 1 && !searchPending && CanUseDisplayedImage)
            {
                slideshow = true;
                statusText.Text = T("SlideshowRunning");
                slideshowButton.ToolTip = UX("停止幻灯片", "Stop slideshow");
                slideshowButton.Opacity = 0.55;
                UpdateCommandStates();
                slideTimer.Start();
            }
            else
            {
                StopSlideshow();
                RefreshTransform();
            }
        }

        private async void SaveCurrent()
        {
            if (string.IsNullOrEmpty(imagePath) || !CanUseDisplayedImage) return;
            var path = imagePath;
            var version = imageLoadVersion;
            var angle = rotate.Angle;
            var mirrored = mirrorHorizontal;
            imageSaveInProgress = true; UpdateCommandStates();
            statusText.Text = T("SavingImage");
            try
            {
                var changed = await ImageProcessingService.SaveDocumentAsync(path, path, angle, mirrored, false, appLifetimeCancellation.Token);
                if (changed) RemoveImageCache(path);
                if (version == imageLoadVersion && string.Equals(path, imagePath, StringComparison.OrdinalIgnoreCase))
                {
                    if (changed) ShowImage(currentIndex);
                    statusText.Text = changed ? string.Format(T("SaveOverwritten"), Path.GetFileName(path)) : UX("没有修改，原文件保持不变。", "No changes; the original file was not rewritten.");
                }
            }
            catch (MultiFrameExportException)
            {
                MessageBox.Show(UX("多帧/多页原文件已保护。请使用另存为导出副本。", "The multi-frame/page original is protected. Use Save As to export a copy."), GetAppDisplayName());
            }
            catch (NotSupportedException)
            {
                MessageBox.Show(T("UnsupportedSave"), GetAppDisplayName());
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Image.Save", ex);
                MessageBox.Show(T("SaveFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { imageSaveInProgress = false; UpdateCommandStates(); }
        }

        private async void SaveAs()
        {
            if (!CanUseDisplayedImage) return;
            var sourcePath = imagePath;
            var angle = rotate.Angle;
            var mirrored = mirrorHorizontal;
            var version = imageLoadVersion;

            var dialog = new Forms.SaveFileDialog
            {
                Title = T("SaveDialogTitle"),
                FileName = string.IsNullOrEmpty(imagePath)
                    ? "image"
                    : Path.GetFileNameWithoutExtension(imagePath),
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

            imageSaveInProgress = true; UpdateCommandStates();
            statusText.Text = T("SavingImage");
            try
            {
                var exportFrame = false;
                try
                {
                    await ImageProcessingService.SaveDocumentAsync(sourcePath, dialog.FileName, angle, mirrored, false, appLifetimeCancellation.Token);
                }
                catch (MultiFrameExportException)
                {
                    if (ImageProcessingService.SamePath(sourcePath, dialog.FileName)) throw;
                    if (MessageBox.Show(UX("仅导出第一帧/页？其他帧/页不会包含在副本中，原文件保持不变。", "Export only the first frame/page? Other frames/pages will not be included in this copy. The original stays unchanged."), GetAppDisplayName(), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    exportFrame = true;
                }
                if (exportFrame) await ImageProcessingService.SaveDocumentAsync(sourcePath, dialog.FileName, angle, mirrored, true, appLifetimeCancellation.Token);
                RemoveImageCache(dialog.FileName);
                if (version == imageLoadVersion)
                {
                    if (ImageProcessingService.SamePath(sourcePath, dialog.FileName)) ShowImage(currentIndex);
                    statusText.Text = T("SavedAs") + Path.GetFileName(dialog.FileName);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Image.SaveAs", ex);
                MessageBox.Show(T("SaveAsFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { imageSaveInProgress = false; UpdateCommandStates(); }
        }

        private async void PrintCurrentImage()
        {
            if (!CanUseDisplayedImage || string.IsNullOrEmpty(imagePath)) return;

            try
            {
                if (Drawing.Printing.PrinterSettings.InstalledPrinters.Count == 0)
                {
                    MessageBox.Show(T("NoPrinters"), GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Image.Print.PrinterDetection", ex);
            }

            var printDialog = new PrintDialog();
            bool? accepted;
            try
            {
                accepted = printDialog.ShowDialog();
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Image.Print.Dialog", ex);
                MessageBox.Show(T("PrintFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (accepted != true) return;

            var path = imagePath;
            var angle = rotate.Angle;
            var mirrored = mirrorHorizontal;
            var version = imageLoadVersion;
            statusText.Text = T("PrintingImage");

            try
            {
                var source = await ImageProcessingService.LoadForOutputAsync(path, angle, mirrored, appLifetimeCancellation.Token);
                if (source == null || version != imageLoadVersion || !string.Equals(path, imagePath, StringComparison.OrdinalIgnoreCase)) return;
                if (source.CanFreeze) source.Freeze();

                var printable = CreatePrintableVisual(source, printDialog.PrintableAreaWidth, printDialog.PrintableAreaHeight);
                printDialog.PrintVisual(printable, Path.GetFileName(path));
                statusText.Text = T("PrintSubmitted");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Image.Print", ex);
                statusText.Text = T("PrintFailed");
                MessageBox.Show(T("PrintFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private FrameworkElement CreatePrintableVisual(BitmapSource source, double printableWidth, double printableHeight)
        {
            if (source == null) throw new ArgumentNullException("source");
            if (double.IsNaN(printableWidth) || double.IsInfinity(printableWidth) || printableWidth <= 0) printableWidth = 1;
            if (double.IsNaN(printableHeight) || double.IsInfinity(printableHeight) || printableHeight <= 0) printableHeight = 1;

            var page = new Grid
            {
                Width = printableWidth,
                Height = printableHeight,
                Background = Brushes.White,
                UseLayoutRounding = true
            };
            page.Children.Add(new System.Windows.Controls.Image
            {
                Source = source,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
            page.Measure(new Size(printableWidth, printableHeight));
            page.Arrange(new Rect(0, 0, printableWidth, printableHeight));
            page.UpdateLayout();
            return page;
        }

        private void ShowResizeImageWindow()
        {
            if (!CanUseDisplayedImage) return;

            var sourcePath = imagePath;
            var sourceAngle = rotate.Angle;
            var sourceMirrored = mirrorHorizontal;
            var originalWidth = Math.Max(1, originalPixelWidth > 0 ? originalPixelWidth : bitmap.PixelWidth);
            var originalHeight = Math.Max(1, originalPixelHeight > 0 ? originalPixelHeight : bitmap.PixelHeight);
            if (((int)Math.Abs(sourceAngle) % 180) == 90)
            {
                var swapped = originalWidth;
                originalWidth = originalHeight;
                originalHeight = swapped;
            }

            var dialog = new Window
            {
                Title = T("ResizeImageTitle"),
                Owner = this,
                Width = 420,
                Height = 430,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = ThemeBrush("Window")
            };
            dialog.SourceInitialized += (s, e) => ApplyWindowChrome(dialog);
            ApplySettingsControlStyles(dialog);

            var dialogRoot = new DockPanel();
            dialog.Content = dialogRoot;

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            var actionsFooter = new Border
            {
                Tag = "SettingsFooter",
                Background = ThemeBrush("SurfaceAlt"),
                BorderBrush = ThemeBrush("Border"),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(18, 12, 18, 16),
                Child = actions
            };
            DockPanel.SetDock(actionsFooter, Dock.Bottom);
            dialogRoot.Children.Add(actionsFooter);

            var root = new StackPanel { Margin = new Thickness(18) };
            dialogRoot.Children.Add(root);

            var title = new TextBlock
            {
                Text = T("ResizeImageTitle"),
                Foreground = ThemeBrush("Text"),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Tag = "SectionText",
                Margin = new Thickness(0, 0, 0, 14)
            };
            root.Children.Add(title);

            var sizeGroup = AddSettingsGroup(root, T("ResizeSize"));
            var unitBox = AddSettingsCombo(sizeGroup, T("ResizeUnit"), new[] { T("ResizePixels"), T("ResizePercent") });
            unitBox.SelectedIndex = 0;

            var sizeGrid = new Grid { Margin = new Thickness(0, 2, 0, 8) };
            sizeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sizeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            sizeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sizeGroup.Children.Add(sizeGrid);

            var widthBox = CreateResizeTextBox(originalWidth.ToString());
            var heightBox = CreateResizeTextBox(originalHeight.ToString());
            AddResizeLabeledInput(sizeGrid, T("ResizeWidth"), widthBox, 0);
            AddResizeLabeledInput(sizeGrid, T("ResizeHeight"), heightBox, 2);

            var keepAspectBox = AddSettingsCheckBox(sizeGroup, T("ResizeKeepAspect"), true);

            var outputText = new TextBlock
            {
                Foreground = ThemeBrush("MutedText"),
                FontFamily = new FontFamily("Segoe UI"),
                Tag = "MutedText",
                Margin = new Thickness(0, 6, 0, 8)
            };
            sizeGroup.Children.Add(outputText);

            var exportGroup = AddSettingsGroup(root, T("ResizeFileType"));
            var typeBox = AddSettingsCombo(exportGroup, T("ResizeFileType"), new[] { "PNG", "JPEG", "BMP", "GIF", "TIFF" });
            typeBox.SelectedIndex = GetDefaultResizeFormatIndex();

            var qualityLabel = new TextBlock
            {
                Text = T("ResizeQuality"),
                Foreground = ThemeBrush("Text"),
                FontFamily = new FontFamily("Segoe UI"),
                Margin = new Thickness(0, 6, 0, 4)
            };
            exportGroup.Children.Add(qualityLabel);

            var qualityRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            qualityRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            qualityRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
            exportGroup.Children.Add(qualityRow);

            var qualitySlider = new Slider
            {
                Minimum = 1,
                Maximum = 100,
                Value = 95,
                TickFrequency = 1,
                IsSnapToTickEnabled = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            Grid.SetColumn(qualitySlider, 0);
            qualityRow.Children.Add(qualitySlider);

            var qualityBox = CreateResizeTextBox("95");
            Grid.SetColumn(qualityBox, 1);
            qualityRow.Children.Add(qualityBox);

            var updating = false;
            Action updateOutputText = () =>
            {
                int targetWidth;
                int targetHeight;
                if (TryGetResizeDimensions(widthBox.Text, heightBox.Text, unitBox.SelectedIndex == 1, originalWidth, originalHeight, out targetWidth, out targetHeight))
                {
                    outputText.Text = string.Format("{0}: {1} x {2}", T("ResizeOutputDimensions"), targetWidth, targetHeight);
                }
                else
                {
                    outputText.Text = string.Format("{0}: -", T("ResizeOutputDimensions"));
                }
            };

            Action<TextBox, TextBox> syncAspect = (changedBox, otherBox) =>
            {
                if (updating || keepAspectBox.IsChecked != true) return;
                double value;
                if (!double.TryParse(changedBox.Text, out value) || value <= 0) return;

                updating = true;
                if (unitBox.SelectedIndex == 1)
                {
                    otherBox.Text = FormatResizeNumber(value);
                }
                else if (changedBox == widthBox)
                {
                    otherBox.Text = Math.Max(1, (int)Math.Round(value * originalHeight / originalWidth)).ToString();
                }
                else
                {
                    otherBox.Text = Math.Max(1, (int)Math.Round(value * originalWidth / originalHeight)).ToString();
                }
                updating = false;
                updateOutputText();
            };

            widthBox.TextChanged += (s, e) =>
            {
                syncAspect(widthBox, heightBox);
                updateOutputText();
            };
            heightBox.TextChanged += (s, e) =>
            {
                syncAspect(heightBox, widthBox);
                updateOutputText();
            };
            keepAspectBox.Checked += (s, e) => syncAspect(widthBox, heightBox);
            unitBox.SelectionChanged += (s, e) =>
            {
                if (updating) return;
                updating = true;
                if (unitBox.SelectedIndex == 1)
                {
                    widthBox.Text = "100";
                    heightBox.Text = "100";
                }
                else
                {
                    widthBox.Text = originalWidth.ToString();
                    heightBox.Text = originalHeight.ToString();
                }
                updating = false;
                updateOutputText();
            };

            qualitySlider.ValueChanged += (s, e) =>
            {
                if (updating) return;
                updating = true;
                qualityBox.Text = ((int)Math.Round(qualitySlider.Value)).ToString();
                updating = false;
            };
            qualityBox.TextChanged += (s, e) =>
            {
                int value;
                if (updating || !int.TryParse(qualityBox.Text, out value)) return;
                updating = true;
                qualitySlider.Value = Math.Max(1, Math.Min(100, value));
                updating = false;
            };

            Action updateQualityEnabled = () =>
            {
                var isQualityFormat = GetSelectedResizeFormat(typeBox) == "JPEG";
                qualitySlider.IsEnabled = isQualityFormat;
                qualityBox.IsEnabled = isQualityFormat;
                qualityLabel.Opacity = isQualityFormat ? 1.0 : 0.55;
            };
            typeBox.SelectionChanged += (s, e) => updateQualityEnabled();

            var cancelButton = CreateSettingsButton(T("Cancel"));
            cancelButton.Click += (s, e) => dialog.Close();
            actions.Children.Add(cancelButton);

            var saveButton = CreateSettingsButton(T("ResizeSave"));
            saveButton.Margin = new Thickness(8, 0, 0, 0);
            saveButton.Click += async (s, e) =>
            {
                int targetWidth;
                int targetHeight;
                if (!TryGetResizeDimensions(widthBox.Text, heightBox.Text, unitBox.SelectedIndex == 1, originalWidth, originalHeight, out targetWidth, out targetHeight))
                {
                    MessageBox.Show(T("ResizeInvalidSize"), GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                int quality;
                if (!int.TryParse(qualityBox.Text, out quality) || quality < 1 || quality > 100)
                {
                    MessageBox.Show(T("ResizeInvalidQuality"), GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var format = GetSelectedResizeFormat(typeBox);
                var outputPath = ChooseResizeOutputPath(format, sourcePath);
                if (string.IsNullOrEmpty(outputPath)) return;

                saveButton.IsEnabled = false;
                statusText.Text = T("ResizingImage");
                try
                {
                    if (await Task.Run(() => ImageProcessingService.ReadFrameCount(sourcePath)) > 1)
                    {
                        if (ImageProcessingService.SamePath(sourcePath, outputPath)) throw new MultiFrameExportException();
                        if (MessageBox.Show(UX("仅调整并导出第一帧/页？原文件保持不变。", "Resize and export the first frame/page only? The original stays unchanged."), GetAppDisplayName(), MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                    }
                    var source = await ImageProcessingService.LoadForOutputAsync(sourcePath, sourceAngle, sourceMirrored, appLifetimeCancellation.Token);
                    var resized = await ImageProcessingService.ResizeAsync(source, targetWidth, targetHeight, appLifetimeCancellation.Token);
                    await ImageProcessingService.SaveAsync(outputPath, resized, format, quality, appLifetimeCancellation.Token, sourcePath);
                    RemoveImageCache(outputPath);
                    if (string.Equals(outputPath, imagePath, StringComparison.OrdinalIgnoreCase))
                    {
                        RemoveImageCache(imagePath);
                        ShowImage(currentIndex);
                    }
                    statusText.Text = T("ResizeSaved") + Path.GetFileName(outputPath);
                    dialog.Close();
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    RongViewDiagnostics.LogException("Image.Resize", ex);
                    MessageBox.Show(T("SaveAsFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally
                {
                    saveButton.IsEnabled = true;
                }
            };
            actions.Children.Add(saveButton);

            updateOutputText();
            updateQualityEnabled();
            dialog.ShowDialog();
        }

        private TextBox CreateResizeTextBox(string value)
        {
            return new TextBox
            {
                Text = value,
                Height = 28,
                FontFamily = new FontFamily("Segoe UI"),
                Style = CreateSettingsTextBoxStyle(),
                Foreground = ThemeBrush("Text"),
                Background = ThemeBrush("Input"),
                BorderBrush = ThemeBrush("ButtonBorder"),
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            };
        }

        private void AddResizeLabeledInput(Grid parent, string label, TextBox input, int column)
        {
            var panel = new StackPanel();
            Grid.SetColumn(panel, column);
            parent.Children.Add(panel);

            panel.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = ThemeBrush("Text"),
                FontFamily = new FontFamily("Segoe UI"),
                Margin = new Thickness(0, 0, 0, 4)
            });
            panel.Children.Add(input);
        }

        private int GetDefaultResizeFormatIndex()
        {
            if (string.IsNullOrEmpty(imagePath)) return 0;
            var extension = Path.GetExtension(imagePath).ToLowerInvariant();
            if (extension == ".jpg" || extension == ".jpeg" || extension == ".jpe" || extension == ".jfif") return 1;
            if (extension == ".bmp" || extension == ".dib") return 2;
            if (extension == ".gif") return 3;
            if (extension == ".tif" || extension == ".tiff") return 4;
            return 0;
        }

        private bool TryGetResizeDimensions(string widthText, string heightText, bool percentMode, int originalWidth, int originalHeight, out int width, out int height)
        {
            width = 0;
            height = 0;
            double widthValue;
            double heightValue;
            if (!double.TryParse(widthText, out widthValue) || !double.TryParse(heightText, out heightValue)) return false;
            if (widthValue <= 0 || heightValue <= 0) return false;

            if (percentMode)
            {
                width = (int)Math.Round(originalWidth * widthValue / 100d);
                height = (int)Math.Round(originalHeight * heightValue / 100d);
            }
            else
            {
                width = (int)Math.Round(widthValue);
                height = (int)Math.Round(heightValue);
            }

            width = Math.Max(1, Math.Min(50000, width));
            height = Math.Max(1, Math.Min(50000, height));
            if ((long)width * height > 250000000L) return false;
            return true;
        }

        private string FormatResizeNumber(double value)
        {
            return Math.Abs(value - Math.Round(value)) < 0.001
                ? ((int)Math.Round(value)).ToString()
                : value.ToString("0.##");
        }

        private string GetSelectedResizeFormat(ComboBox typeBox)
        {
            var selected = typeBox.SelectedItem as string;
            return string.IsNullOrEmpty(selected) ? "PNG" : selected;
        }

        private string ChooseResizeOutputPath(string format, string sourcePath)
        {
            var extension = GetExtensionForResizeFormat(format);
            var baseName = string.IsNullOrEmpty(sourcePath) ? "image" : Path.GetFileNameWithoutExtension(sourcePath);
            var dialog = new Forms.SaveFileDialog
            {
                Title = T("SaveDialogTitle"),
                FileName = baseName + "-resized" + extension,
                Filter = GetSaveFilterForResizeFormat(format),
                FilterIndex = 1
            };

            if (!string.IsNullOrEmpty(sourcePath))
            {
                var directory = Path.GetDirectoryName(sourcePath);
                if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory)) dialog.InitialDirectory = directory;
            }

            return dialog.ShowDialog() == Forms.DialogResult.OK ? dialog.FileName : null;
        }

        private string GetExtensionForResizeFormat(string format)
        {
            switch (format)
            {
                case "JPEG":
                    return ".jpg";
                case "BMP":
                    return ".bmp";
                case "GIF":
                    return ".gif";
                case "TIFF":
                    return ".tif";
                default:
                    return ".png";
            }
        }

        private string GetSaveFilterForResizeFormat(string format)
        {
            switch (format)
            {
                case "JPEG":
                    return "JPEG image|*.jpg";
                case "BMP":
                    return "Bitmap image|*.bmp";
                case "GIF":
                    return "GIF image|*.gif";
                case "TIFF":
                    return "TIFF image|*.tif";
                default:
                    return "PNG image|*.png";
            }
        }

        private BitmapSource CreateResizedBitmap(BitmapSource source, int width, int height)
        {
            return ImageProcessingService.Resize(source, width, height, CancellationToken.None);
        }

        private void CaptureScreenshot()
        {
            if (updateApplying) return;
            if (screenshotOverlayOpen) return;
            try
            {
                screenshotOverlayOpen = true;
                var foregroundTarget = NativeMethods.GetForegroundCaptureTarget();
                var snapshot = ScreenCaptureHelper.CaptureVirtualScreenSnapshot();
                RongViewDiagnostics.LogInfo("Screenshot.Open", snapshot.Geometry.Describe());
                var overlay = new SnipOverlayWindow(IsLightTheme(), snapshot, foregroundTarget);
                overlay.Closed += (sender, e) => screenshotOverlayOpen = false;
                overlay.Show();
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Screenshot.Open", ex);
                screenshotOverlayOpen = false;
                MessageBox.Show(T("ScreenshotFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private BitmapSource GetBitmapForSave()
        {
            BitmapSource source = LoadFullBitmapForSave();
            return ApplyImageTransforms(source, rotate.Angle, mirrorHorizontal);
        }

        private static BitmapSource ApplyImageTransforms(BitmapSource source, double angle, bool mirrored)
        {
            return ImageProcessingService.ApplyTransforms(source, angle, mirrored);
        }

        private BitmapSource LoadFullBitmapForSave()
        {
            if (string.IsNullOrEmpty(imagePath) || !File.Exists(imagePath)) return bitmap;
            return DecodeBitmap(imagePath, 0);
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
                    throw new NotSupportedException(T("UnsupportedSave"));
            }
        }

        private BitmapEncoder CreateEncoder(string format, int quality)
        {
            switch (format)
            {
                case "JPEG":
                    return new JpegBitmapEncoder { QualityLevel = Math.Max(1, Math.Min(100, quality)) };
                case "BMP":
                    return new BmpBitmapEncoder();
                case "GIF":
                    return new GifBitmapEncoder();
                case "TIFF":
                    return new TiffBitmapEncoder();
                default:
                    return new PngBitmapEncoder();
            }
        }

        private void CopyPath()
        {
            if (string.IsNullOrEmpty(imagePath)) return;
            var path = imagePath;
            ClipboardHelper.SetTextAsync(path, this, success =>
            {
                if (success)
                {
                    statusText.Text = T("PathCopied");
                }
            });
        }

        private async void CopyCurrentImage()
        {
            if (!CanUseDisplayedImage || string.IsNullOrEmpty(imagePath)) return;

            var path = imagePath;
            var angle = rotate.Angle;
            var mirrored = mirrorHorizontal;
            var version = imageLoadVersion;
            statusText.Text = T("CopyingImage");

            BitmapSource source;
            try
            {
                source = await ImageProcessingService.LoadForOutputAsync(path, angle, mirrored, imageLoadCancellation.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                statusText.Text = T("CopyImageFailed");
                return;
            }

            if (version != imageLoadVersion || !string.Equals(path, imagePath, StringComparison.OrdinalIgnoreCase)) return;
            ClipboardHelper.SetImageAsync(source, this, success =>
            {
                statusText.Text = success ? T("ImageCopied") : T("CopyImageFailed");
            });
        }

        private BitmapSource LoadBitmapForClipboard(string path, double angle, bool mirrored)
        {
            BitmapSource source = DecodeBitmap(path, 0);
            return ApplyImageTransforms(source, angle, mirrored);
        }

        private async void PinCurrentImageToScreen()
        {
            if (bitmap == null) return;

            var path = imagePath;
            var angle = rotate.Angle;
            var mirrored = mirrorHorizontal;
            statusText.Text = T("PinningImage");
            try
            {
                var source = await ImageProcessingService.LoadForOutputAsync(path, angle, mirrored, appLifetimeCancellation.Token);
                if (source == null) return;
                if (source.CanFreeze) source.Freeze();

                var workArea = SystemParameters.WorkArea;
                var maxWidth = Math.Max(workArea.Width * 0.72, 1);
                var maxHeight = Math.Max(workArea.Height * 0.72, 1);
                var ratio = Math.Min(1.0, Math.Min(maxWidth / Math.Max(source.PixelWidth, 1), maxHeight / Math.Max(source.PixelHeight, 1)));
                var displayWidth = Math.Max(1, source.PixelWidth * ratio);
                var displayHeight = Math.Max(1, source.PixelHeight * ratio);
                var pinned = new PinnedImageWindow(source, displayWidth, displayHeight)
                {
                    Left = workArea.Left + (workArea.Width - displayWidth) / 2,
                    Top = workArea.Top + (workArea.Height - displayHeight) / 2
                };
                pinned.Show();
                statusText.Text = T("ImagePinned");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Image.Pin", ex);
                MessageBox.Show(T("CouldNotOpen") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ShowImageContextMenu()
        {
            var menu = new ContextMenu();

            if (imageOnlyMode)
            {
                AddMenuItem(menu, T("ExitImageOnly"), "纯图片模式", "B", (s, e) => ToggleImageOnlyMode());
                AddMenuSeparator(menu);
            }

            AddMenuItem(menu, T("PreviousImage"), "上一个", "Left", (s, e) => PreviousImage());
            AddMenuItem(menu, T("NextImage"), "下一个", "Right", (s, e) => NextImage());
            AddMenuSeparator(menu);
            AddMenuItem(menu, T("FitContext"), "适应屏幕", "Ctrl+0", (s, e) => FitImage());
            AddMenuItem(menu, T("ActualContext"), "1：1", "Ctrl+1", (s, e) => ActualSize());

            var transformMenu = CreateContextMenuItem(T("TransformMenu"), "顺时针旋转", "");
            AddMenuItem(transformMenu, T("RotateLeftContext"), "逆时针旋转", "[", (s, e) => RotateLeft());
            AddMenuItem(transformMenu, T("RotateRightContext"), "顺时针旋转", "]", (s, e) => RotateRight());
            var mirrorItem = AddMenuItem(transformMenu, T("MirrorContext"), "镜像", "M", (s, e) => ToggleMirror());
            mirrorItem.IsCheckable = true;
            mirrorItem.IsChecked = mirrorHorizontal;
            menu.Items.Add(transformMenu);

            AddMenuSeparator(menu);
            AddMenuItem(menu, T("SaveContext"), "保存", "Ctrl+S", (s, e) => SaveCurrent());
            AddMenuItem(menu, T("SaveAsContext"), "另存为", "Ctrl+Shift+S", (s, e) => SaveAs());
            AddMenuItem(menu, T("PrintContext"), "打印", "Ctrl+P", (s, e) => PrintCurrentImage());

            AddMenuSeparator(menu);

            var moreMenu = CreateContextMenuItem(T("MoreActionsMenu"), "设置", "");
            AddMenuItem(moreMenu, T("ResizeImage"), "1：1", "", (s, e) => ShowResizeImageWindow());
            AddMenuItem(moreMenu, T("PinImageContext"), "贴到屏幕", "", (s, e) => PinCurrentImageToScreen());
            AddMenuItem(moreMenu, T("ScreenshotContext"), "截图", FormatScreenshotHotkey(), (s, e) => CaptureScreenshot());
            AddMenuSeparator(moreMenu);
            AddMenuItem(moreMenu, T("CopyImage"), "复制", CopyImageGesture(), (s, e) => CopyCurrentImage());
            AddMenuItem(moreMenu, T("CopyPathContext"), "复制", "Ctrl+C", (s, e) => CopyPath());
            AddMenuSeparator(moreMenu);
            var languageItem = CreateContextMenuItem(T("Language"), "切换语言", "");
            AddLanguageSubMenuItem(languageItem, "简体中文", "zh-CN");
            AddLanguageSubMenuItem(languageItem, "English", "en-US");
            AddLanguageSubMenuItem(languageItem, "繁體中文", "zh-TW");
            moreMenu.Items.Add(languageItem);
            AddMenuItem(moreMenu, T("Settings"), "设置", "Ctrl+,", (s, e) => ShowSettingsWindow());
            menu.Items.Add(moreMenu);

            var windowMenu = CreateContextMenuItem(T("WindowMenu"), "全屏", "");
            var topItem = AddMenuItem(windowMenu, T("AlwaysOnTopContext"), "置顶", "T", (s, e) => ToggleAlwaysOnTop());
            topItem.IsCheckable = true;
            topItem.IsChecked = alwaysOnTop;
            AddMenuItem(windowMenu, fullscreen ? T("ExitFullscreen") : T("Fullscreen"), "全屏", "F11", (s, e) => ToggleFullScreen());
            menu.Items.Add(windowMenu);

            AddMenuSeparator(menu);
            var deleteItem = AddMenuItem(menu, T("DeleteImage"), "删除", "Delete", (s, e) => DeleteCurrent());
            deleteItem.Tag = "DangerMenuItem";
            deleteItem.Foreground = ThemeBrush("Danger");
            var undoDeleteItem = AddMenuItem(menu, T("UndoDeleteContext"), "逆时针旋转", "Ctrl+Z", (s, e) => UndoPendingDelete());
            undoDeleteItem.IsEnabled = pendingDelete != null;
            AddMenuSeparator(menu);
            AddMenuItem(menu, T("Close"), "关闭", "Esc", (s, e) => Close());

            var refreshItem = new MenuItem { Header = UX("刷新目录", "Refresh folder"), InputGestureText = "F5" };
            refreshItem.Click += (s, e) => RefreshFolderManually();
            menu.Items.Add(refreshItem);
            ApplyMenuCommandStates(menu);
            ApplyMenuTheme(menu);
            menu.PlacementTarget = imageHost;
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        private void ApplyMenuTheme(ItemsControl menu)
        {
            var contextMenu = menu as ContextMenu;
            if (contextMenu != null)
            {
                contextMenu.Style = CreateContextMenuStyle();
                contextMenu.Background = ThemeBrush("MenuSurface");
                contextMenu.BorderBrush = ThemeBrush("MenuBorder");
                contextMenu.BorderThickness = new Thickness(1);
                contextMenu.Padding = new Thickness(5);
                contextMenu.SnapsToDevicePixels = true;
                contextMenu.UseLayoutRounding = true;
                TextOptions.SetTextFormattingMode(contextMenu, TextFormattingMode.Display);
                TextOptions.SetTextRenderingMode(contextMenu, TextRenderingMode.Grayscale);
                contextMenu.Resources[typeof(MenuItem)] = CreateContextMenuItemStyle();
                contextMenu.Resources[typeof(Separator)] = CreateContextMenuSeparatorStyle();
            }

            foreach (var item in menu.Items)
            {
                var separator = item as Separator;
                if (separator != null)
                {
                    separator.Style = CreateContextMenuSeparatorStyle();
                    continue;
                }

                var menuItem = item as MenuItem;
                if (menuItem == null) continue;
                menuItem.Style = CreateContextMenuItemStyle();
                if (menuItem.Items.Count > 0)
                {
                    ApplyMenuTheme(menuItem);
                }
            }
        }

        private Style CreateContextMenuStyle()
        {
            var style = new Style(typeof(ContextMenu));
            style.Setters.Add(new Setter(Control.OverridesDefaultStyleProperty, true));
            style.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("MenuSurface")));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("MenuBorder")));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(5)));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, new FontFamily("Microsoft YaHei UI")));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 12.5));
            style.Setters.Add(new Setter(UIElement.SnapsToDevicePixelsProperty, true));
            style.Setters.Add(new Setter(FrameworkElement.UseLayoutRoundingProperty, true));

            var frame = new FrameworkElementFactory(typeof(Border), "MenuFrame");
            frame.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            frame.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });
            frame.SetBinding(Border.BorderThicknessProperty, new Binding("BorderThickness") { RelativeSource = RelativeSource.TemplatedParent });
            frame.SetBinding(Border.PaddingProperty, new Binding("Padding") { RelativeSource = RelativeSource.TemplatedParent });
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            frame.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
            frame.SetValue(FrameworkElement.UseLayoutRoundingProperty, true);
            frame.SetValue(Border.EffectProperty, new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 18,
                Direction = 270,
                ShadowDepth = 4,
                Opacity = IsLightTheme() ? 0.22 : 0.55
            });

            var itemsHost = new FrameworkElementFactory(typeof(StackPanel));
            itemsHost.SetValue(StackPanel.IsItemsHostProperty, true);
            itemsHost.SetValue(KeyboardNavigation.DirectionalNavigationProperty, KeyboardNavigationMode.Cycle);
            frame.AppendChild(itemsHost);

            style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ContextMenu)) { VisualTree = frame }));
            return style;
        }

        private Style CreateContextMenuItemStyle()
        {
            var style = new Style(typeof(MenuItem));
            style.Setters.Add(new Setter(Control.OverridesDefaultStyleProperty, true));
            style.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Text")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, new FontFamily("Microsoft YaHei UI")));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 12.5));
            style.Setters.Add(new Setter(TextOptions.TextFormattingModeProperty, TextFormattingMode.Display));
            style.Setters.Add(new Setter(TextOptions.TextRenderingModeProperty, TextRenderingMode.Grayscale));
            style.Setters.Add(new Setter(UIElement.SnapsToDevicePixelsProperty, true));
            style.Setters.Add(new Setter(FrameworkElement.UseLayoutRoundingProperty, true));
            style.Setters.Add(new Setter(MenuItem.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            style.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 226.0));
            style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 32.0));

            var border = new FrameworkElementFactory(typeof(Border), "Chrome");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            border.SetValue(Border.MarginProperty, new Thickness(0, 1, 0, 1));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(0));
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });

            var grid = new FrameworkElementFactory(typeof(Grid));
            grid.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
            grid.SetValue(FrameworkElement.UseLayoutRoundingProperty, true);
            border.AppendChild(grid);

            var icon = new FrameworkElementFactory(typeof(ContentPresenter), "IconPresenter");
            icon.SetValue(FrameworkElement.WidthProperty, 17.0);
            icon.SetValue(FrameworkElement.HeightProperty, 17.0);
            icon.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            icon.SetValue(FrameworkElement.MarginProperty, new Thickness(11, 0, 0, 0));
            icon.SetBinding(ContentPresenter.ContentProperty, new Binding("Icon") { RelativeSource = RelativeSource.TemplatedParent });
            grid.AppendChild(icon);

            var check = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path), "CheckMark");
            check.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 2 7 L 6 11 L 14 3"));
            check.SetValue(System.Windows.Shapes.Path.StrokeProperty, ThemeBrush("Accent"));
            check.SetValue(System.Windows.Shapes.Path.StrokeThicknessProperty, 2.0);
            check.SetValue(System.Windows.Shapes.Path.StrokeStartLineCapProperty, PenLineCap.Round);
            check.SetValue(System.Windows.Shapes.Path.StrokeEndLineCapProperty, PenLineCap.Round);
            check.SetValue(System.Windows.Shapes.Path.StrokeLineJoinProperty, PenLineJoin.Round);
            check.SetValue(System.Windows.Shapes.Path.FillProperty, Brushes.Transparent);
            check.SetValue(FrameworkElement.WidthProperty, 16.0);
            check.SetValue(FrameworkElement.HeightProperty, 14.0);
            check.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            check.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            check.SetValue(FrameworkElement.MarginProperty, new Thickness(11, 0, 0, 0));
            check.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            grid.AppendChild(check);

            var text = new FrameworkElementFactory(typeof(TextBlock), "HeaderText");
            text.SetValue(TextBlock.MarginProperty, new Thickness(40, 0, 90, 0));
            text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            text.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Microsoft YaHei UI"));
            text.SetValue(TextBlock.FontSizeProperty, 12.5);
            text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.SetValue(TextOptions.TextFormattingModeProperty, TextFormattingMode.Display);
            text.SetValue(TextOptions.TextRenderingModeProperty, TextRenderingMode.Grayscale);
            text.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
            text.SetBinding(TextBlock.TextProperty, new Binding("Header") { RelativeSource = RelativeSource.TemplatedParent });
            text.SetBinding(TextBlock.ForegroundProperty, new Binding("Foreground") { RelativeSource = RelativeSource.TemplatedParent });
            grid.AppendChild(text);

            var shortcut = new FrameworkElementFactory(typeof(TextBlock), "ShortcutText");
            shortcut.SetValue(TextBlock.MarginProperty, new Thickness(0, 0, 14, 0));
            shortcut.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            shortcut.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            shortcut.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Segoe UI"));
            shortcut.SetValue(TextBlock.FontSizeProperty, 11.5);
            shortcut.SetValue(TextBlock.ForegroundProperty, ThemeBrush("MenuShortcut"));
            shortcut.SetBinding(TextBlock.TextProperty, new Binding("InputGestureText") { RelativeSource = RelativeSource.TemplatedParent });
            grid.AppendChild(shortcut);

            var arrow = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path), "SubmenuArrow");
            arrow.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 0 0 L 4 4 L 0 8"));
            arrow.SetValue(System.Windows.Shapes.Path.StrokeThicknessProperty, 1.6);
            arrow.SetValue(System.Windows.Shapes.Path.StrokeStartLineCapProperty, PenLineCap.Round);
            arrow.SetValue(System.Windows.Shapes.Path.StrokeEndLineCapProperty, PenLineCap.Round);
            arrow.SetValue(System.Windows.Shapes.Path.StrokeLineJoinProperty, PenLineJoin.Round);
            arrow.SetValue(System.Windows.Shapes.Path.FillProperty, Brushes.Transparent);
            arrow.SetValue(System.Windows.Shapes.Path.StrokeProperty, ThemeBrush("MutedText"));
            arrow.SetValue(FrameworkElement.WidthProperty, 5.0);
            arrow.SetValue(FrameworkElement.HeightProperty, 8.0);
            arrow.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0));
            arrow.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            grid.AppendChild(arrow);

            var popup = new FrameworkElementFactory(typeof(Popup), "PART_Popup");
            popup.SetValue(Popup.AllowsTransparencyProperty, true);
            popup.SetValue(Popup.FocusableProperty, false);
            popup.SetValue(Popup.PlacementProperty, PlacementMode.Right);
            popup.SetValue(Popup.HorizontalOffsetProperty, -4.0);
            popup.SetValue(Popup.VerticalOffsetProperty, -6.0);
            popup.SetBinding(Popup.PlacementTargetProperty, new Binding { RelativeSource = RelativeSource.TemplatedParent });
            popup.SetBinding(Popup.IsOpenProperty, new Binding("IsSubmenuOpen") { RelativeSource = RelativeSource.TemplatedParent });

            var popupBorder = new FrameworkElementFactory(typeof(Border));
            popupBorder.SetValue(Border.BackgroundProperty, ThemeBrush("MenuSurface"));
            popupBorder.SetValue(Border.BorderBrushProperty, ThemeBrush("MenuBorder"));
            popupBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            popupBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            popupBorder.SetValue(Border.PaddingProperty, new Thickness(5));
            popupBorder.SetValue(Border.EffectProperty, new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 18,
                Direction = 270,
                ShadowDepth = 4,
                Opacity = IsLightTheme() ? 0.22 : 0.55
            });

            var stack = new FrameworkElementFactory(typeof(StackPanel));
            stack.SetValue(StackPanel.IsItemsHostProperty, true);
            stack.SetValue(KeyboardNavigation.DirectionalNavigationProperty, KeyboardNavigationMode.Cycle);
            popupBorder.AppendChild(stack);
            popup.AppendChild(popupBorder);
            grid.AppendChild(popup);

            var template = new ControlTemplate(typeof(MenuItem)) { VisualTree = border };

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("MenuHover")));
            hover.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush("MenuHover"), "Chrome"));
            hover.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("IconHover")));
            template.Triggers.Add(hover);

            var highlighted = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
            highlighted.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("MenuHover")));
            highlighted.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush("MenuHover"), "Chrome"));
            highlighted.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("IconHover")));
            template.Triggers.Add(highlighted);

            var pressed = new Trigger { Property = MenuItem.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush("Pressed"), "Chrome"));
            template.Triggers.Add(pressed);

            var submenu = new Trigger { Property = MenuItem.RoleProperty, Value = MenuItemRole.SubmenuHeader };
            submenu.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "SubmenuArrow"));
            template.Triggers.Add(submenu);

            var topSubmenu = new Trigger { Property = MenuItem.RoleProperty, Value = MenuItemRole.TopLevelHeader };
            topSubmenu.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "SubmenuArrow"));
            template.Triggers.Add(topSubmenu);

            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            disabled.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.Transparent, "Chrome"));
            disabled.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("MutedText")));
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.52));
            template.Triggers.Add(disabled);

            var checkedItem = new Trigger { Property = MenuItem.IsCheckedProperty, Value = true };
            checkedItem.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed, "IconPresenter"));
            checkedItem.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "CheckMark"));
            template.Triggers.Add(checkedItem);

            var dangerItem = new Trigger { Property = FrameworkElement.TagProperty, Value = "DangerMenuItem" };
            dangerItem.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Danger")));
            template.Triggers.Add(dangerItem);

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private void AddMenuSeparator(ContextMenu menu)
        {
            menu.Items.Add(new Separator { Style = CreateContextMenuSeparatorStyle() });
        }

        private void AddMenuSeparator(MenuItem menu)
        {
            menu.Items.Add(new Separator { Style = CreateContextMenuSeparatorStyle() });
        }

        private Style CreateContextMenuSeparatorStyle()
        {
            var style = new Style(typeof(Separator));
            style.Setters.Add(new Setter(Control.OverridesDefaultStyleProperty, true));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(FrameworkElement.HeightProperty, 8.0));
            style.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 226.0));
            style.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch));

            var grid = new FrameworkElementFactory(typeof(Grid));
            grid.SetValue(FrameworkElement.MarginProperty, new Thickness(40, 3.5, 10, 3.5));
            grid.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);

            var line = new FrameworkElementFactory(typeof(Border));
            line.SetValue(Border.HeightProperty, 1.0);
            line.SetValue(Border.BackgroundProperty, ThemeBrush("Separator"));
            line.SetValue(Border.OpacityProperty, IsLightTheme() ? 0.85 : 0.55);
            line.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            line.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            grid.AppendChild(line);

            var template = new ControlTemplate(typeof(Separator)) { VisualTree = grid };
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private MenuItem CreateContextMenuItem(string header, string iconName, string shortcut)
        {
            var item = new MenuItem
            {
                Header = StripContextMenuShortcut(header, shortcut),
                InputGestureText = shortcut ?? ""
            };
            var actionKey = FindLanguageKey(header);
            if (!string.IsNullOrEmpty(actionKey)) System.Windows.Automation.AutomationProperties.SetAutomationId(item, actionKey);
            if (!string.IsNullOrWhiteSpace(iconName))
            {
                var icon = CreateSvgIcon(iconName, typeof(MenuItem));
                if (icon != null)
                {
                    icon.Width = 17;
                    icon.Height = 17;
                    item.Icon = icon;
                }
            }
            return item;
        }

        private string StripContextMenuShortcut(string header, string shortcut)
        {
            if (string.IsNullOrWhiteSpace(header) || string.IsNullOrWhiteSpace(shortcut)) return header;
            var suffix = " (" + shortcut + ")";
            return header.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                ? header.Substring(0, header.Length - suffix.Length)
                : header;
        }

        private MenuItem AddMenuItem(ContextMenu menu, string header, string iconName, string shortcut, RoutedEventHandler handler)
        {
            var item = CreateContextMenuItem(header, iconName, shortcut);
            item.Click += handler;
            menu.Items.Add(item);
            return item;
        }

        private MenuItem AddMenuItem(MenuItem menu, string header, string iconName, string shortcut, RoutedEventHandler handler)
        {
            var item = CreateContextMenuItem(header, iconName, shortcut);
            item.Click += handler;
            menu.Items.Add(item);
            return item;
        }

        private void AddLanguageSubMenuItem(MenuItem parent, string label, string language)
        {
            var item = CreateContextMenuItem(label, "", "");
            item.IsCheckable = true;
            item.IsChecked = currentLanguage == language;
            item.Click += (s, e) => SetLanguage(language);
            parent.Items.Add(item);
        }

        private void ToggleFullScreen()
        {
            if (!fullscreen)
            {
                CaptureBrowserLayout();
                fullscreen = true;
                previousWindowState = WindowState;
                previousWindowStyle = WindowStyle;
                previousResizeMode = ResizeMode;
                previousTopmost = Topmost;
                previousToolbarVisibility = toolbarBorder.Visibility;
                previousStatusVisibility = statusBorder.Visibility;
                previousSidebarVisibility = sidebar.Visibility;
                previousSidebarWidth = sidebarColumn.Width;
                toolbarBorder.Visibility = Visibility.Collapsed;
                statusBorder.Visibility = Visibility.Collapsed;
                sidebar.Visibility = Visibility.Collapsed;
                sidebarSplitter.Visibility = Visibility.Collapsed;
                sidebarColumn.MinWidth = 0;
                sidebarColumn.Width = new GridLength(0);
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Maximized;
                Topmost = true;
                fullscreen = true;
            }
            else
            {
                toolbarBorder.Visibility = previousToolbarVisibility;
                statusBorder.Visibility = previousStatusVisibility;
                sidebar.Visibility = previousSidebarVisibility;
                sidebarSplitter.Visibility = previousSidebarVisibility;
                sidebarColumn.MinWidth = sidebarVisible ? 220 : 0;
                sidebarColumn.Width = previousSidebarWidth;
                WindowStyle = previousWindowStyle;
                ResizeMode = previousResizeMode;
                WindowState = previousWindowState;
                Topmost = alwaysOnTop || previousTopmost;
                fullscreen = false;
            }
            UpdateImageNavigationVisibility();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (fitToWindow) FitImage();
            }), DispatcherPriority.Loaded);
        }

        private void ToggleImageOnlyMode()
        {
            if (bitmap == null) return;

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
                statusText.Text = T("ImageOnlyOn");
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
                ApplyBackgroundMode();
                statusText.Text = T("ImageOnlyOff");
            }
            if (imageOnlyMode)
            {
                FitImageOnlyWindow();
            }
            else if (fitToWindow)
            {
                FitImage();
            }
            UpdateEmptyStateVisibility();
            UpdateImageNavigationVisibility();
        }

        private void FitImageOnlyWindow()
        {
            if (bitmap == null) return;

            retainNavigationView = false;
            fitToWindow = true;
            viewChangeVersion++;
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
            statusText.Text = alwaysOnTop ? T("AlwaysOnTopOn") : T("AlwaysOnTopOff");
        }

        private string PendingDeleteFolder
        {
            get { return Path.Combine(RongViewDiagnostics.AppDataFolder, "PendingDeletes"); }
        }

        private string CreatePendingDeletePath(string originalPath)
        {
            Directory.CreateDirectory(PendingDeleteFolder);
            var extension = Path.GetExtension(originalPath);
            return Path.Combine(PendingDeleteFolder, Guid.NewGuid().ToString("N") + extension);
        }

        private void MoveFileAllowCrossVolume(string sourcePath, string targetPath)
        {
            try
            {
                File.Move(sourcePath, targetPath);
            }
            catch (IOException)
            {
                var staging = targetPath + ".copying";
                try
                {
                    File.Copy(sourcePath, staging, false);
                    File.Move(staging, targetPath);
                    File.Delete(sourcePath);
                }
                finally { try { if (File.Exists(staging)) File.Delete(staging); } catch { } }
            }
        }

        private void CommitPendingDelete()
        {
            var pending = pendingDelete;
            pendingDelete = null;
            if (pending == null || string.IsNullOrEmpty(pending.TempPath) || !File.Exists(pending.TempPath)) return;

            try
            {
                FileSystem.DeleteFile(pending.TempPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                DeletedImageStore.Forget(pending);
            }
            catch
            {
            }
        }

        private void UndoPendingDelete()
        {
            if (imageSaveInProgress) return;
            var pending = pendingDelete;
            if (pending == null || string.IsNullOrEmpty(pending.TempPath) || !File.Exists(pending.TempPath)) return;

            try
            {
                var restorePath = pending.OriginalPath;
                if (File.Exists(restorePath))
                {
                    var folder = Path.GetDirectoryName(restorePath);
                    var name = Path.GetFileNameWithoutExtension(restorePath);
                    var extension = Path.GetExtension(restorePath);
                    var suffix = 1;
                    do { restorePath = Path.Combine(folder, name + " restored-" + suffix++ + extension); } while (File.Exists(restorePath));
                }

                MoveFileAllowCrossVolume(pending.TempPath, restorePath);
                DeletedImageStore.Forget(pending);
                pendingDelete = DeletedImageStore.LoadLatest(PendingDeleteFolder);

                var folderPath = Path.GetDirectoryName(restorePath);
                LoadFolder(folderPath, restorePath);
                statusText.Text = string.Format(T("DeleteRestored"), Path.GetFileName(restorePath));
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("UndoDeleteFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void DeleteCurrent()
        {
            if (string.IsNullOrEmpty(imagePath) || !CanUseDisplayedImage) return;
            var originalPath = imagePath;
            var version = imageLoadVersion;
            if (MessageBox.Show(T("DeleteConfirm") + "\n\n" + Path.GetFileName(originalPath), GetAppDisplayName(), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            if (version != imageLoadVersion) return;
            imageSaveInProgress = true; UpdateCommandStates();
            try
            {
                CommitPendingDelete();
                var record = new DeletedImageRecord { OriginalPath = originalPath, TempPath = CreatePendingDeletePath(originalPath), OriginalIndex = currentIndex };
                await Task.Run(() =>
                {
                    DeletedImageStore.Persist(record);
                    try { MoveFileAllowCrossVolume(record.OriginalPath, record.TempPath); }
                    catch { if (!File.Exists(record.TempPath)) DeletedImageStore.Forget(record); throw; }
                });
                pendingDelete = record;
                RemoveImageCache(originalPath);
                var removed = files.FindIndex(path => string.Equals(path, originalPath, StringComparison.OrdinalIgnoreCase));
                if (removed >= 0) files.RemoveAt(removed);
                fileListPopulated = false;
                PopulateFileList();
                if (string.Equals(imagePath, originalPath, StringComparison.OrdinalIgnoreCase))
                {
                    if (files.Count > 0) ShowImage(Math.Max(0, Math.Min(removed, files.Count - 1)));
                    else ClearLoadedFolder();
                }
                else currentIndex = files.FindIndex(path => string.Equals(path, imagePath, StringComparison.OrdinalIgnoreCase));
                statusText.Text = string.Format(T("DeleteMovedToUndo"), Path.GetFileName(originalPath));
            }
            catch (Exception ex) { MessageBox.Show(T("DeleteFailed") + "\n" + ex.Message, GetAppDisplayName()); }
            finally { imageSaveInProgress = false; UpdateCommandStates(); }
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var modifiers = Keyboard.Modifiers;

            if (key == Key.F && modifiers == ModifierKeys.Control && !IsScreenshotHotkey(key, modifiers))
            {
                FocusBrowserSearch(); e.Handled = true; return;
            }
            if (key == Key.D && modifiers == ModifierKeys.Control && !IsScreenshotHotkey(key, modifiers))
            {
                if (!e.IsRepeat) OpenComparison(); e.Handled = true; return;
            }
            if (IsControlFocusOwner(Keyboard.FocusedElement as DependencyObject ?? e.OriginalSource as DependencyObject, key, modifiers)) return;
            if (IsScreenshotHotkey(key, modifiers))
            {
                if (!e.IsRepeat) CaptureScreenshot();
                e.Handled = true; return;
            }
            if (key == Key.C && modifiers == (ModifierKeys.Control | ModifierKeys.Alt))
            {
                CopyCurrentImage(); e.Handled = true; return;
            }

            if (HandleSlideshowHotkey(key, modifiers, e.IsRepeat))
            {
                e.Handled = true;
                return;
            }

            if (modifiers == ModifierKeys.Control && key == Key.OemComma)
            {
                ShowSettingsWindow();
                e.Handled = true;
                return;
            }

            if (key == Key.Apps || (key == Key.F10 && modifiers == ModifierKeys.Shift))
            {
                if (bitmap != null) ShowImageContextMenu();
                e.Handled = true;
                return;
            }

            if ((modifiers == ModifierKeys.Control || modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) && key == Key.O)
            {
                if (modifiers.HasFlag(ModifierKeys.Shift)) ChooseFolder(); else ChooseImage();
                e.Handled = true;
                return;
            }

            if (modifiers == ModifierKeys.Control && (key == Key.D0 || key == Key.NumPad0))
            {
                FitImage();
                e.Handled = true;
                return;
            }

            if (modifiers == ModifierKeys.Control && (key == Key.D1 || key == Key.NumPad1))
            {
                ActualSize();
                e.Handled = true;
                return;
            }

            if (modifiers == ModifierKeys.Control && key == Key.C)
            {
                CopyPath();
                e.Handled = true;
                return;
            }

            if (modifiers == ModifierKeys.Control && key == Key.Z)
            {
                UndoPendingDelete();
                e.Handled = true;
                return;
            }

            if ((modifiers == ModifierKeys.Control || modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) && key == Key.S)
            {
                if (modifiers.HasFlag(ModifierKeys.Shift)) SaveAs(); else SaveCurrent();
                e.Handled = true;
                return;
            }

            if (IsPrintShortcut(key, modifiers))
            {
                PrintCurrentImage();
                e.Handled = true;
                return;
            }

            if (key == Key.F5 && modifiers == ModifierKeys.None)
            {
                RefreshFolderManually();
                e.Handled = true;
                return;
            }
            if (modifiers != ModifierKeys.None && !(modifiers == ModifierKeys.Shift && (key == Key.R || key == Key.OemPlus))) return;
            // A held key must not repeatedly cancel a slow frame before it can be shown.
            // Fresh presses still supersede an outstanding request (including direction changes).
            if (e.IsRepeat && imageLoading && (key == Key.Left || key == Key.Right || key == Key.Up || key == Key.Down ||
                key == Key.PageUp || key == Key.PageDown || key == Key.Back || key == Key.P || key == Key.N))
            {
                e.Handled = true;
                return;
            }
            var handled = true;
            switch (key)
            {
                case Key.F1:
                    ShowKeyboardHelp();
                    break;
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
                    BrowseBoundary(false);
                    break;
                case Key.End:
                    BrowseBoundary(true);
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
                case Key.M:
                    ToggleMirror();
                    break;
                case Key.Space:
                    // Space on the canvas does nothing unless the slideshow shortcut is enabled.
                    break;
                case Key.Enter:
                case Key.F11:
                    ToggleFullScreen();
                    break;
                case Key.Delete:
                    DeleteCurrent();
                    break;
                case Key.Escape:
                    if (fullscreen)
                    {
                        ToggleFullScreen();
                    }
                    else if (imageOnlyMode) ToggleImageOnlyMode();
                    else
                    {
                        Close();
                    }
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
