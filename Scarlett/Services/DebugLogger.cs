using System;
using System.IO;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>
    /// Timestamped trace log, kept in every build so users can attach it to bug reports.
    /// Written to %LOCALAPPDATA%\Scarlett\LaunchTrace.log, which Windows redirects for the packaged app to
    /// %LOCALAPPDATA%\Packages\{family name}\LocalCache\Local\Scarlett\LaunchTrace.log
    /// (Settings → About → Open log folder). At 1 MB the log moves to LaunchTrace.old.log and starts over,
    /// so the two files never take more than about 2 MB.
    /// </summary>
    public static class DebugLogger
    {
        private const long MaxBytes = 1024 * 1024;

        private static readonly string Folder =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Scarlett");
        private static readonly string LogFile = Path.Combine(Folder, "LaunchTrace.log");
        private static readonly string OldFile = Path.Combine(Folder, "LaunchTrace.old.log");

        private static readonly object Gate = new();
        private static long _size = -1;

        internal static string[] RecentLines()
        {
            lock (Gate) return File.Exists(LogFile) ? File.ReadLines(LogFile).TakeLast(100).ToArray() : Array.Empty<string>();
        }

        public static void Log(string message)
        {
            try
            {
                lock (Gate)
                {
                    if (_size < 0)
                    {
                        Directory.CreateDirectory(Folder);
                        _size = File.Exists(LogFile) ? new FileInfo(LogFile).Length : 0;
                    }
                    if (_size > MaxBytes)
                    {
                        File.Move(LogFile, OldFile, overwrite: true);
                        _size = 0;
                    }
                    string line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}\n";
                    File.AppendAllText(LogFile, line);
                    _size += line.Length;
                }
            }
            catch { /* logging must never break the app */ }
        }
    }
}
