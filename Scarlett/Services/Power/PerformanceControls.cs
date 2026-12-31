using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// Fan mode on the ROG Ally: which of the firmware's own fan profiles the fans follow. The firmware ties each
    /// profile to one of its operating modes (ASUS's "throttle thermal policy", <see cref="AsusAcpi.PerformanceMode"/>):
    /// 0 is the balanced mode Armoury Crate calls Performance (shown as Balanced), 1 is Turbo, 2 is Silent. Automatic holds the
    /// mode the power limit stands for, so the fans follow the limit: with Armoury Crate's services off nothing else sets
    /// it, and the firmware would keep the mode it started in. The mode is written before the power limits, because
    /// writing it can make the firmware load that mode's own limits.
    /// </summary>
    internal static class FanProfiles
    {
        public const string Automatic = "auto";

        /// <summary>The choices in the order they are stepped through: the id saved in settings, the mode it stands for, its label's resource key.</summary>
        public static readonly (string Id, string Mode, string Key)[] Choices =
        {
            (Automatic, "", "FanModeAutomatic"),
            ("silent", "Silent", "Silent"),
            ("performance", "Performance", "FanBalanced"),
            ("turbo", "Turbo", "Turbo"),
        };

        /// <summary>The player's own curve (<see cref="FanCurve"/>). The mode follows the power limit, as under Automatic: it can cap the power.</summary>
        public const string Custom = "custom";

        private static readonly (string Id, string Mode, string Key)[] WithCurve = Choices.Append((Custom, "", "Custom")).ToArray();

        /// <summary>The choices where the fans can follow a curve of the player's (<paramref name="curve"/>), or without one.</summary>
        public static (string Id, string Mode, string Key)[] For(bool curve) => curve ? WithCurve : Choices;

        /// <summary>
        /// A saved choice, or Automatic for anything unknown: nothing saved yet, a setting from a newer version, or the
        /// player's curve where it isn't offered (<paramref name="curve"/>).
        /// </summary>
        public static string Normalize(string? id, bool curve = false) => For(curve).Any(c => c.Id == id) ? id! : Automatic;

        public static string KeyFor(string? id, bool curve = false) => For(curve).First(c => c.Id == Normalize(id, curve)).Key;

        /// <summary>The firmware's value for one of Armoury Crate's modes (<see cref="PowerService.ModeFor(int)"/> names them), or null for another name.</summary>
        public static int? PolicyForMode(string mode) => mode switch
        {
            "Silent" => 2,
            "Performance" => 0,
            "Turbo" => 1,
            _ => null,
        };

        /// <summary>The firmware value a choice holds the fans to, or null for Automatic.</summary>
        public static int? PolicyFor(string? choice)
        {
            string id = Normalize(choice);
            return id == Automatic ? null : PolicyForMode(Choices.First(c => c.Id == id).Mode);
        }

        /// <summary>
        /// What to write when Scarlett applies a power limit whose mode is <paramref name="limitMode"/>, given the value this
        /// session last wrote (<paramref name="written"/>, null when nothing was): the chosen profile's, or under Automatic
        /// the limit's own mode. Null when it is in force already. The first limit of a session always writes, as nothing is
        /// known of the mode the firmware started in, and so does the first after something else may have changed it
        /// (<paramref name="stale"/>: power was handed back, control changed hands or the device slept since).
        /// </summary>
        public static int? ToWrite(string? choice, string limitMode, int? written, bool stale = false)
        {
            int? wanted = PolicyFor(choice) ?? PolicyForMode(limitMode);
            return wanted == written && !stale ? null : wanted;
        }
    }

    /// <summary>The steps of the frame rate limit: Off (0), then the common handheld caps and the panel's refresh rate.</summary>
    internal static class FrameRateLimits
    {
        private static readonly int[] Common = { 30, 40, 45, 60 };
        // With VRR the screen shows any of them evenly.
        private static readonly int[] WithVrr = { 30, 40, 45, 50, 60, 70, 80, 90, 100, 120 };

        /// <summary>
        /// Off, then 30, 40, 45, 60 and <paramref name="refreshHz"/> inside the driver's range (<paramref name="min"/>..<paramref name="max"/>;
        /// no range known keeps them all), lowest first. A <paramref name="current"/> limit set elsewhere (Adrenalin) is kept
        /// as a step, so stepping starts from it instead of jumping to Off.
        /// </summary>
        /// <param name="vrrCeiling">With VRR: the highest limit that makes sense (VrrRules.Ceiling), in place of the refresh rate and with more steps below it. 0: without VRR.</param>
        public static List<int> Steps(int min, int max, int refreshHz, int current, int vrrCeiling = 0)
        {
            bool ranged = max > 0 && max >= min;
            var steps = (vrrCeiling > 0 ? WithVrr.Where(fps => fps < vrrCeiling).Append(vrrCeiling) : Common.Append(refreshHz)).Append(current)
                .Where(fps => fps > 0 && (!ranged || (fps >= min && fps <= max)))
                .Distinct().OrderBy(fps => fps).ToList();
            steps.Insert(0, 0);
            return steps;
        }

        /// <summary>
        /// The limit Scarlett writes to the driver (0 = off), or null to leave the driver alone: nothing has been chosen
        /// in Scarlett yet (<paramref name="defaultLimit"/> is null). <paramref name="gameLimit"/> is the running game's
        /// own limit, null for a game without one, with Game preset off, or with no game running.
        /// </summary>
        public static int? Target(int? gameLimit, int? defaultLimit) => defaultLimit == null ? null : gameLimit ?? defaultLimit;

        /// <summary>
        /// The default after a limit is chosen: the new one when it was chosen as the default (<paramref name="forGame"/>
        /// false). A limit for a game leaves the default as it is, and the first of them keeps what the driver has
        /// (<paramref name="driver"/>, 0 = off) as the default, so the game's limit ends with the game.
        /// </summary>
        public static int DefaultAfter(int? defaultLimit, int driver, int chosen, bool forGame) => forGame ? defaultLimit ?? driver : chosen;

        // ── After an earlier build's cap (FrameLimit.PutBackAfterOldCap) ──

        /// <summary>What the driver's limit was when a cap was put over it: on or off, and its rate (kept by the driver while off).</summary>
        public readonly record struct Before(bool On, int Fps);

        /// <summary>
        /// What to write so the driver has what it would have had without the cap: the limit chosen in Scarlett as it
        /// is now (<paramref name="chosen"/>: Target; 0 = off, keeping the old rate), else exactly what the driver had
        /// before, off with its old rate included.
        /// </summary>
        public static Before AfterCap(int? chosen, Before before) =>
            chosen is int limit ? new Before(limit > 0, limit > 0 ? limit : before.Fps) : before;

        /// <summary>What to do about a cap an earlier build may have left in the driver.</summary>
        public enum OldCap
        {
            /// <summary>The driver can't be read now: look again later, keep the saved value.</summary>
            Wait,
            /// <summary>The driver still has that cap: write the player's limit, and keep the saved value until it reads back.</summary>
            Write,
            /// <summary>The driver has the player's limit: the saved value can go.</summary>
            Back,
            /// <summary>The driver has something that build can't have written (the player changed it since): leave it, the saved value can go.</summary>
            Changed,
        }

        /// <summary>
        /// The driver against what an earlier build saved before its cap. <paramref name="caps"/>: the rates that build
        /// can have written, Dynamic's saved targets (one never chosen, 0, was 60). Only a limit that is on at one of
        /// them is taken for the cap and written over; anything else is the player's and stays.
        /// </summary>
        public static (OldCap What, Before Back) AfterOldCap(bool supported, bool driverOn, int driverFps, int? chosen, Before before,
            System.Collections.Generic.IEnumerable<int> caps)
        {
            Before back = AfterCap(chosen, before);
            if (!supported) return (OldCap.Wait, back);
            if (driverOn == back.On && (!back.On || driverFps == back.Fps)) return (OldCap.Back, back);
            if (driverOn)
                foreach (int cap in caps)
                    if ((cap > 0 ? cap : 60) == driverFps) return (OldCap.Write, back);
            return (OldCap.Changed, back);
        }
    }

    /// <summary>
    /// Processor performance boost mode values of a Windows power plan (Microsoft's "Processor performance boost mode"
    /// power setting): 0 is Disabled, every other value lets the processor boost (1 Enabled, 2 Aggressive, ...).
    /// </summary>
    internal static class BoostIndex
    {
        public const uint Disabled = 0;
        /// <summary>What "on" writes when there is nothing to put back: Aggressive, as before.</summary>
        public const uint Aggressive = 2;

        public static bool IsOn(uint value) => value != Disabled;

        /// <summary>A plan's values before boost was turned off, kept in settings as "ac,dc".</summary>
        public static string Encode(uint ac, uint dc) => $"{ac},{dc}";

        public static (uint Ac, uint Dc)? Decode(string? text)
        {
            var parts = text?.Split(',');
            return parts is { Length: 2 } && uint.TryParse(parts[0], out var ac) && uint.TryParse(parts[1], out var dc) ? (ac, dc) : null;
        }

        /// <summary>The values turning boost back on writes: the plan's own when they let it boost, otherwise Aggressive.</summary>
        public static (uint Ac, uint Dc) Restored((uint Ac, uint Dc)? before) =>
            (before is { } b && IsOn(b.Ac) ? b.Ac : Aggressive, before is { } d && IsOn(d.Dc) ? d.Dc : Aggressive);
    }
}
