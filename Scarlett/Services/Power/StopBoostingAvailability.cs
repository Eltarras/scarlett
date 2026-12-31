namespace Scarlett.Services.Power
{
    /// <summary>Why Stop boosting can't be used now, or <see cref="None"/> when it can.</summary>
    internal enum StopBoostingBlock
    {
        None,
        /// <summary>Scarlett never boosts this device's power limits: there is nothing to stop.</summary>
        NeverBoosts,
        /// <summary>Another app controls performance (Armoury Crate, Legion Space).</summary>
        OtherAppInControl,
        /// <summary>A Legion Go's helper is an older Scarlett's or missing: limits boost once it is renewed.</summary>
        HelperOutdated,
    }

    /// <summary>
    /// Whether Stop boosting can be used, and if not, why: said in its place in Settings, Scarlett's menu, the Game preset
    /// editor and the Game Bar widget, so that a player who looks for it finds it (J 0 X's report). Command Center has no
    /// tile of it where limits don't boost. Pure, linked into the tests.
    /// </summary>
    internal static class StopBoostingAvailability
    {
        /// <summary>The device comes first: where it never boosts, neither control nor a helper would change that.</summary>
        /// <param name="mayBoost">Limits can boost on this device, once Scarlett controls it with a current helper (IPowerBackend.MayBoost).</param>
        /// <param name="scarlettControls">Scarlett controls performance.</param>
        /// <param name="canBoost">Limits boost now (PowerService.CanBoost).</param>
        /// <param name="helperOutdated">The helper has to be renewed (PowerService.HelperNeedsRenewal). One that is behind for something else still boosts.</param>
        internal static StopBoostingBlock Why(bool mayBoost, bool scarlettControls, bool canBoost, bool helperOutdated) =>
            !mayBoost ? StopBoostingBlock.NeverBoosts
            : !scarlettControls ? StopBoostingBlock.OtherAppInControl
            : canBoost ? StopBoostingBlock.None
            : helperOutdated ? StopBoostingBlock.HelperOutdated
            : StopBoostingBlock.NeverBoosts;

        /// <summary>The resource key of the reason ({0} is the app in control); null when Stop boosting can be used.</summary>
        internal static string? ReasonKey(StopBoostingBlock block) => block switch
        {
            StopBoostingBlock.NeverBoosts => "StopBoostingNotHere",
            StopBoostingBlock.OtherAppInControl => "StopBoostingOtherApp0",
            StopBoostingBlock.HelperOutdated => "LegionHelperNeeded",
            _ => null,
        };
    }
}
