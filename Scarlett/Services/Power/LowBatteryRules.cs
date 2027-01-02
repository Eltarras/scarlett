using System;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// The low battery limit: on battery with little charge left, the power limit is lowered to a few watts, unless the player
    /// keeps their own. When, and how low, with no Windows calls so it can be tested (Scarlett.Tests/LowBatteryRulesTests.cs);
    /// <see cref="LowBattery"/> asks.
    /// </summary>
    internal static class LowBatteryRules
    {
        /// <summary>For a player who hasn't chosen.</summary>
        internal const bool OnByDefault = false;
        internal const int DefaultWatts = 13;
        /// <summary>A battery is low from this charge (%) down.</summary>
        internal const int StartsAt = LimitNoticeRules.LowBattery;
        /// <summary>And no longer from this one up: apart from <see cref="StartsAt"/>, so a reading that goes back and forth changes nothing.</summary>
        internal const int EndsAt = 25;

        /// <summary>The low battery limit as saved (null: the player hasn't chosen), inside the device's range.</summary>
        internal static int Watts(int? saved, int min, int max) => Math.Clamp(saved ?? DefaultWatts, min, Math.Max(min, max));

        /// <summary>
        /// The limit to apply in place of <paramref name="own"/>, or null: that one stays. Only ever lower, and never where no
        /// limit is set (0: the maker's software or Windows decides).
        /// </summary>
        internal static int? Lowered(int own, int? limit) => limit is int low && own > low ? low : null;

        /// <summary>
        /// A limit the player set while the low battery limit was in force counts as keeping their power: one raised past both
        /// the limit they had and the low one. Lowering it is no reason to raise the power.
        /// </summary>
        internal static bool Keeps(int before, int now, int? limit) => limit is int low && now > before && now > low;
    }

    /// <summary>
    /// Whether the battery is low now, and whether the player kept their power: that lasts until the battery has been charged
    /// (<see cref="LowBatteryRules.EndsAt"/>), not until Scarlett's next look and not only until the charger is pulled out again.
    /// </summary>
    internal sealed class LowBatteryState
    {
        /// <summary>On battery with little left.</summary>
        internal bool Low { get; private set; }
        /// <summary>The player keeps their own power this time.</summary>
        internal bool Kept { get; private set; }
        /// <summary>The notification was shown this time.</summary>
        internal bool Said { get; set; }

        /// <summary>A look at the battery. True when <see cref="Low"/> changed. A charge that can't be read (null) changes nothing by itself.</summary>
        internal bool Look(bool onBattery, int? charge)
        {
            bool was = Low;
            if (charge >= LowBatteryRules.EndsAt)
            {
                Kept = false;
                Said = false;
            }
            Low = onBattery && (charge is not int percent ? Low : percent <= LowBatteryRules.StartsAt || (Low && percent < LowBatteryRules.EndsAt));
            return Low != was;
        }

        internal void Keep() => Kept = true;

        /// <summary>The player turned the low battery limit on: from now, whatever was kept before.</summary>
        internal void Again() => Kept = false;

        /// <summary>The low battery limit while it counts: on, the battery low and the power not kept.</summary>
        internal int? Limit(bool on, int watts) => on && Low && !Kept ? watts : null;
    }

    /// <summary>
    /// A button held for <see cref="Seconds"/>, for a notification that came up by itself: only after it was seen up, so one
    /// that was down already when the notification appeared doesn't answer it.
    /// </summary>
    internal sealed class NoticeHold
    {
        internal const double Seconds = 0.8;
        private bool _seenUp;
        private double? _since;

        /// <summary>One look at the button at <paramref name="now"/> (seconds). True once it was held long enough.</summary>
        internal bool Look(bool down, double now)
        {
            if (!down)
            {
                _seenUp = true;
                _since = null;
                return false;
            }
            if (!_seenUp) return false;
            _since ??= now;
            return now - _since >= Seconds;
        }
    }

    /// <summary>What the low battery limit replaces now. <paramref name="Own"/>: the player's own limit; null under Dynamic, which has none.</summary>
    internal sealed record LoweredLimit(int Watts, int? Own);

    /// <summary>The words for the low battery limit: the string and its values.</summary>
    internal static class LowBatteryTexts
    {
        /// <summary>
        /// The notification. What the device does counts: where the firmware doesn't take the limit (<paramref name="refused"/>)
        /// it says so, and names no limit as in force.
        /// </summary>
        internal static (string Key, object?[] Values) Notice(int charge, int limit, LimitRefusal? refused) => refused switch
        {
            null => ("LowBatteryNoticeLimited01", new object?[] { charge, limit }),
            { Held: int held } => ("LowBatteryNoticeLimited01", new object?[] { charge, held }),
            { Mode: { } mode } => ("LowBatteryNoticeMode012", new object?[] { charge, limit, mode }),
            _ => ("LowBatteryNoticeRefused01", new object?[] { charge, limit }),
        };

        /// <summary>A sentence for the Power card, Settings and the widget, while the low battery limit is in force.</summary>
        internal static (string Key, object?[] Values) Card(LoweredLimit low) => low.Own is int own
            ? ("LowBatteryLimitInUse01", new object?[] { low.Watts, own })
            : ("LowBatteryLimitDynamic0", new object?[] { low.Watts });
    }
}
