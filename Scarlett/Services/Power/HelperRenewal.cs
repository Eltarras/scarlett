using Scarlett.Services.Devices;

// Pure: no settings, no firmware, so the tests can check every rule (Scarlett.Tests/HelperRenewalTests.cs).
namespace Scarlett.Services.Power
{
    /// <summary>
    /// Scarlett's helper on a Legion Go is only replaced by the handoff (one administrator prompt), which the player starts:
    /// by choosing Scarlett again under Performance control, or from the line that says power limits don't boost yet, at the
    /// power levels in Settings and in Scarlett's menu. Nothing here ever starts it by itself.
    /// </summary>
    internal static class HelperRenewal
    {
        /// <summary>The installed helper serves Scarlett, but is older than Scarlett needs.</summary>
        internal static bool Behind(int? version) => version < LegionHelperProtocol.Needed;

        /// <summary>
        /// Power limits would boost here if the helper were renewed: said where the player looks for it. Not to someone
        /// who turned boosting off.
        /// </summary>
        internal static bool BoostWaits(bool needsRenewal, bool stopBoosting) => needsRenewal && !stopBoosting;

        /// <summary>
        /// Performance control's list, the option in use chosen again: it runs the switch when that turns other apps off, and
        /// for Scarlett (the first option) when its helper has to be renewed, and for the maker's software when it is switched off.
        /// </summary>
        internal static bool ChooseAgain(int option, bool othersToTurnOff, bool needsRenewal, bool switchedOff = false) =>
            othersToTurnOff || (option == 0 ? needsRenewal : switchedOff);

        /// <summary>
        /// A switch has nothing to do: the device is already where it should go, no app has to be turned off for it, and the
        /// helper the handoff installs is a current one. <paramref name="force"/>: go ahead even so (control didn't hold).
        /// <paramref name="targetOff"/>: the maker's software is chosen and its services are disabled, so it has the device in
        /// name only (Scarlett was installed again after it was deleted while it had control).
        /// </summary>
        internal static bool NothingToDo(bool force, bool toScarlett, bool scarlettControls, bool ownerIsTarget, bool othersToTurnOff, bool needsRenewal, bool targetOff = false) =>
            !force && toScarlett == scarlettControls && (toScarlett || (ownerIsTarget && !targetOff)) && !othersToTurnOff && !(toScarlett && needsRenewal);
    }
}
