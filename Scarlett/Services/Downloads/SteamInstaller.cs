using Microsoft.Win32;
using Scarlett.Services.Library;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Downloads
{
    /// <summary>
    /// Steam games, downloaded by the Steam client running silently in the background (no Steam window).
    /// Scarlett writes the game's install manifest marked "needs download", then quietly restarts Steam so it
    /// picks it up. If a Steam game is being played, the restart waits until that game is closed.
    /// Progress comes from the manifest Steam keeps updating.
    /// </summary>
    internal sealed class SteamInstaller : IInstaller
    {
        public bool CanPause => false;

        public async Task RunAsync(DownloadJob job, Action report, CancellationToken ct)
        {
            var steam = GameSources.SteamPath() ?? throw new InvalidOperationException(L10n.Get("SteamIsnTInstalled"));
            var appId = job.Item.Id;
            var appsDir = PickLibrary();
            var manifest = Path.Combine(appsDir, $"appmanifest_{appId}.acf");

            if (!File.Exists(manifest))
            {
                var installDir = Regex.Replace(job.Item.Title, @"[<>:""/\\|?*]", "").Trim();
                File.WriteAllText(manifest, $$"""
                    "AppState"
                    {
                    	"appid"		"{{appId}}"
                    	"Universe"		"1"
                    	"name"		"{{job.Item.Title.Replace("\"", "")}}"
                    	"StateFlags"		"1026"
                    	"installdir"		"{{installDir}}"
                    	"LastUpdated"		"0"
                    	"SizeOnDisk"		"0"
                    	"buildid"		"0"
                    	"BytesToDownload"		"0"
                    	"BytesDownloaded"		"0"
                    	"AutoUpdateBehavior"		"0"
                    	"AllowOtherDownloadsWhileRunning"		"0"
                    	"ScheduledAutoUpdate"		"0"
                    }
                    """);
                DebugLogger.Log($"[Steam] wrote {manifest}");
            }

            // Never interrupt a play session: wait for any Steam game to close before restarting Steam.
            while (RunningAppId() != 0)
            {
                job.State = DownloadState.WaitingForGame;
                report();
                await Task.Delay(5000, ct);
            }

            job.State = DownloadState.Starting;
            job.Message = L10n.Get("StartingSteamInTheBackground");
            report();
            await RestartSteamSilentlyAsync(steam, ct);

            // Steam doesn't update the manifest while downloading, so progress is estimated from the total size
            // in Steam's content log and the bytes Steam has written to disk since the download began.
            var logPath = Path.Combine(steam, "logs", "content_log.txt");
            var startedAt = DateTime.Now;
            var started = DateTime.UtcNow;
            long baseline = SteamBytesWritten();
            long lastWritten = 0;
            var lastTime = DateTime.UtcNow;
            long totalHint = 0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(1500, ct);
                if (!File.Exists(manifest)) throw new InvalidOperationException(L10n.Get("SteamRemovedTheInstall"));
                var st = VdfNode.Parse(File.ReadAllText(manifest)).Child("AppState");
                int.TryParse(st?.Get("StateFlags"), out var flags);
                if (flags == 4) return; // fully installed

                if (totalHint == 0) totalHint = TotalFromContentLog(logPath, appId, startedAt);
                long written = Math.Max(0, SteamBytesWritten() - baseline);
                if (baseline == 0) { baseline = SteamBytesWritten(); written = 0; } // Steam wasn't up yet

                var now = DateTime.UtcNow;
                job.BytesPerSecond = Math.Max(0, (written - lastWritten) / Math.Max(0.5, (now - lastTime).TotalSeconds));
                lastWritten = written;
                lastTime = now;

                if (totalHint > 0)
                {
                    job.BytesTotal = totalHint;
                    job.BytesDone = Math.Min(written, totalHint);
                    job.Progress = Math.Min(0.99, (double)written / totalHint);
                    job.State = DownloadState.Downloading;
                }
                else
                {
                    job.State = DownloadState.Starting;
                    job.Message = L10n.Get("WaitingForSteam");
                    if (DateTime.UtcNow - started > TimeSpan.FromMinutes(2) && Process.GetProcessesByName("steam").Length == 0)
                    {
                        started = DateTime.UtcNow;
                        StartSteamSilently(steam);
                    }
                }
                report();
            }
        }

        private static readonly Regex UpdateStarted = new(@"^\[(?<t>[\d\- :]+)\] AppID (?<id>\d+) update started : download \d+/(?<dl>\d+), store \d+/\d+, reuse \d+/\d+, delta \d+/\d+, stage \d+/(?<stage>\d+)", RegexOptions.Compiled);

        /// <summary>Bytes Steam will write for this update ("stage" size, else download size), from content_log.txt.</summary>
        private static long TotalFromContentLog(string logPath, string appId, DateTime since)
        {
            try
            {
                using var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                fs.Seek(Math.Max(0, fs.Length - 256 * 1024), SeekOrigin.Begin);
                using var reader = new StreamReader(fs);
                long total = 0;
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    var m = UpdateStarted.Match(line);
                    if (!m.Success || m.Groups["id"].Value != appId) continue;
                    if (DateTime.TryParse(m.Groups["t"].Value, out var t) && t < since.AddMinutes(-1)) continue;
                    long.TryParse(m.Groups["stage"].Value, out var stage);
                    long.TryParse(m.Groups["dl"].Value, out var dl);
                    total = stage > 0 ? stage : dl;
                }
                return total;
            }
            catch { return 0; }
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct IoCounters { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);

        /// <summary>Total bytes written by Steam's processes so far.</summary>
        private static long SteamBytesWritten()
        {
            long total = 0;
            foreach (var p in Process.GetProcessesByName("steam"))
            {
                try { if (GetProcessIoCounters(p.Handle, out var c)) total += (long)c.WriteBytes; }
                catch { }
                finally { p.Dispose(); }
            }
            return total;
        }

        public void Pause(DownloadJob job) { }
        public void Resume(DownloadJob job) { }

        public void Cancel(DownloadJob job)
        {
            // Removing the manifest stops Steam from continuing the download after its next restart.
            try
            {
                foreach (var dir in GameSources.SteamAppsFolders())
                {
                    var m = Path.Combine(dir, $"appmanifest_{job.Item.Id}.acf");
                    if (File.Exists(m) && VdfNode.Parse(File.ReadAllText(m)).Child("AppState")?.Get("StateFlags") != "4") File.Delete(m);
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Steam] cancel cleanup failed: {ex.Message}"); }
        }

        /// <summary>The Steam library with the most free space.</summary>
        private static string PickLibrary()
        {
            var libs = GameSources.SteamAppsFolders();
            if (libs.Count == 0) throw new InvalidOperationException(L10n.Get("NoSteamLibraryFound"));
            return libs.OrderByDescending(d =>
            {
                try { return new DriveInfo(Path.GetPathRoot(d)!).AvailableFreeSpace; } catch { return 0L; }
            }).First();
        }

        /// <summary>The Steam game currently running (0 when none).</summary>
        internal static int RunningAppId() =>
            Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("RunningAppID") is int id ? id : 0;

        internal static string SteamExe(string steam) =>
            Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamExe") as string is string exe && File.Exists(exe.Replace('/', '\\'))
                ? exe.Replace('/', '\\')
                : Path.Combine(steam, "steam.exe");

        internal static async Task RestartSteamSilentlyAsync(string steam, CancellationToken ct)
        {
            var exe = SteamExe(steam);
            if (Process.GetProcessesByName("steam").Length > 0)
            {
                DebugLogger.Log("[Steam] shutting down Steam to pick up the new download");
                Process.Start(new ProcessStartInfo(exe, "-shutdown") { UseShellExecute = false, CreateNoWindow = true });
                for (int i = 0; i < 60 && Process.GetProcessesByName("steam").Length > 0; i++)
                    await Task.Delay(500, ct);
            }
            StartSteamSilently(steam);
        }

        internal static void StartSteamSilently(string steam)
        {
            DebugLogger.Log("[Steam] starting Steam silently");
            Process.Start(new ProcessStartInfo(SteamExe(steam), "-silent") { UseShellExecute = false, WorkingDirectory = steam });
        }
    }
}
