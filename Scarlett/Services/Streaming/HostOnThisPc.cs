using Scarlett.Services.Devices;
using Scarlett.Services.Drivers;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// Scarlett Host on the PC Scarlett itself runs on (Settings → Library → Streaming → Set up this PC for streaming):
    /// whether it runs or is there, and its download, which opens it. It is a program of its own, in a folder of its own, that
    /// stays when Scarlett goes. Scarlett starts it and does nothing in it. Everything here is asked for by the player:
    /// nothing is looked up or downloaded by itself.
    /// </summary>
    internal static class HostOnThisPc
    {
        private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
        private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Scarlett Host");
        private static readonly HostProgramFile Kept = new(Folder, path => Authenticode.SignedWith(path, HostRelease.Certificate), FreeBytes);
        private static CancellationTokenSource? _stop;

        /// <summary>
        /// A PC that others may play from: any that isn't a handheld Scarlett knows. Only with a release to offer, and on the
        /// Experimental channel.
        /// </summary>
        public static bool Offered => PcHostStreams.On && HostRelease.Known != null && Handheld.Current.Family == HandheldFamily.Generic;

        public static HostRelease? Release => HostRelease.Known;
        public static HostFile? File => HostRelease.Known?.For(RuntimeInformation.OSArchitecture == Architecture.Arm64);

        public static HostOnPc State { get; private set; } = HostOnPc.Download;
        /// <summary>The version that runs, or else the one kept here; null with neither.</summary>
        public static string? Version { get; private set; }
        /// <summary>Under way: how much of the download has come, in percent; 100 while it is checked and opened. Null when nothing is.</summary>
        public static int? Percent { get; private set; }
        public static HostFileProblem Problem { get; private set; }

        /// <summary>Any of the above changed. Any thread.</summary>
        public static event Action? Changed;

        /// <summary>Looks whether it runs, and which is kept here.</summary>
        public static async Task LookAsync()
        {
            var (running, kept) = await Task.Run(() =>
            {
                Kept.Tidy();
                return (RunningVersion(), VersionOf(Kept.Program));
            });
            var state = HostRelease.OnThisPc(HostRelease.Known, running, kept);
            if (state == HostOnPc.Open && Problem == HostFileProblem.Changed) state = HostOnPc.Download;
            var version = running ?? kept;
            if (state == State && version == Version) return;
            (State, Version) = (state, version);
            Changed?.Invoke();
        }

        /// <summary>Downloads the known release, checks it and opens it. Nothing when that is under way.</summary>
        public static Task DownloadAsync() => WorkAsync(async (file, ct) =>
        {
            await Kept.DownloadAsync(Http, file, percent => Say(Math.Min(percent, 99)), ct);
            Say(100);
            await Kept.OpenAsync(file, Start, CancellationToken.None);
        });

        /// <summary>Opens the one kept here, checked again.</summary>
        public static Task OpenAsync() => WorkAsync((file, _) =>
        {
            Say(100);
            return Kept.OpenAsync(file, Start, CancellationToken.None);
        });

        /// <summary>Has the one that runs show its window, as it does when it is opened again (its Program.cs). No file is started.</summary>
        public static void ShowWindow()
        {
            AllowSetForegroundWindow(-1); // Scarlett is in front, and lets it come there
            if (!EventWaitHandle.TryOpenExisting(@"Local\ScarlettHostShow", out var asked)) return;
            using (asked) asked.Set();
        }

        /// <summary>Stops the download. What came of it is deleted.</summary>
        public static void Cancel() => _stop?.Cancel();

        private static async Task WorkAsync(Func<HostFile, CancellationToken, Task> work)
        {
            if (_stop != null || File is not { } file) return;
            using var stop = _stop = new CancellationTokenSource();
            Problem = HostFileProblem.None;
            Say(0);
            try
            {
                await Task.Run(() => work(file, stop.Token));
                DebugLogger.Log($"[Stream] Scarlett Host {HostRelease.Known?.Version} opened");
                await UntilItRunsAsync();
            }
            catch (OperationCanceledException) { DebugLogger.Log("[Stream] Scarlett Host: stopped by the player"); }
            catch (HostFileException ex)
            {
                Problem = ex.Problem;
                DebugLogger.Log($"[Stream] Scarlett Host: {ex.Problem}: {ex.Message}");
            }
            finally
            {
                _stop = null;
                Percent = null;
                await LookAsync();
                Changed?.Invoke();
            }
        }

        private static void Say(int percent)
        {
            Percent = percent;
            Changed?.Invoke();
        }

        private static async Task UntilItRunsAsync()
        {
            for (int i = 0; i < 20 && await Task.Run(RunningVersion) == null; i++) await Task.Delay(250);
        }

        /// <summary>
        /// On its own: Windows starts it outside Scarlett's package, so its settings and Start with Windows are its own and
        /// stay when Scarlett is removed, and it goes on when Scarlett closes.
        /// </summary>
        private static void Start(string program)
        {
            using var started = Process.Start(new ProcessStartInfo(program) { UseShellExecute = false, WorkingDirectory = Folder });
        }

        /// <summary>
        /// The version of the Scarlett Host this person runs, whatever its file is called; null when none does. Read from where
        /// its file is now: an update renames the old one's while it runs.
        /// </summary>
        private static string? RunningVersion()
        {
            using var me = Process.GetCurrentProcess();
            string? version = null;
            foreach (var process in Process.GetProcesses())
                using (process)
                {
                    try
                    {
                        if (version != null || !process.ProcessName.StartsWith("ScarlettHost", StringComparison.OrdinalIgnoreCase) || process.SessionId != me.SessionId) continue;
                        if (ProgramPath(process.Id) is { } path && VersionOf(path) is { } found) version = found;
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { } // gone, or not this person's
                }
            return version;
        }

        private static string? VersionOf(string program)
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(program);
                return info.ProductName is "Scarlett Host" or "ScarlettHost" ? info.ProductVersion ?? "" : null; // as 0.1.0 and 0.1.1 have it
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; } // not there
        }

        private static long? FreeBytes()
        {
            try { return new DriveInfo(Path.GetPathRoot(Folder)!).AvailableFreeSpace; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
        }

        private static string? ProgramPath(int pid)
        {
            var process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)pid);
            if (process == IntPtr.Zero) return null;
            try
            {
                var path = new StringBuilder(1024);
                int length = path.Capacity;
                return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString() : null;
            }
            finally { CloseHandle(process); }
        }

        [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int process);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);
    }
}
