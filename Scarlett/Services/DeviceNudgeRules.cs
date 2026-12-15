using System;

namespace Scarlett.Services
{
    /// <summary>
    /// When a game unfrozen after a wake is told "devices changed" (QuickResume's nudge for the device changes it missed
    /// while frozen). Where the device's built-in controller drops in standby and comes back on its own after the wake, a
    /// game told too early looks for its controllers before the controller is there, and may never look again: on a Legion
    /// Go 2 (2026-12-15, Schedule I from Game Pass, a Unity game) the nudge went out 350 ms before the controller came
    /// back, and the game stayed on keyboard and mouse. So the nudge waits for the controller, at most
    /// <see cref="Cap"/> after the wake, and goes out again when the controller comes back within
    /// <see cref="AgainWithin"/> of a nudge that didn't wait for it. Pure: the tests check it. Times are any monotonic clock.
    /// </summary>
    internal static class DeviceNudgeRules
    {
        /// <summary>
        /// How long after the wake the nudge waits for the controller. A Go 2's comes back 1.6 to 4.4 s after the screen
        /// comes on; a device whose controller stayed connected never reports a return, and its games wait this long.
        /// </summary>
        internal static readonly TimeSpan Cap = TimeSpan.FromSeconds(6);

        /// <summary>From the controller's return to the nudge: Windows adds the gamepad in a burst of device changes.</summary>
        internal static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(500);

        /// <summary>How long after a nudge that didn't wait for the controller its return still sends the nudge again.</summary>
        internal static readonly TimeSpan AgainWithin = TimeSpan.FromSeconds(15);

        /// <summary>The longest single wait, so a return is seen soon after it comes.</summary>
        internal static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(100);

        internal enum Kind
        {
            /// <summary>Look again after <see cref="Step.After"/>.</summary>
            Wait,
            /// <summary>Tell the game devices changed.</summary>
            Nudge,
            /// <summary>The controller came back after the nudge: tell the game again. Nothing follows.</summary>
            NudgeAgain,
            /// <summary>Nothing more to do.</summary>
            Done,
        }

        internal readonly record struct Step(Kind Kind, TimeSpan After = default, string Why = "");

        /// <param name="now">The time now.</param>
        /// <param name="expectsReturn">
        /// The device's built-in controller drops in standby and its return is reported (IControllerPower
        /// ReportsReturnAfterWake), and nothing holds it off now.
        /// </param>
        /// <param name="wakeAt">The last wake (system resume or screen on after standby), or null when there was none.</param>
        /// <param name="returnAt">When the built-in controller last came back, or null when it never did.</param>
        /// <param name="nudgedAt">When this game was nudged, or null when it hasn't been yet.</param>
        internal static Step Decide(TimeSpan now, bool expectsReturn, TimeSpan? wakeAt, TimeSpan? returnAt, TimeSpan? nudgedAt)
        {
            if (nudgedAt is { } nudged)
            {
                if (!expectsReturn) return new Step(Kind.Done);
                if (returnAt is { } back && back > nudged)
                    return Ready(now, back, Kind.NudgeAgain, "the controller came back after the game was told: telling it again");
                var left = nudged + AgainWithin - now;
                return left > TimeSpan.Zero ? Wait(left, "") : new Step(Kind.Done, Why: "the controller didn't come back after the game was told");
            }

            if (!expectsReturn) return new Step(Kind.Nudge, Why: "no controller return to wait for");
            if (wakeAt is not { } wake) return new Step(Kind.Nudge, Why: "no wake to wait after");
            if (returnAt is { } returned && returned >= wake)
                return Ready(now, returned, Kind.Nudge, "the controller is back");
            var capLeft = wake + Cap - now;
            return capLeft > TimeSpan.Zero
                ? Wait(capLeft, "waiting for the controller to come back")
                : new Step(Kind.Nudge, Why: $"the controller wasn't back {Cap.TotalSeconds:0} s after the wake: telling the game anyway");
        }

        private static Step Ready(TimeSpan now, TimeSpan back, Kind kind, string why)
        {
            var settle = back + Settle - now;
            return settle > TimeSpan.Zero ? Wait(settle, "letting the controller settle") : new Step(kind, Why: why);
        }

        private static Step Wait(TimeSpan left, string why) => new(Kind.Wait, left < Poll ? left : Poll, why);
    }
}
