using System;
using System.Diagnostics;
using System.IO;

namespace RongView
{
    internal static class RongViewDiagnostics
    {
        private static readonly object SyncRoot = new object();
        private const long MaxLogBytes = 2L * 1024L * 1024L;

        public static string AppDataFolder
        {
            get
            {
                var overridePath = Environment.GetEnvironmentVariable("RONGVIEW_APPDATA");
                if (!string.IsNullOrWhiteSpace(overridePath) && Path.IsPathRooted(overridePath))
                {
                    return overridePath;
                }
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "RongView");
            }
        }

        public static string LogFolder
        {
            get { return Path.Combine(AppDataFolder, "Logs"); }
        }

        public static string LogPath
        {
            get { return Path.Combine(LogFolder, "RongView.log"); }
        }

        public static void Initialize()
        {
            LogInfo("Application", "RongView started. Version=" + GetVersionText());
        }

        public static void LogInfo(string area, string message)
        {
            Write("INFO", area, message, null);
        }

        public static void LogWarning(string area, string message)
        {
            Write("WARN", area, message, null);
        }

        public static void LogException(string area, Exception exception)
        {
            Write("ERROR", area, exception == null ? "Unknown exception" : exception.Message, exception);
        }

        public static bool TryOpenLogFolder()
        {
            try
            {
                Directory.CreateDirectory(LogFolder);
                Process.Start(new ProcessStartInfo
                {
                    FileName = LogFolder,
                    UseShellExecute = true
                });
                return true;
            }
            catch (Exception ex)
            {
                LogException("Diagnostics.OpenLogFolder", ex);
                return false;
            }
        }

        private static string GetVersionText()
        {
            try
            {
                var assembly = typeof(RongViewDiagnostics).Assembly.GetName();
                return assembly.Version == null ? "unknown" : assembly.Version.ToString();
            }
            catch
            {
                return "unknown";
            }
        }

        private static void Write(string level, string area, string message, Exception exception)
        {
            try
            {
                lock (SyncRoot)
                {
                    Directory.CreateDirectory(LogFolder);
                    RotateIfNeeded();
                    var line = string.Format(
                        "{0:yyyy-MM-dd HH:mm:ss.fff} [{1}] [{2}] {3}{4}{5}",
                        DateTime.Now,
                        level,
                        string.IsNullOrWhiteSpace(area) ? "General" : area,
                        message ?? "",
                        exception == null ? "" : Environment.NewLine,
                        exception == null ? "" : exception.ToString());
                    File.AppendAllText(LogPath, line + Environment.NewLine, System.Text.Encoding.UTF8);
                }
            }
            catch
            {
                // Diagnostics must never interfere with the viewer itself.
            }
        }

        private static void RotateIfNeeded()
        {
            if (!File.Exists(LogPath) || new FileInfo(LogPath).Length < MaxLogBytes) return;

            var previousPath = Path.Combine(LogFolder, "RongView.previous.log");
            if (File.Exists(previousPath)) File.Delete(previousPath);
            File.Move(LogPath, previousPath);
        }
    }
}
