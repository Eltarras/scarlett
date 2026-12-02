using System;
using System.Diagnostics;
using System.IO;

namespace Scarlett.Services
{
    /// <summary>
    /// Timestamped trace log for debug builds; calls compile away in release builds.
    /// Written to %LOCALAPPDATA%\Scarlett\LaunchTrace.log, which Windows redirects for the packaged app to
    /// %LOCALAPPDATA%\Packages\{family name}\LocalCache\Local\Scarlett\LaunchTrace.log
    /// (Settings → About → Open log folder).
    /// </summary>
    public static class DebugLogger
    {
        private static readonly string LogFile =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Scarlett", "LaunchTrace.log");

        private static readonly object Gate = new();

        [Conditional("DEBUG")]
        public static void Log(string message)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
                    File.AppendAllText(LogFile, $"[{DateTime.Now:HH:mm:ss.fff}] {message}\n");
                }
            }
            catch { /* logging must never break the app */ }
        }
    }
}
