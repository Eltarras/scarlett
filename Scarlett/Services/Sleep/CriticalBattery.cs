using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Sleep
{
    /// <summary>
    /// What Windows itself does when the battery is nearly empty, for the log. Several players saw their handheld go to sleep
    /// at 5%, on the charger too. Nothing in Scarlett does that: Windows has a level and an action for it in every power plan,
    /// apart for plugged in and on battery, and each maker can set its own. Only read, never written. Free of Windows calls,
    /// so it can be tested.
    /// </summary>
    internal static class CriticalBattery
    {
        public static readonly Guid Subgroup = new("e73a048d-bf27-4f12-9731-8b2076e8891f");
        public static readonly Guid Action = new("637ea02f-bbcb-4015-8e2c-a1c7b9c0b546");
        public static readonly Guid Level = new("9a66d8d7-4ff7-4ef9-b5a2-5a326ca2a469");

        /// <summary>
        /// The active plan's values, then those of any plan that differs: Scarlett and the maker's software switch between them.
        /// Null when the active plan's can't be read. No plan is named, as people name their own.
        /// </summary>
        public static string? Describe(IPowerPlanStore actions, IPowerPlanStore levels)
        {
            if (actions.ActivePlan() is not Guid active || Of(active) is not string now) return null;
            var others = actions.Plans().Where(plan => plan != active).Select(Of).ToList();
            var different = others.Where(o => o != now).GroupBy(o => o).Select(g => $"{g.Count()} with {g.Key ?? "values that can't be read"}").ToList();
            return different.Count > 0 ? $"{now}; other power plans: {string.Join("; ", different)}"
                : others.Count > 0 ? $"{now}, the same in all {others.Count + 1} power plans"
                : now;

            string? Of(Guid plan) => actions.Read(plan) is var (acAction, dcAction) && levels.Read(plan) is var (acLevel, dcLevel)
                ? $"{Name(acAction)} at {acLevel}% plugged in, {Name(dcAction)} at {dcLevel}% on battery" : null;
        }

        private static string Name(uint action) => action switch
        {
            0 => "do nothing",
            1 => "sleep",
            2 => "hibernate",
            3 => "shut down",
            _ => $"action {action}",
        };
    }
}
