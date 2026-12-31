using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.AdminSetup
{
    /// <summary>What the player chose on setup's pages, or already uses on the update screen: what decides which changes start on.</summary>
    /// <param name="Control">Scarlett was chosen to control the device and doesn't yet.</param>
    /// <param name="EnhancedSleep">Enhanced sleep is on, or was chosen.</param>
    /// <param name="PowerButton">This device's power button needs the access to be followed.</param>
    /// <param name="DownloadMode">Download mode is in use.</param>
    /// <param name="FrameCounter">A frame counter is on show and has nothing to count with.</param>
    internal readonly record struct AdminChoices(bool Control, bool EnhancedSleep, bool PowerButton, bool DownloadMode, bool FrameCounter = false);

    /// <summary>One line of the list before the one administrator prompt.</summary>
    internal readonly record struct AdminPlanLine(AdminItem Item, bool On);

    /// <summary>
    /// The list the player sees before Windows asks once: which changes are on it and which of them start on. Whatever a
    /// prompt is going to do has a line of its own here. Kept apart from the pages so it can be checked without a device.
    /// </summary>
    internal static class AdminPlan
    {
        /// <summary>
        /// Starts on: what was chosen, and what the choice doesn't work without. Taking control has given the frame counter's
        /// access since 0.2.1, so the access starts on with it, on a line of its own. The gamepad's tasks and the
        /// Xbox button's driver never do: nobody has asked for them.
        /// </summary>
        public static bool StartsOn(AdminItem item, AdminChoices choices) => item switch
        {
            AdminItem.Control => choices.Control,
            AdminItem.Access => choices.Control || choices.FrameCounter || (choices.EnhancedSleep && choices.PowerButton),
            AdminItem.ScreenOff => choices.EnhancedSleep && choices.DownloadMode,
            _ => false,
        };

        /// <summary>
        /// The lines, in order: everything in <paramref name="missing"/> (not set up, and possible here). Control only when it
        /// was chosen: someone who keeps the maker's app has answered that already.
        /// </summary>
        public static IReadOnlyList<AdminPlanLine> Lines(IReadOnlyCollection<AdminItem> missing, AdminChoices choices) =>
            AdminItems.All.Where(item => missing.Contains(item) && (item != AdminItem.Control || choices.Control))
                .Select(item => new AdminPlanLine(item, StartsOn(item, choices))).ToList();

        /// <summary>The page is only for someone who needs it: something on it starts on.</summary>
        public static bool Needed(IEnumerable<AdminPlanLine> lines) => lines.Any(line => line.On);

        /// <summary>What a run left: how many of the asked-for changes are there, and which to try again.</summary>
        public static (int Done, int Asked, IReadOnlyList<AdminItem> Again) Result(IReadOnlyDictionary<AdminItem, AdminOutcome> outcomes) =>
            (outcomes.Count(outcome => outcome.Value == AdminOutcome.Done), outcomes.Count,
                AdminItems.All.Where(item => outcomes.TryGetValue(item, out var outcome) && outcome != AdminOutcome.Done).ToList());

        /// <summary>
        /// The answer to the prompt itself when it stopped everything: declined or blocked; null when something ran (or
        /// nothing was asked). The page then says that nothing changed rather than that each item failed.
        /// </summary>
        public static AdminOutcome? Stopped(IReadOnlyDictionary<AdminItem, AdminOutcome> outcomes) =>
            outcomes.Count == 0 ? null
            : outcomes.Values.All(outcome => outcome == AdminOutcome.Declined) ? AdminOutcome.Declined
            : outcomes.Values.All(outcome => outcome == AdminOutcome.Blocked) ? AdminOutcome.Blocked
            : null;

        /// <summary>A second try's outcomes over the first's: what worked before stays done.</summary>
        public static Dictionary<AdminItem, AdminOutcome> Merge(IReadOnlyDictionary<AdminItem, AdminOutcome>? before, IReadOnlyDictionary<AdminItem, AdminOutcome> now)
        {
            var all = before == null ? new Dictionary<AdminItem, AdminOutcome>() : before.ToDictionary(pair => pair.Key, pair => pair.Value);
            foreach (var (item, outcome) in now) all[item] = outcome;
            return all;
        }

        /// <summary>
        /// In Settings: what one press concerns when it needs more than one change, so the list is shown first; with one
        /// change (or none) the prompt does only what its row says, and it comes at once.
        /// </summary>
        /// <param name="wanted">What the press is about, and what goes with it.</param>
        public static IReadOnlyList<AdminItem> Concerned(IReadOnlyCollection<AdminItem> missing, params AdminItem[] wanted) =>
            AdminItems.All.Where(item => wanted.Contains(item) && missing.Contains(item)).ToList() is { Count: > 1 } several ? several : Array.Empty<AdminItem>();
    }
}
