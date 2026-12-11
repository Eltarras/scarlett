using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>
    /// Decides whether Scarlett was updated since it last ran and which new-feature steps are still to show.
    /// Free of WinUI so it can be tested on its own.
    /// </summary>
    internal static class UpdateFlow
    {
        /// <summary>The last release that did not record which version was last seen: settings without a value were written by it or an older one.</summary>
        internal static readonly Version Baseline = new(0, 1, 9);

        /// <summary>The version the user last saw: the saved one, or Baseline when nothing (or something unreadable) is saved.</summary>
        internal static Version LastSeen(string? saved) =>
            Version.TryParse(saved?.Trim(), out var version) ? Normalize(version) : Baseline;

        /// <summary>True when the installed version is newer than the last one seen.</summary>
        internal static bool IsUpdate(string? saved, Version installed) => Normalize(installed) > LastSeen(saved);

        /// <summary>How a version is saved and shown: "0.1.10" (major.minor.build).</summary>
        internal static string Format(Version version) => $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";

        /// <summary>The ids from <paramref name="catalogue"/> that are not in <paramref name="seen"/>, in catalogue order. <paramref name="seen"/> may be null.</summary>
        internal static IReadOnlyList<string> Pending(IEnumerable<string> catalogue, IEnumerable<string>? seen)
        {
            var done = new HashSet<string>(seen ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            return catalogue.Where(id => !done.Contains(id)).ToList();
        }

        /// <summary>
        /// The steps the update screen offers, in catalogue order (<see cref="FeatureStepIds.ScreenOf"/>): each
        /// <see cref="StepScreen.Update"/> step not in <paramref name="seen"/> (may be null), so a release skipped still
        /// has its steps offered; the <see cref="StepScreen.EveryUpdate"/> page (the Discord invitation) on every update
        /// unless <paramref name="inviteOff"/>, whatever was seen; <see cref="StepScreen.SetupOnly"/> steps never.
        /// </summary>
        internal static IReadOnlyList<string> Offered(IEnumerable<string> catalogue, IEnumerable<string>? seen, bool inviteOff)
        {
            var done = new HashSet<string>(seen ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            bool compat = !done.Contains(FeatureStepIds.EnhancedSleepCompat);
            return catalogue.Where(id => FeatureStepIds.ScreenOf(id) switch
            {
                StepScreen.SetupOnly => false,
                StepScreen.EveryUpdate => !inviteOff,
                StepScreen.AfterSleepCompat => compat,
                _ => !done.Contains(id),
            }).ToList();
        }

        /// <summary>
        /// The dev preview's stand-in for SeenUpdateSteps: the steps that came in <paramref name="from"/> or earlier
        /// (<see cref="FeatureStepIds.Introduced"/>), as an update from that version has them saved, so the preview shows
        /// what that update would. Empty or unreadable means 0.1.9 (<see cref="Baseline"/>).
        /// </summary>
        internal static IReadOnlyList<string> SeenBy(string? from)
        {
            var version = LastSeen(from);
            return FeatureStepIds.Introduced.Where(step => step.Version <= version).Select(step => step.Id).ToList();
        }

        /// <summary>Three parts, so 0.1.10.0 and 0.1.10 compare equal.</summary>
        private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));
    }

    /// <summary>Which screens a feature step is on (<see cref="FeatureStepIds.Introduced"/>).</summary>
    internal enum StepScreen
    {
        /// <summary>
        /// News to people updating: the update screen, once per install (saved in SeenUpdateSteps), also after a skipped
        /// release. First-run setup too where it gives the step a page (SetupFlow).
        /// </summary>
        Update,
        /// <summary>
        /// First-run setup only: never on the update screen, whatever was seen. For a step that isn't news to people
        /// updating, such as one whose release's update screen has been and gone (0.2.0's, from 0.2.1 on).
        /// </summary>
        SetupOnly,
        /// <summary>
        /// Special case, not a once-per-install step: ends every update screen, each release, until turned off on the
        /// page itself (ScarlettSettingsData.DiscordInviteOff), and is in first-run setup too. Only the Discord invitation.
        /// </summary>
        EveryUpdate,
        /// <summary>
        /// First-run setup, and on the update screen only with the Enhanced sleep compatibility page, whatever was seen:
        /// the sleep animation and Hibernate pages, for someone that page turns Enhanced sleep on for (FeatureSteps.WantsSleepAnimation).
        /// </summary>
        AfterSleepCompat,
    }

    /// <summary>
    /// The ids of the new-feature steps (FeatureSteps.Catalogue). Each is saved in SeenUpdateSteps once offered, so an
    /// id is never renamed or reused. Free of WinUI so the tests can hold them to that.
    /// </summary>
    internal static class FeatureStepIds
    {
        // 0.2.0
        internal const string EnhancedSleep = "enhanced-sleep", SleepAnimation = "sleep-animation", HoldShortcuts = "hold-shortcuts",
            EmulatedGames = "emulated-games", SettingsLayout = "settings-layout", Discord = "discord", Hibernate = "hibernate";
        // 0.2.1
        internal const string EnhancedSleepCompat = "enhanced-sleep-compat", AchievementPopups = "achievement-popups";
        // 0.2.2
        internal const string Colors = "colors";
        // 0.2.4
        internal const string QuickAccess = "quick-access";
        // 0.2.5
        internal const string PanelOff = "panel-off";
        // Retired, never to be used again: the approval page of 0.2.1's test builds, replaced by EnhancedSleepCompat (a
        // new id, so the builds that saved this one still see the new page).
        internal const string EnhancedSleepApproval = "enhanced-sleep-approval";

        /// <summary>
        /// Every step: the release it came in (the update screen's dev preview goes by it, <see cref="UpdateFlow.SeenBy"/>)
        /// and the screens it is on (<see cref="UpdateFlow.Offered"/>). The update screen shows what is new in a release:
        /// 0.2.0's steps had their turn on 0.2.0's update screen and are setup-only from 0.2.1 on, so someone updating
        /// from 0.1.x straight to 0.2.1 isn't asked about them either (they are all in Settings).
        /// </summary>
        internal static readonly (string Id, Version Version, StepScreen Screen)[] Introduced =
        {
            (EnhancedSleep, new(0, 2, 0), StepScreen.SetupOnly), (SleepAnimation, new(0, 2, 0), StepScreen.AfterSleepCompat),
            (HoldShortcuts, new(0, 2, 0), StepScreen.SetupOnly), (EmulatedGames, new(0, 2, 0), StepScreen.SetupOnly),
            (SettingsLayout, new(0, 2, 0), StepScreen.SetupOnly), (Hibernate, new(0, 2, 0), StepScreen.AfterSleepCompat),
            (Discord, new(0, 2, 0), StepScreen.EveryUpdate),
            (EnhancedSleepCompat, new(0, 2, 1), StepScreen.Update), (AchievementPopups, new(0, 2, 1), StepScreen.Update),
            (Colors, new(0, 2, 2), StepScreen.Update),
            (QuickAccess, new(0, 2, 4), StepScreen.Update),
            (PanelOff, new(0, 2, 5), StepScreen.Update),
        };

        /// <summary>The screens a step is on; an id not in <see cref="Introduced"/> counts as an update-screen step.</summary>
        internal static StepScreen ScreenOf(string id)
        {
            foreach (var step in Introduced)
                if (step.Id == id) return step.Screen;
            return StepScreen.Update;
        }
    }
}
