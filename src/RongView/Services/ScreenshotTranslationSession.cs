using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RongView
{
    internal enum TranslationFailure { Network, Timeout, Busy, RateLimited, Rejected, InvalidResponse }

    internal sealed class TranslationException : InvalidOperationException
    {
        internal readonly TranslationFailure Kind;
        internal readonly int RetryAfterSeconds;
        internal TranslationException(TranslationFailure kind, string message, int retryAfterSeconds = 0, Exception inner = null)
            : base(message, inner) { Kind = kind; RetryAfterSeconds = retryAfterSeconds; }
        internal bool CanRetry { get { return Kind == TranslationFailure.Network || Kind == TranslationFailure.Timeout || Kind == TranslationFailure.Busy; } }
    }

    internal sealed class TranslationProgress
    {
        internal int Completed, Total;
        internal bool Retrying;
        internal string Text;
    }

    // A result window owns its session. Successful chunks are reused on retry, never written to disk.
    internal sealed class ScreenshotTranslationSession
    {
        private readonly Dictionary<string, string> cache = new Dictionary<string, string>();
        private int cachedCharacters;
        internal Task<string> TranslateAsync(string text, Action<TranslationProgress> progress, CancellationToken cancellation)
        {
            return Task.Run(() => Translate(text, ScreenshotTranslationService.RequestTranslation, progress, cancellation,
                (delay, token) => { if (token.WaitHandle.WaitOne(delay)) token.ThrowIfCancellationRequested(); }), cancellation);
        }

        internal string Translate(string text, Func<string, CancellationToken, string> request, Action<TranslationProgress> progress,
            CancellationToken cancellation, Action<int, CancellationToken> wait)
        {
            cancellation.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(text)) return "";
            if (text.Length > 30000) throw new InvalidOperationException("截图文字过多，请缩小选区后再翻译（最多 30000 个字符）。");
            var chunks = ScreenshotTranslationService.SplitText(text, 3000).ToArray();
            var result = new StringBuilder();
            for (int i = 0; i < chunks.Length; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                Report(progress, i, chunks.Length, false, result.ToString());
                string translated;
                if (!cache.TryGetValue(chunks[i], out translated))
                {
                    for (int attempt = 0; ; attempt++)
                    {
                        try
                        {
                            translated = request(chunks[i], cancellation);
                            cancellation.ThrowIfCancellationRequested();
                            if (string.IsNullOrWhiteSpace(translated)) throw new TranslationException(TranslationFailure.InvalidResponse, "翻译服务未返回译文，请稍后重试。识别原文已保留。");
                            break;
                        }
                        catch (TranslationException ex)
                        {
                            // One bounded retry for transient failures. Never retry 429 automatically.
                            if (attempt != 0 || !ex.CanRetry || ex.RetryAfterSeconds > 2) throw;
                            Report(progress, i, chunks.Length, true, result.ToString());
                            wait(Math.Max(800, ex.RetryAfterSeconds * 1000), cancellation);
                        }
                    }
                    var cost = chunks[i].Length + translated.Length;
                    if (cachedCharacters + cost > 120000) { cache.Clear(); cachedCharacters = 0; }
                    if (cost <= 120000) { cache[chunks[i]] = translated; cachedCharacters += cost; }
                }
                if (result.Length > 0) result.AppendLine();
                result.Append(translated.Trim());
                Report(progress, i + 1, chunks.Length, false, result.ToString());
            }
            return result.ToString();
        }

        private static void Report(Action<TranslationProgress> progress, int completed, int total, bool retrying, string text)
        {
            if (progress != null) progress(new TranslationProgress { Completed = completed, Total = total, Retrying = retrying, Text = text });
        }
    }
}
