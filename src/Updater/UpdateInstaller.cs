using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Xml;
using Microsoft.Win32;

namespace RongView
{
    internal static class UpdateInstaller
    {
        internal const string Marker = ".rongview-install.json";
        private const long MaxExpanded = 512L * 1024 * 1024;

        internal static string Extract(string zip, string stage, UpdateRelease release)
        {
            Directory.CreateDirectory(stage);
            var prefix = "RongView-" + release.Version + "-win-x64/";
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long expanded = 0;
            using (var archive = ZipFile.OpenRead(zip))
            {
                if (archive.Entries.Count > 1000) throw new InvalidDataException("Too many package entries.");
                foreach (var entry in archive.Entries)
                {
                    if (!entry.FullName.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException("Unexpected package root.");
                    var relative = entry.FullName.Substring(prefix.Length);
                    if (relative.Length == 0 || relative.EndsWith("/"))
                    {
                        if (relative.Length > 0) UpdateProtocol.SafePath(stage, relative.TrimEnd('/'));
                        if (entry.Length != 0) throw new InvalidDataException("Invalid directory entry.");
                        continue;
                    }
                    var path = UpdateProtocol.SafePath(stage, relative);
                    if (!UpdateProtocol.IsAppFile(relative) || !names.Add(relative) || ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                        throw new InvalidDataException("Unexpected, duplicate or linked package entry.");
                    expanded += entry.Length;
                    if (entry.Length < 0 || expanded > MaxExpanded) throw new InvalidDataException("Expanded package is too large.");
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using (var input = entry.Open())
                    using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                    {
                        var buffer = new byte[65536]; int read; long count = 0;
                        while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
                        {
                            count += read;
                            if (count > entry.Length) throw new InvalidDataException("Invalid expanded length.");
                            output.Write(buffer, 0, read);
                        }
                        if (count != entry.Length) throw new InvalidDataException("Truncated package entry.");
                        output.Flush(true);
                    }
                }
            }
            var sums = ReadChecksums(stage);
            if (names.Count != sums.Count + 1 || !names.Contains("SHA256SUMS.txt")) throw new InvalidDataException("Incomplete file inventory.");
            foreach (var pair in sums)
                if (!names.Contains(pair.Key) || UpdateProtocol.HashFile(UpdateProtocol.SafePath(stage, pair.Key)) != pair.Value)
                    throw new InvalidDataException("Package file failed verification: " + pair.Key);
            foreach (var required in new[] { "RongView.exe", "RongView.Updater.exe", "build-info.json", "release-manifest.json", "VERSION", "Install-RongView.ps1" })
                if (!sums.ContainsKey(required)) throw new InvalidDataException("Incomplete update package.");
            if (File.ReadAllText(Path.Combine(stage, "VERSION")).Trim() != release.Version ||
                FileVersionInfo.GetVersionInfo(Path.Combine(stage, "RongView.exe")).ProductVersion != release.Version)
                throw new InvalidDataException("Package version does not match signed metadata.");
            return stage;
        }

        private static Dictionary<string, string> ReadChecksums(string folder)
        {
            var file = Path.Combine(folder, "SHA256SUMS.txt");
            if (new FileInfo(file).Length > UpdateProtocol.MaxManifestBytes) throw new InvalidDataException("Oversized checksum list.");
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in File.ReadAllLines(file))
            {
                var match = Regex.Match(line, "^([a-f0-9]{64})  (.+)$");
                if (!match.Success) throw new InvalidDataException("Invalid checksum entry.");
                var relative = match.Groups[2].Value;
                UpdateProtocol.SafePath(folder, relative);
                if (!UpdateProtocol.IsAppFile(relative) || relative == "SHA256SUMS.txt" || result.ContainsKey(relative))
                    throw new InvalidDataException("Unexpected checksum entry.");
                result.Add(relative, match.Groups[1].Value);
            }
            return result;
        }

        internal static void ValidateTarget(string target)
        {
            target = Path.GetFullPath(target).TrimEnd('\\');
            if (!Directory.Exists(target) || target == Path.GetPathRoot(target).TrimEnd('\\')) throw new IOException("Invalid application folder.");
            UpdateProtocol.RejectLinks(target);
            if (!File.Exists(Path.Combine(target, "RongView.exe"))) throw new IOException("RongView.exe is missing.");
            if (FileVersionInfo.GetVersionInfo(Path.Combine(target, "RongView.exe")).CompanyName != "RongView")
                throw new IOException("Target is not a RongView application folder.");
        }

        // The entire journal is durable BEFORE touching any installed file. Replaying rollback is idempotent.
        internal static string Install(string stage, string target, string version, Action<int> afterFile)
        {
            ValidateTarget(target);
            if (File.Exists(Path.Combine(target, UpdateProtocol.JournalName))) throw new IOException("A previous transaction needs recovery.");
            var incoming = ReadChecksums(stage);
            incoming.Add("SHA256SUMS.txt", UpdateProtocol.HashFile(Path.Combine(stage, "SHA256SUMS.txt")));
            var operations = new HashSet<string>(incoming.Keys, StringComparer.OrdinalIgnoreCase);
            var oldSums = Path.Combine(target, "SHA256SUMS.txt");
            if (File.Exists(oldSums))
            {
                foreach (var old in ReadChecksums(target))
                {
                    var existing = UpdateProtocol.SafePath(target, old.Key);
                    // Preserve locally modified obsolete files; only remove unchanged app-owned files.
                    if (!incoming.ContainsKey(old.Key) && File.Exists(existing) && UpdateProtocol.HashFile(existing) == old.Value) operations.Add(old.Key);
                }
            }
            var installed = PrepareInstallMarker(stage, target, version, incoming.Keys);
            if (installed) operations.Add(Marker);
            var backupName = ".rongview-update-backup-" + Guid.NewGuid().ToString("N");
            var backup = UpdateProtocol.SafePath(target, backupName);
            Directory.CreateDirectory(backup);
            var doc = new XmlDocument(); var journal = doc.CreateElement("Transaction"); doc.AppendChild(journal);
            journal.SetAttribute("backup", backupName); journal.SetAttribute("committed", "false");
            foreach (var relative in operations.OrderBy(p => p, StringComparer.Ordinal))
            {
                var destination = UpdateProtocol.SafePath(target, relative);
                if (Directory.Exists(destination)) throw new IOException("A directory conflicts with a program file: " + relative);
                var node = doc.CreateElement("File"); node.SetAttribute("path", relative);
                node.SetAttribute("existed", File.Exists(destination) ? "true" : "false");
                if (File.Exists(destination))
                {
                    var copy = UpdateProtocol.SafePath(backup, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(copy));
                    CopyDurable(destination, copy);
                    node.SetAttribute("sha256", UpdateProtocol.HashFile(copy));
                }
                journal.AppendChild(node);
            }
            var journalPath = Path.Combine(target, UpdateProtocol.JournalName);
            if (Encoding.UTF8.GetByteCount(doc.OuterXml) > UpdateProtocol.MaxManifestBytes) throw new InvalidDataException("Recovery journal is too large.");
            UpdateProtocol.AtomicWrite(journalPath, Encoding.UTF8.GetBytes(doc.OuterXml));
            try
            {
                int index = 0;
                foreach (XmlElement item in journal.ChildNodes)
                {
                    var relative = item.GetAttribute("path");
                    var destination = UpdateProtocol.SafePath(target, relative);
                    var source = UpdateProtocol.SafePath(stage, relative);
                    if (File.Exists(source)) ReplaceFrom(source, destination);
                    else if (File.Exists(destination)) File.Delete(destination);
                    if (afterFile != null) afterFile(++index);
                }
                foreach (var pair in incoming)
                    if (UpdateProtocol.HashFile(UpdateProtocol.SafePath(target, pair.Key)) != pair.Value) throw new IOException("Post-install verification failed.");
                journal.SetAttribute("committed", "true");
                UpdateProtocol.AtomicWrite(journalPath, Encoding.UTF8.GetBytes(doc.OuterXml));
            }
            catch
            {
                // Keep the journal and backup if rollback is blocked by another process. Next launch recovers.
                Recover(target);
                throw;
            }
            File.Delete(journalPath);
            if (installed) UpdateRegistryVersion(target, version);
            return backup;
        }

        internal static void Recover(string target)
        {
            UpdateProtocol.RejectLinks(target);
            var path = Path.Combine(target, UpdateProtocol.JournalName);
            if (!File.Exists(path)) return;
            UpdateProtocol.RejectLinks(path);
            var journal = UpdateProtocol.ReadXml(UpdateProtocol.ReadManifestFile(path)).DocumentElement;
            if (journal.Name != "Transaction" || !Regex.IsMatch(journal.GetAttribute("backup"), "^\\.rongview-update-backup-[a-f0-9]{32}$"))
                throw new InvalidDataException("Invalid recovery journal.");
            if (journal.GetAttribute("committed") == "true") { File.Delete(path); return; }
            var backup = UpdateProtocol.SafePath(target, journal.GetAttribute("backup"));
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Verify every backup before restoring any file.
            foreach (XmlElement item in journal.ChildNodes)
            {
                var relative = item.GetAttribute("path");
                if (item.Name != "File" || (!UpdateProtocol.IsAppFile(relative) && relative != Marker) || !names.Add(relative))
                    throw new InvalidDataException("Invalid recovery file.");
                UpdateProtocol.SafePath(target, relative);
                var source = UpdateProtocol.SafePath(backup, relative);
                if (item.GetAttribute("existed") == "true" && UpdateProtocol.HashFile(source) != item.GetAttribute("sha256"))
                    throw new InvalidDataException("Recovery backup is damaged.");
                if (item.GetAttribute("existed") != "true" && item.GetAttribute("existed") != "false") throw new InvalidDataException("Invalid recovery state.");
            }
            foreach (XmlElement item in journal.ChildNodes)
            {
                var relative = item.GetAttribute("path"); var destination = UpdateProtocol.SafePath(target, relative);
                if (item.GetAttribute("existed") == "true") ReplaceFrom(UpdateProtocol.SafePath(backup, relative), destination);
                else if (File.Exists(destination)) File.Delete(destination);
            }
            File.Delete(path);
        }

        private static void CopyDurable(string source, string target)
        {
            using (var input = File.OpenRead(source))
            using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { input.CopyTo(output); output.Flush(true); }
        }

        private static void ReplaceFrom(string source, string destination)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            var temp = destination + ".update-" + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                CopyDurable(source, temp);
                if (File.Exists(destination)) File.Replace(temp, destination, null); else File.Move(temp, destination);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        private static bool PrepareInstallMarker(string stage, string target, string version, IEnumerable<string> files)
        {
            var path = Path.Combine(target, Marker);
            if (!File.Exists(path)) return false;
            if (new FileInfo(path).Length > UpdateProtocol.MaxManifestBytes) throw new InvalidDataException("Invalid install marker.");
            var serializer = new JavaScriptSerializer();
            var marker = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            if (!marker.ContainsKey("product") || (string)marker["product"] != "RongView") throw new InvalidDataException("Unexpected installation marker.");
            marker["version"] = version; marker["files"] = files.Select(p => p.Replace('/', '\\')).ToArray();
            File.WriteAllText(Path.Combine(stage, Marker), serializer.Serialize(marker), new UTF8Encoding(false));
            return true;
        }

        private static void UpdateRegistryVersion(string target, string version)
        {
            try
            {
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RONGVIEW_APPDATA"))) return;
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\RongView", true))
                    if (key != null && string.Equals(key.GetValue("InstallLocation") as string, target, StringComparison.OrdinalIgnoreCase))
                        key.SetValue("DisplayVersion", version);
            }
            catch (Exception) { /* The application is already verified and committed; registry metadata is best effort. */ }
        }
    }
}
