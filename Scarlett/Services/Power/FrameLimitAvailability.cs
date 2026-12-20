namespace Scarlett.Services.Power
{
    /// <summary>Why Scarlett's frame rate limit isn't offered here, or <see cref="None"/> when it is.</summary>
    internal enum FrameLimitBlock
    {
        None,
        /// <summary>The graphics driver has no frame rate limit: not AMD Radeon graphics, or AMD Software without one.</summary>
        NoDriverLimit,
        /// <summary>Scarlett doesn't control this device's performance (a living-room PC, a handheld it doesn't know).</summary>
        NoPerformanceControl,
        /// <summary>
        /// The driver has no limit and Scarlett's own frame limiter, which would hold the limit by itself here
        /// (<see cref="FrameLimitSource.OwnAlone"/>), is switched off in Settings → Performance.
        /// </summary>
        OwnLimiterOff,
    }

    /// <summary>
    /// Whether the in-game menu offers the frame rate limit, and if not, the line it shows in its place so the setting
    /// isn't simply missing (Muted-Green-2880's report: a PC with no limit anywhere and no word why). The limit is the AMD
    /// driver's own (FrameLimit, AmdGraphics), kept with the power limits where Scarlett controls performance, or, where
    /// the driver has none, Scarlett's own frame limiter's alone (<see cref="FrameLimitSource"/>).
    /// </summary>
    internal static class FrameLimitAvailability
    {
        /// <summary>
        /// The driver comes first: without its limit, performance control would change nothing.
        /// <paramref name="ownLimiterOff"/>: Scarlett's own limiter would hold the limit here without the driver, and only
        /// its switch is off (<see cref="FrameLimitSource.OnlySwitchedOff"/>); the line then says where to turn it on.
        /// </summary>
        internal static FrameLimitBlock Why(bool driverHasLimit, bool performanceControl, bool ownLimiterOff = false) =>
            !driverHasLimit ? (ownLimiterOff ? FrameLimitBlock.OwnLimiterOff : FrameLimitBlock.NoDriverLimit)
            : !performanceControl ? FrameLimitBlock.NoPerformanceControl
            : FrameLimitBlock.None;

        /// <summary>The resource key of the line said in the limit's place; null when the limit is offered.</summary>
        internal static string? ReasonKey(FrameLimitBlock block) => block switch
        {
            FrameLimitBlock.NoDriverLimit => "FrameLimitNeedsAmdDriver",
            FrameLimitBlock.NoPerformanceControl => "FrameLimitNeedsPerformanceControl",
            FrameLimitBlock.OwnLimiterOff => "FrameLimitNeedsOwnLimiter",
            _ => null,
        };
    }

    /// <summary>
    /// Where the frame rate limit comes from on a PC whose graphics driver has none (NVIDIA graphics, AMD Software
    /// without the setting): Scarlett's own frame limiter works inside the game and needs no driver, so there it
    /// holds the limit by itself. Experimental channel only for now (ExperimentalFeature.FrameLimitAnyGraphics): on
    /// Stable the limit stays missing without the driver's, as in 0.2.8. Not with Intel graphics
    /// (<see cref="OfferedWithoutDriver"/>). With the driver's limit, nothing here applies.
    /// Free of Windows calls: FrameLimit gathers the facts.
    /// </summary>
    internal static class FrameLimitSource
    {
        /// <summary>Intel's PCI vendor id, as a graphics adapter reports it.</summary>
        internal const uint IntelVendorId = 0x8086;

        /// <summary>
        /// Scarlett's limiter is offered where the driver has no limit: on the Experimental channel
        /// (<paramref name="experimental"/>: ExperimentalFeature.FrameLimitAnyGraphics is on), and not with Intel
        /// graphics (<paramref name="graphicsVendor"/>: the PCI vendor id of the graphics, null when unknown), which
        /// are left as they were: a frame limit for them is to come with the support for the devices that have them,
        /// tried on those. Unknown graphics count as not Intel's.
        /// </summary>
        internal static bool OfferedWithoutDriver(bool experimental, uint? graphicsVendor) =>
            experimental && graphicsVendor != IntelVendorId;

        /// <summary>
        /// Scarlett's limiter holds the limit by itself: the driver has none, the limiter is offered without it
        /// (<paramref name="offeredWithoutDriver"/>: the Experimental channel), its switch is on and its library is in
        /// this build.
        /// </summary>
        internal static bool OwnAlone(bool driverHasLimit, bool offeredWithoutDriver, bool limiterOn, bool libraryInBuild) =>
            !driverHasLimit && offeredWithoutDriver && limiterOn && libraryInBuild;

        /// <summary>
        /// The limit is missing only because the limiter's switch is off: turning it on in Settings → Performance would
        /// bring the limit back (<see cref="FrameLimitBlock.OwnLimiterOff"/>).
        /// </summary>
        internal static bool OnlySwitchedOff(bool driverHasLimit, bool offeredWithoutDriver, bool limiterOn, bool libraryInBuild) =>
            !limiterOn && OwnAlone(driverHasLimit, offeredWithoutDriver, limiterOn: true, libraryInBuild);

        /// <summary>
        /// Settings → Performance shows the limiter's switch: beside the driver's limit as before, and without it where
        /// the limiter is offered alone, also while it is off (so it can be turned on) or not in this build (the row
        /// says so).
        /// </summary>
        internal static bool SwitchShown(bool driverHasLimit, bool offeredWithoutDriver) => driverHasLimit || offeredWithoutDriver;

        /// <summary>
        /// Limits chosen where the limiter held them alone (<paramref name="chosenWithoutDriver"/>) are kept but not put
        /// in a game once that is no longer offered (the player went back to the Stable channel): no menu would show the
        /// limit or let it be turned off there. Offered again, they come back as they were. Never while the driver has
        /// a limit (<paramref name="driverHasLimit"/>, as last read): the menus show the limit then, whatever it was
        /// chosen with, as when a driver that read as missing for a moment (AMD Software's service not yet running) was
        /// taken for no driver limit.
        /// </summary>
        internal static bool HeldBack(bool chosenWithoutDriver, bool offeredWithoutDriver, bool driverHasLimit) =>
            chosenWithoutDriver && !offeredWithoutDriver && !driverHasLimit;

        /// <summary>
        /// What the menus show as the limit where the limiter holds it alone: the player's own choice for what runs now
        /// (<paramref name="target"/>: FrameLimit.TargetNow, 0 = off or none chosen), whether or not the library is in
        /// the game yet. A game it can't be in says so on the line under it (FrameLimitLines).
        /// </summary>
        internal static (bool On, int Fps) ShownAlone(int target) => target > 0 ? (true, target) : (false, 0);
    }
}
