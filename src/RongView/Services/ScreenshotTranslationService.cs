using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace RongView
{
    internal static class ScreenshotTranslationService
    {
        // Public Google Translate endpoint; availability/rate limits can change.
        // Keep failures explicit and preserve the OCR source in the result window.
        private const string Endpoint = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=zh-CN&dt=t";
        private static long cooldownUntilUtcTicks;

        static ScreenshotTranslationService()
        {
            // The legacy portable compiler otherwise opts into SSL3/TLS1.0 even
            // on .NET 4.8. Online translation requires modern TLS with normal
            // certificate validation.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        public static Task<string> TranslateToChineseAsync(string text, CancellationToken cancellation)
        {
            return new ScreenshotTranslationSession().TranslateAsync(text, null, cancellation);
        }

        internal static string Translate(string text, Func<string, CancellationToken, string> request, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            if (text.Length > 30000) throw new InvalidOperationException("截图文字过多，请缩小选区后再翻译（最多 30000 个字符）。");
            var result = new StringBuilder();
            foreach (var part in SplitText(text, 3000))
            {
                cancellation.ThrowIfCancellationRequested();
                var translated = request(part, cancellation);
                if (string.IsNullOrWhiteSpace(translated)) throw new InvalidOperationException("翻译服务未返回译文，请稍后重试。识别原文已保留。");
                if (result.Length > 0) result.AppendLine();
                result.Append(translated.Trim());
            }
            return result.ToString();
        }

        internal static IEnumerable<string> SplitText(string text, int maximum)
        {
            var offset = 0;
            while (offset < text.Length)
            {
                var length = Math.Min(maximum, text.Length - offset);
                if (offset + length < text.Length)
                {
                    var boundary = text.LastIndexOf('\n', offset + length - 1, length);
                    if (boundary < offset + length / 2) boundary = text.LastIndexOf(' ', offset + length - 1, length);
                    if (boundary >= offset + length / 2) length = boundary - offset + 1;
                    if (char.IsHighSurrogate(text[offset + length - 1])) length--;
                }
                var part = text.Substring(offset, length);
                offset += length;
                if (!string.IsNullOrWhiteSpace(part)) yield return part;
            }
        }

        internal static string RequestTranslation(string text, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var cooldown = Math.Max(0, (int)Math.Ceiling((new DateTime(Interlocked.Read(ref cooldownUntilUtcTicks), DateTimeKind.Utc) - DateTime.UtcNow).TotalSeconds));
            if (cooldown > 0) throw new TranslationException(TranslationFailure.RateLimited,
                "Google 翻译请求较多，已暂停重试。原文已保留，可复制原文或使用网页翻译。", cooldown);
            var request = (HttpWebRequest)WebRequest.Create(Endpoint);
            request.Method = "POST";
            request.ContentType = "application/x-www-form-urlencoded; charset=utf-8";
            request.UserAgent = "RongView/1.0";
            request.Timeout = 10000;
            request.ReadWriteTimeout = 10000;
            request.AllowAutoRedirect = false;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            var bytes = Encoding.UTF8.GetBytes("q=" + Uri.EscapeDataString(text));
            request.ContentLength = bytes.Length;
            using (cancellation.Register(request.Abort))
            {
                try
                {
                    cancellation.ThrowIfCancellationRequested();
                    using (var stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
                    using (var response = (HttpWebResponse)request.GetResponse())
                    using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                    {
                        if (response.StatusCode != HttpStatusCode.OK) throw FailureForStatus((int)response.StatusCode, ParseRetryAfter(response.Headers["Retry-After"], DateTime.UtcNow));
                        var json = new StringBuilder();
                        var buffer = new char[4096];
                        int count;
                        while ((count = reader.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            json.Append(buffer, 0, count);
                            if (json.Length > 1024 * 1024) throw new TranslationException(TranslationFailure.InvalidResponse, "翻译服务返回了异常结果，请稍后重试。");
                        }
                        return ParseResponse(json.ToString());
                    }
                }
                catch (WebException ex)
                {
                    var response = ex.Response as HttpWebResponse;
                    var code = response == null ? 0 : (int)response.StatusCode;
                    var retryAfter = response == null ? 0 : ParseRetryAfter(response.Headers["Retry-After"], DateTime.UtcNow);
                    if (ex.Response != null) ex.Response.Dispose();
                    cancellation.ThrowIfCancellationRequested();
                    if (code == 429)
                    {
                        retryAfter = Math.Max(30, retryAfter);
                        var until = DateTime.UtcNow.AddSeconds(retryAfter).Ticks;
                        long previous;
                        do { previous = Interlocked.Read(ref cooldownUntilUtcTicks); if (previous >= until) break; }
                        while (Interlocked.CompareExchange(ref cooldownUntilUtcTicks, until, previous) != previous);
                    }
                    if (code != 0) throw FailureForStatus(code, retryAfter);
                    if (ex.Status == WebExceptionStatus.Timeout) throw new TranslationException(TranslationFailure.Timeout, "翻译连接超时。可重试，或打开网页翻译；原文已保留。", 0, ex);
                    if (ex.Status == WebExceptionStatus.TrustFailure || ex.Status == WebExceptionStatus.SecureChannelFailure)
                        throw new TranslationException(TranslationFailure.Rejected, "无法建立安全的翻译连接。请检查网络或使用网页翻译；原文已保留。", 0, ex);
                    throw new TranslationException(TranslationFailure.Network, "翻译连接中断。可重试，或打开网页翻译；原文已保留。", 0, ex);
                }
                catch (IOException)
                {
                    cancellation.ThrowIfCancellationRequested();
                    throw new TranslationException(TranslationFailure.Network, "翻译连接中断。可重试，或打开网页翻译；原文已保留。");
                }
            }
        }

        internal static int ParseRetryAfter(string header, DateTime now)
        {
            long seconds;
            if (long.TryParse(header, NumberStyles.None, CultureInfo.InvariantCulture, out seconds)) return (int)Math.Min(int.MaxValue, seconds);
            DateTime date;
            if (DateTime.TryParse(header, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out date))
                return (int)Math.Min(int.MaxValue, Math.Max(0, Math.Ceiling((date - now).TotalSeconds)));
            return 0;
        }

        internal static TranslationException FailureForStatus(int status, int retryAfter)
        {
            if (status == 429) return new TranslationException(TranslationFailure.RateLimited, "Google 翻译请求较多，已暂停重试。原文已保留，可复制原文或使用网页翻译。", Math.Max(30, retryAfter));
            if (status == 408 || status == 500 || status == 502 || status == 503 || status == 504)
                return new TranslationException(TranslationFailure.Busy, "翻译服务繁忙。可稍后重试，或使用网页翻译；原文已保留。", retryAfter);
            return new TranslationException(TranslationFailure.Rejected, "翻译服务未接受请求。可使用网页翻译；原文已保留。");
        }

        internal static string BuildBrowserUrl(string text)
        {
            const string url = "https://translate.google.com/?sl=auto&tl=zh-CN&op=translate";
            // For long selections the caller copies the full source to clipboard.
            if (text != null && text.Length > 5000) return url;
            var encoded = Uri.EscapeDataString(text ?? string.Empty);
            return encoded.Length <= 6000 ? url + "&text=" + encoded : url;
        }

        internal static string ParseResponse(string json)
        {
            try
            {
                var root = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 }.DeserializeObject(json) as object[];
                var segments = root != null && root.Length > 0 ? root[0] as object[] : null;
                if (segments == null || segments.Length == 0) throw new FormatException();
                var text = new StringBuilder();
                foreach (var item in segments)
                {
                    var segment = item as object[];
                    if (segment == null || segment.Length == 0 || !(segment[0] is string)) throw new FormatException();
                    text.Append((string)segment[0]);
                }
                if (string.IsNullOrWhiteSpace(text.ToString())) throw new FormatException();
                return text.ToString();
            }
            catch (Exception ex)
            {
                if (!(ex is ArgumentException) && !(ex is InvalidOperationException) && !(ex is FormatException)) throw;
                throw new TranslationException(TranslationFailure.InvalidResponse, "翻译服务返回了无法读取的结果，请稍后重试。识别原文已保留。");
            }
        }
    }
}
