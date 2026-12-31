using System;

namespace Scarlett.Services
{
    /// <summary>
    /// Whether a resumed game, frozen while the built-in controller went away and came back, still needs the
    /// controller reconnected for it (QuickResume). Steam Input in the game only picks the controller up from a reconnect
    /// it sees while running, so the question is whether the controller came back after the game was unfrozen. Pure: the
    /// tests check it.
    /// </summary>
    internal static class ControllerReturnRules
    {
        /// <summary>
        /// How far Steam's controller log can trail the controller's real arrival. On a Legion Go 2 (2026-12-13) Scarlett
        /// saw the controller come back at 18:40:24.79 and unfroze the game at 18:40:25.17, and Steam wrote "Local Device
        /// Found" and "PollState Changed from 0 to 1" stamped 18:40:25: after the mark taken before the thaw, although
        /// the controller had returned while the game was still frozen. Steam's "opened" line right after the mark is
        /// therefore not trusted when Scarlett saw the controller arrive at most this long before the thaw.
        /// </summary>
        internal static readonly TimeSpan SteamLogLag = TimeSpan.FromSeconds(3);

        /// <summary>
        /// How long after the thaw the controller has to be seen arriving to count as arriving while the game ran. A game
        /// waiting for the first press after a wake is unfrozen within milliseconds of the controller's return, as only
        /// the controller can give that press, and Windows can tell Scarlett of the same return once more a moment later.
        /// On a Go 2, returns 23 ms to 0.8 s before the thaw were missed, and those about 4 s after it were not
        /// (2026-12-17 to 26).
        /// </summary>
        internal static readonly TimeSpan RunningFrom = TimeSpan.FromSeconds(1);

        /// <summary>The controller arrived with the game running.</summary>
        /// <param name="arrivalBeforeThaw">As in <see cref="Decide"/>.</param>
        internal static bool CameBackRunning(TimeSpan? arrivalBeforeThaw) => arrivalBeforeThaw is { } before && before <= -RunningFrom;

        /// <summary>
        /// The controller was switched off before the game was frozen for sleep, but came back by itself before the game
        /// ran, so switching it on connected nothing and the game still waits for it: reconnect.
        /// </summary>
        /// <param name="alreadyBack">It was there before it was switched on (<see cref="Devices.IControllerPower.AlreadyBack"/>).</param>
        /// <param name="arrivalBeforeThaw">As in <see cref="Decide"/>.</param>
        internal static bool MissedReturn(bool alreadyBack, TimeSpan? arrivalBeforeThaw) => alreadyBack && !CameBackRunning(arrivalBeforeThaw);

        /// <summary>
        /// The game was resumed behind the lock screen, so its controller came back, or would have been reconnected, while
        /// it had no focus: reconnect once it is in front. On a Go 2 (2026-12-30) both reconnects went out behind the lock
        /// screen, Steam gave the controller to its desktop layout each time, and nothing was tried once the game was in front.
        /// </summary>
        /// <param name="takesReconnect">As in <see cref="QuickResumeRules.AfterResume"/>.</param>
        /// <param name="locked">The lock screen was in front right before the controller step, or is after it.</param>
        /// <param name="returnedInFront">As in <see cref="Decide"/>.</param>
        internal static bool OwedInFront(QuickResumeRules.ControllerStep step, bool takesReconnect, bool locked, bool returnedInFront) =>
            step is QuickResumeRules.ControllerStep.SwitchOn or QuickResumeRules.ControllerStep.Reconnect
            && takesReconnect && locked && !returnedInFront;

        /// <summary>How often the wait for a game behind the lock screen looks at what is in front.</summary>
        internal static readonly TimeSpan FrontLook = TimeSpan.FromMilliseconds(500);

        /// <summary>Looks in a row that must find the game in front: one alone can catch it in passing while Windows unlocks.</summary>
        internal const int FrontLooks = 2;

        internal enum Wait
        {
            On,
            /// <summary>In front, and the device in use: reconnect.</summary>
            Reconnect,
            /// <summary>Suspended again: no controller change may be made for it now.</summary>
            Frozen,
            Gone,
        }

        /// <param name="asleep">Enhanced sleep's flow is running: it switches the controller itself.</param>
        /// <param name="looksInFront">Looks in a row that found the game in front.</param>
        internal static Wait WaitForFront(bool suspended, bool alive, bool asleep, int looksInFront)
        {
            if (suspended) return Wait.Frozen;
            if (!alive) return Wait.Gone;
            return !asleep && looksInFront >= FrontLooks ? Wait.Reconnect : Wait.On;
        }

        internal enum Return
        {
            /// <summary>The controller came back with the game running in front: nothing to do.</summary>
            InFront,
            /// <summary>Not a Steam game, and the controller came back with it running: nothing to do.</summary>
            Running,
            /// <summary>Steam opened the controller after the game was unfrozen: nothing to do.</summary>
            SteamFound,
            /// <summary>
            /// Steam's log shows the controller opened after the thaw, but Scarlett saw it arrive shortly before: the line
            /// is that earlier arrival written late, which the frozen game missed. Reconnect.
            /// </summary>
            SteamLate,
            /// <summary>No sign the game saw the controller come back: reconnect.</summary>
            Reconnect,
        }

        /// <param name="returnedInFront">Scarlett saw the built-in controller arrive with the game's window in front, after it was brought there.</param>
        /// <param name="steamOpened">Steam's controller log shows the controller opened since the mark taken right before the thaw.</param>
        /// <param name="arrivalBeforeThaw">
        /// How long before the thaw Scarlett last saw the built-in controller arrive (negative: after it), or null when it
        /// never did.
        /// </param>
        /// <param name="steamGame">False for a game without Steam, whose log then says nothing about it.</param>
        internal static Return Decide(bool returnedInFront, bool steamOpened, TimeSpan? arrivalBeforeThaw, bool steamGame = true)
        {
            if (returnedInFront) return Return.InFront;
            if (!steamGame) return CameBackRunning(arrivalBeforeThaw) ? Return.Running : Return.Reconnect;
            if (!steamOpened) return Return.Reconnect;
            if (arrivalBeforeThaw is { } before && before > TimeSpan.Zero && before <= SteamLogLag) return Return.SteamLate;
            return Return.SteamFound;
        }
    }
}
