using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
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
using System.Xml;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace RongView
{
    public class AppEntry
    {
        private const string PipeName = "RongView.SingleInstancePipe";
        private const string ShowMainWindowCommand = "__RONGVIEW_SHOW__";

        [STAThread]
        public static void Main(string[] args)
        {
            bool createdNew;
            using (var mutex = new Mutex(true, @"Local\RongView.SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    SendArgsToExistingInstance(args);
                    return;
                }

                var app = new Application();
                app.Run(new MainWindow(args));
            }
        }

        private static void SendArgsToExistingInstance(string[] args)
        {
            try
            {
                using (var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    client.Connect(700);
                    using (var writer = new StreamWriter(client))
                    {
                        writer.WriteLine(args != null && args.Length > 0 ? args[0] : ShowMainWindowCommand);
                        writer.Flush();
                    }
                }
            }
            catch
            {
            }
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

        private static readonly string[] CommonAssociationExtensions =
        {
            ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico", ".jfif",
            ".heic", ".heif", ".avif", ".jp2", ".jxr", ".wdp", ".raw", ".dng", ".cr2", ".cr3",
            ".nef", ".arw", ".orf", ".rw2", ".raf", ".pef", ".srw"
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
            public BitmapImage Bitmap;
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

        private class PendingDelete
        {
            public string OriginalPath;
            public string TempPath;
            public int OriginalIndex;
        }

        private readonly List<string> files = new List<string>();
        private readonly Dictionary<string, ImageCacheEntry> imageCache = new Dictionary<string, ImageCacheEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly object imageCacheLock = new object();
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
        private readonly Grid emptyState = new Grid();
        private readonly ColumnDefinition sidebarColumn = new ColumnDefinition();
        private readonly Border sidebar = new Border();
        private Button sidebarToggleButton;
        private readonly RotateTransform rotate = new RotateTransform(0);
        private readonly TranslateTransform translate = new TranslateTransform(0, 0);
        private readonly System.Windows.Threading.DispatcherTimer slideTimer = new System.Windows.Threading.DispatcherTimer();
        private readonly Dictionary<string, Dictionary<string, string>> languages = new Dictionary<string, Dictionary<string, string>>();

        private int currentIndex = -1;
        private int imageLoadVersion;
        private int preloadVersion;
        private string currentLanguage = "zh-CN";
        private string defaultZoomMode = "Fit";
        private string backgroundMode = "Grid";
        private string appTheme = "Dark";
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
        private BitmapImage bitmap;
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
        private PendingDelete pendingDelete;
        private HorizontalAlignment previousImageHostHorizontalAlignment;
        private VerticalAlignment previousImageHostVerticalAlignment;
        private int folderScanVersion;
        private Point panStart;
        private bool singleInstancePipeRunning;

        public MainWindow(string[] args)
        {
            Title = AppChineseName;
            TrySetWindowIcon();
            InitializeLanguages();
            LoadSettings();
            Title = GetAppDisplayName();
            Width = 1180;
            Height = 760;
            MinWidth = 780;
            MinHeight = 500;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
            Background = Brush("#111318");
            Focusable = true;

            BuildUi();
            BindEvents();
            InitializeTrayIcon();
            ApplySettingsToUi(false);

            slideTimer.Interval = TimeSpan.FromSeconds(slideshowDelaySeconds);
            slideTimer.Tick += (sender, e) => NextImage();
            StartSingleInstancePipeServer();

            if (args.Length > 0)
            {
                var startupPath = args[0];
                Loaded += (sender, e) =>
                {
                    if (File.Exists(startupPath) || Directory.Exists(startupPath))
                    {
                        OpenPath(Path.GetFullPath(startupPath));
                    }
                };
            }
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
            catch
            {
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
                {"RotateLeft", "左旋 ([)"}, {"RotateRight", "右旋 (])"},
                {"Save", "保存 (Ctrl+S)"}, {"SaveAs", "另存为 (Ctrl+Shift+S)"}, {"Screenshot", "截图 (Ctrl+Shift+C)"},
                {"Slideshow", "幻灯片 (Space)"}, {"DeleteImage", "删除图片 (Delete)"},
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
                {"RotateLeftContext", "左旋"}, {"RotateRightContext", "右旋"}, {"SaveContext", "保存"},
                {"SaveAsContext", "另存为..."}, {"ScreenshotContext", "截图..."}, {"CopyPathContext", "复制路径"}, {"AlwaysOnTopContext", "窗口置顶"},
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
                {"RegisterAssociationsHint", "关联 jpg/png/webp/tif/ico/raw 等常见图片格式"},
                {"RegisterStarted", "已启动文件关联注册，请在弹出的管理员窗口中确认。"},
                {"AssociationsApplied", "文件格式关联已应用"},
                {"RegisterFailed", "启动文件关联注册失败："},
                {"UnsupportedSave", "此格式不能直接保存。请使用另存为并选择 PNG、JPEG、BMP、GIF、TIFF 或 WDP。"}
            };

            languages["en-US"] = new Dictionary<string, string>
            {
                {"ShowImageList", "Show image list"}, {"HideImageList", "Hide image list"},
                {"OpenImage", "Open image (Ctrl+O)"}, {"OpenFolder", "Open folder (Ctrl+Shift+O)"},
                {"PreviousImage", "Previous image (Left)"}, {"NextImage", "Next image (Right)"},
                {"FitToWindow", "Fit to window (Ctrl+0)"}, {"ActualSize", "Actual size (Ctrl+1)"},
                {"ZoomOut", "Zoom out (-)"}, {"ZoomIn", "Zoom in (+)"},
                {"RotateLeft", "Rotate left ([)"}, {"RotateRight", "Rotate right (])"},
                {"Save", "Save (Ctrl+S)"}, {"SaveAs", "Save as (Ctrl+Shift+S)"}, {"Screenshot", "Screenshot (Ctrl+Shift+C)"},
                {"Slideshow", "Slideshow (Space)"}, {"DeleteImage", "Delete image (Delete)"},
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
                {"RotateLeftContext", "Rotate left"}, {"RotateRightContext", "Rotate right"}, {"SaveContext", "Save"},
                {"SaveAsContext", "Save as..."}, {"ScreenshotContext", "Screenshot..."}, {"CopyPathContext", "Copy path"}, {"AlwaysOnTopContext", "Always on top"},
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
                {"RegisterAssociationsHint", "Associate common image formats such as jpg, png, webp, tif, ico, and raw"},
                {"RegisterStarted", "Association registration started. Please confirm the administrator prompt."},
                {"AssociationsApplied", "File associations applied"},
                {"RegisterFailed", "Failed to start association registration:"},
                {"UnsupportedSave", "This format cannot be saved directly. Use Save As and choose PNG, JPEG, BMP, GIF, TIFF, or WDP."}
            };

            var zhTw = new Dictionary<string, string>(languages["zh-CN"]);
            zhTw["ShowImageList"] = "顯示圖片列表"; zhTw["HideImageList"] = "隱藏圖片列表";
            zhTw["OpenImage"] = "開啟圖片 (Ctrl+O)"; zhTw["OpenFolder"] = "開啟資料夾 (Ctrl+Shift+O)";
            zhTw["PreviousImage"] = "上一張 (Left)"; zhTw["NextImage"] = "下一張 (Right)";
            zhTw["FitToWindow"] = "適應視窗 (Ctrl+0)"; zhTw["ActualSize"] = "實際大小 (Ctrl+1)";
            zhTw["ZoomOut"] = "縮小 (-)"; zhTw["ZoomIn"] = "放大 (+)";
            zhTw["RotateLeft"] = "左旋 ([)"; zhTw["RotateRight"] = "右旋 (])";
            zhTw["Save"] = "儲存 (Ctrl+S)"; zhTw["SaveAs"] = "另存新檔 (Ctrl+Shift+S)"; zhTw["Screenshot"] = "截圖 (Ctrl+Shift+C)";
            zhTw["Slideshow"] = "投影片播放 (Space)"; zhTw["DeleteImage"] = "刪除圖片 (Delete)";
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
            zhTw["RotateLeftContext"] = "左旋"; zhTw["RotateRightContext"] = "右旋"; zhTw["SaveContext"] = "儲存";
            zhTw["SaveAsContext"] = "另存新檔..."; zhTw["ScreenshotContext"] = "截圖..."; zhTw["CopyPathContext"] = "複製路徑"; zhTw["AlwaysOnTopContext"] = "視窗置頂";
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
            zhTw["RegisterAssociationsHint"] = "關聯 jpg/png/webp/tif/ico/raw 等常見圖片格式";
            zhTw["RegisterStarted"] = "已啟動檔案關聯註冊，請在彈出的系統管理員視窗中確認。";
            zhTw["AssociationsApplied"] = "檔案格式關聯已套用";
            zhTw["RegisterFailed"] = "啟動檔案關聯註冊失敗：";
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

        private string SettingsPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    GetAppDisplayName(),
                    "settings.ini");
            }
        }

        private void LoadSettings()
        {
            var path = SettingsPath;
            if (!File.Exists(path)) return;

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
                else if (key == "AssociationExtensions")
                {
                    selectedAssociationExtensions.Clear();
                    foreach (var ext in value.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        selectedAssociationExtensions.Add(ext.Trim());
                    }
                }
                else if (key == "StartWithImageList") startWithImageList = value == "true";
                else if (key == "StartAlwaysOnTop") startAlwaysOnTop = value == "true";
                else if (key == "OpenImageOnlyOnOpen") openImageOnlyOnOpen = value == "true";
                else if (key == "StartWithWindows") startWithWindows = value == "true";
                else if (key == "MinimizeToTrayOnClose") minimizeToTrayOnClose = value == "true";
                else if (key == "ScreenshotHotkey") SetScreenshotHotkeyFromText(value);
                else if (key == "SlideshowDelaySeconds")
                {
                    int seconds;
                    if (int.TryParse(value, out seconds)) slideshowDelaySeconds = Math.Max(1, Math.Min(seconds, 60));
                }
            }
        }

        private void SaveSettings()
        {
            var path = SettingsPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllLines(path, new[]
            {
                "Language=" + currentLanguage,
                "DefaultZoomMode=" + defaultZoomMode,
                "BackgroundMode=" + backgroundMode,
                "AppTheme=" + appTheme,
                "AssociationExtensions=" + string.Join(";", selectedAssociationExtensions.ToArray()),
                "StartWithImageList=" + (startWithImageList ? "true" : "false"),
                "StartAlwaysOnTop=" + (startAlwaysOnTop ? "true" : "false"),
                "OpenImageOnlyOnOpen=" + (openImageOnlyOnOpen ? "true" : "false"),
                "StartWithWindows=" + (startWithWindows ? "true" : "false"),
                "MinimizeToTrayOnClose=" + (minimizeToTrayOnClose ? "true" : "false"),
                "ScreenshotHotkey=" + FormatScreenshotHotkey(),
                "SlideshowDelaySeconds=" + slideshowDelaySeconds
            });
        }

        private void ApplySettingsToUi(bool updateStatus)
        {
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
            catch
            {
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

        private string ThemeHex(string role)
        {
            var light = IsLightTheme();
            switch (role)
            {
                case "Window": return light ? "#F7F7F4" : "#0F151C";
                case "Surface": return light ? "#FFFFFF" : "#111820";
                case "SurfaceAlt": return light ? "#F3F2EE" : "#10171E";
                case "Panel": return light ? "#F7F7F4" : "#111820";
                case "PanelAlt": return light ? "#FFFFFF" : "#0E1722";
                case "Border": return light ? "#DAD8D2" : "#24313C";
                case "Text": return light ? "#202123" : "#EEF3FF";
                case "MutedText": return light ? "#6B6F76" : "#93A0AE";
                case "Icon": return light ? "#4D525A" : "#A8B4C2";
                case "IconHover": return light ? "#202123" : "#D8E2EE";
                case "IconPressed": return light ? "#111318" : "#F2F7FF";
                case "Hover": return light ? "#ECEBE7" : "#1A2631";
                case "Pressed": return light ? "#E3E1DC" : "#223343";
                case "Separator": return light ? "#DAD8D2" : "#25313C";
                case "MenuSurface": return light ? "#FFFFFF" : "#10171E";
                case "MenuBorder": return light ? "#DAD8D2" : "#2B3642";
                case "MenuHover": return light ? "#ECEBE7" : "#223343";
                case "Danger": return light ? "#D1242F" : "#FF5C6A";
                case "Input": return light ? "#FFFFFF" : "#1C222B";
                case "Button": return light ? "#FFFFFF" : "#2A2F3A";
                case "ButtonBorder": return light ? "#CFCBC3" : "#3A4150";
                case "Selection": return light ? "#E9E7E1" : "#223343";
                case "SelectionHover": return light ? "#F0EFEB" : "#1A2631";
                case "Accent": return light ? "#10A37F" : "#10A37F";
                case "CheckerBase": return light ? "#F7F7F4" : "#19242B";
                case "CheckerCell": return light ? "#EBE9E3" : "#22303A";
                default: return light ? "#202123" : "#EEF3FF";
            }
        }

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

            ApplyModernScrollBarStyle(viewer);
            ApplyToolbarTheme(toolbarBorder);
            ApplyEmptyStateTheme(emptyState);
            ApplyWindowChrome();
        }

        private void ApplyToolbarTheme(DependencyObject root)
        {
            if (root == null) return;

            var button = root as Button;
            if (button != null)
            {
                button.Style = CreateToolbarButtonStyle();
                button.Background = Brushes.Transparent;
                button.BorderBrush = Brushes.Transparent;
                button.Foreground = Equals(button.Tag, "DangerToolbarButton") ? ThemeBrush("Danger") : ThemeBrush("Icon");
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
            if (button != null)
            {
                ApplyEmptyStateButtonTheme(button);
            }

            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                ApplyEmptyStateTheme(VisualTreeHelper.GetChild(root, i));
            }
        }

        private void ApplyEmptyStateButtonTheme(Button button)
        {
            if (button == null) return;
            var primary = Equals(button.Tag, "EmptyPrimary");
            button.Foreground = primary ? Brushes.White : ThemeBrush("Text");
            button.Background = primary ? ThemeBrush("Accent") : ThemeBrush("Button");
            button.BorderBrush = primary ? ThemeBrush("Accent") : ThemeBrush("ButtonBorder");
        }

        private Style CreateFileListItemStyle()
        {
            var style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Text")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(7, 5, 7, 5)));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("SelectionHover")));
            style.Triggers.Add(hover);

            var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
            selected.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Selection")));
            selected.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Text")));
            style.Triggers.Add(selected);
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
            var color = "#151B22";
            if (backgroundMode == "Black") color = "#000000";
            else if (backgroundMode == "White") color = "#FFFFFF";
            else if (backgroundMode == "Light") color = "#EEF2F7";
            else if (backgroundMode == "Gray") color = "#20262E";
            Brush brush;
            if (backgroundMode == "Transparent") brush = Brushes.Transparent;
            else if (backgroundMode == "Grid") brush = CreateCheckerBrush();
            else brush = Brush(color);
            if (!imageOnlyMode)
            {
                Background = brush;
                rootPanel.Background = brush;
                mainGrid.Background = brush;
                viewer.Background = brush;
                imageHost.Background = brush;
            }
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

            Background = Brush("#0F151C");
            rootPanel.Background = Brush("#0F151C");

            toolbarBorder.Background = Brush("#111820");
            toolbarBorder.BorderBrush = Brush("#24313C");
            toolbarBorder.BorderThickness = new Thickness(0, 0, 0, 1);
            toolbarBorder.CornerRadius = new CornerRadius(0);
            toolbarBorder.Padding = new Thickness(12, 5, 12, 6);
            toolbarBorder.Margin = new Thickness(0);
            toolbarBorder.Effect = null;
            DockPanel.SetDock(toolbarBorder, Dock.Top);
            rootPanel.Children.Add(toolbarBorder);

            var toolbarGrid = new Grid();
            toolbarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toolbarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            toolbarBorder.Child = toolbarGrid;

            var leftTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            toolbarGrid.Children.Add(leftTools);

            sidebarToggleButton = AddSvgIconButton(leftTools, "列表侧边栏", T("ShowImageList"), (s, e) => ToggleSidebar());
            AddToolbarSeparator(leftTools);
            AddSvgIconButton(leftTools, "打开", T("OpenImage"), (s, e) => ChooseImage());
            AddSvgIconButton(leftTools, "打开文件夹", T("OpenFolder"), (s, e) => ChooseFolder());
            AddSvgIconButton(leftTools, "保存", T("Save"), (s, e) => SaveCurrent());
            AddSvgIconButton(leftTools, "另存为", T("SaveAs"), (s, e) => SaveAs());
            AddToolbarSeparator(leftTools);
            AddSvgIconButton(leftTools, "上一个", T("PreviousImage"), (s, e) => PreviousImage());
            AddSvgIconButton(leftTools, "下一个", T("NextImage"), (s, e) => NextImage());
            AddSvgIconButton(leftTools, "播放", T("Slideshow"), (s, e) => ToggleSlideshow());
            AddToolbarSeparator(leftTools);
            AddSvgIconButton(leftTools, "缩小", T("ZoomOut"), (s, e) => SetZoom(zoom / 1.15));
            AddSvgIconButton(leftTools, "放大", T("ZoomIn"), (s, e) => SetZoom(zoom * 1.15));
            AddSvgIconButton(leftTools, "适应屏幕", T("FitToWindow"), (s, e) => FitImage());
            AddSvgIconButton(leftTools, "1：1", T("ActualSize"), (s, e) => ActualSize());
            AddToolbarSeparator(leftTools);
            AddSvgIconButton(leftTools, "逆时针旋转", T("RotateLeft"), (s, e) => RotateLeft());
            AddSvgIconButton(leftTools, "顺时针旋转", T("RotateRight"), (s, e) => RotateRight());
            AddSvgIconButton(leftTools, "复制", T("CopyImage"), (s, e) => CopyCurrentImage());

            var rightTools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(rightTools, 1);
            toolbarGrid.Children.Add(rightTools);
            AddSvgIconButton(rightTools, "截图", T("Screenshot"), (s, e) => CaptureScreenshot());
            AddSvgIconButton(rightTools, "纯图片模式", T("ImageOnly"), (s, e) => ToggleImageOnlyMode());
            AddSvgIconButton(rightTools, "置顶", T("AlwaysOnTop"), (s, e) => ToggleAlwaysOnTop());
            AddSvgIconButton(rightTools, "全屏", T("Fullscreen"), (s, e) => ToggleFullScreen());
            AddToolbarSeparator(rightTools);
            AddSvgIconButton(rightTools, "切换语言", T("Language"), (s, e) => ShowLanguageMenu());
            AddSvgIconButton(rightTools, "设置", T("Settings"), (s, e) => ShowSettingsWindow());

            statusBorder.Background = Brush("#10171E");
            statusBorder.BorderBrush = Brush("#24313C");
            statusBorder.BorderThickness = new Thickness(0, 1, 0, 0);
            statusBorder.CornerRadius = new CornerRadius(0);
            statusBorder.Padding = new Thickness(14, 5, 14, 5);
            statusBorder.Margin = new Thickness(0);
            DockPanel.SetDock(statusBorder, Dock.Bottom);
            rootPanel.Children.Add(statusBorder);
            statusText.Text = T("Ready");
            statusText.Foreground = Brush("#93A0AE");
            statusText.FontFamily = new FontFamily("Segoe UI");
            statusText.FontSize = 12;
            statusBorder.Child = statusText;

            sidebarColumn.Width = new GridLength(0);
            mainGrid.ColumnDefinitions.Add(sidebarColumn);
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rootPanel.Children.Add(mainGrid);

            sidebar.Background = Brush("#111820");
            sidebar.BorderBrush = Brush("#24313C");
            sidebar.BorderThickness = new Thickness(0, 0, 1, 0);
            sidebar.Visibility = Visibility.Collapsed;
            Grid.SetColumn(sidebar, 0);
            mainGrid.Children.Add(sidebar);

            var sideDock = new DockPanel();
            sidebar.Child = sideDock;

            ConfigureText(folderText, T("NoFolderLoaded"), "#8D98AB");
            folderText.Padding = new Thickness(12, 12, 12, 8);
            folderText.TextTrimming = TextTrimming.CharacterEllipsis;
            DockPanel.SetDock(folderText, Dock.Top);
            sideDock.Children.Add(folderText);

            ConfigureText(infoText, T("OpenImageToBegin"), "#8D98AB");
            infoText.Padding = new Thickness(12);
            infoText.LineHeight = 21;
            DockPanel.SetDock(infoText, Dock.Bottom);
            sideDock.Children.Add(infoText);

            fileList.Background = Brush("#0E1722");
            fileList.Foreground = Brush("#B9C4D0");
            fileList.BorderThickness = new Thickness(0);
            fileList.FontFamily = new FontFamily("Segoe UI");
            fileList.FontSize = 13;
            fileList.Margin = new Thickness(8, 0, 8, 6);
            sideDock.Children.Add(fileList);

            viewer.Background = CreateCheckerBrush();
            viewer.Margin = new Thickness(0);
            viewer.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            viewer.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            ApplyModernScrollBarStyle(viewer);
            Grid.SetColumn(viewer, 1);
            mainGrid.Children.Add(viewer);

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
            image.LayoutTransform = rotate;
            image.RenderTransform = translate;
            image.RenderTransformOrigin = new Point(0.5, 0.5);
            Panel.SetZIndex(image, 1);
            imageHost.Children.Add(image);
            Panel.SetZIndex(emptyState, 2);
            UpdateEmptyStateVisibility();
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
                Tag = primary ? "EmptyPrimary" : "EmptySecondary",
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
            ApplyEmptyStateButtonTheme(button);
            return button;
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
            Closing += OnWindowClosing;
            Closed += (sender, e) =>
            {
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
            menu.Items.Add("设置", null, (sender, e) => ShowSettingsFromTray());
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("全屏截图", null, (sender, e) => CaptureFullScreenToPin());
            menu.Items.Add("自定义截图", null, (sender, e) => CaptureScreenshot());
            var hotkeyItem = menu.Items.Add("当前截图快捷键：" + FormatScreenshotHotkey());
            hotkeyItem.Enabled = false;
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(T("TrayExit"), null, (sender, e) => ExitFromTray());
            trayIcon.ContextMenuStrip = menu;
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
            if (imageOnlyMode) return;
            ShowInTaskbar = true;
            WindowState = WindowState.Normal;
            if (!IsVisible)
            {
                Show();
            }
            Activate();
            Topmost = Topmost;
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

        private void ListenForSingleInstanceMessages()
        {
            while (singleInstancePipeRunning)
            {
                try
                {
                    using (var server = new NamedPipeServerStream("RongView.SingleInstancePipe", PipeDirection.In, 1, PipeTransmissionMode.Message, PipeOptions.None))
                    {
                        server.WaitForConnection();
                        using (var reader = new StreamReader(server))
                        {
                            var path = reader.ReadLine();
                            if (!string.IsNullOrWhiteSpace(path))
                            {
                                Dispatcher.BeginInvoke(new Action(() => OpenExternalPath(path)), DispatcherPriority.Background);
                            }
                        }
                    }
                }
                catch
                {
                    if (!singleInstancePipeRunning) return;
                    Thread.Sleep(200);
                }
            }
        }

        private void OpenExternalPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            path = path.Trim();
            if (string.Equals(path, ShowMainWindowCommand, StringComparison.Ordinal))
            {
                ShowFromTray();
                return;
            }
            if (!File.Exists(path) && !Directory.Exists(path)) return;
            ShowFromTray();
            OpenPath(Path.GetFullPath(path));
        }

        private void CaptureFullScreenToPin()
        {
            try
            {
                var bounds = Forms.SystemInformation.VirtualScreen;
                var dpiScale = ScreenCaptureHelper.GetSystemDpiScale();
                var captured = ScreenCaptureHelper.CaptureVirtualScreen(bounds);
                var pinned = new PinnedImageWindow(captured, bounds.Width / dpiScale.Width, bounds.Height / dpiScale.Height);
                pinned.Left = bounds.Left / dpiScale.Width;
                pinned.Top = bounds.Top / dpiScale.Height;
                pinned.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("ScreenshotFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ExitFromTray()
        {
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
            SetZoom(e.Delta > 0 ? zoom * 1.15 : zoom / 1.15);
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
                Foreground = ThemeBrush("Icon"),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            button.Style = CreateToolbarButtonStyle();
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
                    RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1)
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
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Icon")));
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
            content.SetBinding(ContentPresenter.MarginProperty, new Binding("Padding") { RelativeSource = RelativeSource.TemplatedParent });
            border.AppendChild(content);

            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            style.Setters.Add(new Setter(Control.TemplateProperty, template));

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("IconHover")));
            hover.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Hover")));
            style.Triggers.Add(hover);

            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("IconPressed")));
            pressed.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Pressed")));
            style.Triggers.Add(pressed);

            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(Control.OpacityProperty, 0.45));
            style.Triggers.Add(disabled);
            return style;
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
            sidebarColumn.Width = sidebarVisible ? new GridLength(260) : new GridLength(0);
            if (sidebarToggleButton != null)
            {
                sidebarToggleButton.ToolTip = sidebarVisible ? T("HideImageList") : T("ShowImageList");
            }
            if (sidebarVisible)
            {
                PopulateFileList();
            }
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
            statusText.Text = T("LanguageChanged");
            if (folderText.Text == "No folder loaded" || folderText.Text == "尚未打开文件夹" || folderText.Text == "尚未開啟資料夾")
            {
                folderText.Text = T("NoFolderLoaded");
            }
            if (infoText.Text == "Open an image to begin" || infoText.Text == "打开一张图片开始" || infoText.Text == "開啟一張圖片開始")
            {
                infoText.Text = T("OpenImageToBegin");
            }
            if (sidebarToggleButton != null)
            {
                sidebarToggleButton.ToolTip = sidebarVisible ? T("HideImageList") : T("ShowImageList");
            }
        }

        private void ShowSettingsWindow()
        {
            var dialog = new Window
            {
                Title = T("Settings"),
                Owner = this,
                Width = 460,
                Height = 550,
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
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(18, 10, 18, 18)
            };
            DockPanel.SetDock(actions, Dock.Bottom);
            dialogRoot.Children.Add(actions);

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(0)
            };
            ApplyModernScrollBarStyle(scroll);
            dialogRoot.Children.Add(scroll);

            var root = new StackPanel { Margin = new Thickness(18, 18, 18, 8) };
            scroll.Content = root;

            var title = new TextBlock
            {
                Text = T("GeneralSettings"),
                Foreground = ThemeBrush("Text"),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 14)
            };
            root.Children.Add(title);

            var generalGroup = AddSettingsGroup(root, "常规");
            var viewerGroup = AddSettingsGroup(root, "图片浏览");
            var screenshotGroup = AddSettingsGroup(root, "截图快捷键");
            var startupGroup = AddSettingsGroup(root, "启动与托盘");
            var associationGroup = AddSettingsGroup(root, "文件关联");

            var languageBox = AddSettingsCombo(generalGroup, T("Language"), new[] { "\u7b80\u4f53\u4e2d\u6587", "English", "\u7e41\u9ad4\u4e2d\u6587" });
            languageBox.SelectedIndex = currentLanguage == "en-US" ? 1 : currentLanguage == "zh-TW" ? 2 : 0;

            var themeBox = AddSettingsCombo(generalGroup, T("Theme"), new[] { T("DarkTheme"), T("LightTheme") });
            themeBox.SelectedIndex = appTheme == "Light" ? 1 : 0;

            var zoomBox = AddSettingsCombo(viewerGroup, T("DefaultZoomMode"), new[] { T("Fit"), T("Actual") });
            zoomBox.SelectedIndex = defaultZoomMode == "Actual" ? 1 : 0;

            var backgroundBox = AddSettingsCombo(viewerGroup, T("Background"), new[] { T("Dark"), T("Black"), T("Gray"), T("Light"), T("White"), T("Transparent"), T("Grid") });
            backgroundBox.SelectedIndex = backgroundMode == "Black" ? 1 : backgroundMode == "Gray" ? 2 : backgroundMode == "Light" ? 3 : backgroundMode == "White" ? 4 : backgroundMode == "Transparent" ? 5 : backgroundMode == "Grid" ? 6 : 0;

            var delayBox = AddSettingsCombo(viewerGroup, T("SlideshowDelay"), new[] { "1", "2", "3", "5", "8", "10", "15", "30", "60" });
            delayBox.SelectedItem = slideshowDelaySeconds.ToString();
            if (delayBox.SelectedIndex < 0) delayBox.SelectedIndex = 2;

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
                    Foreground = ThemeBrush("Text"),
                    FontFamily = new FontFamily("Consolas"),
                    Margin = new Thickness(0, 2, 12, 4),
                    MinWidth = 58
                };
                associationChecks.Add(check);
                associationPanel.Children.Add(check);
            }

            Action applySettings = () =>
            {
                currentLanguage = languageBox.SelectedIndex == 1 ? "en-US" : languageBox.SelectedIndex == 2 ? "zh-TW" : "zh-CN";
                appTheme = themeBox.SelectedIndex == 1 ? "Light" : "Dark";
                defaultZoomMode = zoomBox.SelectedIndex == 1 ? "Actual" : "Fit";
                backgroundMode = backgroundBox.SelectedIndex == 1 ? "Black" : backgroundBox.SelectedIndex == 2 ? "Gray" : backgroundBox.SelectedIndex == 3 ? "Light" : backgroundBox.SelectedIndex == 4 ? "White" : backgroundBox.SelectedIndex == 5 ? "Transparent" : backgroundBox.SelectedIndex == 6 ? "Grid" : "Dark";
                int seconds;
                if (int.TryParse((string)delayBox.SelectedItem, out seconds)) slideshowDelaySeconds = Math.Max(1, Math.Min(seconds, 60));
                SetScreenshotHotkeyFromText(hotkeyBox.Text);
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
                SaveSettings();
                ApplySettingsToUi(true);
                ApplySettingsDialogTheme(dialog);
                if (screenshotHotkeyRegistrationFailed)
                {
                    MessageBox.Show(T("HotkeyConflict"), GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                RegisterImageAssociations(selectedAssociationExtensions);
            };

            var cancelButton = CreateSettingsButton(T("Cancel"));
            cancelButton.Click += (s, e) => dialog.Close();
            actions.Children.Add(cancelButton);

            var applyButton = CreateSettingsButton(T("Apply"));
            applyButton.Margin = new Thickness(8, 0, 0, 0);
            applyButton.Click += (s, e) => applySettings();
            actions.Children.Add(applyButton);

            var okButton = CreateSettingsButton(T("OK"));
            okButton.Margin = new Thickness(8, 0, 0, 0);
            okButton.Click += (s, e) =>
            {
                applySettings();
                dialog.Close();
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

        private Style CreateSettingsTextBoxStyle()
        {
            var style = new Style(typeof(TextBox));
            style.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Text")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Input")));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("ButtonBorder")));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(7, 2, 7, 2)));
            style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            style.Setters.Add(new Setter(Control.SnapsToDevicePixelsProperty, true));

            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderThicknessProperty, new Binding("BorderThickness") { RelativeSource = RelativeSource.TemplatedParent });

            var contentHost = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            contentHost.SetValue(ScrollViewer.MarginProperty, new Thickness(0));
            border.AppendChild(contentHost);

            var template = new ControlTemplate(typeof(TextBox)) { VisualTree = border };
            style.Setters.Add(new Setter(Control.TemplateProperty, template));

            var focus = new Trigger { Property = UIElement.IsKeyboardFocusWithinProperty, Value = true };
            focus.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("Accent")));
            style.Triggers.Add(focus);

            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(Control.OpacityProperty, 0.55));
            style.Triggers.Add(disabled);
            return style;
        }

        private Style CreateSettingsButtonStyle()
        {
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Text")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Button")));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("ButtonBorder")));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 4, 12, 4)));
            style.Setters.Add(new Setter(Control.SnapsToDevicePixelsProperty, true));

            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderThicknessProperty, new Binding("BorderThickness") { RelativeSource = RelativeSource.TemplatedParent });

            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            content.SetBinding(ContentPresenter.MarginProperty, new Binding("Padding") { RelativeSource = RelativeSource.TemplatedParent });
            border.AppendChild(content);

            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            style.Setters.Add(new Setter(Control.TemplateProperty, template));

            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Hover")));
            hover.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("Border")));
            style.Triggers.Add(hover);

            var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Pressed")));
            pressed.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("Accent")));
            style.Triggers.Add(pressed);

            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(Control.OpacityProperty, 0.55));
            style.Triggers.Add(disabled);
            return style;
        }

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
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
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
            popupBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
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
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, ThemeBrush("Border"), "Chrome"));
            template.Triggers.Add(hover);
            var open = new Trigger { Property = ComboBox.IsDropDownOpenProperty, Value = true };
            open.Setters.Add(new Setter(Border.BorderBrushProperty, ThemeBrush("Accent"), "Chrome"));
            template.Triggers.Add(open);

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
            style.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Text")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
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
                Foreground = ThemeBrush("Text"),
                Background = ThemeBrush("Input"),
                BorderBrush = ThemeBrush("ButtonBorder"),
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
                Foreground = ThemeBrush("Text"),
                FontFamily = new FontFamily("Segoe UI"),
                Margin = new Thickness(0, 6, 0, 2)
            };
            root.Children.Add(check);
            return check;
        }

        private void ApplySettingsTextBoxStyle(TextBox textBox)
        {
            textBox.Style = CreateSettingsTextBoxStyle();
            textBox.Foreground = ThemeBrush("Text");
            textBox.Background = ThemeBrush("Input");
            textBox.BorderBrush = ThemeBrush("ButtonBorder");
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
                textBlock.Foreground = textBlock.FontWeight == FontWeights.SemiBold ? ThemeBrush("Text") : ThemeBrush("Text");
            }

            var checkBox = root as CheckBox;
            if (checkBox != null)
            {
                checkBox.Style = CreateSettingsCheckBoxStyle();
                checkBox.Foreground = ThemeBrush("Text");
            }

            var comboBox = root as ComboBox;
            if (comboBox != null)
            {
                comboBox.Style = CreateSettingsComboBoxStyle();
                comboBox.ItemContainerStyle = CreateSettingsComboBoxItemStyle();
                comboBox.Foreground = ThemeBrush("Text");
                comboBox.Background = ThemeBrush("Input");
                comboBox.BorderBrush = ThemeBrush("ButtonBorder");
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
                button.Foreground = ThemeBrush("Text");
                button.Background = ThemeBrush("Button");
                button.BorderBrush = ThemeBrush("ButtonBorder");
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
                Height = 30,
                Style = CreateSettingsButtonStyle(),
                Padding = new Thickness(12, 4, 12, 4),
                Foreground = ThemeBrush("Text"),
                Background = ThemeBrush("Button"),
                BorderBrush = ThemeBrush("ButtonBorder"),
                FontFamily = new FontFamily("Segoe UI")
            };
        }

        private void RegisterImageAssociations(IEnumerable<string> extensions)
        {
            try
            {
                var selected = extensions.Where(ext => !string.IsNullOrWhiteSpace(ext)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (selected.Count == 0) return;

                var exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                var command = "\"" + exe + "\" \"%1\"";
                var appExeName = Path.GetFileName(exe);
                var registeredDisplayName = GetRegisteredDisplayName();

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
                using (var appTypesKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\" + appExeName + @"\SupportedTypes"))
                {
                    foreach (var ext in selected) appTypesKey.SetValue(ext, "");
                }
                using (var appAssocKey = Registry.CurrentUser.CreateSubKey(AppRegistryRoot + @"\Capabilities\FileAssociations"))
                {
                    foreach (var ext in selected) appAssocKey.SetValue(ext, AppProgId);
                }
                using (var appCapabilitiesKey = Registry.CurrentUser.CreateSubKey(AppRegistryRoot + @"\Capabilities"))
                {
                    appCapabilitiesKey.SetValue("ApplicationName", registeredDisplayName);
                    appCapabilitiesKey.SetValue("ApplicationDescription", AppDescription);
                    appCapabilitiesKey.SetValue("ApplicationIcon", "\"" + exe + "\",0");
                }
                using (var registeredApps = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
                {
                    registeredApps.SetValue(AppRegistryName, AppRegistryRoot + @"\Capabilities");
                }

                foreach (var ext in selected)
                {
                    using (var openWithProgIds = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext + @"\OpenWithProgids"))
                    {
                        openWithProgIds.SetValue(AppProgId, new byte[0], RegistryValueKind.Binary);
                    }
                    using (var extAppProgIds = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + ext + @"\OpenWithProgids"))
                    {
                        extAppProgIds.SetValue(AppProgId, new byte[0], RegistryValueKind.Binary);
                    }
                    using (var openWithList = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + ext + @"\OpenWithList"))
                    {
                        openWithList.SetValue("a", appExeName);
                        openWithList.SetValue("MRUList", "a");
                    }
                    using (var shellKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\SystemFileAssociations\" + ext + @"\shell\RongView"))
                    {
                        shellKey.SetValue("MUIVerb", "Open with " + registeredDisplayName);
                        shellKey.SetValue("Icon", "\"" + exe + "\",0");
                    }
                    using (var shellCommandKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\SystemFileAssociations\" + ext + @"\shell\RongView\command"))
                    {
                        shellCommandKey.SetValue("", command);
                    }

                    using (var userChoice = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + ext + @"\UserChoice"))
                    {
                        if (userChoice == null)
                        {
                            using (var extKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext))
                            {
                                extKey.SetValue("", AppProgId);
                            }
                        }
                    }
                }

                statusText.Text = T("AssociationsApplied");
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("RegisterFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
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
            thumbStyle.Setters.Add(new Setter(Thumb.BackgroundProperty, IsLightTheme() ? Brush("#B9B6AE") : Brush("#5E6D7B")));
            thumbStyle.Setters.Add(new Setter(Thumb.BorderBrushProperty, Brushes.Transparent));
            thumbStyle.Setters.Add(new Setter(Thumb.BorderThicknessProperty, new Thickness(0)));
            thumbStyle.Setters.Add(new Setter(Thumb.OpacityProperty, 0.68));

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

        private int GetInitialDecodeSize(string path)
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension == ".gif" || extension == ".ico") return 0;

            var width = GetViewerWidth();
            var height = GetViewerHeight();
            var longest = Math.Max(width, height);
            if (longest < 1) longest = Math.Max(ActualWidth, ActualHeight);
            return (int)Math.Min(Math.Max(longest * 2, 1200), 4096);
        }

        private BitmapImage DecodeBitmap(string path, int decodeWidth)
        {
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var loaded = new BitmapImage();
                loaded.BeginInit();
                loaded.CacheOption = BitmapCacheOption.OnLoad;
                loaded.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (decodeWidth > 0)
                {
                    loaded.DecodePixelWidth = decodeWidth;
                }
                loaded.StreamSource = stream;
                loaded.EndInit();
                loaded.Freeze();
                return loaded;
            }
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

        private void AddBitmapToCache(string path, BitmapImage loaded, bool isFullResolution, FileInfo fileInfo)
        {
            if (loaded == null || string.IsNullOrEmpty(path) || fileInfo == null) return;
            lock (imageCacheLock)
            {
                imageCache[path] = new ImageCacheEntry
                {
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

        private void PreloadAdjacentImages()
        {
            if (files.Count <= 1 || currentIndex < 0) return;
            var version = Volatile.Read(ref preloadVersion);
            var targets = new List<PreloadTarget>();
            AddPreloadTarget(targets, (currentIndex + 1) % files.Count);
            AddPreloadTarget(targets, (currentIndex - 1 + files.Count) % files.Count);
            if (targets.Count == 0) return;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                foreach (var target in targets)
                {
                    if (version != Volatile.Read(ref preloadVersion)) return;
                    TryPreloadImage(target, version);
                }
            });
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

        private void TryPreloadImage(PreloadTarget target, int version)
        {
            try
            {
                if (target == null || string.IsNullOrEmpty(target.Path) || !File.Exists(target.Path)) return;
                ImageCacheEntry ignored;
                if (TryGetCachedBitmap(target.Path, out ignored)) return;
                if (version != Volatile.Read(ref preloadVersion)) return;

                var fileInfo = new FileInfo(target.Path);
                var loaded = DecodeBitmap(target.Path, target.DecodeSize);
                if (version != Volatile.Read(ref preloadVersion)) return;
                AddBitmapToCache(target.Path, loaded, target.DecodeSize <= 0, fileInfo);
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
                Filter = "Image files|*.jpg;*.jpeg;*.png;*.gif;*.bmp;*.webp;*.tif;*.tiff;*.ico;*.heic;*.heif;*.avif;*.raw;*.dng;*.cr2;*.cr3;*.nef;*.arw;*.orf;*.rw2|All files|*.*"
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
            if (!string.IsNullOrEmpty(selectedPath) && File.Exists(selectedPath))
            {
                folderText.Text = folder;
                files.Clear();
                files.Add(selectedPath);
                fileListPopulated = false;
                fileList.Items.Clear();
                ShowImage(0);
                StartBackgroundFolderScan(folder, selectedPath);
                return;
            }

            StartProgressiveFolderLoad(folder);
        }

        private void StartProgressiveFolderLoad(string folder)
        {
            var version = ++folderScanVersion;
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
            fileList.Items.Clear();
            UpdateEmptyStateVisibility();

            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                var items = new List<string>();
                var firstImageDispatched = false;

                try
                {
                    foreach (var path in Directory.EnumerateFiles(folder))
                    {
                        if (!IsImageFile(path)) continue;
                        items.Add(path);

                        if (firstImageDispatched) continue;
                        firstImageDispatched = true;
                        var firstPath = path;
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (version != folderScanVersion || files.Count > 0) return;
                            files.Add(firstPath);
                            ShowImage(0);
                        }), DispatcherPriority.Background);
                    }
                }
                catch
                {
                    return;
                }

                if (items.Count == 0)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (version == folderScanVersion)
                        {
                            MessageBox.Show(T("NoImagesFound"), GetAppDisplayName());
                        }
                    }), DispatcherPriority.Background);
                    return;
                }

                var sortedItems = items
                    .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (version != folderScanVersion) return;

                    var currentPath = imagePath;
                    var index = currentPath == null ? 0 : sortedItems.FindIndex(x => string.Equals(x, currentPath, StringComparison.OrdinalIgnoreCase));
                    if (index < 0) index = 0;

                    files.Clear();
                    files.AddRange(sortedItems);
                    currentIndex = index;
                    fileListPopulated = false;
                    if (sidebarVisible)
                    {
                        PopulateFileList();
                    }
                    else
                    {
                        fileList.Items.Clear();
                    }

                    if (currentPath == null)
                    {
                        ShowImage(index);
                    }
                    else
                    {
                        UpdateInfoText(currentPath);
                    }
                }), DispatcherPriority.Background);
            });
        }

        private void StartBackgroundFolderScan(string folder, string selectedPath)
        {
            var version = ++folderScanVersion;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                List<string> items;
                try
                {
                    items = Directory.EnumerateFiles(folder)
                        .Where(IsImageFile)
                        .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
                catch
                {
                    return;
                }

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (version != folderScanVersion || items.Count == 0) return;
                    var currentPath = imagePath;
                    var index = items.FindIndex(x => string.Equals(x, currentPath, StringComparison.OrdinalIgnoreCase));
                    if (index < 0) index = items.FindIndex(x => string.Equals(x, selectedPath, StringComparison.OrdinalIgnoreCase));
                    if (index < 0) index = 0;

                    files.Clear();
                    files.AddRange(items);
                    currentIndex = index;
                    fileListPopulated = false;
                    if (sidebarVisible)
                    {
                        PopulateFileList();
                    }
                    else
                    {
                        fileList.Items.Clear();
                    }
                    UpdateInfoText(currentPath);
                }), DispatcherPriority.Background);
            });
        }

        private void PopulateFileList()
        {
            if (fileListPopulated) return;

            fileList.BeginInit();
            try
            {
                fileList.Items.Clear();
                foreach (var item in files)
                {
                    fileList.Items.Add(Path.GetFileName(item));
                }
                fileListPopulated = true;
                if (currentIndex >= 0 && currentIndex < fileList.Items.Count)
                {
                    fileList.SelectedIndex = currentIndex;
                    fileList.ScrollIntoView(fileList.Items[currentIndex]);
                }
            }
            finally
            {
                fileList.EndInit();
            }
        }

        private void ShowImage(int index)
        {
            if (files.Count == 0 || index < 0 || index >= files.Count) return;

            var path = files[index];
            var loadVersion = Interlocked.Increment(ref imageLoadVersion);
            Interlocked.Increment(ref preloadVersion);
            currentIndex = index;
            imagePath = path;
            fitToWindow = true;
            bitmapIsFullResolution = false;
            rotate.Angle = 0;
            translate.X = 0;
            translate.Y = 0;
            Title = GetAppDisplayName() + "  |  " + Path.GetFileName(path);

            if (fileListPopulated && index < fileList.Items.Count)
            {
                fileList.SelectedIndex = index;
                if (sidebarVisible)
                {
                    fileList.ScrollIntoView(fileList.Items[index]);
                }
            }

            var fileInfo = new FileInfo(path);
            originalPixelWidth = 0;
            originalPixelHeight = 0;
            infoText.Text = string.Format("{0} / {1}\n...\n{2}", index + 1, files.Count, FormatBytes(fileInfo.Length));
            statusText.Text = Path.GetFileName(path);
            FocusMainWindow();

            var initialDecodeSize = GetInitialDecodeSize(path);
            ImageCacheEntry cached;
            if (TryGetCachedBitmap(path, out cached))
            {
                bitmap = cached.Bitmap;
                bitmapIsFullResolution = cached.IsFullResolution;
                originalPixelWidth = bitmap.PixelWidth;
                originalPixelHeight = bitmap.PixelHeight;
                SetDisplayedBitmap(bitmap);
                UpdateInfoText(path, fileInfo.Length);
                ApplyDefaultViewAfterImageLoaded();
                ScheduleDeferredImageWork(path, fileInfo.Length, loadVersion);
                return;
            }

            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                BitmapImage loaded;
                try
                {
                    loaded = DecodeBitmap(path, initialDecodeSize);
                    if (loadVersion != Volatile.Read(ref imageLoadVersion)) return;
                    AddBitmapToCache(path, loaded, initialDecodeSize <= 0, fileInfo);
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (loadVersion == imageLoadVersion)
                        {
                            MessageBox.Show(T("CouldNotOpen") + "\n" + path + "\n\n" + ex.Message, GetAppDisplayName());
                        }
                    }), DispatcherPriority.Background);
                    return;
                }

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (loadVersion != imageLoadVersion || !string.Equals(imagePath, path, StringComparison.OrdinalIgnoreCase)) return;
                    bitmap = loaded;
                    bitmapIsFullResolution = initialDecodeSize <= 0;
                    originalPixelWidth = bitmap.PixelWidth;
                    originalPixelHeight = bitmap.PixelHeight;
                    SetDisplayedBitmap(bitmap);
                    UpdateInfoText(path, fileInfo.Length);
                    ApplyDefaultViewAfterImageLoaded();
                    ScheduleDeferredImageWork(path, fileInfo.Length, loadVersion);
                }), DispatcherPriority.Background);
            });
        }

        private void ScheduleDeferredImageWork(string path, long fileLength, int loadVersion)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (loadVersion != imageLoadVersion || !string.Equals(imagePath, path, StringComparison.OrdinalIgnoreCase)) return;
                BeginLoadOriginalImageSize(path, fileLength);

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (loadVersion != imageLoadVersion || !string.Equals(imagePath, path, StringComparison.OrdinalIgnoreCase)) return;
                    PreloadAdjacentImages();
                }), DispatcherPriority.ContextIdle);
            }), DispatcherPriority.ContextIdle);
        }

        private void ApplyDefaultViewAfterImageLoaded()
        {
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
                if (bitmap == null) return;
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
            image.Source = source;
            image.Visibility = Visibility.Visible;
            image.Opacity = 1.0;
            imageHost.Visibility = Visibility.Visible;
            imageHost.Opacity = 1.0;
            UpdateEmptyStateVisibility();
            if (!imageOnlyMode)
            {
                var canvasBrush = backgroundMode == "Grid" ? CreateCheckerBrush() : viewer.Background;
                viewer.Background = canvasBrush;
                imageHost.Background = canvasBrush;
            }
            image.InvalidateMeasure();
            image.InvalidateVisual();
            imageHost.InvalidateMeasure();
        }

        private void UpdateEmptyStateVisibility()
        {
            var show = bitmap == null && !imageOnlyMode;
            emptyState.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                imageHost.Width = Math.Max(viewer.ViewportWidth > 0 ? viewer.ViewportWidth : viewer.ActualWidth, 1);
                imageHost.Height = Math.Max(viewer.ViewportHeight > 0 ? viewer.ViewportHeight : viewer.ActualHeight, 1);
            }
        }

        private void UpdateInfoText(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            UpdateInfoText(path, new FileInfo(path).Length);
        }

        private void UpdateInfoText(string path, long fileLength)
        {
            UpdateInfoText(path, fileLength, null);
        }

        private void UpdateInfoText(string path, long fileLength, IEnumerable<string> metadataLines)
        {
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
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                int width = originalPixelWidth;
                int height = originalPixelHeight;
                List<string> metadataLines = null;
                try
                {
                    using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                        width = frame.PixelWidth;
                        height = frame.PixelHeight;
                        metadataLines = ReadImageMetadataLines(frame);
                    }
                }
                catch
                {
                    return;
                }

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!string.Equals(imagePath, path, StringComparison.OrdinalIgnoreCase)) return;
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
            EnsureFullResolutionBitmap();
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

        private void EnsureFullResolutionBitmap()
        {
            if (bitmap == null || string.IsNullOrEmpty(imagePath) || !File.Exists(imagePath)) return;
            if (bitmapIsFullResolution && originalPixelWidth > 0 && originalPixelHeight > 0 &&
                bitmap.PixelWidth >= originalPixelWidth && bitmap.PixelHeight >= originalPixelHeight)
            {
                return;
            }

            try
            {
                var fileInfo = new FileInfo(imagePath);
                var loaded = DecodeBitmap(imagePath, 0);
                bitmap = loaded;
                bitmapIsFullResolution = true;
                SetDisplayedBitmap(bitmap);
                originalPixelWidth = bitmap.PixelWidth;
                originalPixelHeight = bitmap.PixelHeight;
                AddBitmapToCache(imagePath, loaded, true, fileInfo);
                UpdateInfoText(imagePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("CouldNotOpen") + "\n" + imagePath + "\n\n" + ex.Message, GetAppDisplayName());
            }
        }

        private void SetZoom(double value)
        {
            if (bitmap == null) return;
            fitToWindow = false;
            zoom = Math.Max(0.05, Math.Min(value, 12.0));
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
            if (string.IsNullOrEmpty(imagePath))
            {
                statusText.Text = T("Ready");
                return;
            }

            var fileName = Path.GetFileName(imagePath);
            var extension = Path.GetExtension(imagePath);
            var format = string.IsNullOrWhiteSpace(extension) ? "" : extension.TrimStart('.').ToUpperInvariant();
            var size = "";
            if (File.Exists(imagePath))
            {
                try
                {
                    size = FormatBytes(new FileInfo(imagePath).Length);
                }
                catch
                {
                    size = "";
                }
            }

            var parts = new List<string>
            {
                fileName,
                string.Format("{0}%", Math.Round(zoom * 100))
            };
            if (originalPixelWidth > 0 && originalPixelHeight > 0)
            {
                parts.Add(string.Format("{0} x {1}", originalPixelWidth, originalPixelHeight));
            }
            if (!string.IsNullOrEmpty(format)) parts.Add(format);
            if (!string.IsNullOrEmpty(size)) parts.Add(size);
            statusText.Text = string.Join("   \u00B7   ", parts);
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
            return bitmap == null ? 1 : Math.Max(bitmap.PixelWidth, 1);
        }

        private double GetNaturalImageHeight()
        {
            return bitmap == null ? 1 : Math.Max(bitmap.PixelHeight, 1);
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
                statusText.Text = T("SlideshowRunning");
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
                RemoveImageCache(imagePath);
                statusText.Text = string.Format(T("SaveOverwritten"), Path.GetFileName(imagePath));
            }
            catch (NotSupportedException)
            {
                SaveAs();
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("SaveFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SaveAs()
        {
            if (bitmap == null) return;

            var dialog = new Forms.SaveFileDialog
            {
                Title = T("SaveDialogTitle"),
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
                RemoveImageCache(dialog.FileName);
                statusText.Text = T("SavedAs") + Path.GetFileName(dialog.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("SaveAsFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ShowResizeImageWindow()
        {
            if (bitmap == null) return;

            var source = GetBitmapForSave();
            var originalWidth = Math.Max(1, source.PixelWidth);
            var originalHeight = Math.Max(1, source.PixelHeight);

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
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(18, 10, 18, 18)
            };
            DockPanel.SetDock(actions, Dock.Bottom);
            dialogRoot.Children.Add(actions);

            var root = new StackPanel { Margin = new Thickness(18) };
            dialogRoot.Children.Add(root);

            var title = new TextBlock
            {
                Text = T("ResizeImageTitle"),
                Foreground = ThemeBrush("Text"),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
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
                Foreground = Brush("#8D98AB"),
                FontFamily = new FontFamily("Segoe UI"),
                Margin = new Thickness(0, 6, 0, 8)
            };
            sizeGroup.Children.Add(outputText);

            var exportGroup = AddSettingsGroup(root, T("ResizeFileType"));
            var typeBox = AddSettingsCombo(exportGroup, T("ResizeFileType"), new[] { "PNG", "JPEG", "BMP", "GIF", "TIFF" });
            typeBox.SelectedIndex = GetDefaultResizeFormatIndex();

            var qualityLabel = new TextBlock
            {
                Text = T("ResizeQuality"),
                Foreground = Brush("#DDE5F4"),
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
            saveButton.Click += (s, e) =>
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
                var outputPath = ChooseResizeOutputPath(format);
                if (string.IsNullOrEmpty(outputPath)) return;

                try
                {
                    var resized = CreateResizedBitmap(source, targetWidth, targetHeight);
                    SaveBitmapToPath(outputPath, resized, format, quality);
                    RemoveImageCache(outputPath);
                    if (string.Equals(outputPath, imagePath, StringComparison.OrdinalIgnoreCase))
                    {
                        RemoveImageCache(imagePath);
                        ShowImage(currentIndex);
                    }
                    statusText.Text = T("ResizeSaved") + Path.GetFileName(outputPath);
                    dialog.Close();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(T("SaveAsFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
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

        private string ChooseResizeOutputPath(string format)
        {
            var extension = GetExtensionForResizeFormat(format);
            var baseName = string.IsNullOrEmpty(imagePath) ? "image" : Path.GetFileNameWithoutExtension(imagePath);
            var dialog = new Forms.SaveFileDialog
            {
                Title = T("SaveDialogTitle"),
                FileName = baseName + "-resized" + extension,
                Filter = GetSaveFilterForResizeFormat(format),
                FilterIndex = 1
            };

            if (!string.IsNullOrEmpty(imagePath))
            {
                var directory = Path.GetDirectoryName(imagePath);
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
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.DrawImage(source, new Rect(0, 0, width, height));
            }

            var resized = new RenderTargetBitmap(width, height, source.DpiX, source.DpiY, PixelFormats.Pbgra32);
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            resized.Render(visual);
            resized.Freeze();
            return resized;
        }

        private void CaptureScreenshot()
        {
            if (screenshotOverlayOpen) return;
            try
            {
                screenshotOverlayOpen = true;
                var overlay = new SnipOverlayWindow(IsLightTheme());
                overlay.Closed += (sender, e) => screenshotOverlayOpen = false;
                overlay.Show();
            }
            catch (Exception ex)
            {
                screenshotOverlayOpen = false;
                MessageBox.Show(T("ScreenshotFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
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

        private void SaveBitmapToPath(string targetPath, BitmapSource source, string format, int quality)
        {
            var encoder = CreateEncoder(format, quality);
            encoder.Frames.Add(BitmapFrame.Create(source));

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
            BitmapSource source = LoadFullBitmapForSave();
            var normalizedAngle = ((int)rotate.Angle % 360 + 360) % 360;
            if (normalizedAngle == 0) return source;

            var transform = new RotateTransform(normalizedAngle);
            var transformed = new TransformedBitmap(source, transform);
            transformed.Freeze();
            return transformed;
        }

        private BitmapSource LoadFullBitmapForSave()
        {
            if (string.IsNullOrEmpty(imagePath) || !File.Exists(imagePath)) return bitmap;

            using (var stream = File.Open(imagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var loaded = new BitmapImage();
                loaded.BeginInit();
                loaded.CacheOption = BitmapCacheOption.OnLoad;
                loaded.StreamSource = stream;
                loaded.EndInit();
                loaded.Freeze();
                return loaded;
            }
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

        private void CopyCurrentImage()
        {
            if (bitmap == null || string.IsNullOrEmpty(imagePath)) return;

            var path = imagePath;
            var angle = rotate.Angle;
            var version = imageLoadVersion;
            statusText.Text = T("CopyingImage");

            ThreadPool.QueueUserWorkItem(_ =>
            {
                BitmapSource source = null;
                try
                {
                    source = LoadBitmapForClipboard(path, angle);
                }
                catch
                {
                    source = null;
                }

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (version != imageLoadVersion || !string.Equals(path, imagePath, StringComparison.OrdinalIgnoreCase)) return;
                    if (source == null)
                    {
                        statusText.Text = T("CopyImageFailed");
                        return;
                    }

                    ClipboardHelper.SetImageAsync(source, this, success =>
                    {
                        statusText.Text = success ? T("ImageCopied") : T("CopyImageFailed");
                    });
                }), DispatcherPriority.Background);
            });
        }

        private BitmapSource LoadBitmapForClipboard(string path, double angle)
        {
            BitmapSource source = DecodeBitmap(path, 0);
            var normalizedAngle = ((int)Math.Round(angle) % 360 + 360) % 360;
            if (normalizedAngle == 0) return source;

            var transformed = new TransformedBitmap(source, new RotateTransform(normalizedAngle));
            transformed.Freeze();
            return transformed;
        }

        private void PinCurrentImageToScreen()
        {
            if (bitmap == null) return;

            try
            {
                var source = GetBitmapForSave();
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
            catch (Exception ex)
            {
                MessageBox.Show(T("CouldNotOpen") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ShowImageContextMenu()
        {
            var menu = new ContextMenu();

            if (imageOnlyMode)
            {
                AddMenuItem(menu, T("ExitImageOnly"), (s, e) => ToggleImageOnlyMode());
                AddMenuSeparator(menu);
            }

            AddMenuItem(menu, T("PreviousImage"), (s, e) => PreviousImage());
            AddMenuItem(menu, T("NextImage"), (s, e) => NextImage());
            AddMenuSeparator(menu);
            AddMenuItem(menu, T("FitContext"), (s, e) => FitImage());
            AddMenuItem(menu, T("ActualContext"), (s, e) => ActualSize());
            AddMenuItem(menu, T("RotateLeftContext"), (s, e) => RotateLeft());
            AddMenuItem(menu, T("RotateRightContext"), (s, e) => RotateRight());
            AddMenuSeparator(menu);
            AddMenuItem(menu, T("SaveContext"), (s, e) => SaveCurrent());
            AddMenuItem(menu, T("SaveAsContext"), (s, e) => SaveAs());
            AddMenuItem(menu, T("ResizeImage"), (s, e) => ShowResizeImageWindow());
            AddMenuItem(menu, T("PinImageContext"), (s, e) => PinCurrentImageToScreen());
            AddMenuItem(menu, T("ScreenshotContext"), (s, e) => CaptureScreenshot());
            AddMenuItem(menu, T("CopyImage"), (s, e) => CopyCurrentImage());
            AddMenuItem(menu, T("CopyPathContext"), (s, e) => CopyPath());
            AddMenuSeparator(menu);
            var languageItem = new MenuItem { Header = T("Language") };
            AddLanguageSubMenuItem(languageItem, "简体中文", "zh-CN");
            AddLanguageSubMenuItem(languageItem, "English", "en-US");
            AddLanguageSubMenuItem(languageItem, "繁體中文", "zh-TW");
            menu.Items.Add(languageItem);
            AddMenuItem(menu, T("Settings"), (s, e) => ShowSettingsWindow());
            AddMenuSeparator(menu);

            var topItem = AddMenuItem(menu, T("AlwaysOnTopContext"), (s, e) => ToggleAlwaysOnTop());
            topItem.IsCheckable = true;
            topItem.IsChecked = alwaysOnTop;
            AddMenuItem(menu, fullscreen ? T("ExitFullscreen") : T("Fullscreen"), (s, e) => ToggleFullScreen());
            AddMenuSeparator(menu);
            var deleteItem = AddMenuItem(menu, T("DeleteImage"), (s, e) => DeleteCurrent());
            deleteItem.Foreground = ThemeBrush("Danger");
            var undoDeleteItem = AddMenuItem(menu, T("UndoDeleteContext"), (s, e) => UndoPendingDelete());
            undoDeleteItem.IsEnabled = pendingDelete != null;
            AddMenuSeparator(menu);
            AddMenuItem(menu, T("Close"), (s, e) => Close());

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
                contextMenu.Background = ThemeBrush("MenuSurface");
                contextMenu.BorderBrush = ThemeBrush("MenuBorder");
                contextMenu.BorderThickness = new Thickness(1);
                contextMenu.Padding = new Thickness(4);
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
                menuItem.Foreground = ThemeBrush("Text");
                menuItem.Background = ThemeBrush("MenuSurface");
                if (menuItem.Items.Count > 0)
                {
                    ApplyMenuTheme(menuItem);
                }
            }
        }

        private Style CreateContextMenuItemStyle()
        {
            var style = new Style(typeof(MenuItem));
            style.Setters.Add(new Setter(Control.OverridesDefaultStyleProperty, true));
            style.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Text")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("MenuSurface")));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("Separator")));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, new FontFamily("Microsoft YaHei UI")));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
            style.Setters.Add(new Setter(TextOptions.TextFormattingModeProperty, TextFormattingMode.Display));
            style.Setters.Add(new Setter(TextOptions.TextRenderingModeProperty, TextRenderingMode.Grayscale));
            style.Setters.Add(new Setter(UIElement.SnapsToDevicePixelsProperty, true));
            style.Setters.Add(new Setter(FrameworkElement.UseLayoutRoundingProperty, true));
            style.Setters.Add(new Setter(MenuItem.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            style.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 148.0));

            var border = new FrameworkElementFactory(typeof(Border), "Chrome");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            border.SetValue(Border.MarginProperty, new Thickness(1));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(0));
            border.SetValue(Border.BorderBrushProperty, ThemeBrush("Separator"));
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });

            var grid = new FrameworkElementFactory(typeof(Grid));
            grid.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
            grid.SetValue(FrameworkElement.UseLayoutRoundingProperty, true);
            border.AppendChild(grid);

            var text = new FrameworkElementFactory(typeof(TextBlock), "HeaderText");
            text.SetValue(TextBlock.MarginProperty, new Thickness(44, 6, 24, 6));
            text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            text.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Microsoft YaHei UI"));
            text.SetValue(TextBlock.FontSizeProperty, 12.0);
            text.SetValue(TextBlock.LineStackingStrategyProperty, LineStackingStrategy.BlockLineHeight);
            text.SetValue(TextBlock.LineHeightProperty, 18.0);
            text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.SetValue(TextOptions.TextFormattingModeProperty, TextFormattingMode.Display);
            text.SetValue(TextOptions.TextRenderingModeProperty, TextRenderingMode.Grayscale);
            text.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
            text.SetBinding(TextBlock.TextProperty, new Binding("Header") { RelativeSource = RelativeSource.TemplatedParent });
            text.SetBinding(TextBlock.ForegroundProperty, new Binding("Foreground") { RelativeSource = RelativeSource.TemplatedParent });
            grid.AppendChild(text);

            var leftMask = new FrameworkElementFactory(typeof(Border), "LeftMask");
            leftMask.SetValue(Border.WidthProperty, 38.0);
            leftMask.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            leftMask.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Stretch);
            leftMask.SetValue(Border.BackgroundProperty, ThemeBrush("MenuSurface"));
            leftMask.SetValue(UIElement.IsHitTestVisibleProperty, false);
            grid.AppendChild(leftMask);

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
            arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));
            arrow.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            grid.AppendChild(arrow);

            var popup = new FrameworkElementFactory(typeof(Popup), "PART_Popup");
            popup.SetValue(Popup.AllowsTransparencyProperty, true);
            popup.SetValue(Popup.FocusableProperty, false);
            popup.SetValue(Popup.PlacementProperty, PlacementMode.Right);
            popup.SetValue(Popup.HorizontalOffsetProperty, -2.0);
            popup.SetBinding(Popup.IsOpenProperty, new Binding("IsSubmenuOpen") { RelativeSource = RelativeSource.TemplatedParent });

            var popupBorder = new FrameworkElementFactory(typeof(Border));
            popupBorder.SetValue(Border.BackgroundProperty, ThemeBrush("MenuSurface"));
            popupBorder.SetValue(Border.BorderBrushProperty, ThemeBrush("MenuBorder"));
            popupBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            popupBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            popupBorder.SetValue(Border.PaddingProperty, new Thickness(4));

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
            hover.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush("MenuHover"), "LeftMask"));
            hover.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("IconHover")));
            template.Triggers.Add(hover);

            var highlighted = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
            highlighted.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("MenuHover")));
            highlighted.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush("MenuHover"), "Chrome"));
            highlighted.Setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush("MenuHover"), "LeftMask"));
            highlighted.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("IconHover")));
            template.Triggers.Add(highlighted);

            var submenu = new Trigger { Property = MenuItem.RoleProperty, Value = MenuItemRole.SubmenuHeader };
            submenu.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "SubmenuArrow"));
            template.Triggers.Add(submenu);

            var topSubmenu = new Trigger { Property = MenuItem.RoleProperty, Value = MenuItemRole.TopLevelHeader };
            topSubmenu.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "SubmenuArrow"));
            template.Triggers.Add(topSubmenu);

            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.48));
            template.Triggers.Add(disabled);

            var checkedItem = new Trigger { Property = MenuItem.IsCheckedProperty, Value = true };
            checkedItem.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Accent")));
            template.Triggers.Add(checkedItem);

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private void AddMenuSeparator(ContextMenu menu)
        {
            menu.Items.Add(new Separator { Style = CreateContextMenuSeparatorStyle() });
        }

        private Style CreateContextMenuSeparatorStyle()
        {
            var style = new Style(typeof(Separator));
            style.Setters.Add(new Setter(Control.OverridesDefaultStyleProperty, true));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(FrameworkElement.HeightProperty, 9.0));
            style.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 116.0));
            style.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch));

            var grid = new FrameworkElementFactory(typeof(Grid));
            grid.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 4, 10, 4));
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

        private MenuItem AddMenuItem(ContextMenu menu, string header, RoutedEventHandler handler)
        {
            var item = new MenuItem { Header = header };
            item.Click += handler;
            menu.Items.Add(item);
            return item;
        }

        private void AddLanguageSubMenuItem(MenuItem parent, string label, string language)
        {
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = currentLanguage == language };
            item.Click += (s, e) => SetLanguage(language);
            parent.Items.Add(item);
        }

        private void ToggleFullScreen()
        {
            if (!fullscreen)
            {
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
                sidebarColumn.Width = previousSidebarWidth;
                WindowStyle = previousWindowStyle;
                ResizeMode = previousResizeMode;
                WindowState = previousWindowState;
                Topmost = alwaysOnTop || previousTopmost;
                fullscreen = false;
            }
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
            statusText.Text = alwaysOnTop ? T("AlwaysOnTopOn") : T("AlwaysOnTopOff");
        }

        private string PendingDeleteFolder
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    AppEnglishName,
                    "PendingDeletes");
            }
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
                File.Copy(sourcePath, targetPath, false);
                File.Delete(sourcePath);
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
            }
            catch
            {
            }
        }

        private void UndoPendingDelete()
        {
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
                    restorePath = Path.Combine(folder, name + " restored" + extension);
                }

                MoveFileAllowCrossVolume(pending.TempPath, restorePath);
                pendingDelete = null;

                var folderPath = Path.GetDirectoryName(restorePath);
                LoadFolder(folderPath, restorePath);
                statusText.Text = string.Format(T("DeleteRestored"), Path.GetFileName(restorePath));
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("UndoDeleteFailed") + "\n" + ex.Message, GetAppDisplayName(), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void DeleteCurrent()
        {
            if (string.IsNullOrEmpty(imagePath)) return;

            var result = MessageBox.Show(T("DeleteConfirm") + "\n\n" + Path.GetFileName(imagePath), GetAppDisplayName(), MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result != MessageBoxResult.Yes) return;

            try
            {
                CommitPendingDelete();
                var originalPath = imagePath;
                var tempPath = CreatePendingDeletePath(originalPath);
                RemoveImageCache(originalPath);
                MoveFileAllowCrossVolume(originalPath, tempPath);
                pendingDelete = new PendingDelete
                {
                    OriginalPath = originalPath,
                    TempPath = tempPath,
                    OriginalIndex = currentIndex
                };
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("DeleteFailed") + "\n" + ex.Message, GetAppDisplayName());
                return;
            }

            var removed = currentIndex;
            files.RemoveAt(removed);
            if (fileListPopulated && removed >= 0 && removed < fileList.Items.Count)
            {
                fileList.Items.RemoveAt(removed);
            }
            if (files.Count > 0)
            {
                ShowImage(Math.Min(removed, files.Count - 1));
            }
            else
            {
                image.Source = null;
                image.Visibility = Visibility.Collapsed;
                bitmap = null;
                imagePath = null;
                currentIndex = -1;
                infoText.Text = T("NoImages");
                statusText.Text = T("NoImages");
                UpdateEmptyStateVisibility();
            }
            statusText.Text = string.Format(T("DeleteMovedToUndo"), Path.GetFileName(pendingDelete.OriginalPath));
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

            if (IsScreenshotHotkey(key, modifiers))
            {
                CaptureScreenshot();
                e.Handled = true;
                return;
            }

            if (modifiers.HasFlag(ModifierKeys.Control) && key == Key.C)
            {
                CopyPath();
                e.Handled = true;
                return;
            }

            if (modifiers.HasFlag(ModifierKeys.Control) && key == Key.Z)
            {
                UndoPendingDelete();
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
                    if (fullscreen)
                    {
                        ToggleFullScreen();
                    }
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
