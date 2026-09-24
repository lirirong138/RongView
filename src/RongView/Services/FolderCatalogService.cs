using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace RongView
{
    internal static class FolderCatalogService
    {
        public const string NameAscending = "NameAscending";
        public const string NameDescending = "NameDescending";
        public const string NewestFirst = "NewestFirst";
        public const string OldestFirst = "OldestFirst";

        public static bool IsValidSortMode(string value)
        {
            return value == NameAscending || value == NameDescending ||
                   value == NewestFirst || value == OldestFirst;
        }

        public static List<string> Scan(
            string folder,
            Func<string, bool> isSupported,
            string sortMode,
            CancellationToken cancellationToken,
            Action<string> firstImageFound)
        {
            if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentNullException("folder");
            if (isSupported == null) throw new ArgumentNullException("isSupported");

            var items = new List<string>();
            foreach (var path in Directory.EnumerateFiles(folder))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!isSupported(path)) continue;
                items.Add(path);
                if (items.Count == 1 && firstImageFound != null) firstImageFound(path);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (sortMode == NewestFirst || sortMode == OldestFirst)
            {
                var timestamps = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
                foreach (var path in items)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try { timestamps[path] = File.GetLastWriteTimeUtc(path); }
                    catch { timestamps[path] = DateTime.MinValue; }
                }
                var names = CreateComparer(NameAscending);
                items.Sort((left, right) =>
                {
                    var comparison = timestamps[left].CompareTo(timestamps[right]);
                    if (sortMode == NewestFirst) comparison = -comparison;
                    return comparison == 0 ? names.Compare(left, right) : comparison;
                });
            }
            else items.Sort(CreateComparer(sortMode));
            return items;
        }

        public static IComparer<string> CreateComparer(string sortMode)
        {
            return new FilePathComparer(IsValidSortMode(sortMode) ? sortMode : NameAscending);
        }

        private sealed class FilePathComparer : IComparer<string>
        {
            private readonly string sortMode;

            public FilePathComparer(string sortMode)
            {
                this.sortMode = sortMode;
            }

            public int Compare(string left, string right)
            {
                if (ReferenceEquals(left, right)) return 0;
                if (left == null) return -1;
                if (right == null) return 1;

                int result;
                if (sortMode == NewestFirst || sortMode == OldestFirst)
                {
                    var leftTime = SafeLastWriteTimeUtc(left);
                    var rightTime = SafeLastWriteTimeUtc(right);
                    result = leftTime.CompareTo(rightTime);
                    if (sortMode == NewestFirst) result = -result;
                    if (result != 0) return result;
                }

                result = NaturalStringComparer.Compare(Path.GetFileName(left), Path.GetFileName(right));
                if (sortMode == NameDescending) result = -result;
                if (result != 0) return result;
                return StringComparer.OrdinalIgnoreCase.Compare(left, right);
            }

            private static DateTime SafeLastWriteTimeUtc(string path)
            {
                try { return File.GetLastWriteTimeUtc(path); }
                catch { return DateTime.MinValue; }
            }
        }
    }

    internal static class NaturalStringComparer
    {
        public static int Compare(string left, string right)
        {
            if (ReferenceEquals(left, right)) return 0;
            if (left == null) return -1;
            if (right == null) return 1;

            var leftIndex = 0;
            var rightIndex = 0;
            while (leftIndex < left.Length && rightIndex < right.Length)
            {
                var leftIsDigit = char.IsDigit(left[leftIndex]);
                var rightIsDigit = char.IsDigit(right[rightIndex]);
                if (leftIsDigit && rightIsDigit)
                {
                    var leftStart = leftIndex;
                    var rightStart = rightIndex;
                    while (leftIndex < left.Length && char.IsDigit(left[leftIndex])) leftIndex++;
                    while (rightIndex < right.Length && char.IsDigit(right[rightIndex])) rightIndex++;

                    var leftSignificant = leftStart;
                    var rightSignificant = rightStart;
                    while (leftSignificant < leftIndex - 1 && left[leftSignificant] == '0') leftSignificant++;
                    while (rightSignificant < rightIndex - 1 && right[rightSignificant] == '0') rightSignificant++;

                    var leftDigits = leftIndex - leftSignificant;
                    var rightDigits = rightIndex - rightSignificant;
                    if (leftDigits != rightDigits) return leftDigits.CompareTo(rightDigits);

                    for (var offset = 0; offset < leftDigits; offset++)
                    {
                        var digitResult = left[leftSignificant + offset].CompareTo(right[rightSignificant + offset]);
                        if (digitResult != 0) return digitResult;
                    }

                    var runLengthResult = (leftIndex - leftStart).CompareTo(rightIndex - rightStart);
                    if (runLengthResult != 0) return runLengthResult;
                    continue;
                }

                var leftChar = char.ToUpperInvariant(left[leftIndex]);
                var rightChar = char.ToUpperInvariant(right[rightIndex]);
                var charResult = leftChar.CompareTo(rightChar);
                if (charResult != 0) return charResult;
                leftIndex++;
                rightIndex++;
            }

            var lengthResult = (left.Length - leftIndex).CompareTo(right.Length - rightIndex);
            if (lengthResult != 0) return lengthResult;
            return StringComparer.Ordinal.Compare(left, right);
        }
    }
}
