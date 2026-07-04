using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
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

        private static readonly string[] CommonAssociationExtensions =
        {
            ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico", ".jfif",
            ".heic", ".heif", ".avif", ".jp2", ".jxr", ".wdp", ".raw", ".dng", ".cr2", ".cr3",
            ".nef", ".arw", ".orf", ".rw2", ".raf", ".pef", ".srw"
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
        private readonly Dictionary<string, Dictionary<string, string>> languages = new Dictionary<string, Dictionary<string, string>>();

        private int currentIndex = -1;
        private int imageLoadVersion;
        private string currentLanguage = "zh-CN";
        private string defaultZoomMode = "Fit";
        private string backgroundMode = "Dark";
        private readonly HashSet<string> selectedAssociationExtensions = new HashSet<string>(CommonAssociationExtensions, StringComparer.OrdinalIgnoreCase);
        private bool startWithImageList;
        private bool startAlwaysOnTop;
        private bool openImageOnlyOnOpen;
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
        private int folderScanVersion;
        private Point panStart;

        public MainWindow(string[] args)
        {
            Title = "ImageViwer";
            TrySetWindowIcon();
            InitializeLanguages();
            LoadSettings();
            Width = 1180;
            Height = 760;
            MinWidth = 780;
            MinHeight = 500;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brush("#111318");
            Focusable = true;

            BuildUi();
            BindEvents();
            ApplySettingsToUi(false);

            slideTimer.Interval = TimeSpan.FromSeconds(slideshowDelaySeconds);
            slideTimer.Tick += (sender, e) => NextImage();

            if (args.Length > 0)
            {
                var startupPath = args[0];
                Loaded += (sender, e) =>
                {
                    if (File.Exists(startupPath) || Directory.Exists(startupPath))
                    {
                        Dispatcher.BeginInvoke(new Action(() => OpenPath(Path.GetFullPath(startupPath))), DispatcherPriority.Background);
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
                {"Save", "保存 (Ctrl+S)"}, {"SaveAs", "另存为 (Ctrl+Shift+S)"},
                {"Slideshow", "幻灯片 (Space)"}, {"DeleteImage", "删除图片 (Delete)"},
                {"CopyPath", "复制路径"}, {"Language", "语言"}, {"ImageOnly", "纯图片模式 (B)"},
                {"AlwaysOnTop", "窗口置顶 (T)"}, {"Fullscreen", "全屏 (F11)"},
                {"Ready", "准备就绪"}, {"NoFolderLoaded", "尚未打开文件夹"},
                {"OpenImageToBegin", "打开一张图片开始"}, {"OpenImageTitle", "打开图片"},
                {"ChooseFolder", "选择图片文件夹"}, {"UnsupportedFormat", "暂不支持这个图片格式。"},
                {"NoImagesFound", "这个文件夹里没有支持的图片。"}, {"CouldNotOpen", "无法打开图片："},
                {"SlideshowRunning", "幻灯片播放中"}, {"Saved", "已保存"}, {"SavedAs", "已另存为 "},
                {"SaveFailed", "保存失败："}, {"SaveAsFailed", "另存为失败："},
                {"SaveDialogTitle", "图片另存为"}, {"PathCopied", "路径已复制"},
                {"ExitImageOnly", "退出纯图片模式"}, {"FitContext", "适应窗口"}, {"ActualContext", "实际大小"},
                {"RotateLeftContext", "左旋"}, {"RotateRightContext", "右旋"}, {"SaveContext", "保存"},
                {"SaveAsContext", "另存为..."}, {"CopyPathContext", "复制路径"}, {"AlwaysOnTopContext", "窗口置顶"},
                {"ExitFullscreen", "退出全屏"}, {"Close", "关闭"}, {"ImageOnlyOn", "纯图片模式已开启"},
                {"ImageOnlyOff", "纯图片模式已关闭"}, {"AlwaysOnTopOn", "已置顶"}, {"AlwaysOnTopOff", "已取消置顶"},
                {"DeleteConfirm", "删除这张图片？"}, {"DeleteFailed", "删除失败："}, {"NoImages", "没有图片"},
                {"LanguageChanged", "语言已切换为简体中文"},
                {"Settings", "设置"}, {"SettingsSaved", "设置已保存"}, {"GeneralSettings", "常规设置"},
                {"DefaultZoomMode", "默认缩放"}, {"Fit", "适应窗口"}, {"Actual", "实际大小"},
                {"Background", "背景"}, {"Dark", "深色"}, {"Black", "黑色"}, {"Gray", "灰色"}, {"Light", "浅色"},
                {"Transparent", "透明"}, {"Grid", "网格"}, {"OK", "确定"},
                {"SlideshowDelay", "幻灯片间隔（秒）"}, {"StartWithImageList", "启动时显示图片列表"},
                {"StartAlwaysOnTop", "启动时窗口置顶"}, {"OpenImageOnlyOnOpen", "打开图片后进入纯图片模式"},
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
                {"Save", "Save (Ctrl+S)"}, {"SaveAs", "Save as (Ctrl+Shift+S)"},
                {"Slideshow", "Slideshow (Space)"}, {"DeleteImage", "Delete image (Delete)"},
                {"CopyPath", "Copy path"}, {"Language", "Language"}, {"ImageOnly", "Image-only mode (B)"},
                {"AlwaysOnTop", "Always on top (T)"}, {"Fullscreen", "Fullscreen (F11)"},
                {"Ready", "Ready"}, {"NoFolderLoaded", "No folder loaded"},
                {"OpenImageToBegin", "Open an image to begin"}, {"OpenImageTitle", "Open image"},
                {"ChooseFolder", "Choose image folder"}, {"UnsupportedFormat", "This image format is not supported yet."},
                {"NoImagesFound", "No supported images were found in this folder."}, {"CouldNotOpen", "Could not open image:"},
                {"SlideshowRunning", "Slideshow running"}, {"Saved", "Saved"}, {"SavedAs", "Saved as "},
                {"SaveFailed", "Save failed:"}, {"SaveAsFailed", "Save as failed:"},
                {"SaveDialogTitle", "Save image as"}, {"PathCopied", "Path copied"},
                {"ExitImageOnly", "Exit image-only mode"}, {"FitContext", "Fit to window"}, {"ActualContext", "Actual size"},
                {"RotateLeftContext", "Rotate left"}, {"RotateRightContext", "Rotate right"}, {"SaveContext", "Save"},
                {"SaveAsContext", "Save as..."}, {"CopyPathContext", "Copy path"}, {"AlwaysOnTopContext", "Always on top"},
                {"ExitFullscreen", "Exit fullscreen"}, {"Close", "Close"}, {"ImageOnlyOn", "Image-only mode on"},
                {"ImageOnlyOff", "Image-only mode off"}, {"AlwaysOnTopOn", "Always on top"}, {"AlwaysOnTopOff", "Always on top off"},
                {"DeleteConfirm", "Delete this image?"}, {"DeleteFailed", "Delete failed:"}, {"NoImages", "No images"},
                {"LanguageChanged", "Language changed to English"},
                {"Settings", "Settings"}, {"SettingsSaved", "Settings saved"}, {"GeneralSettings", "General settings"},
                {"DefaultZoomMode", "Default zoom"}, {"Fit", "Fit to window"}, {"Actual", "Actual size"},
                {"Background", "Background"}, {"Dark", "Dark"}, {"Black", "Black"}, {"Gray", "Gray"}, {"Light", "Light"},
                {"Transparent", "Transparent"}, {"Grid", "Grid"}, {"OK", "OK"},
                {"SlideshowDelay", "Slideshow interval (seconds)"}, {"StartWithImageList", "Show image list on startup"},
                {"StartAlwaysOnTop", "Always on top on startup"}, {"OpenImageOnlyOnOpen", "Open images in image-only mode"},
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
            zhTw["Save"] = "儲存 (Ctrl+S)"; zhTw["SaveAs"] = "另存新檔 (Ctrl+Shift+S)";
            zhTw["Slideshow"] = "投影片播放 (Space)"; zhTw["DeleteImage"] = "刪除圖片 (Delete)";
            zhTw["CopyPath"] = "複製路徑"; zhTw["Language"] = "語言"; zhTw["ImageOnly"] = "純圖片模式 (B)";
            zhTw["AlwaysOnTop"] = "視窗置頂 (T)"; zhTw["Fullscreen"] = "全螢幕 (F11)";
            zhTw["Ready"] = "準備就緒"; zhTw["NoFolderLoaded"] = "尚未開啟資料夾";
            zhTw["OpenImageToBegin"] = "開啟一張圖片開始"; zhTw["OpenImageTitle"] = "開啟圖片";
            zhTw["ChooseFolder"] = "選擇圖片資料夾"; zhTw["UnsupportedFormat"] = "暫不支援這個圖片格式。";
            zhTw["NoImagesFound"] = "這個資料夾裡沒有支援的圖片。"; zhTw["CouldNotOpen"] = "無法開啟圖片：";
            zhTw["SlideshowRunning"] = "投影片播放中"; zhTw["Saved"] = "已儲存"; zhTw["SavedAs"] = "已另存為 ";
            zhTw["SaveFailed"] = "儲存失敗："; zhTw["SaveAsFailed"] = "另存新檔失敗：";
            zhTw["SaveDialogTitle"] = "圖片另存新檔"; zhTw["PathCopied"] = "路徑已複製";
            zhTw["ExitImageOnly"] = "退出純圖片模式"; zhTw["FitContext"] = "適應視窗"; zhTw["ActualContext"] = "實際大小";
            zhTw["RotateLeftContext"] = "左旋"; zhTw["RotateRightContext"] = "右旋"; zhTw["SaveContext"] = "儲存";
            zhTw["SaveAsContext"] = "另存新檔..."; zhTw["CopyPathContext"] = "複製路徑"; zhTw["AlwaysOnTopContext"] = "視窗置頂";
            zhTw["ExitFullscreen"] = "退出全螢幕"; zhTw["Close"] = "關閉"; zhTw["ImageOnlyOn"] = "純圖片模式已開啟";
            zhTw["ImageOnlyOff"] = "純圖片模式已關閉"; zhTw["AlwaysOnTopOn"] = "已置頂"; zhTw["AlwaysOnTopOff"] = "已取消置頂";
            zhTw["DeleteConfirm"] = "刪除這張圖片？"; zhTw["DeleteFailed"] = "刪除失敗："; zhTw["NoImages"] = "沒有圖片";
            zhTw["LanguageChanged"] = "語言已切換為繁體中文";
            zhTw["Settings"] = "設定"; zhTw["SettingsSaved"] = "設定已儲存"; zhTw["GeneralSettings"] = "一般設定";
            zhTw["DefaultZoomMode"] = "預設縮放"; zhTw["Fit"] = "適應視窗"; zhTw["Actual"] = "實際大小";
            zhTw["Background"] = "背景"; zhTw["Dark"] = "深色"; zhTw["Black"] = "黑色"; zhTw["Gray"] = "灰色"; zhTw["Light"] = "淺色";
            zhTw["Transparent"] = "透明"; zhTw["Grid"] = "網格"; zhTw["OK"] = "確定";
            zhTw["SlideshowDelay"] = "投影片間隔（秒）"; zhTw["StartWithImageList"] = "啟動時顯示圖片列表";
            zhTw["StartAlwaysOnTop"] = "啟動時視窗置頂"; zhTw["OpenImageOnlyOnOpen"] = "開啟圖片後進入純圖片模式";
            zhTw["Cancel"] = "取消"; zhTw["Apply"] = "套用"; zhTw["RegisterAssociations"] = "註冊圖片檔案關聯";
            zhTw["RegisterAssociationsHint"] = "關聯 jpg/png/webp/tif/ico/raw 等常見圖片格式";
            zhTw["RegisterStarted"] = "已啟動檔案關聯註冊，請在彈出的系統管理員視窗中確認。";
            zhTw["AssociationsApplied"] = "檔案格式關聯已套用";
            zhTw["RegisterFailed"] = "啟動檔案關聯註冊失敗：";
            zhTw["UnsupportedSave"] = "此格式不能直接儲存。請使用另存新檔並選擇 PNG、JPEG、BMP、GIF、TIFF 或 WDP。";
            languages["zh-TW"] = zhTw;
        }

        private string T(string key)
        {
            Dictionary<string, string> table;
            if (languages.TryGetValue(currentLanguage, out table) && table.ContainsKey(key)) return table[key];
            if (languages.TryGetValue("en-US", out table) && table.ContainsKey(key)) return table[key];
            return key;
        }

        private string SettingsPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ImageViwer",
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
                "AssociationExtensions=" + string.Join(";", selectedAssociationExtensions.ToArray()),
                "StartWithImageList=" + (startWithImageList ? "true" : "false"),
                "StartAlwaysOnTop=" + (startAlwaysOnTop ? "true" : "false"),
                "OpenImageOnlyOnOpen=" + (openImageOnlyOnOpen ? "true" : "false"),
                "SlideshowDelaySeconds=" + slideshowDelaySeconds
            });
        }

        private void ApplySettingsToUi(bool updateStatus)
        {
            ApplyBackgroundMode();
            alwaysOnTop = startAlwaysOnTop;
            Topmost = alwaysOnTop || fullscreen;
            slideTimer.Interval = TimeSpan.FromSeconds(slideshowDelaySeconds);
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
                statusText.Text = T("SettingsSaved");
            }
        }

        private void ApplyBackgroundMode()
        {
            var color = "#111318";
            if (backgroundMode == "Black") color = "#000000";
            else if (backgroundMode == "Light") color = "#F3F4F6";
            else if (backgroundMode == "Gray") color = "#2B2F36";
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
            group.Children.Add(new GeometryDrawing(Brush("#F0F1F3"), null, new RectangleGeometry(new Rect(0, 0, 20, 20))));
            group.Children.Add(new GeometryDrawing(Brush("#D8DADF"), null, new RectangleGeometry(new Rect(0, 0, 10, 10))));
            group.Children.Add(new GeometryDrawing(Brush("#D8DADF"), null, new RectangleGeometry(new Rect(10, 10, 10, 10))));
            var brush = new DrawingBrush(group)
            {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, 20, 20),
                ViewportUnits = BrushMappingMode.Absolute,
                Stretch = Stretch.None
            };
            brush.Freeze();
            return brush;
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

            sidebarToggleButton = AddIconButton(leftTools, "\uE8A5", T("ShowImageList"), (s, e) => ToggleSidebar());
            AddIconButton(leftTools, "\uE8E5", T("OpenImage"), (s, e) => ChooseImage());
            AddIconButton(leftTools, "\uED43", T("OpenFolder"), (s, e) => ChooseFolder());
            AddIconButton(leftTools, "\uE72B", T("PreviousImage"), (s, e) => PreviousImage());
            AddIconButton(leftTools, "\uE72A", T("NextImage"), (s, e) => NextImage());
            AddIconButton(leftTools, "\uE740", T("FitToWindow"), (s, e) => FitImage());
            AddTextButton(leftTools, "1:1", T("ActualSize"), (s, e) => ActualSize());
            AddIconButton(leftTools, "\uE71F", T("ZoomOut"), (s, e) => SetZoom(zoom / 1.15));
            AddIconButton(leftTools, "\uE710", T("ZoomIn"), (s, e) => SetZoom(zoom * 1.15));
            AddIconButton(leftTools, "\uE7AD", T("RotateLeft"), (s, e) => RotateLeft());
            AddIconButton(leftTools, "\uE7AD", T("RotateRight"), (s, e) => RotateRight(), 180);
            AddIconButton(leftTools, "\uE74E", T("Save"), (s, e) => SaveCurrent());
            AddIconButton(leftTools, "\uE792", T("SaveAs"), (s, e) => SaveAs());
            AddIconButton(leftTools, "\uE768", T("Slideshow"), (s, e) => ToggleSlideshow());
            AddIconButton(leftTools, "\uE74D", T("DeleteImage"), (s, e) => DeleteCurrent());

            var rightTools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            toolbarGrid.Children.Add(rightTools);
            AddIconButton(rightTools, "\uE713", T("Settings"), (s, e) => ShowSettingsWindow());
            AddIconButton(rightTools, "\uE8C8", T("CopyPath"), (s, e) => CopyPath());
            AddTextButton(rightTools, "Lang", T("Language"), (s, e) => ShowLanguageMenu());
            AddIconButton(rightTools, "\uE73F", T("ImageOnly"), (s, e) => ToggleImageOnlyMode());
            AddIconButton(rightTools, "\uE718", T("AlwaysOnTop"), (s, e) => ToggleAlwaysOnTop());
            AddIconButton(rightTools, "\uE740", T("Fullscreen"), (s, e) => ToggleFullScreen());

            statusBorder.Background = Brush("#20242D");
            statusBorder.Padding = new Thickness(10, 6, 10, 6);
            DockPanel.SetDock(statusBorder, Dock.Bottom);
            rootPanel.Children.Add(statusBorder);
            statusText.Text = T("Ready");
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
            ApplyModernScrollBarStyle(viewer);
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
                Height = 520,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Brush("#20242D")
            };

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
                Foreground = Brush("#EEF3FF"),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 14)
            };
            root.Children.Add(title);

            var languageBox = AddSettingsCombo(root, T("Language"), new[] { "\u7b80\u4f53\u4e2d\u6587", "English", "\u7e41\u9ad4\u4e2d\u6587" });
            languageBox.SelectedIndex = currentLanguage == "en-US" ? 1 : currentLanguage == "zh-TW" ? 2 : 0;

            var zoomBox = AddSettingsCombo(root, T("DefaultZoomMode"), new[] { T("Fit"), T("Actual") });
            zoomBox.SelectedIndex = defaultZoomMode == "Actual" ? 1 : 0;

            var backgroundBox = AddSettingsCombo(root, T("Background"), new[] { T("Dark"), T("Black"), T("Gray"), T("Light"), T("Transparent"), T("Grid") });
            backgroundBox.SelectedIndex = backgroundMode == "Black" ? 1 : backgroundMode == "Gray" ? 2 : backgroundMode == "Light" ? 3 : backgroundMode == "Transparent" ? 4 : backgroundMode == "Grid" ? 5 : 0;

            var delayBox = AddSettingsCombo(root, T("SlideshowDelay"), new[] { "1", "2", "3", "5", "8", "10", "15", "30", "60" });
            delayBox.SelectedItem = slideshowDelaySeconds.ToString();
            if (delayBox.SelectedIndex < 0) delayBox.SelectedIndex = 2;

            var listCheck = AddSettingsCheckBox(root, T("StartWithImageList"), startWithImageList);
            var topCheck = AddSettingsCheckBox(root, T("StartAlwaysOnTop"), startAlwaysOnTop);
            var imageOnlyCheck = AddSettingsCheckBox(root, T("OpenImageOnlyOnOpen"), openImageOnlyOnOpen);

            var associationHint = new TextBlock
            {
                Text = T("RegisterAssociationsHint"),
                Foreground = Brush("#8D98AB"),
                FontFamily = new FontFamily("Segoe UI"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 14, 0, 6)
            };
            root.Children.Add(associationHint);

            var associationChecks = new List<CheckBox>();
            var associationPanel = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            root.Children.Add(associationPanel);
            foreach (var ext in CommonAssociationExtensions)
            {
                var check = new CheckBox
                {
                    Content = ext,
                    Tag = ext,
                    IsChecked = selectedAssociationExtensions.Contains(ext),
                    Foreground = Brush("#DDE5F4"),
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
                defaultZoomMode = zoomBox.SelectedIndex == 1 ? "Actual" : "Fit";
                backgroundMode = backgroundBox.SelectedIndex == 1 ? "Black" : backgroundBox.SelectedIndex == 2 ? "Gray" : backgroundBox.SelectedIndex == 3 ? "Light" : backgroundBox.SelectedIndex == 4 ? "Transparent" : backgroundBox.SelectedIndex == 5 ? "Grid" : "Dark";
                int seconds;
                if (int.TryParse((string)delayBox.SelectedItem, out seconds)) slideshowDelaySeconds = Math.Max(1, Math.Min(seconds, 60));
                startWithImageList = listCheck.IsChecked == true;
                startAlwaysOnTop = topCheck.IsChecked == true;
                openImageOnlyOnOpen = imageOnlyCheck.IsChecked == true;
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

        private ComboBox AddSettingsCombo(Panel root, string label, string[] values)
        {
            var text = new TextBlock
            {
                Text = label,
                Foreground = Brush("#DDE5F4"),
                FontFamily = new FontFamily("Segoe UI"),
                Margin = new Thickness(0, 6, 0, 4)
            };
            root.Children.Add(text);
            var combo = new ComboBox
            {
                Height = 28,
                FontFamily = new FontFamily("Segoe UI"),
                Margin = new Thickness(0, 0, 0, 8)
            };
            foreach (var value in values) combo.Items.Add(value);
            root.Children.Add(combo);
            return combo;
        }

        private CheckBox AddSettingsCheckBox(Panel root, string label, bool value)
        {
            var check = new CheckBox
            {
                Content = label,
                IsChecked = value,
                Foreground = Brush("#DDE5F4"),
                FontFamily = new FontFamily("Segoe UI"),
                Margin = new Thickness(0, 6, 0, 2)
            };
            root.Children.Add(check);
            return check;
        }

        private Button CreateSettingsButton(string text)
        {
            return new Button
            {
                Content = text,
                MinWidth = 76,
                Height = 30,
                Padding = new Thickness(12, 4, 12, 4),
                Foreground = Brush("#EEF3FF"),
                Background = Brush("#2A2F3A"),
                BorderBrush = Brush("#3A4150"),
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
                const string progId = "ImageViwer.Image";

                using (var progKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + progId))
                {
                    progKey.SetValue("", "ImageViwer Image");
                }
                using (var iconKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + progId + @"\DefaultIcon"))
                {
                    iconKey.SetValue("", "\"" + exe + "\",0");
                }
                using (var commandKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + progId + @"\shell\open\command"))
                {
                    commandKey.SetValue("", command);
                }

                using (var appKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\ImageViwer.exe"))
                {
                    appKey.SetValue("", "ImageViwer");
                    appKey.SetValue("FriendlyAppName", "ImageViwer");
                    appKey.SetValue("ApplicationCompany", "ImageViwer");
                    appKey.SetValue("ApplicationDescription", "Lightweight image viewer");
                    appKey.SetValue("ApplicationIcon", "\"" + exe + "\",0");
                }
                using (var appCommandKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\ImageViwer.exe\shell\open\command"))
                {
                    appCommandKey.SetValue("", command);
                }
                using (var appTypesKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\ImageViwer.exe\SupportedTypes"))
                {
                    foreach (var ext in selected) appTypesKey.SetValue(ext, "");
                }
                using (var appAssocKey = Registry.CurrentUser.CreateSubKey(@"Software\ImageViwer\Capabilities\FileAssociations"))
                {
                    foreach (var ext in selected) appAssocKey.SetValue(ext, progId);
                }
                using (var appCapabilitiesKey = Registry.CurrentUser.CreateSubKey(@"Software\ImageViwer\Capabilities"))
                {
                    appCapabilitiesKey.SetValue("ApplicationName", "ImageViwer");
                    appCapabilitiesKey.SetValue("ApplicationDescription", "Lightweight image viewer");
                    appCapabilitiesKey.SetValue("ApplicationIcon", "\"" + exe + "\",0");
                }
                using (var registeredApps = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
                {
                    registeredApps.SetValue("ImageViwer", @"Software\ImageViwer\Capabilities");
                }

                foreach (var ext in selected)
                {
                    using (var openWithProgIds = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext + @"\OpenWithProgids"))
                    {
                        openWithProgIds.SetValue(progId, new byte[0], RegistryValueKind.Binary);
                    }
                    using (var extAppProgIds = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + ext + @"\OpenWithProgids"))
                    {
                        extAppProgIds.SetValue(progId, new byte[0], RegistryValueKind.Binary);
                    }
                    using (var openWithList = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + ext + @"\OpenWithList"))
                    {
                        openWithList.SetValue("a", "ImageViwer.exe");
                        openWithList.SetValue("MRUList", "a");
                    }
                    using (var shellKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\SystemFileAssociations\" + ext + @"\shell\ImageViwer"))
                    {
                        shellKey.SetValue("MUIVerb", "Open with ImageViwer");
                        shellKey.SetValue("Icon", "\"" + exe + "\",0");
                    }
                    using (var shellCommandKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\SystemFileAssociations\" + ext + @"\shell\ImageViwer\command"))
                    {
                        shellCommandKey.SetValue("", command);
                    }

                    using (var userChoice = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + ext + @"\UserChoice"))
                    {
                        if (userChoice == null)
                        {
                            using (var extKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext))
                            {
                                extKey.SetValue("", progId);
                            }
                        }
                    }
                }

                statusText.Text = T("AssociationsApplied");
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("RegisterFailed") + "\n" + ex.Message, "ImageViwer", MessageBoxButton.OK, MessageBoxImage.Error);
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
            scrollBarStyle.Setters.Add(new Setter(ScrollBar.ForegroundProperty, Brush("#DDE5F4")));

            var thumbStyle = new Style(typeof(Thumb));
            thumbStyle.Setters.Add(new Setter(Thumb.BackgroundProperty, Brush("#88DDE5F4")));
            thumbStyle.Setters.Add(new Setter(Thumb.BorderBrushProperty, Brushes.Transparent));
            thumbStyle.Setters.Add(new Setter(Thumb.BorderThicknessProperty, new Thickness(0)));
            thumbStyle.Setters.Add(new Setter(Thumb.OpacityProperty, 0.72));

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
                MessageBox.Show(T("UnsupportedFormat"), "ImageViwer");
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

            var items = Directory.EnumerateFiles(folder)
                .Where(IsImageFile)
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (items.Count == 0)
            {
                MessageBox.Show(T("NoImagesFound"), "ImageViwer");
                return;
            }

            files.Clear();
            files.AddRange(items);
            fileListPopulated = false;
            if (sidebarVisible)
            {
                PopulateFileList();
            }
            else
            {
                fileList.Items.Clear();
            }

            folderText.Text = folder;
            var index = selectedPath == null ? 0 : files.FindIndex(x => string.Equals(x, selectedPath, StringComparison.OrdinalIgnoreCase));
            ShowImage(index >= 0 ? index : 0);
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
            var loadVersion = ++imageLoadVersion;
            currentIndex = index;
            imagePath = path;
            fitToWindow = true;
            bitmapIsFullResolution = false;
            rotate.Angle = 0;
            translate.X = 0;
            translate.Y = 0;
            Title = Path.GetFileName(path) + " - ImageViwer";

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
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                BitmapImage loaded;
                try
                {
                    using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        loaded = new BitmapImage();
                        loaded.BeginInit();
                        loaded.CacheOption = BitmapCacheOption.OnLoad;
                        loaded.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                        if (initialDecodeSize > 0)
                        {
                            loaded.DecodePixelWidth = initialDecodeSize;
                        }
                        loaded.StreamSource = stream;
                        loaded.EndInit();
                        loaded.Freeze();
                    }
                }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (loadVersion == imageLoadVersion)
                        {
                            MessageBox.Show(T("CouldNotOpen") + "\n" + path + "\n\n" + ex.Message, "ImageViwer");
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
                    image.Source = bitmap;
                    UpdateInfoText(path, fileInfo.Length);
                    BeginLoadOriginalImageSize(path, fileInfo.Length);
                    ApplyDefaultViewAfterImageLoaded();
                }), DispatcherPriority.Background);
            });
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
        }

        private void UpdateInfoText(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            UpdateInfoText(path, new FileInfo(path).Length);
        }

        private void UpdateInfoText(string path, long fileLength)
        {
            infoText.Text = string.Format(
                "{0} / {1}\n{2} x {3}px\n{4}",
                currentIndex + 1,
                files.Count,
                originalPixelWidth,
                originalPixelHeight,
                FormatBytes(fileLength));
        }

        private void SetOriginalImageSize(string path)
        {
            originalPixelWidth = bitmap == null ? 0 : bitmap.PixelWidth;
            originalPixelHeight = bitmap == null ? 0 : bitmap.PixelHeight;
            try
            {
                using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                    originalPixelWidth = frame.PixelWidth;
                    originalPixelHeight = frame.PixelHeight;
                }
            }
            catch
            {
            }
        }

        private void BeginLoadOriginalImageSize(string path, long fileLength)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                int width = originalPixelWidth;
                int height = originalPixelHeight;
                try
                {
                    using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                        width = frame.PixelWidth;
                        height = frame.PixelHeight;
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
                    UpdateInfoText(path, fileLength);
                }), DispatcherPriority.Background);
            });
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
                using (var stream = File.Open(imagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var loaded = new BitmapImage();
                    loaded.BeginInit();
                    loaded.CacheOption = BitmapCacheOption.OnLoad;
                    loaded.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    loaded.StreamSource = stream;
                    loaded.EndInit();
                    loaded.Freeze();

                    bitmap = loaded;
                    bitmapIsFullResolution = true;
                    image.Source = bitmap;
                    originalPixelWidth = bitmap.PixelWidth;
                    originalPixelHeight = bitmap.PixelHeight;
                    UpdateInfoText(imagePath);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("CouldNotOpen") + "\n" + imagePath + "\n\n" + ex.Message, "ImageViwer");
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
                statusText.Text = T("Saved");
            }
            catch (NotSupportedException)
            {
                SaveAs();
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("SaveFailed") + "\n" + ex.Message, "ImageViwer", MessageBoxButton.OK, MessageBoxImage.Error);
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
                statusText.Text = T("SavedAs") + Path.GetFileName(dialog.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("SaveAsFailed") + "\n" + ex.Message, "ImageViwer", MessageBoxButton.OK, MessageBoxImage.Error);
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

        private void CopyPath()
        {
            if (string.IsNullOrEmpty(imagePath)) return;
            Clipboard.SetText(imagePath);
            statusText.Text = T("PathCopied");
        }

        private void ShowImageContextMenu()
        {
            var menu = new ContextMenu();

            if (imageOnlyMode)
            {
                AddMenuItem(menu, T("ExitImageOnly"), (s, e) => ToggleImageOnlyMode());
                menu.Items.Add(new Separator());
            }

            AddMenuItem(menu, T("PreviousImage"), (s, e) => PreviousImage());
            AddMenuItem(menu, T("NextImage"), (s, e) => NextImage());
            menu.Items.Add(new Separator());
            AddMenuItem(menu, T("FitContext"), (s, e) => FitImage());
            AddMenuItem(menu, T("ActualContext"), (s, e) => ActualSize());
            AddMenuItem(menu, T("RotateLeftContext"), (s, e) => RotateLeft());
            AddMenuItem(menu, T("RotateRightContext"), (s, e) => RotateRight());
            menu.Items.Add(new Separator());
            AddMenuItem(menu, T("SaveContext"), (s, e) => SaveCurrent());
            AddMenuItem(menu, T("SaveAsContext"), (s, e) => SaveAs());
            AddMenuItem(menu, T("CopyPathContext"), (s, e) => CopyPath());
            menu.Items.Add(new Separator());
            var languageItem = new MenuItem { Header = T("Language") };
            AddLanguageSubMenuItem(languageItem, "简体中文", "zh-CN");
            AddLanguageSubMenuItem(languageItem, "English", "en-US");
            AddLanguageSubMenuItem(languageItem, "繁體中文", "zh-TW");
            menu.Items.Add(languageItem);
            AddMenuItem(menu, T("Settings"), (s, e) => ShowSettingsWindow());
            menu.Items.Add(new Separator());

            var topItem = AddMenuItem(menu, T("AlwaysOnTopContext"), (s, e) => ToggleAlwaysOnTop());
            topItem.IsCheckable = true;
            topItem.IsChecked = alwaysOnTop;
            AddMenuItem(menu, fullscreen ? T("ExitFullscreen") : T("Fullscreen"), (s, e) => ToggleFullScreen());
            menu.Items.Add(new Separator());
            AddMenuItem(menu, T("Close"), (s, e) => Close());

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

        private void DeleteCurrent()
        {
            if (string.IsNullOrEmpty(imagePath)) return;

            var result = MessageBox.Show(T("DeleteConfirm") + "\n\n" + Path.GetFileName(imagePath), "ImageViwer", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result != MessageBoxResult.Yes) return;

            try
            {
                FileSystem.DeleteFile(imagePath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }
            catch (Exception ex)
            {
                MessageBox.Show(T("DeleteFailed") + "\n" + ex.Message, "ImageViwer");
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
                infoText.Text = T("NoImages");
                statusText.Text = T("NoImages");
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
                    Close();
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
