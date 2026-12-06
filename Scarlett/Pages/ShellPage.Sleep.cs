using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Sleep;
using System;
using System.Linq;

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
                    IsOn = () => d.EnhancedSleep,
                    Adjust = _ => { d.EnhancedSleep = !d.EnhancedSleep; SettingsStore.Save(); PowerButtonService.Apply(); } },
                new() { Label = L10n.Get("SleepAnimation"), Glyph = "", Indent = true,
                    PreviewDetail = L10n.Get("SleepAnimationDescription"),
                    Note = () => d.EnhancedSleep ? null : L10n.Format("UsedWhen0IsOn", L10n.Get("EnhancedSleep")),
                    Options = SleepAnimations.All.Select(animation => L10n.Get(animation.NameKey())).ToArray(),
                    Selected = () => IndexOf(SleepAnimations.FromId(d.SleepAnimation)),
                    Choose = i => { d.SleepAnimation = SleepAnimations.All[i].Id(); SettingsStore.Save(); },
                    Preview = () => SleepScreen.Preview(SleepAnimations.FromId(d.SleepAnimation)),
                    PreviewOption = i => SleepScreen.Preview(SleepAnimations.All[i]) },
            };

            static int IndexOf(SleepAnimation animation)
            {
                for (int i = 0; i < SleepAnimations.All.Count; i++) if (SleepAnimations.All[i] == animation) return i;
                return 0;
            }
        }
    }
}
