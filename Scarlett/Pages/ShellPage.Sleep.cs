using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Sleep;
using System;
using System.Linq;

namespace Scarlett.Pages
{
    // Settings → Quick Resume → Sleep (the hub: its own Sleep tile).
    public sealed partial class ShellPage
    {
        /// <summary>
        /// Settings: the sleep animation previews show "Entering download mode" instead of "Going to sleep" (both screens
        /// use the chosen animation). Flipped with Y on the Enhanced sleep and Sleep animation rows; reset when Settings opens.
        /// </summary>
        private bool _sleepPreviewDownload;

        /// <summary>The Sleep rows, only where Scarlett can take over the power button (a ROG Ally as a handheld).</summary>
        /// <param name="header">Start with a "Sleep" section heading (not wanted where Sleep is a category of its own).</param>
        private PadRow[] SleepSettingsRows(bool header = true)
        {
            if (!PowerButtonService.CanRun) return Array.Empty<PadRow>();
            var d = SettingsStore.Data;
            var rows = new PadRow[]
            {
                new() { Label = L10n.Get("EnhancedSleep"), Glyph = "",
                    Detail = L10n.Get("EnhancedSleepDescription"),
                    IsOn = () => d.EnhancedSleep,
                    Adjust = _ => { d.EnhancedSleep = !d.EnhancedSleep; SettingsStore.Save(); PowerButtonService.Apply(); },
                    Preview = () => SleepPreview(SleepAnimations.FromId(d.SleepAnimation)),
                    ExtraLabel = SleepPreviewSwitchLabel, ExtraAction = SwitchSleepPreview },
                new() { Label = L10n.Get("DownloadMode"), Glyph = "", Indent = true,
                    Detail = L10n.Get("DownloadModeDescription"),
                    Blocked = () => d.EnhancedSleep ? null : L10n.Format("UsedWhen0IsOn", L10n.Get("EnhancedSleep")),
                    Options = new[] { L10n.Get("DownloadModeOn"), L10n.Get("DownloadModeOnlyOnCharger"), L10n.Get("DownloadModeOff") },
                    Selected = () => Array.IndexOf(SleepModeDecision.DownloadModes, SleepModeDecision.DownloadModeFor(d.DownloadMode)),
                    Choose = i => { d.DownloadMode = SleepModeDecision.DownloadModes[i]; SettingsStore.Save(); } },
                new() { Label = L10n.Get("SleepAnimation"), Glyph = "", Indent = true,
                    PreviewDetail = L10n.Get("SleepAnimationDescription"),
                    Note = () => d.EnhancedSleep ? null : L10n.Format("UsedWhen0IsOn", L10n.Get("EnhancedSleep")),
                    Options = SleepAnimations.All.Select(animation => L10n.Get(animation.NameKey())).ToArray(),
                    Selected = () => IndexOf(SleepAnimations.FromId(d.SleepAnimation)),
                    Choose = i => { d.SleepAnimation = SleepAnimations.All[i].Id(); SettingsStore.Save(); },
                    Preview = () => SleepPreview(SleepAnimations.FromId(d.SleepAnimation)),
                    PreviewOption = i => SleepPreview(SleepAnimations.All[i]),
                    ExtraLabel = SleepPreviewSwitchLabel, ExtraAction = SwitchSleepPreview },
            };
            if (!header) return rows;
            return [PadRow.Section(L10n.Get("Sleep")), .. rows];

            static int IndexOf(SleepAnimation animation)
            {
                for (int i = 0; i < SleepAnimations.All.Count; i++) if (SleepAnimations.All[i] == animation) return i;
                return 0;
            }
        }

        /// <summary>Settings → Sleep summary: "Enhanced sleep off", or "Enhanced sleep on · Lights out".</summary>
        private static string SleepSummary()
        {
            var d = SettingsStore.Data;
            return d.EnhancedSleep
                ? L10n.Format("EnhancedSleepOn0", L10n.Get(SleepAnimations.FromId(d.SleepAnimation).NameKey()))
                : L10n.Get("EnhancedSleepOff");
        }

        private string SleepPreviewSwitchLabel() => L10n.Get(_sleepPreviewDownload ? "ShowSleep" : "ShowDownloadMode");

        private void SwitchSleepPreview() => _sleepPreviewDownload = !_sleepPreviewDownload;

        /// <summary>The real sleep screen playing this animation, in the variant chosen with Y, with a line saying which it is.</summary>
        private UIElement SleepPreview(SleepAnimation animation) => new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock
                {
                    Text = L10n.Get(_sleepPreviewDownload ? "PreviewDownloadMode" : "PreviewGoingToSleep"),
                    FontSize = 14, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Colors.White),
                },
                SleepScreen.Preview(animation, _sleepPreviewDownload),
            },
        };
    }
}
