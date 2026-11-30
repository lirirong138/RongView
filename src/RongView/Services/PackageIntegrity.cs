using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml;

namespace RongView
{
    // This raises the cost of casual tampering; it is not an unbreakable DRM boundary.
    internal static class PackageIntegrity
    {
        internal const string ManifestName = "integrity.xml";
#if PROTECTED_RELEASE
        internal static readonly bool Required = true;
#else
        internal static readonly bool Required = false;
#endif
        internal static void Verify(string folder, bool helperOnly)
        {
            VerifyCore(folder, helperOnly, false);
        }

        // Bind startup to the host executable, not merely a clean file beside it.
        internal static void VerifyCurrentProcess()
        {
            VerifyCore(AppDomain.CurrentDomain.BaseDirectory, false, true);
        }

        private static void VerifyCore(string folder, bool helperOnly, bool currentProcess)
        {
            var manifest = UpdateProtocol.SafePath(folder, ManifestName);
            if (!Required && !File.Exists(manifest)) return;
            var envelope = UpdateProtocol.ReadXml(UpdateProtocol.ReadManifestFile(manifest));
            var schema = envelope.DocumentElement.GetAttribute("schema");
            if (envelope.DocumentElement.Name != "RongViewIntegrity" || (schema != "1" && schema != "2") ||
                envelope.DocumentElement.ChildNodes.Count != 2) throw new InvalidDataException("Invalid integrity manifest.");
            var payloadNode = envelope.SelectSingleNode("/RongViewIntegrity/Payload");
            var signatureNode = envelope.SelectSingleNode("/RongViewIntegrity/Signature");
            if (payloadNode == null || signatureNode == null) throw new InvalidDataException("Missing integrity signature.");
            var payload = Convert.FromBase64String(payloadNode.InnerText);
            using (var rsa = new RSACryptoServiceProvider())
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(UpdateTrust.PublicKey);
                if (!rsa.VerifyData(payload, CryptoConfig.MapNameToOID("SHA256"), Convert.FromBase64String(signatureNode.InnerText)))
                    throw new InvalidDataException("Integrity signature verification failed.");
            }
            var doc = UpdateProtocol.ReadXml(payload);
            if (doc.DocumentElement.Name != "Files" || doc.DocumentElement.GetAttribute("product") != "RongView")
                throw new InvalidDataException("Invalid integrity file inventory.");
            if (currentProcess)
            {
                if (schema != "2") throw new InvalidDataException("This version requires a signed application identity.");
                var identity = doc.DocumentElement;
                var executable = UpdateProtocol.SafePath(folder, "RongView.exe");
                var assembly = Assembly.GetExecutingAssembly();
                string host;
                using (var process = Process.GetCurrentProcess()) host = process.MainModule.FileName;
                if (!string.Equals(Path.GetFullPath(host), executable, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(Path.GetFullPath(assembly.Location), executable, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The running executable does not match the official package entry point.");
                var info = FileVersionInfo.GetVersionInfo(executable);
                if (identity.GetAttribute("entryPoint") != "RongView.exe" ||
                    identity.GetAttribute("title") != "RongView" ||
                    identity.GetAttribute("displayName") != "荣学长看图 / RongView" ||
                    identity.GetAttribute("publisher") != "RongView" ||
                    identity.GetAttribute("copyright") != "Copyright © 2026 RongView" ||
                    identity.GetAttribute("displayName") != info.ProductName ||
                    identity.GetAttribute("publisher") != info.CompanyName ||
                    identity.GetAttribute("copyright") != info.LegalCopyright ||
                    identity.GetAttribute("version") != info.ProductVersion ||
                    identity.GetAttribute("assemblyVersion") != assembly.GetName().Version.ToString() ||
                    ((AssemblyTitleAttribute)Attribute.GetCustomAttribute(assembly, typeof(AssemblyTitleAttribute))).Title != identity.GetAttribute("title"))
                    throw new InvalidDataException("The signed application identity does not match this program.");
            }
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (XmlNode item in doc.DocumentElement.ChildNodes)
            {
                var file = item as XmlElement;
                if (file == null || file.Name != "File") throw new InvalidDataException("Invalid integrity entry.");
                var relative = file.GetAttribute("path");
                var expected = file.GetAttribute("sha256");
                var path = UpdateProtocol.SafePath(folder, relative);
                if (!names.Add(relative) || !UpdateProtocol.IsAppFile(relative) || relative == ManifestName ||
                    !Regex.IsMatch(expected, "^[a-f0-9]{64}$")) throw new InvalidDataException("Invalid integrity entry.");
                if ((!helperOnly || relative == "RongView.Updater.exe") && (!File.Exists(path) || UpdateProtocol.HashFile(path) != expected))
                    throw new InvalidDataException("Missing or changed program file: " + relative);
            }
            if (!names.Contains("RongView.exe") || !names.Contains("RongView.Updater.exe") || !names.Contains("app-icon.ico"))
                throw new InvalidDataException("Incomplete integrity inventory.");
        }
    }
}
