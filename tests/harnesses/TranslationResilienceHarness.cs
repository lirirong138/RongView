using System;
using System.Threading;
using RongView;

internal static class TranslationResilienceHarness
{
    static int checks;
    static void Assert(bool value, string label) { if (!value) throw new Exception(label); checks++; Console.WriteLine("PASS " + label); }
    static void NoWait(int ms, CancellationToken token) { token.ThrowIfCancellationRequested(); }
    static int Main()
    {
        try
        {
            var now = new DateTime(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);
            Assert(ScreenshotTranslationService.ParseRetryAfter("120", now) == 120, "Retry-After seconds");
            Assert(ScreenshotTranslationService.ParseRetryAfter(now.AddMinutes(2).ToString("r"), now) == 120, "Retry-After date");
            Assert(ScreenshotTranslationService.ParseRetryAfter("invalid", now) == 0, "bad header fallback");
            Assert(ScreenshotTranslationService.ParseRetryAfter("2147483648", now) == int.MaxValue, "overflow-safe header");
            var session = new ScreenshotTranslationSession(); int calls = 0, retries = 0;
            var result = session.Translate("hello", (text, token) => { if (++calls == 1) throw ScreenshotTranslationService.FailureForStatus(503, 1); return "你好"; },
                p => { if (p.Retrying) retries++; }, CancellationToken.None, NoWait);
            Assert(calls == 2 && retries == 1 && result == "你好", "transient outage retries once");
            foreach (int code in new[] { 429, 403, 503 })
            {
                calls = 0;
                try { new ScreenshotTranslationSession().Translate("x", (text, token) => { calls++; throw ScreenshotTranslationService.FailureForStatus(code, code == 503 ? 60 : 0); }, null, CancellationToken.None, NoWait); throw new Exception("Failure ignored"); }
                catch (TranslationException) { }
                Assert(calls == 1, "no hammering on rate limit/rejection/server cooldown " + code);
            }
            calls = 0;
            try { new ScreenshotTranslationSession().Translate("x", (text, token) => { calls++; throw ScreenshotTranslationService.FailureForStatus(502, 0); }, null, CancellationToken.None, NoWait); throw new Exception("Failure ignored"); }
            catch (TranslationException) { }
            Assert(calls == 2, "retry budget is bounded");
            session = new ScreenshotTranslationSession(); calls = 0;
            var source = new string('a', 3000) + new string('b', 100);
            TranslationProgress latest = null;
            try { session.Translate(source, (text, token) => { calls++; if (text[0] == 'b') throw ScreenshotTranslationService.FailureForStatus(429, 30); return "第一段"; }, p => latest = p, CancellationToken.None, NoWait); throw new Exception("Failure ignored"); }
            catch (TranslationException) { }
            Assert(latest.Completed == 1 && latest.Total == 2 && latest.Text == "第一段", "partial translation survives failure");
            calls = 0;
            result = session.Translate(source, (text, token) => { calls++; return "第二段"; }, null, CancellationToken.None, NoWait);
            Assert(calls == 1 && result == "第一段" + Environment.NewLine + "第二段", "manual retry only sends failed chunk");
            calls = 0;
            session.Translate(source, (text, token) => { calls++; return "wrong"; }, null, CancellationToken.None, NoWait);
            Assert(calls == 0, "identical retry reuses memory cache");
            calls = 0;
            new ScreenshotTranslationSession().Translate(source, (text, token) => { calls++; return "new"; }, null, CancellationToken.None, NoWait);
            Assert(calls == 2, "cache is scoped to the result window");
            using (var cancel = new CancellationTokenSource())
            {
                calls = 0;
                try { new ScreenshotTranslationSession().Translate("x", (text, token) => { calls++; throw ScreenshotTranslationService.FailureForStatus(502, 0); }, null, cancel.Token,
                    (delay, token) => { cancel.Cancel(); token.ThrowIfCancellationRequested(); }); throw new Exception("Cancellation ignored"); }
                catch (OperationCanceledException) { }
                Assert(calls == 1, "stop cancels pending retry");
            }
            Console.WriteLine("TRANSLATION_RESILIENCE=PASS checks=" + checks); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
