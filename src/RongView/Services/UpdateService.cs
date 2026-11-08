using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace RongView
{
    internal enum UpdateStatus { Idle, Checking, Available, Downloading, Ready, Current, Unavailable, Failed }

    internal sealed class UpdateService
    {
        internal bool CheckAutomatically = true, DownloadAutomatically = true;
        internal string SkippedVersion = "";
        internal DateTime LastCheckUtc;
        internal UpdateRelease Release;
        internal UpdateStatus Status;
        internal string Error = "";
        internal int Progress;
        internal event Action Changed;
        internal readonly string CacheDirectory;
        private readonly string settingsPath, currentVersion;
        private readonly Action<string, Stream, long, Action<long>, CancellationToken> fetch;
        private readonly object preferencesLock = new object();
        private int busy;
        internal bool Busy { get { return busy != 0; } }

        internal UpdateService(string appData, string installDirectory, string version,
            Action<string, Stream, long, Action<long>, CancellationToken> transport = null)
        {
            fetch = transport ?? Fetch;
            currentVersion = version;
            settingsPath = Path.Combine(appData, "update-settings.xml");
            CacheDirectory = Path.Combine(appData, "Updates", UpdateProtocol.HashText(Path.GetFullPath(installDirectory).ToUpperInvariant()).Substring(0, 24));
            try
            {
                if (!File.Exists(settingsPath)) return;
                var root = UpdateProtocol.ReadXml(UpdateProtocol.ReadManifestFile(settingsPath)).DocumentElement;
                CheckAutomatically = root.GetAttribute("check") != "false";
                DownloadAutomatically = root.GetAttribute("download") != "false";
                SkippedVersion = root.GetAttribute("skip");
                DateTime parsed;
                if (DateTime.TryParse(root.GetAttribute("checkedUtc"), null, System.Globalization.DateTimeStyles.RoundtripKind, out parsed)) LastCheckUtc = parsed.ToUniversalTime();
            }
            catch (Exception ex) { RongViewDiagnostics.LogException("Update.Settings.Load", ex); }
        }

        internal void SavePreferences()
        {
            lock (preferencesLock)
            {
            var doc = new XmlDocument(); var root = doc.CreateElement("Updates"); doc.AppendChild(root);
            root.SetAttribute("check", CheckAutomatically ? "true" : "false");
            root.SetAttribute("download", DownloadAutomatically ? "true" : "false");
            root.SetAttribute("skip", SkippedVersion);
            root.SetAttribute("checkedUtc", LastCheckUtc.ToString("o"));
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
            UpdateProtocol.AtomicWrite(settingsPath, Encoding.UTF8.GetBytes(doc.OuterXml));
            }
        }

        internal bool IsDue(DateTime now)
        {
            return CheckAutomatically && !Busy && (LastCheckUtc > now || now - LastCheckUtc >= TimeSpan.FromHours(24));
        }

        internal void Notify() { var callback = Changed; if (callback != null) callback(); }

        internal void RestoreCachedRelease()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            try
            {
            var manifest = Path.Combine(CacheDirectory, "update.xml");
            var package = Path.Combine(CacheDirectory, "package.zip");
            if (!File.Exists(manifest) || !File.Exists(package)) return;
            var found = UpdateProtocol.Verify(UpdateProtocol.ReadManifestFile(manifest), UpdateTrust.PublicKey);
            if (UpdateProtocol.ParseVersion(found.Version) <= UpdateProtocol.ParseVersion(currentVersion)) return;
            UpdateProtocol.VerifyPackage(package, found);
            Release = found; Status = UpdateStatus.Ready;
            }
            finally { Interlocked.Exchange(ref busy, 0); }
        }

        internal async Task CheckAsync(bool manual, CancellationToken cancellation)
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            Status = UpdateStatus.Checking; Error = ""; Notify();
            try
            {
                await Task.Run(() => {
                    Directory.CreateDirectory(CacheDirectory);
                    // Record attempts as well as successes; offline users must not be retried every hour.
                    LastCheckUtc = DateTime.UtcNow; SavePreferences();
                    byte[] bytes;
                    using (var stream = new MemoryStream())
                    { fetch(UpdateProtocol.FeedUrl, stream, UpdateProtocol.MaxManifestBytes, null, cancellation); bytes = stream.ToArray(); }
                    var found = UpdateProtocol.Verify(bytes, UpdateTrust.PublicKey);
                    cancellation.ThrowIfCancellationRequested();
                    Release = found;
                    if (UpdateProtocol.ParseVersion(found.Version) <= UpdateProtocol.ParseVersion(currentVersion))
                    { Status = UpdateStatus.Current; Release = null; return; }
                    UpdateProtocol.AtomicWrite(Path.Combine(CacheDirectory, "update.xml"), bytes);
                    Status = UpdateStatus.Available;
                    var package = Path.Combine(CacheDirectory, "package.zip");
                    if (File.Exists(package))
                    {
                        try { UpdateProtocol.VerifyPackage(package, found); Status = UpdateStatus.Ready; }
                        catch (InvalidDataException) { File.Delete(package); }
                    }
                }, cancellation);
            }
            catch (OperationCanceledException) { Status = UpdateStatus.Idle; }
            catch (WebException ex)
            {
                var response = ex.Response as HttpWebResponse;
                Status = response != null && response.StatusCode == HttpStatusCode.NotFound ? UpdateStatus.Unavailable : UpdateStatus.Failed;
                Error = ex.Message; RongViewDiagnostics.LogException("Update.Check", ex);
                if (response != null) response.Dispose();
            }
            catch (Exception ex) { Status = UpdateStatus.Failed; Error = ex.Message; RongViewDiagnostics.LogException("Update.Check", ex); }
            finally { Interlocked.Exchange(ref busy, 0); Notify(); }
            // A temporary feed outage must not hide an already verified, installable download.
            if (!cancellation.IsCancellationRequested && (Status == UpdateStatus.Failed || Status == UpdateStatus.Unavailable))
            {
                try { await Task.Run(() => RestoreCachedRelease(), cancellation); }
                catch (Exception ex) { RongViewDiagnostics.LogException("Update.CachedFallback", ex); }
                Notify();
            }
            if (!cancellation.IsCancellationRequested && Status == UpdateStatus.Available && DownloadAutomatically &&
                (manual || Release.Version != SkippedVersion)) await DownloadAsync(cancellation);
        }

        internal async Task DownloadAsync(CancellationToken cancellation)
        {
            if (Release == null || Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            var release = Release;
            Status = UpdateStatus.Downloading; Progress = 0; Notify();
            var temp = Path.Combine(CacheDirectory, "package.download");
            try
            {
                await Task.Run(() => {
                    using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        fetch(release.Url, stream, release.Size, count => {
                            var next = (int)(count * 100 / release.Size);
                            if (next != Progress) { Progress = next; Notify(); }
                        }, cancellation);
                        stream.Flush(true);
                    }
                    UpdateProtocol.VerifyPackage(temp, release);
                    cancellation.ThrowIfCancellationRequested();
                    var package = Path.Combine(CacheDirectory, "package.zip");
                    if (File.Exists(package)) File.Replace(temp, package, null); else File.Move(temp, package);
                }, cancellation);
                Status = UpdateStatus.Ready;
            }
            catch (OperationCanceledException) { Status = UpdateStatus.Available; }
            catch (Exception ex) { Status = UpdateStatus.Failed; Error = ex.Message; RongViewDiagnostics.LogException("Update.Download", ex); }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { }
                Interlocked.Exchange(ref busy, 0); Notify();
            }
        }

        // Synchronous I/O runs only on a worker thread. Cancellation aborts the current request.
        internal static void Fetch(string url, Stream output, long maximum, Action<long> progress, CancellationToken cancellation)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var uri = new Uri(url); var timer = Stopwatch.StartNew();
            for (int redirects = 0; redirects < 6; redirects++)
            {
                if (uri.Scheme != "https" || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo) ||
                    !(uri.Host == "github.com" || uri.Host == "release-assets.githubusercontent.com" || uri.Host == "objects.githubusercontent.com"))
                    throw new InvalidDataException("Untrusted update redirect.");
                cancellation.ThrowIfCancellationRequested();
                var request = (HttpWebRequest)WebRequest.Create(uri);
                request.UserAgent = "RongView-Updater/1"; request.AllowAutoRedirect = false;
                request.Timeout = 20000; request.ReadWriteTimeout = 20000;
                request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
                using (cancellation.Register(request.Abort))
                {
                    try
                    {
                        using (var response = (HttpWebResponse)request.GetResponse())
                        {
                            if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400)
                            { uri = new Uri(uri, response.Headers["Location"]); continue; }
                            if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > maximum)
                                throw new InvalidDataException("Unexpected update response or oversized download.");
                            using (var input = response.GetResponseStream())
                            {
                                var buffer = new byte[65536]; long count = 0; int read;
                                while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
                                {
                                    cancellation.ThrowIfCancellationRequested();
                                    count += read;
                                    if (count > maximum || timer.Elapsed > TimeSpan.FromMinutes(10)) throw new InvalidDataException("Update download exceeded its limit.");
                                    output.Write(buffer, 0, read); if (progress != null) progress(count);
                                }
                                if (response.ContentLength >= 0 && count != response.ContentLength) throw new EndOfStreamException("Incomplete update download.");
                            }
                            return;
                        }
                    }
                    catch (WebException) { cancellation.ThrowIfCancellationRequested(); throw; }
                }
            }
            throw new InvalidDataException("Too many update redirects.");
        }
    }
}
