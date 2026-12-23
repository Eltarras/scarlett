using Microsoft.UI.Dispatching;
using Scarlett.Models;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using Scarlett.Services.Sleep;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Scarlett.Services.Updates
{
    /// <summary>
    /// Updates that start by themselves (Settings → Library → Update games automatically): on the charger, with nobody
    /// playing, over a connection that isn't paid by use. They go through the downloads like the player's own, so the power
    /// button lets them finish with the screen off as it does any download. A game starting, the charger pulled out or the
    /// connection changing sets them aside until it is quiet again. Steam's and Epic's only: Windows updates its own.
    /// </summary>
    internal static partial class GameUpdates
    {
        /// <summary>How often it is looked at: slowly while nothing goes, quickly while an update has to give way in time.</summary>
        private static readonly TimeSpan Look = TimeSpan.FromMinutes(1), LookWhileUpdating = TimeSpan.FromSeconds(3);

        private static DispatcherQueueTimer? _automatic;
        private static DateTimeOffset _busyUntil = DateTimeOffset.UtcNow, _lookedAt = DateTimeOffset.UtcNow;
        /// <summary>Not again by itself before then: it failed, or the player stopped it.</summary>
        private static readonly Dictionary<string, DateTimeOffset> NotBefore = new();
        /// <summary>Set aside here, not by the player: they go on by themselves.</summary>
        private static readonly HashSet<DownloadJob> SetAside = new();

        private static void StartAutomatic(DispatcherQueue ui)
        {
            _automatic = ui.CreateTimer();
            _automatic.Interval = Look;
            _automatic.Tick += (_, _) =>
            {
                try { LookAround(); }
                catch (Exception ex) { DebugLogger.Log($"[Updates] automatic: {ex.GetType().Name} {ex.Message}"); }
            };
            _automatic.Start();
        }

        private static IEnumerable<DownloadJob> AutomaticJobs => DownloadManager.ActiveJobs.Where(j => j.Automatic);

        private static void LookAround()
        {
            var now = DateTimeOffset.UtcNow;
            // A long gap between two looks: the device slept in between (or the clock was changed).
            bool woke = (now - _lookedAt).Duration() > Look * 3;
            _lookedAt = now;
            var going = AutomaticJobs.ToList();
            if (going.Count == 0 && !SettingsStore.Data.AutoGameUpdates && !SettingsStore.Data.GameAutoUpdate.ContainsValue(true)) return;

            bool playing = PowerService.ForegroundGame != null || SteamInstaller.GameLaunching?.Invoke() == true;
            if (woke || playing) _busyUntil = now;
            if (!playing && PowerService.Source != PowerSource.Plugged && going.Count == 0) return; // on battery: nothing more to look at
            bool may = GameUpdateRules.MayUpdateByItself(playing, PowerService.Source == PowerSource.Plugged, Connection.Metered(), BatterySaver());
            if (going.Count > 0)
            {
                if (may) GoOn(going);
                else GiveWay(going);
            }
            else if (may && now - _busyUntil >= GameUpdateRules.QuietFor && !SleepCoordinator.Active && !DownloadManager.ActiveJobs.Any()) Begin(now);
            var interval = AutomaticJobs.Any() ? LookWhileUpdating : Look;
            if (_automatic!.Interval != interval) _automatic.Interval = interval;
        }

        /// <summary>All of them at once: the queue takes them one after the other, and one notice says how they went.</summary>
        private static void Begin(DateTimeOffset now)
        {
            var start = GameUpdateRules.ForUpdateAll(Listed().Select(l => l.Update), IsOpen).Select(u => u.Key).ToHashSet();
            // Steam isn't started for this: it could come up with a window nobody asked for. Its games wait until it runs.
            bool? steam = null;
            foreach (var (game, update) in Listed())
            {
                if (!start.Contains(game.Key) || !UpdatesItself(game) || NotBefore.TryGetValue(game.Key, out var then) && now < then) continue;
                if (game.Source == GameSource.Steam && !(steam ??= SteamInstaller.SteamRunning())) continue;
                if (!RoomFor(game, update))
                {
                    DebugLogger.Log($"[Updates] {game.Name} isn't updated by itself: too little free on the drive");
                    NotBefore[game.Key] = now + GameUpdateRules.CheckEvery;
                    continue;
                }
                DebugLogger.Log($"[Updates] {game.Name}: updating by itself");
                DownloadManager.Update(game, ItemOf(game), together: true, automatic: true);
            }
        }

        /// <summary>
        /// Someone plays, or the charger is out: what waits its turn leaves the queue (it is found again later), what can be
        /// paused is paused, and Steam is asked to leave its download for later.
        /// </summary>
        private static void GiveWay(List<DownloadJob> going)
        {
            foreach (var job in going)
            {
                if (job.State == DownloadState.Paused) continue;
                if (job.Begun && job.CanPause)
                {
                    if (job.State is not (DownloadState.Downloading or DownloadState.Starting)) continue; // Epic is ending it
                    DownloadManager.Pause(job);
                    if (job.State == DownloadState.Paused) SetAside.Add(job);
                }
                else
                {
                    SetAside.Add(job);
                    DownloadManager.Cancel(job);
                }
                DebugLogger.Log($"[Updates] {job.Title}: set aside ({(job.State == DownloadState.Paused ? "paused" : "for later")})");
            }
        }

        private static void GoOn(List<DownloadJob> going)
        {
            foreach (var job in going)
                if (job.State == DownloadState.Paused && SetAside.Remove(job)) DownloadManager.GoOnInTurn(job);
        }

        /// <summary>An automatic update is through (DownloadManager): one that failed or that the player stopped rests for a day.</summary>
        internal static void AutomaticEnded(DownloadJob job)
        {
            if (!SetAside.Remove(job) && job.State != DownloadState.Done && job.Updates is { } game)
                NotBefore[game.Key] = DateTimeOffset.UtcNow + GameUpdateRules.CheckEvery;
        }

        // ── Per game ────────────────────────────────────────────────────

        /// <summary>The games Scarlett can update by itself: Steam's, and Epic's installed through Scarlett.</summary>
        public static bool CanUpdateItself(Game game) =>
            game.Source == GameSource.Steam || game.Source == GameSource.Epic && Legendary.IsInstalled;

        /// <summary>The game's own choice (≡ Options → Automatic updates); null: as the setting says.</summary>
        public static bool? OwnChoice(Game game) => SettingsStore.Data.GameAutoUpdate.TryGetValue(game.Key, out bool own) ? own : null;

        public static void Choose(Game game, bool? own)
        {
            if (own is { } choice) SettingsStore.Data.GameAutoUpdate[game.Key] = choice;
            else SettingsStore.Data.GameAutoUpdate.Remove(game.Key);
            SettingsStore.Save();
        }

        private static bool UpdatesItself(Game game) => CanUpdateItself(game) && (OwnChoice(game) ?? SettingsStore.Data.AutoGameUpdates);

        // ── Conditions ──────────────────────────────────────────────────

        private static bool BatterySaver()
        {
            try { return Windows.System.Power.PowerManager.EnergySaverStatus == Windows.System.Power.EnergySaverStatus.On; }
            catch { return false; }
        }

        /// <summary>Room for the download and the files it replaces. A drive that can't be read has none.</summary>
        private static bool RoomFor(Game game, GameUpdate update)
        {
            try
            {
                string? root = game.InstallDir is { Length: > 0 } dir ? Path.GetPathRoot(dir) : null;
                return root != null && new DriveInfo(root).AvailableFreeSpace >= GameUpdateRules.RoomNeeded(update.Bytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
        }
    }
}
