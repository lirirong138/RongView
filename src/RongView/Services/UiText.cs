using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.VisualBasic;

namespace RongView
{
    internal static class UiText
    {
        internal static string Language = "zh-CN";
        private static readonly Dictionary<string, string> English = new Dictionary<string, string>
        {
            { "无法联系已打开的看图窗口。请从任务栏或托盘打开它后重试；若仍无响应，请退出该窗口再重新打开。", "Cannot contact the open viewer. Open it from the taskbar or system tray and try again. If it is unresponsive, exit that window and reopen the image." },
            { "截图翻译 · 中文", "Screenshot translation · Chinese" },
            { "提取文字", "Extract text" },
            { "正在识别截图中的文字…", "Recognizing text in the screenshot…" },
            { "联网翻译：仅将识别原文发送至 Google 翻译。", "Online translation: only the recognized text is sent to Google Translate." },
            { "截图预览", "Screenshot preview" },
            { "中文译文，可编辑并复制", "Chinese translation, editable and ready to copy" },
            { "识别结果，可编辑并复制", "Recognized text, editable and ready to copy" },
            { "中文译文", "Chinese translation" },
            { "识别结果", "Recognized text" },
            { "识别原文，可校对后重新翻译", "Recognized source text; edit and translate again" },
            { "识别原文", "Source text" },
            { "重新翻译", "Translate again" },
            { "复制原文", "Copy source" },
            { "原文已复制。", "Source text copied." },
            { "停止等待", "Stop waiting" },
            { "复制已有译文", "Copy partial translation" },
            { "正在翻译第 {0}/{1} 段…", "Translating section {0} of {1}…" },
            { "连接暂时中断，正在自动重试一次…", "Connection interrupted. Retrying once…" },
            { "已停止等待，原文和已有译文已保留。可重新翻译或打开网页继续。", "Stopped waiting. Source and existing translation are retained. Retry or continue on the website." },
            { "等待时间较长，已停止请求。原文和已有译文已保留，可重试或使用网页翻译。", "The request took too long and was stopped. Source and existing translation are retained. Retry or use the website." },
            { "已保留 {0}/{1} 段译文，重试会复用已完成的段落。", "Retained {0} of {1} translated sections. Retry reuses completed sections." },
            { "{0} 秒后重试", "Retry in {0}s" },
            { "服务正在限制请求，倒计时结束后可重试；现在可以复制原文或打开网页翻译。", "Requests are temporarily limited. Retry after the countdown, or copy the source / use the website now." },
            { "等待较久，可以停止等待，或直接打开网页继续翻译。", "This is taking a while. Stop waiting or continue translating on the website." },
            { "Google 翻译请求较多，已暂停重试。原文已保留，可复制原文或使用网页翻译。", "Google Translate is limiting requests. Retries are paused. Copy the retained source or use the website." },
            { "翻译连接超时。可重试，或打开网页翻译；原文已保留。", "Translation timed out. Retry or use the website; the source is retained." },
            { "无法建立安全的翻译连接。请检查网络或使用网页翻译；原文已保留。", "A secure translation connection could not be established. Check your network or use the website; the source is retained." },
            { "翻译连接中断。可重试，或打开网页翻译；原文已保留。", "The translation connection was interrupted. Retry or use the website; the source is retained." },
            { "翻译服务繁忙。可稍后重试，或使用网页翻译；原文已保留。", "Translation is busy. Retry later or use the website; the source is retained." },
            { "翻译服务未接受请求。可使用网页翻译；原文已保留。", "The translation service did not accept the request. Use the website; the source is retained." },
            { "网页翻译", "Open web translator" },
            { "复制完整原文并打开 Google 翻译网页", "Copy all source text and open Google Translate" },
            { "原文已修改，点击“重新翻译”更新中文译文。", "Source text changed. Choose Translate again to update the Chinese translation." },
            { "复制译文", "Copy translation" },
            { "复制文字", "Copy text" },
            { "返回截图", "Back to screenshot" },
            { "未识别到文字。可以返回截图，重新选择更清晰的文字区域。", "No text found. Return to the screenshot and select a clearer text region." },
            { "识别完成，可修改文字后复制。", "Recognition complete. Edit the text and copy it." },
            { "正在翻译成中文…", "Translating into Chinese…" },
            { "翻译完成，可编辑并复制中文译文。", "Translation complete. Edit and copy the Chinese translation." },
            { "复制原文失败，请重试。", "Could not copy the source text. Please try again." },
            { "原文已复制，已打开 Google 翻译网页。长文本可在网页中粘贴；关闭此窗口返回截图。", "Source text copied and Google Translate opened. Paste longer text on the website. Close this window to return to the screenshot." },
            { "原文已复制，但未能打开浏览器。请手动打开 Google 翻译后粘贴。", "Source text copied, but the browser could not open. Open Google Translate and paste the text." },
            { "译文已复制。", "Translation copied." },
            { "文字已复制。", "Text copied." },
            { "复制失败，结果已保留，请重试。", "Copy failed. Your text is retained; please try again." },
            { "翻译成中文（联网）", "Translate into Chinese (online)" },
            { "翻译成中文", "Translate into Chinese" },
            { "翻译", "Translate" },
            { "截图文字过多，请缩小选区后再翻译（最多 30000 个字符）。", "Too much text. Select a smaller area (30,000 characters maximum)." },
            { "翻译服务未返回译文，请稍后重试。识别原文已保留。", "No translation returned. Try again later; the source text is retained." },
            { "翻译服务暂时不可用，请稍后重试。", "Translation is temporarily unavailable. Try again later." },
            { "翻译服务返回了异常结果，请稍后重试。", "The translation response was invalid. Try again later." },
            { "Google 翻译暂时限制了请求。请稍后重试，或点击“网页翻译”继续。识别原文已保留。", "Google Translate temporarily limited requests. Try again later or open the web translator. The source text is retained." },
            { "无法连接 Google 翻译或请求超时，请检查网络后点击“重新翻译”。识别原文已保留。", "Google Translate could not be reached or timed out. Check your connection and translate again. The source text is retained." },
            { "翻译连接已中断，请检查网络后点击“重新翻译”。识别原文已保留。", "The translation connection was interrupted. Check your connection and translate again. The source text is retained." },
            { "翻译服务返回了无法读取的结果，请稍后重试。识别原文已保留。", "The translation response could not be read. Try again later; the source text is retained." },
            { "当前系统无法使用文字识别。需要 Windows 10/11，并安装相应的文字识别语言包。", "Text recognition requires Windows 10/11 and an installed OCR language pack." },
            { "未找到可用的文字识别语言包。请在 Windows 设置 → 时间和语言 → 语言选项中安装中文或所需语言的文字识别功能。", "No OCR language pack found. Install text recognition for your language in Windows Settings > Time & language > Language options." },
            { "文字识别失败，请重试，或检查 Windows 的文字识别语言包。", "Text recognition failed. Try again or check your Windows OCR language packs." },
            { "检测到可恢复的删除，按 Ctrl+Z 恢复。", "A deleted image can be recovered with Ctrl+Z." },
            { "检测在本机执行，不上传图片。样本成功不代表同格式的所有编码变体均支持。GIF 支持动画播放，其他多页格式当前仅预览第一页。", "Tests run locally without uploading images. A successful sample does not guarantee every encoding variant. GIF animations play automatically; other multi-page formats preview the first page only." },
            { "正在检测…", "Checking…" },
            { "检测一个实际文件…", "Test an image file…" },
            { "图片格式支持", "Image format support" },
            { "预览解码成功；帧/页数：", "Preview decoded; frames/pages: " },
            { "全屏截图", "Full-screen screenshot" },
            { "自定义截图", "Capture region" },
            { "当前截图快捷键：", "Screenshot shortcut: " },
            { "文件或目录不存在，或暂时无法访问。", "The file or folder is missing or inaccessible." },
            { "启用幻灯片快捷键（默认关闭）", "Enable slideshow shortcut (off by default)" },
            { "幻灯片快捷键", "Slideshow shortcut" },
            { "开启后仅在看图窗口使用；默认 Space（空格）开始/停止。启用快捷键不会立即开始播放。", "When enabled, the shortcut works in the viewer only. Space starts/stops by default. Enabling the shortcut does not start playback." },
            { "幻灯片快捷键与截图快捷键相同，请更换一个。", "The slideshow and screenshot shortcuts conflict. Choose another shortcut." },
            { "正在打开：", "Opening: " },
            { " 帧（动画预览）", " frames (animated preview)" },
            { "包含 ", "Contains " },
            { " 页；当前仅显示第一页", " pages; showing the first only" },
            { "停止幻灯片", "Stop slideshow" },
            { "没有修改，原文件保持不变。", "No changes; the original file was not rewritten." },
            { "多帧/多页原文件已保护。请使用另存为导出副本。", "The multi-frame/page original is protected. Use Save As to export a copy." },
            { "仅导出第一帧/页？其他帧/页不会包含在副本中，原文件保持不变。", "Export only the first frame/page? Other frames/pages will not be included in this copy. The original stays unchanged." },
            { "仅调整并导出第一帧/页？原文件保持不变。", "Resize and export the first frame/page only? The original stays unchanged." },
            { "刷新目录", "Refresh folder" },
            { "幻灯片", "Slideshow" },
            { "GIF 动画无法继续播放，可重新打开。", "GIF playback failed. Reopen the image to retry." },
            { "没有可撤销的删除。", "There is no deletion to undo." },
            { "正在处理图片，请稍候。", "An image operation is in progress." },
            { "图片正在加载。", "The image is loading." },
            { "请先打开一张图片。", "Open an image first." },
            { "至少需要两张图片。", "At least two images are required." },
            { "目录暂时无法监视，正在重试。可按 F5 刷新。", "Folder monitoring is unavailable; retrying. Press F5 to refresh." },
            { "可继续切图，或按 F5 重试。", "Continue browsing, or press F5 to retry." },
        };

        private static readonly Dictionary<string, string> Canonical = CreateCanonicalTexts();

        private static Dictionary<string, string> CreateCanonicalTexts()
        {
            var result = new Dictionary<string, string>();
            foreach (var pair in English)
            {
                result[pair.Key] = pair.Key;
                result[pair.Value] = pair.Key;
                result[Traditional(pair.Key)] = pair.Key;
            }
            return result;
        }

        private static string Traditional(string text)
        {
            try { return Strings.StrConv(text, VbStrConv.TraditionalChinese, 0x404).Replace("複制", "複製").Replace("復制", "複製"); }
            catch (ArgumentException) { return text; }
        }

        internal static string Translate(string text) { return Translate(text, Language); }
        internal static string Translate(string text, string language)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string canonical;
            if (Canonical.TryGetValue(text, out canonical)) text = canonical;
            if (language == "en-US") { string result; return English.TryGetValue(text, out result) ? result : text; }
            if (language == "zh-TW")
            {
                return Traditional(text);
            }
            return text;
        }

        internal static string ReadSavedLanguage()
        {
            try
            {
                var path = Path.Combine(RongViewDiagnostics.AppDataFolder, "settings.ini");
                if (File.Exists(path)) foreach (var line in File.ReadAllLines(path))
                    if (line.StartsWith("Language=", StringComparison.OrdinalIgnoreCase)) return line.Substring(9).Trim();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return "zh-CN";
        }
    }
}
