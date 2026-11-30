using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Microsoft.Win32;

namespace RongView
{
    internal static class FormatSupportService
    {
        public static List<string> Inspect(bool english)
        {
            var results = new List<string>();
            var folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "format-probes");
            foreach (var extension in new[] { "jpg", "png", "bmp", "gif", "tif", "ico", "webp", "avif", "svg" })
            {
                var path = Path.Combine(folder, "sample." + extension);
                if (!File.Exists(path)) { results.Add(extension.ToUpperInvariant() + (english ? " — test sample unavailable" : " — 检测样本缺失")); continue; }
                try
                {
                    var bitmap = ImageProcessingService.Decode(path, 64, CancellationToken.None);
                    if (bitmap.PixelWidth != 32 || bitmap.PixelHeight != (extension == "ico" ? 32 : 24))
                        throw new InvalidDataException("Unexpected sample dimensions.");
                    results.Add(extension.ToUpperInvariant() + (english ? " — sample decoded successfully" : " — 本机样本解码成功") + " (" + bitmap.PixelWidth + "×" + bitmap.PixelHeight + ")");
                }
                catch
                {
                    var hint = extension == "svg"
                        ? (english ? " — sample could not be decoded; check that the program files are complete" : " — 样本未能解码，请检查程序文件是否完整")
                        : (english ? " — sample could not be decoded; a system codec may be required" : " — 样本未能解码，可能需要安装系统图像扩展");
                    results.Add(extension.ToUpperInvariant() + hint);
                }
            }
            results.Add(english ? "PSD / PSB — composite preview only; layers are not loaded or overwritten" : "PSD / PSB — 仅合成预览，不读取或覆盖图层");
            results.Add(english ? "HEIC / HEIF / RAW — validate with your own sample; camera/encoding variants depend on installed codecs" : "HEIC / HEIF / RAW — 请用实际文件检测；相机型号与编码变体取决于系统解码器");
            using (var category = Registry.ClassesRoot.OpenSubKey(@"CLSID\{7ED96837-96F0-4812-B211-F13C24117ED3}\Instance"))
            {
                if (category != null) foreach (var id in category.GetSubKeyNames())
                    using (var codec = Registry.ClassesRoot.OpenSubKey(@"CLSID\" + id))
                    {
                        if (codec == null) continue;
                        var name = codec.GetValue("FriendlyName") as string;
                        if (!string.IsNullOrEmpty(name)) results.Add((english ? "Registered extension: " : "检测到扩展注册：") + name);
                    }
            }
            return results;
        }
    }
}
