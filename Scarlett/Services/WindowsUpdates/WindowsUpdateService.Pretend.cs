#if DEBUG
using Scarlett.Services.Drivers;
using System;
using System.Collections.Generic;
using System.IO;

namespace Scarlett.Services.WindowsUpdates
{
    /// <summary>
    /// Development only, Debug builds: a file named dev-windows-updates in LocalState stands in for Windows Update, to look at
    /// the page, the restart question and the power menu. It holds one word: "none", "offers", "installing", "restart",
    /// "failed", "updated", "notupdated", "paused", "managed" or "noanswer", then optionally "stuck" (with "restart": the first
    /// suspended game doesn't close). While the file is there from the start nothing is asked of Windows, installed or saved,
    /// no game is closed, and neither Scarlett's restart nor its shut-down does anything (PowerActions). Read at every check.
    /// </summary>
    internal static partial class WindowsUpdateService
    {
        /// <summary>The file was there when Scarlett started: true until it closes, also when the file goes.</summary>
        internal static bool Pretending { get; } = ReadPretend() != null;
        internal static bool PretendAsked { get; set; }
        internal static bool PretendStuck { get; private set; }
        /// <summary>The suspended games the restart is asked about with.</summary>
        internal static IReadOnlyList<(string Key, string Name)>? PretendGames { get; private set; }

        private static string? ReadPretend()
        {
            try
            {
                string file = Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "dev-windows-updates");
                return File.Exists(file) ? File.ReadAllText(file).Trim().ToLowerInvariant() : null;
            }
            catch { return null; }
        }

        private static bool Pretend()
        {
            if (!Pretending) return false;
            var words = (ReadPretend() ?? "none").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string state = words.Length > 0 ? words[0] : "none";
            WindowsUpdateOffer Offer(int n, string title, string? kb, RestartNeed restart = RestartNeed.No, WindowsUpdateGroup group = WindowsUpdateGroup.Normal, WindowsSettingsReason reason = WindowsSettingsReason.None) =>
                new($"00000000-0000-0000-0000-{n:000000000000}", title, kb, group, reason, restart);
            var net = Offer(1, "2026-12 Cumulative Update for .NET Framework 3.5 and 4.8.1", "KB1234567");
            var monthly = Offer(2, "2026-12 Security Update (26200.10000)", "KB2345678", RestartNeed.Maybe);
            var preview = Offer(3, "2026-12 Preview Update (26200.10100)", "KB3456789", RestartNeed.Maybe, WindowsUpdateGroup.Optional);
            var version = Offer(4, "Windows 11, version 26H2", null, RestartNeed.Yes, WindowsUpdateGroup.InWindowsSettings, WindowsSettingsReason.NewVersion);
            Installs.Clear();
            _done.Clear();
            Offers = state is "none" or "noanswer" or "updated" or "managed" ? Array.Empty<WindowsUpdateOffer>() : new[] { net, monthly, preview, version };
            AfterRestart = Array.Empty<WindowsUpdateAfterRestart>();
            PausedUntil = state == "paused" ? DateTime.UtcNow.AddDays(6) : null;
            Managed = state == "managed";
            ActiveHours = (9, 3);
            PretendStuck = Array.IndexOf(words, "stuck") >= 0;
            PretendGames = state == "restart" ? new[] { ("pretend:1", "Forza Horizon 6"), ("pretend:2", "No Man's Sky") } : Array.Empty<(string, string)>();
            _windowsWantsRestart = state == "restart";
            Status = state == "noanswer" ? State.Failed : Offers.Count > 0 ? State.Available : State.UpToDate;
            switch (state)
            {
                case "installing":
                    Installs[net.Id] = new(InstallStep.Installing, 0.4);
                    Installs[monthly.Id] = new(InstallStep.Waiting);
                    break;
                case "restart":
                    Offers = new[] { preview, version };
                    _done.AddRange(new[] { net, monthly });
                    Installs[net.Id] = new(InstallStep.Installed, Result: WindowsUpdateResult.Installed);
                    Installs[monthly.Id] = new(InstallStep.NeedsRestart, Result: WindowsUpdateResult.InstalledNeedsRestart);
                    break;
                case "failed":
                    Installs[net.Id] = new(InstallStep.Failed, Result: WindowsUpdateResult.InstallFailed);
                    Installs[monthly.Id] = new(InstallStep.Failed, Result: WindowsUpdateResult.WindowsBusy);
                    break;
                case "updated" or "notupdated":
                    AfterRestart = new[] { new WindowsUpdateAfterRestart(monthly.Title, state == "updated") };
                    break;
            }
            DebugLogger.Log($"[Dev] Windows updates shown as '{state}', whatever this PC has");
            return true;
        }
    }
}
#endif
