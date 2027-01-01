using Scarlett.Services.Downloads;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.WindowsUpdates
{
    internal enum UpdateRestartWay { Restart, ShutDown }

    /// <summary>Where finishing the updates got to.</summary>
    internal enum UpdateRestartStep
    {
        /// <summary>Windows is on its way down.</summary>
        Going,
        /// <summary>A game was suspended that the question didn't name: it is asked again.</summary>
        AskAgain,
        /// <summary>These games didn't close when asked. Nothing is forced without the player's word.</summary>
        DidntClose,
        /// <summary>These couldn't be ended either.</summary>
        CouldntEnd,
        GameRunning, Installing, OthersSignedIn,
        /// <summary>One of these is already under way.</summary>
        Busy,
        /// <summary>The player went back to the game meanwhile.</summary>
        LeftAlone,
    }

    /// <param name="Games">The games the step is about.</param>
    internal sealed record UpdateRestartResult(UpdateRestartStep Step, IReadOnlyList<(string Key, string Name)> Games);

    /// <summary>
    /// The restart that finishes Windows' updates, only ever after the player chose it: on Home, on the Windows updates page or
    /// in the power menu. Scarlett closes the suspended games the question named first, since a frozen game can't answer Windows
    /// and would hold the restart up (the user's ruling 2026-12-29).
    /// </summary>
    internal static class WindowsRestart
    {
        private static int _going;

        /// <summary>The games suspended in Quick Resume, which a restart ends.</summary>
        internal static IReadOnlyList<(string Key, string Name)> Games() =>
#if DEBUG
            WindowsUpdateService.PretendGames ??
#endif
            QuickResume.AliveGames().Select(g => (g.Key, g.Name)).ToList();

        /// <summary>How many of Scarlett's downloads the restart stops.</summary>
        internal static int Downloads() =>
#if DEBUG
            WindowsUpdateService.PretendGames != null ? 1 :
#endif
            DownloadManager.ActiveJobs.Count();

        /// <summary>Finishing the updates can take a while: off the charger, or low, the question says to plug in first.</summary>
        internal static bool PlugInFirst() =>
            PowerService.Source != PowerSource.Plugged || DriverUpdatesBattery() is int p && p < WindowsUpdateRules.MinBatteryPercent;

        private static int? DriverUpdatesBattery() => Drivers.DriverUpdates.BatteryPercent();

        /// <summary>The restart was asked about (here, or after a driver): not again for a day.</summary>
        internal static void Asked()
        {
#if DEBUG
            if (WindowsUpdateService.Pretending) { WindowsUpdateService.PretendAsked = true; return; }
#endif
            SettingsStore.Data.WindowsRestartAskedAt = DateTime.UtcNow;
            SettingsStore.Save();
        }

        internal static bool AskDue() =>
#if DEBUG
            WindowsUpdateService.Pretending ? WindowsUpdateService.RestartPending && !WindowsUpdateService.PretendAsked :
#endif
            WindowsUpdateRules.AskDue(WindowsUpdateService.RestartPending, WindowsUpdateService.RestartLeftAlone, SettingsStore.Data.WindowsRestartAskedAt, DateTime.UtcNow);

        /// <summary>
        /// Closes the games of <paramref name="named"/> one after another (each is asked to quit and gets half a minute), then
        /// restarts or shuts down with the updates. Stops at the first thing the player has to hear of first.
        /// </summary>
        /// <param name="named">The games, by key, the question told the player would close.</param>
        /// <param name="running">The game under the menu, which the question named too; Windows closes it as before.</param>
        /// <param name="force">End the named games without saving: the player's answer to "didn't close".</param>
        /// <param name="closing">A game is being closed (its name).</param>
        /// <param name="before">Just before Windows is asked; false when it shouldn't be any more.</param>
        internal static async Task<UpdateRestartResult> FinishAsync(UpdateRestartWay way, IReadOnlyCollection<string> named, string? running, bool force, Action<string> closing, Func<bool>? before = null)
        {
            if (Interlocked.Exchange(ref _going, 1) == 1) return new(UpdateRestartStep.Busy, []);
            try
            {
                Asked();
                if (Stop(named, running) is { } first) return first;
#if DEBUG
                if (WindowsUpdateService.Pretending) return await PretendAsync(way, named, force, closing, before);
#endif
                // A game let go to close is the running one for a moment, and must not be held behind Scarlett: it would never end.
                using var goes = HomeGameHold.Block();
                var stuck = new List<(string, string)>();
                foreach (var game in QuickResume.AliveGames().Where(g => named.Contains(g.Key)))
                {
                    // Resumed or closed by hand meanwhile.
                    if (!QuickResume.IsSuspended(game.Key)) continue;
                    closing(game.Name);
                    bool closed = force ? await QuickResume.ForceCloseSuspendedAsync(game) : await QuickResume.CloseSuspendedAsync(game);
                    if (!closed) stuck.Add((game.Key, game.Name));
                }
                if (stuck.Count > 0) return new(force ? UpdateRestartStep.CouldntEnd : UpdateRestartStep.DidntClose, stuck);
                // One that was let go to close can count as the game being played for a moment longer.
                for (int i = 0; i < 6 && named.Count > 0 && OtherGame(running); i++) await Task.Delay(500);
                // Closing them can have taken a while.
                if (Stop([], running) is { } now) return now;
                if (before?.Invoke() == false) return new(UpdateRestartStep.LeftAlone, []);
                DebugLogger.Log($"[Windows updates] the player chose {way}: finishing the updates");
                return new(PowerActions.FinishUpdates(way == UpdateRestartWay.Restart) ? UpdateRestartStep.Going : UpdateRestartStep.OthersSignedIn, []);
            }
            finally { Volatile.Write(ref _going, 0); }
        }

        /// <summary>What keeps the restart from going on: an install, a game being played, a suspended game that wasn't named.</summary>
        private static UpdateRestartResult? Stop(IReadOnlyCollection<string> named, string? running)
        {
            if (WindowsUpdateService.Installing || Drivers.DriverUpdates.Installing || WindowsUpdateService.ScriptRunning()) return new(UpdateRestartStep.Installing, []);
            if (OtherGame(running)) return new(UpdateRestartStep.GameRunning, []);
            var others = Games().Where(g => !named.Contains(g.Key)).ToList();
            return others.Count > 0 ? new(UpdateRestartStep.AskAgain, others) : null;
        }

        /// <summary>
        /// A game the question didn't name runs or is starting: a second one behind the menu's, or one started while the
        /// suspended ones closed. A game stream counts. UI thread.
        /// </summary>
        private static bool OtherGame(string? running)
        {
            bool Other(string? key) => key != null && key != running && !QuickResume.IsSuspended(key);
            return Streaming.StreamSession.Open || Other(PowerService.ForegroundGame?.Key) || Other(PowerService.ProfileGame?.Key)
                || PowerService.RunningGames().Any(g => Other(g.Key));
        }

#if DEBUG
        private static async Task<UpdateRestartResult> PretendAsync(UpdateRestartWay way, IReadOnlyCollection<string> named, bool force, Action<string> closing, Func<bool>? before)
        {
            foreach (var game in Games().Where(g => named.Contains(g.Key)))
            {
                closing(game.Name);
                await Task.Delay(1500);
            }
            if (WindowsUpdateService.PretendStuck && !force) return new(UpdateRestartStep.DidntClose, Games().Take(1).ToList());
            if (before?.Invoke() == false) return new(UpdateRestartStep.LeftAlone, []);
            PowerActions.FinishUpdates(way == UpdateRestartWay.Restart); // only says what it would do
            return new(UpdateRestartStep.Going, []);
        }
#endif
    }
}
