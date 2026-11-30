using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace RongView
{
    // Shared by the viewer and the standalone updater. Never trust a hash from an unsigned feed.
    internal sealed class UpdateRelease
    {
        internal string Version, Url, Sha256, Notes;
        internal long Size;
    }

    internal static class UpdateProtocol
    {
        internal const string FeedUrl = "https://github.com/lirirong138/RongView/releases/latest/download/update.xml";
        internal const string ReleasesUrl = "https://github.com/lirirong138/RongView/releases";
        internal const long MaxPackageBytes = 128L * 1024 * 1024;
        internal const int MaxManifestBytes = 65536;
        internal const string LockName = ".rongview-update.lock";
        internal const string JournalName = ".rongview-update-transaction.xml";

        internal static Version ParseVersion(string value)
        {
            if (value == null || !Regex.IsMatch(value, @"^(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})$"))
                throw new InvalidDataException("Invalid stable version.");
            return new Version(value);
        }

        internal static XmlDocument ReadXml(byte[] bytes)
        {
            if (bytes.Length > MaxManifestBytes) throw new InvalidDataException("Manifest is too large.");
            var doc = new XmlDocument { XmlResolver = null };
            using (var stream = new MemoryStream(bytes))
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxManifestBytes })) doc.Load(reader);
            return doc;
        }

        internal static UpdateRelease Verify(byte[] envelope, string publicKey)
        {
            var doc = ReadXml(envelope);
            if (doc.DocumentElement.Name != "RongViewUpdate" || doc.DocumentElement.GetAttribute("schema") != "1" ||
                doc.DocumentElement.ChildNodes.Count != 2) throw new InvalidDataException("Unsupported update manifest.");
            var payloadNode = doc.SelectSingleNode("/RongViewUpdate/Payload");
            var signatureNode = doc.SelectSingleNode("/RongViewUpdate/Signature");
            if (payloadNode == null || signatureNode == null) throw new InvalidDataException("Missing signature.");
            var payload = Convert.FromBase64String(payloadNode.InnerText);
            var signature = Convert.FromBase64String(signatureNode.InnerText);
            using (var rsa = new RSACryptoServiceProvider())
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(publicKey);
                if (!rsa.VerifyData(payload, CryptoConfig.MapNameToOID("SHA256"), signature))
                    throw new InvalidDataException("Update signature verification failed.");
            }
            var release = ReadXml(payload).DocumentElement;
            if (release.Name != "Release" || release.GetAttribute("product") != "RongView" ||
                release.GetAttribute("platform") != "windows-x64" || release.GetAttribute("channel") != "stable")
                throw new InvalidDataException("Unexpected product, platform or channel.");
            var result = new UpdateRelease { Version = release.GetAttribute("version"), Url = release.GetAttribute("url"),
                Sha256 = release.GetAttribute("sha256"), Notes = release.InnerText };
            ParseVersion(result.Version);
            if (!long.TryParse(release.GetAttribute("size"), NumberStyles.None, CultureInfo.InvariantCulture, out result.Size) ||
                result.Size < 1 || result.Size > MaxPackageBytes || !Regex.IsMatch(result.Sha256, "^[a-f0-9]{64}$") || result.Notes.Length > 4000)
                throw new InvalidDataException("Invalid update size, hash or notes.");
            var expected = "https://github.com/lirirong138/RongView/releases/download/v" + result.Version + "/RongView-" + result.Version + "-win-x64.zip";
            if (!string.Equals(result.Url, expected, StringComparison.Ordinal)) throw new InvalidDataException("Unexpected download location.");
            return result;
        }

        internal static string HashFile(string path)
        {
            using (var file = File.OpenRead(path))
            using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(file));
        }

        internal static byte[] ReadManifestFile(string path)
        {
            if (new FileInfo(path).Length > MaxManifestBytes) throw new InvalidDataException("Manifest is too large.");
            return File.ReadAllBytes(path);
        }

        internal static string HashText(string value)
        {
            using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(value)));
        }
        private static string Hex(byte[] value) { return BitConverter.ToString(value).Replace("-", "").ToLowerInvariant(); }

        internal static void VerifyPackage(string path, UpdateRelease release)
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != release.Size || HashFile(path) != release.Sha256)
                throw new InvalidDataException("Update package hash or length does not match.");
        }

        internal static void AtomicWrite(string path, byte[] value)
        {
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { file.Write(value, 0, value.Length); file.Flush(true); }
                if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal static string SafePath(string root, string relative)
        {
            if (string.IsNullOrEmpty(relative) || relative.Length > 180 || relative.Contains("\\") || relative.Contains(":"))
                throw new InvalidDataException("Unsafe package path.");
            foreach (var part in relative.Split('/'))
            {
                if (part.Length == 0 || part == "." || part == ".." || part.EndsWith(".") || part.EndsWith(" ") ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    Regex.IsMatch(part, @"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])($|\.)", RegexOptions.IgnoreCase))
                    throw new InvalidDataException("Unsafe package path.");
            }
            var target = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(Path.GetFullPath(root).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Path escapes the update folder.");
            RejectLinks(target);
            return target;
        }

        internal static void RejectLinks(string path)
        {
            var current = Path.GetFullPath(path);
            while (!string.IsNullOrEmpty(current))
            {
                if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Symbolic links and junctions are not supported for updates.");
                current = Path.GetDirectoryName(current);
            }
        }

        internal static bool IsAppFile(string relative)
        {
            switch (relative)
            {
                case "RongView.exe": case "RongView.Updater.exe": case "app-icon.ico": case "LICENSE":
                case "README.md": case "CHANGELOG.md": case "docs/AUTO-UPDATE.md": case "VERSION": case "release-manifest.json":
                case "integrity.xml": case "使用说明.txt":
                case "svg-renderer/RongView.SvgRenderer.exe":
                case "build-info.json": case "SHA256SUMS.txt": case "Register-RongView.ps1":
                case "Register-RongView-As-Admin.bat": case "Unregister-RongView.ps1":
                case "Install-RongView.ps1": case "Install-RongView.cmd": case "Uninstall-RongView.ps1": case "Uninstall-RongView.cmd": return true;
            }
            return relative.StartsWith("icons/", StringComparison.Ordinal) || relative.StartsWith("licenses/", StringComparison.Ordinal) ||
                relative.StartsWith("format-probes/", StringComparison.Ordinal);
        }
    }
}
