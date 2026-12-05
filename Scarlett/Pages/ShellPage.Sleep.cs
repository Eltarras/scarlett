using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Sleep;
using System;

namespace Scarlett.Pages
{
    // Settings → Home → Sleep (Enhanced sleep).
    public sealed partial class ShellPage
    {
        /// <summary>The Sleep section, only where Scarlett can take over the power button (a ROG Ally as a handheld).</summary>
        private static PadRow[] SleepSettingsRows()
        {
            if (!PowerButtonService.CanRun) return Array.Empty<PadRow>();
            var d = SettingsStore.Data;
            return new PadRow[]
            {
                PadRow.Section(L10n.Get("Sleep")),
                new() { Label = L10n.Get("EnhancedSleep"), Glyph = "",
                    Detail = L10n.Get("EnhancedSleepDescription"),
                    Value = () => d.EnhancedSleep ? L10n.Get("On") : L10n.Get("Off"),
                    Adjust = _ => { d.EnhancedSleep = !d.EnhancedSleep; SettingsStore.Save(); PowerButtonService.Apply(); } },
            };
        }
    }
}
