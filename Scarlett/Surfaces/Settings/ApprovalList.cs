using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.AdminSetup;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The list before a prompt in Settings that does more than one thing: each change with a switch and what it does, then
    /// "Set up". It only collects the answer; whoever opened it runs what is on. With a single change there is no list: the
    /// prompt then does what its row says (<see cref="AdminPlan.Concerned"/>).
    /// </summary>
    internal static class ApprovalList
    {
        /// <param name="name">What was pressed, for the page's head.</param>
        /// <param name="items">The changes concerned; <paramref name="off"/> of them start off.</param>
        /// <param name="run">Runs the ones left on, once the page has closed. Not called for "Not now" or B.</param>
        public static void Open(SettingsSurface settings, string name, IReadOnlyList<AdminItem> items, IReadOnlyCollection<AdminItem> off,
            Action<IReadOnlyList<AdminItem>> run)
        {
            var on = items.Where(item => !off.Contains(item)).ToHashSet();
            var page = new PadPanel(PanelSide.Full, name, L10n.Get("AdminPlanTitle"), settingsRows: true);
            var rows = items.Select(item => new PadRow
            {
                Label = AdminSetupSettingsRows.Name(item), Glyph = AdminSetupSettingsRows.Glyph(item),
                Summary = () => AdminSetupSettingsRows.PlanSummary(item),
                Preview = () => AdminSetupSettingsRows.PlanCard(item),
                IsOn = () => on.Contains(item),
                Adjust = _ => { if (!on.Remove(item)) on.Add(item); },
            }).ToList();
            rows.Add(new()
            {
                Label = L10n.Get("AdminPlanSetUp"), Glyph = "\uE83D", Detail = L10n.Get("AdminPlanPromptHint"),
                Value = () => on.Count.ToString(System.Globalization.CultureInfo.CurrentCulture),
                Blocked = () => on.Count == 0 ? L10n.Get("AdminPlanNothingOn") : null,
                Invoke = () =>
                {
                    var chosen = items.Where(on.Contains).ToList();
                    if (chosen.Count == 0) return;
                    DebugLogger.Log($"[Admin] {name}: set up {string.Join(", ", chosen)}");
                    page.Back?.Invoke();
                    run(chosen);
                },
            });
            rows.Add(new() { Label = L10n.Get("NotNow"), Glyph = "\uE711", Invoke = () => page.Back?.Invoke() });
            page.List.SetRows(rows, items.Count);
            DebugLogger.Log($"[Admin] {name} needs {items.Count} changes: listing {string.Join(", ", items)}");
            settings.OpenPage(page, L10n.Get("AdminPlanTitle"), L10n.Get("AdminPlanListDescription"));
        }
    }
}
