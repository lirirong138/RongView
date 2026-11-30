using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace RongView
{
    internal sealed class BrowseItem
    {
        public string Path { get; private set; }
        public string Name { get; private set; }
        public string Extension { get; private set; }
        internal BrowseItem(string path) { Path = path; Name = System.IO.Path.GetFileName(path); Extension = System.IO.Path.GetExtension(path).TrimStart('.').ToUpperInvariant(); }
        public override string ToString() { return Name; }

        internal static List<BrowseItem> Filter(IEnumerable<string> paths, string query, CancellationToken token)
        {
            var words = (query ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var result = new List<BrowseItem>();
            foreach (var path in paths)
            {
                token.ThrowIfCancellationRequested();
                var item = new BrowseItem(path);
                if (words.All(word => item.Name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)) result.Add(item);
            }
            return result;
        }
    }

    internal sealed class ThumbnailCache
    {
        private sealed class Entry { internal string Key; internal BitmapSource Bitmap; internal long Bytes; internal long Used; }
        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        // Leave a decoder slot available to the main image and comparison views.
        private readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
        private readonly object sync = new object();
        private long clock, epoch;
        internal const long MaxBytes = 16L * 1024 * 1024;
        internal const int MaxEntries = 128;
        internal int Count { get { lock (sync) return entries.Count; } }
        internal long Bytes { get { lock (sync) return entries.Values.Sum(e => e.Bytes); } }
        internal int DecodeCount { get; private set; }

        internal async Task<BitmapSource> GetAsync(string path, CancellationToken token)
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var generation = Interlocked.Read(ref epoch);
                var key = await Task.Run(() => FileKey(path), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                lock (sync)
                {
                    Entry cached;
                    if (entries.TryGetValue(path, out cached) && cached.Key == key) { cached.Used = ++clock; return cached.Bitmap; }
                }
                var bitmap = await ImageProcessingService.DecodeAsync(path, 192, token, upscaleSvg: true).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var after = await Task.Run(() => FileKey(path), token).ConfigureAwait(false);
                if (key != after || generation != Interlocked.Read(ref epoch)) return null;
                lock (sync)
                {
                    if (generation != Interlocked.Read(ref epoch)) return null;
                    DecodeCount++;
                    entries[path] = new Entry { Key = key, Bitmap = bitmap, Bytes = (long)bitmap.PixelWidth * bitmap.PixelHeight * Math.Max(4, bitmap.Format.BitsPerPixel / 8), Used = ++clock };
                    var bytes = entries.Values.Sum(e => e.Bytes);
                    foreach (var old in entries.OrderBy(pair => pair.Value.Used).ToArray())
                    {
                        if (entries.Count <= MaxEntries && bytes <= MaxBytes) break;
                        bytes -= old.Value.Bytes; entries.Remove(old.Key);
                    }
                }
                return bitmap;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { RongViewDiagnostics.LogException("Thumbnail.Decode", ex); return null; }
            finally { gate.Release(); }
        }

        private static string FileKey(string path)
        {
            var file = new FileInfo(path);
            return file.Length + ":" + file.LastWriteTimeUtc.Ticks;
        }

        internal void Clear()
        {
            Interlocked.Increment(ref epoch);
            lock (sync) entries.Clear();
        }
    }

    // Recycling containers never retain callbacks for their previous file.
    internal sealed class ThumbnailView : Image
    {
        public static readonly DependencyProperty CacheProperty = DependencyProperty.Register("Cache", typeof(ThumbnailCache), typeof(ThumbnailView));
        private CancellationTokenSource request;
        private int generation;
        public ThumbnailView()
        {
            Loaded += (s, e) => Refresh();
            DataContextChanged += (s, e) => { if (IsLoaded) Refresh(); };
            Unloaded += (s, e) => { Cancel(); Source = null; };
        }
        private void Cancel()
        {
            generation++;
            var old = request; request = null;
            if (old != null) old.Cancel();
        }
        private async void Refresh()
        {
            Cancel(); Source = null;
            var item = DataContext as BrowseItem;
            var cache = (ThumbnailCache)GetValue(CacheProperty);
            if (item == null || cache == null) return;
            var owner = new CancellationTokenSource(); request = owner;
            var token = owner.Token; var version = generation;
            try
            {
                var bitmap = await cache.GetAsync(item.Path, token);
                if (!token.IsCancellationRequested && version == generation && IsLoaded && ReferenceEquals(DataContext, item)) Source = bitmap;
            }
            catch (OperationCanceledException) { }
            finally { if (ReferenceEquals(request, owner)) request = null; owner.Dispose(); }
        }
    }
}
