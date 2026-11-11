using System;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace RongView
{
    internal static class UpdateBootstrap
    {
        internal static string PrepareHelper(string target, string cache)
        {
            // Recovery can contain mixed file versions. Authenticate the helper first.
            var verifiedSource = target;
            try { PackageIntegrity.Verify(target, true); }
            catch
            {
                // If interrupted between helper and manifest replacement, use the
                // previous signed helper from the transaction's backup directory.
                var journal = UpdateProtocol.ReadXml(UpdateProtocol.ReadManifestFile(Path.Combine(target, UpdateProtocol.JournalName)));
                var backupName = journal.DocumentElement.GetAttribute("backup");
                if (!backupName.StartsWith(".rongview-update-backup-", StringComparison.Ordinal) || backupName.Contains("/")) throw;
                verifiedSource = UpdateProtocol.SafePath(target, backupName);
                PackageIntegrity.Verify(verifiedSource, true);
            }
            UpdateProtocol.RejectLinks(target); UpdateProtocol.RejectLinks(cache);
            Directory.CreateDirectory(cache);
            var source = Path.Combine(verifiedSource, "RongView.Updater.exe");
            if (!File.Exists(source)) throw new IOException("RongView.Updater.exe is missing. Extract the complete release package.");
            var helper = Path.Combine(cache, "RongView.Updater.exe");
            File.Copy(source, helper, true);
            if (UpdateProtocol.HashFile(source) != UpdateProtocol.HashFile(helper)) throw new IOException("Could not prepare the updater.");
            var integrity = Path.Combine(verifiedSource, PackageIntegrity.ManifestName);
            if (PackageIntegrity.Required || File.Exists(integrity))
            {
                File.Copy(integrity, Path.Combine(cache, PackageIntegrity.ManifestName), true);
                PackageIntegrity.Verify(cache, true);
            }
            return helper;
        }

        internal static Process StartHelper(string helper, string mode, string target, string cache)
        {
            var process = Process.GetCurrentProcess();
            var arguments = mode + " " + Quote(target.TrimEnd('\\')) + " " + Quote(cache.TrimEnd('\\')) + " " +
                process.Id + " " + process.StartTime.ToUniversalTime().Ticks + " " + Quote(SingleInstanceService.MutexName);
            return Process.Start(new ProcessStartInfo(helper, arguments) {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = cache });
        }

        private static string Quote(string value)
        {
            if (value.Contains("\"") || value.Contains("\r") || value.Contains("\n")) throw new IOException("Invalid update path.");
            return "\"" + value + "\"";
        }

        // Runs before the single-instance mutex and before loading any application window.
        internal static bool HandlePendingRecovery()
        {
            var target = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            var gate = Path.Combine(target, UpdateProtocol.LockName);
            try
            {
                if (File.Exists(gate))
                {
                    using (File.Open(gate, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { }
                }
                if (!File.Exists(Path.Combine(target, UpdateProtocol.JournalName))) return false;
                var cache = Path.Combine(RongViewDiagnostics.AppDataFolder, "Updates", "recovery-" + Guid.NewGuid().ToString("N"));
                var helper = PrepareHelper(target, cache);
                using (StartHelper(helper, "--recover", target, cache)) { }
                return true;
            }
            catch (Exception ex)
            {
                RongViewDiagnostics.LogException("Update.Startup", ex);
                MessageBox.Show("程序正在更新或需要恢复，请稍后重新打开。\nAn update is in progress or needs recovery. Please reopen RongView shortly.\n\n" + ex.Message,
                    "RongView", MessageBoxButton.OK, MessageBoxImage.Information);
                return true;
            }
        }
    }
}
