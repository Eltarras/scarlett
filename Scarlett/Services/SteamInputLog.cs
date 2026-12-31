using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// Steam's controller log (logs\controller.txt), read from a mark onwards; what its lines say is
    /// <see cref="SteamInputLogLines"/>. Steam writes "Queueing activation for controller: N app: APPID" when Steam Input
    /// takes the controller for that game: after a reconnect, the sign Quick Resume waits for. It writes the same line at
    /// every focus change to the game too, with no device change (seen on a Legion Go 2, 2026-12-13), so on its own it
    /// never says the controller came back; only "PollState Changed from 0 to 1" does.
    /// </summary>
    internal sealed class SteamInputLog
    {
        private readonly LogTail _log;

        private SteamInputLog(LogTail log) => _log = log;

        /// <summary>The log from its current end, or null when Steam or its log isn't found.</summary>
        public static SteamInputLog? Open()
        {
            if (Library.GameSources.SteamPath() is not { } steam) return null;
            return LogTail.FromEndOrNull(Path.Combine(steam, "logs", "controller.txt")) is { } log ? new SteamInputLog(log) : null;
        }

        /// <summary>
        /// Since the mark, Steam opened the controller: with the mark taken right before a game is unfrozen, the controller
        /// came back while the game was running, which is all Steam Input needs (after a short standby the controller
        /// returns about a second after wake, when Scarlett has already unfrozen the game). Activation lines don't count:
        /// the resume itself brings the game to the front, and Steam writes one at every focus change. Steam's log can
        /// trail the real arrival by a moment, so the caller weighs this against its own sighting
        /// (<see cref="ControllerReturnRules"/>). With <paramref name="builtIn"/> (USB vendor and product), an opening of
        /// some other controller doesn't count. Moves the mark.
        /// </summary>
        public bool OpenedSinceMark(Func<ushort, ushort, bool>? builtIn = null)
        {
            bool opened = SteamInputLogLines.ShowsOpened(_log.ReadNew(), builtIn, out var other);
            // Said, so a built-in controller Steam names by other ids than Scarlett knows shows up in one read of the log.
            if (!opened && other is { } ids)
                DebugLogger.Log($"[QuickResume] Steam opened controller {ids.Vid:x4}:{ids.Pid:x4} since the mark: not the built-in one, so not counted as it coming back");
            return opened;
        }

        /// <summary>
        /// From the mark on, wait for Steam Input to take the controller for <paramref name="appId"/>, or for the controller
        /// to settle in Steam without that (<see cref="SteamActivation"/>). Gives up after <paramref name="limit"/>. Moves
        /// the mark.
        /// </summary>
        public async Task<SteamActivation.Result> WaitForActivationAsync(string appId, TimeSpan quiet, TimeSpan limit)
        {
            var sw = Stopwatch.StartNew();
            var activation = new SteamActivation(appId, quiet, limit);
            while (true)
            {
                if (activation.Read(_log.ReadNew(), sw.Elapsed) is { } result) return result;
                await Task.Delay(200);
            }
        }
    }
}
