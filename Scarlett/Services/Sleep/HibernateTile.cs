namespace Scarlett.Services.Sleep
{
    /// <summary>How the Hibernate tile hibernates this PC (<see cref="HibernateWays"/>).</summary>
    internal enum HibernateWay
    {
        /// <summary>
        /// Sleep as usual, with Windows' "hibernate after" at <see cref="HibernatePlanner.SoonSeconds"/> for this one sleep:
        /// what the Hibernate setting does with Standard.
        /// </summary>
        AfterStandby,

        /// <summary>Ask Windows to hibernate (PowerActions.HibernateAsync).</summary>
        AtOnce,
    }

    /// <summary>Which <see cref="HibernateWay"/> fits this PC, kept free of Windows so it can be tested.</summary>
    internal static class HibernateWays
    {
        /// <summary>
        /// With Modern Standby (<paramref name="modernStandby"/>, null when it couldn't be read) always through standby. Asked
        /// directly once, on a ROG Ally with four suspended games, the device never came back and the games were lost
        /// (2026-12-06); through standby the same device hibernated and resumed. Where Windows ignores the timeout, the PC
        /// only stays asleep. A PC that says it has no Modern Standby has no standby to go through, or an S3 one that
        /// needs its clock to wake it for this, so there Windows is asked.
        /// </summary>
        public static HibernateWay For(bool? modernStandby) => modernStandby == false ? HibernateWay.AtOnce : HibernateWay.AfterStandby;
    }

    /// <summary>The Hibernate tile beside Sleep in the menu and Quick access (experimental): where it is, and what it says.</summary>
    internal static partial class HibernateTile
    {
        /// <summary>
        /// Only where Windows can hibernate, and not on a handheld whose controller may not come back
        /// (<see cref="WaitsForController"/>): there a tile would lead many more players to it than the setting does.
        /// </summary>
        /// <param name="ally">The ROG Ally's board code ("RC73X"), null on anything else.</param>
        public static bool Offered(bool canHibernate, string? ally, UpdateChannel channel) =>
            canHibernate && !WaitsForController(ally) && ExperimentalFeatures.IsOn(ExperimentalFeature.HibernateTile, channel);

        /// <summary>
        /// A ROG Xbox Ally's controller can stay dead after hibernation until Windows restarts (PR 483). Whether the older Allys
        /// have it isn't known, so every Ally waits until the fix has been tried on one.
        /// </summary>
        internal static bool WaitsForController(string? ally) => ally != null;

        /// <summary>The text for the tile: when the power goes, and with Forza open that it may not survive.</summary>
        public static string DescriptionKey(HibernateWay way, bool forza) => (way, forza) switch
        {
            (HibernateWay.AfterStandby, false) => "HibernateAfterAMinute",
            (HibernateWay.AfterStandby, true) => "HibernateAfterAMinuteForza",
            (_, false) => "HibernateAtOnce",
            _ => "HibernateAtOnceForza",
        };
    }
}
