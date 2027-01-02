namespace Scarlett.Services.Power
{
    /// <summary>
    /// What the Power card and the notification say about a limit the firmware doesn't hold (<see cref="LimitRefusal"/>):
    /// the string and its values. Free of Windows, so the choice can be tested on its own (Scarlett.Tests/LimitNoticeRulesTests.cs).
    /// </summary>
    internal static class LimitNoticeRules
    {
        /// <summary>
        /// The Power card's note: a restriction says the range (or the one value it allows), a refusal what the firmware
        /// reads and Lenovo's mode in force, when it could be set.
        /// </summary>
        internal static (string Key, object?[] Values) Card(LimitRefusal r)
        {
            if (r.Restricted)
                return r.RangeMin == null || r.RangeMax == null || r.RangeMin == r.RangeMax
                    ? ("LimitRestrictedFixed01", new object?[] { r.Watts, r.Held })
                    : ("LimitRestricted0123", new object?[] { r.Watts, r.Held, r.RangeMin, r.RangeMax });
            return r.Mode != null
                ? ("LimitNotAppliedReads01234", new object?[] { r.Watts, r.Mode, Reads(r.Sustained), Reads(r.SlowBoost), Reads(r.FastBoost) })
                : ("LimitNotApplied0123", new object?[] { r.Watts, Reads(r.Sustained), Reads(r.SlowBoost), Reads(r.FastBoost) });
        }

        /// <summary>
        /// The notification, once when it is found: a restriction is information (the firmware did it, nothing failed), a
        /// refusal an error.
        /// </summary>
        internal static (string Key, object?[] Values, NoticeKind Kind) Toast(LimitRefusal r)
        {
            if (r.Restricted) return ("LimitRestrictedToast01", new object?[] { r.Watts, r.Held }, NoticeKind.Info);
            return r.Mode != null
                ? ("LimitNotAppliedReadsToast012", new object?[] { r.Watts, r.Mode, Reads(r.Sustained) }, NoticeKind.Error)
                : ("LimitNotAppliedReadsToast01", new object?[] { r.Watts, Reads(r.Sustained) }, NoticeKind.Error);
        }

        /// <summary>
        /// A battery is low from here down. A Go 2 took every limit at 23.6 % and none below 25 W from about 20 % to 5 %
        /// (one evening, 2026-12-15); other devices aren't known.
        /// </summary>
        internal const int LowBattery = 20;

        /// <summary>The charge to name when the battery is low and discharging, else null.</summary>
        internal static int? LowCharge(bool discharging, int? percent) => discharging && percent is >= 0 and <= LowBattery ? percent : null;

        /// <summary>
        /// The watts the firmware has instead of the limit, where that goes with a low battery: null where it reads its usual
        /// most (or more, or that isn't known), which is how a Go 2 reads when it ignores limits after a hibernation.
        /// </summary>
        private static int? LowBatteryWatts(LimitRefusal r) =>
            r.Held ?? (r.Sustained is int reads && reads > r.Watts && reads < r.UsualMax ? reads : null);

        /// <summary>
        /// With a low battery (<see cref="LowCharge"/>), the card's note in place of <see cref="Card"/>: the charge and what the
        /// firmware has instead of the limit, both as read. That one brings the other can't be proven here, so it isn't said.
        /// Null otherwise.
        /// </summary>
        internal static (string Key, object?[] Values)? LowBatteryCard(LimitRefusal r, int? charge)
        {
            if (charge == null || LowBatteryWatts(r) is not int watts) return null;
            return r.Mode != null
                ? ("LowBatteryMode0123", new object?[] { charge, watts, r.Watts, r.Mode })
                : ("LowBatteryHolds012", new object?[] { charge, watts, r.Watts });
        }

        /// <summary>The same in a few words, beside the limit on the Power tile.</summary>
        internal static (string Key, object?[] Values)? LowBatteryLine(LimitRefusal r, int? charge)
        {
            if (charge == null || LowBatteryWatts(r) is not int watts) return null;
            return r.Mode != null ? ("LowBatteryModeLine0", new object?[] { r.Mode }) : ("LowBatteryHoldsLine0", new object?[] { watts });
        }

        /// <summary>A limit as read, or "?" when it wasn't.</summary>
        private static string Reads(int? value) => value?.ToString() ?? "?";
    }
}
