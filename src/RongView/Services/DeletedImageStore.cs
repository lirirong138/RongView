using System;
using System.IO;
using System.Linq;
using System.Text;

namespace RongView
{
    internal sealed class DeletedImageRecord
    {
        public string OriginalPath;
        public string TempPath;
        public int OriginalIndex;
    }

    internal static class DeletedImageStore
    {
        public static void Persist(DeletedImageRecord record)
        {
            var contents = Convert.ToBase64String(Encoding.UTF8.GetBytes(Path.GetFullPath(record.OriginalPath))) + "\n" +
                Convert.ToBase64String(Encoding.UTF8.GetBytes(Path.GetFullPath(record.TempPath)));
            File.WriteAllText(record.TempPath + ".pending", contents, Encoding.UTF8);
        }

        public static void Forget(DeletedImageRecord record)
        {
            if (record != null && File.Exists(record.TempPath + ".pending")) File.Delete(record.TempPath + ".pending");
        }

        public static DeletedImageRecord LoadLatest(string folder)
        {
            if (!Directory.Exists(folder)) return null;
            var expectedFolder = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
            foreach (var journal in Directory.GetFiles(folder, "*.pending").OrderByDescending(File.GetLastWriteTimeUtc))
            {
                try
                {
                    var lines = File.ReadAllLines(journal, Encoding.UTF8);
                    if (lines.Length != 2) continue;
                    var original = Encoding.UTF8.GetString(Convert.FromBase64String(lines[0]));
                    var temporary = Encoding.UTF8.GetString(Convert.FromBase64String(lines[1]));
                    if (!Path.IsPathRooted(original) || !Path.IsPathRooted(temporary)) continue;
                    if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(temporary)), expectedFolder, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.Equals(Path.GetFullPath(temporary + ".pending"), Path.GetFullPath(journal), StringComparison.OrdinalIgnoreCase)) continue;
                    if (File.Exists(temporary)) return new DeletedImageRecord { OriginalPath = original, TempPath = temporary };
                }
                catch { /* An invalid journal must not block other recoverable images. */ }
            }
            return null;
        }
    }
}
