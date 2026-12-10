using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Sleep;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Settings → Sleep: Enhanced sleep and the rows under it, only where Scarlett can take over the power button. On the
    /// hub Sleep is a tile of its own, without a "Sleep" heading over its rows; in the rail its rows are a group of Quick
    /// Resume, after Quick Resume's own, under that heading.
    /// </summary>
    internal sealed class SleepSettingsRows : SettingsRowsBase
    {
        /// <summary>The shell's thread, where a finished setup's toast and rows are shown.</summary>
        private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();

        /// <summary>
        /// Settings: the sleep animation previews show "Entering download mode" instead of "Going to sleep" (both screens
        /// use the chosen animation). Flipped with Y on the Enhanced sleep and Sleep animation rows; reset when Settings opens.
        /// </summary>
        private bool _sleepPreviewDownload;

        public SleepSettingsRows(SettingsRowsContext context) : base(context) { }

        public override void Register()
        {
            AddCategory(SettingsViewModel.SleepId, rail: 450, hub: 200, () => new(L10n.Get("Sleep"), "\uE708", SleepSummary),
                visible: hub => hub);
            AddRows("sleep", SettingsViewModel.SleepId, 0, () => SleepRows(header: false));
            AddRows("quickResume.sleep", SettingsViewModel.QuickResumeId, 300, () => SleepRows(), visible: hub => !hub);
            // A setup from Settings or from first-run setup's answer; the rows live as long as the app.
            PowerButtonAccessService.Finished += OnEnhancedSleepSetupFinished;
        }

        /// <summary>Settings opened: the animation previews start on "Going to sleep" again.</summary>
        public void SettingsOpened() => _sleepPreviewDownload = false;

        /// <summary>The Sleep rows, only where Scarlett can take over the power button (a ROG Ally as a handheld).</summary>
        /// <param name="header">Start with a "Sleep" section heading (not wanted where Sleep is a category of its own).</param>
        private PadRow[] SleepRows(bool header = true)
        {
            if (!PowerButtonService.CanRun) return Array.Empty<PadRow>();
            var d = SettingsStore.Data;
            PadRow[] rows =
            [
                new() { Label = L10n.Get("EnhancedSleep"), Glyph = "",
                    Detail = L10n.Get("EnhancedSleepDescription"),
                    IsOn = () => d.EnhancedSleep,
                    Adjust = _ => { d.EnhancedSleep = !d.EnhancedSleep; SettingsStore.Save(); PowerButtonService.Apply(); Hibernation.Apply(); EnhancedSleepSwitched(); },
                    Preview = () => SleepPreview(SleepAnimations.FromId(d.SleepAnimation)),
                    ExtraLabel = SleepPreviewSwitchLabel, ExtraAction = SwitchSleepPreview },
                .. EnhancedSleepAccessRows(),
                new() { Label = L10n.Get("DownloadMode"), Glyph = "", Indent = true,
                    Detail = L10n.Get("DownloadModeDescription"),
                    Blocked = () => d.EnhancedSleep ? null : L10n.Format("UsedWhen0IsOn", L10n.Get("EnhancedSleep")),
                    Options = new[] { L10n.Get("DownloadModeOn"), L10n.Get("DownloadModeOnlyOnCharger"), L10n.Get("DownloadModeOff") },
                    Selected = () => Array.IndexOf(SleepModeDecision.DownloadModes, SleepModeDecision.DownloadModeFor(d.DownloadMode)),
                    Choose = i => { d.DownloadMode = SleepModeDecision.DownloadModes[i]; SettingsStore.Save(); } },
                IdleSleepRow(battery: true),
                IdleSleepRow(battery: false),
                new() { Label = L10n.Get("HibernateExperimental"), Glyph = "\uE708", Indent = true,
                    Detail = L10n.Get("HibernateDescription"),
                    Blocked = () => !d.EnhancedSleep ? L10n.Format("UsedWhen0IsOn", L10n.Get("EnhancedSleep"))
                        : !Hibernation.Available ? L10n.Get("HibernateUnavailable") : null,
                    Note = () => Hibernation.AdaptiveMinutesNow is int minutes ? L10n.Format("HibernateAdaptiveNow0", minutes) : null,
                    Options = new[] { L10n.Get("Off"), L10n.Get("HibernateStandard"), L10n.Get("HibernateAdaptive") },
                    Selected = () => Array.IndexOf(HibernatePlanner.Modes, HibernatePlanner.ModeFor(d.Hibernate)),
                    Choose = i => { d.Hibernate = HibernatePlanner.Modes[i]; SettingsStore.Save(); Hibernation.Apply(); },
                    Preview = HibernateChoicesInfo,
                    PreviewOption = i => HibernateInfo(HibernatePlanner.Modes[i]) },
                new() { Label = L10n.Get("HibernateBudget"), Glyph = "\uE83F", Indent = true,
                    Detail = L10n.Get("HibernateBudgetDescription"),
                    Blocked = () => d.EnhancedSleep && Hibernation.Available && HibernatePlanner.ModeFor(d.Hibernate) == HibernatePlanner.Adaptive
                        ? null : L10n.Format("UsedWith0", L10n.Get("HibernateAdaptive")),
                    Note = () => Hibernation.AdaptiveMinutesNow is int minutes ? L10n.Format("HibernateAdaptiveNow0", minutes) : null,
                    Options = HibernatePlanner.Budgets.Select(budget => L10n.Format("BatteryPercent", budget.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture))).ToArray(),
                    Selected = () => Array.IndexOf(HibernatePlanner.Budgets, HibernatePlanner.BudgetFor(d.HibernateBudget)),
                    Choose = i => { d.HibernateBudget = HibernatePlanner.Budgets[i]; SettingsStore.Save(); Hibernation.Apply(); } },
                new() { Label = L10n.Get("SleepAnimation"), Glyph = "", Indent = true,
                    PreviewDetail = L10n.Get("SleepAnimationDescription"),
                    Note = () => d.EnhancedSleep ? null : L10n.Format("UsedWhen0IsOn", L10n.Get("EnhancedSleep")),
                    Options = SleepAnimations.All.Select(animation => L10n.Get(animation.NameKey())).ToArray(),
                    Selected = () => IndexOf(SleepAnimations.FromId(d.SleepAnimation)),
                    Choose = i => { d.SleepAnimation = SleepAnimations.All[i].Id(); SettingsStore.Save(); },
                    Preview = () => SleepPreview(SleepAnimations.FromId(d.SleepAnimation)),
                    PreviewOption = i => SleepPreview(SleepAnimations.All[i]),
                    ExtraLabel = SleepPreviewSwitchLabel, ExtraAction = SwitchSleepPreview },
            ];
            if (!header) return rows;
            return [PadRow.Section(L10n.Get("Sleep")), .. rows];

            static int IndexOf(SleepAnimation animation)
            {
                for (int i = 0; i < SleepAnimations.All.Count; i++) if (SleepAnimations.All[i] == animation) return i;
                return 0;
            }
        }

        /// <summary>
        /// Sleep when idle for one power source (see IdleSleep): Off or a time. Windows' own timers are left alone: when
        /// its screen-off or sleep timeout for that power source comes first, a note under the row says so.
        /// </summary>
        private static PadRow IdleSleepRow(bool battery)
        {
            var d = SettingsStore.Data;
            return new()
            {
                Label = L10n.Get(battery ? "SleepWhenIdleOnBattery" : "SleepWhenIdlePluggedIn"), Glyph = battery ? "\uE859" : "\uE83E", Indent = true,
                Detail = L10n.Get("SleepWhenIdleDescription"),
                Blocked = () => d.EnhancedSleep ? null : L10n.Format("UsedWhen0IsOn", L10n.Get("EnhancedSleep")),
                Note = () => IdleSleepWindowsNote(battery, IdleSleepRules.MinutesFor(battery ? d.IdleSleepBattery : d.IdleSleepPlugged, battery)),
                Options = IdleSleepRules.Choices.Select(IdleSleepChoiceLabel).ToArray(),
                Selected = () => Array.IndexOf(IdleSleepRules.Choices, IdleSleepRules.MinutesFor(battery ? d.IdleSleepBattery : d.IdleSleepPlugged, battery)),
                Choose = i =>
                {
                    if (battery) d.IdleSleepBattery = IdleSleepRules.Choices[i];
                    else d.IdleSleepPlugged = IdleSleepRules.Choices[i];
                    SettingsStore.Save();
                },
            };
        }

        private static string IdleSleepChoiceLabel(int minutes) =>
            minutes == 0 ? L10n.Get("Off") : IdleSleepDuration((uint)minutes * 60);

        /// <summary>A time from Windows' timers or the setting's choices: "45 s", "15 min", "1 h".</summary>
        private static string IdleSleepDuration(uint seconds) =>
            seconds < 60 ? L10n.Format("IdleSleepSeconds0", seconds)
            : seconds % 3600 == 0 ? L10n.Format("IdleSleepHours0", seconds / 3600)
            : L10n.Format("IdleSleepMinutes0", (int)Math.Round(seconds / 60.0));

        /// <summary>"Windows turns the screen off after 15 min plugged in, before this", or null when Windows' timers come later (or can't be read).</summary>
        private static string? IdleSleepWindowsNote(bool battery, int minutes)
        {
            if (minutes == 0 || IdleSleep.WindowsTimeouts(battery) is not { } windows) return null;
            var (timer, seconds) = IdleSleepRules.WindowsFirst(minutes, windows.ScreenOff, windows.Sleep);
            string? key = timer switch
            {
                WindowsTimer.ScreenOff => battery ? "IdleSleepWindowsScreenOffBattery0" : "IdleSleepWindowsScreenOffPlugged0",
                WindowsTimer.Sleep => battery ? "IdleSleepWindowsSleepBattery0" : "IdleSleepWindowsSleepPlugged0",
                _ => null,
            };
            return key == null ? null : L10n.Format(key, IdleSleepDuration(seconds));
        }

        /// <summary>
        /// Under Enhanced sleep, on the Allys whose power button only Windows' power events show
        /// (PowerButtonAccessService.NeedsTrace) while it is on: the one-time setup while it is needed, a fact while it
        /// waits for a sign-out, while the daemon waits for its first power-button sleep or wake, or when it couldn't
        /// follow the button; nothing once it owns the button. Built with the page: Settings rebuilds after a setup.
        /// </summary>
        private IEnumerable<PadRow> EnhancedSleepAccessRows()
        {
            if (!SettingsStore.Data.EnhancedSleep || !PowerButtonAccessService.NeedsTrace) yield break;
            var state = PowerButtonAccessService.State;
            var daemon = PowerButtonService.DaemonState;
            if (state == PowerButtonAccessState.NeedsSetup)
                yield return new() { Label = L10n.Get("SetUpEnhancedSleep"), Glyph = "\uE7EF", Indent = true,
                    Detail = L10n.Get("SetUpEnhancedSleepDescription"),
                    Invoke = RunEnhancedSleepSetup };
            else if (state == PowerButtonAccessState.NeedsSignOut)
                yield return Fact("EnhancedSleepSignOutNeeded", "EnhancedSleepSetUpSignOut");
            else if (state == PowerButtonAccessState.Ready && daemon == PowerButtonDaemonState.Listening)
                yield return Fact("PowerButtonWaitingForFirstPress", "PowerButtonListeningDescription");
            else if (state == PowerButtonAccessState.Ready && daemon is PowerButtonDaemonState.Failed or PowerButtonDaemonState.NoAccess)
                yield return Fact("PowerButtonWindowsHandlesIt", "PowerButtonFailedDescription");

            static PadRow Fact(string value, string detail) => new()
            {
                Label = L10n.Get("PowerButton"), Glyph = "\uE7E8", Indent = true, Fact = true,
                Value = () => L10n.Get(value), Detail = L10n.Get(detail),
            };
        }

        /// <summary>
        /// Enhanced sleep was switched on or off in Settings: the rows under it follow, and switched on where the one-time
        /// setup is still needed, the setup starts right away (its admin prompt) rather than waiting to be found.
        /// </summary>
        private void EnhancedSleepSwitched()
        {
            _dispatcher.TryEnqueue(() =>
            {
                Settings.Rebuild();
                if (SettingsStore.Data.EnhancedSleep && PowerButtonAccessService.NeedsTrace
                    && PowerButtonAccessService.State == PowerButtonAccessState.NeedsSetup) RunEnhancedSleepSetup();
            });
        }

        /// <summary>
        /// Run Enhanced sleep's one-time setup (the Set up Enhanced sleep row, or switching it on where it is needed). How
        /// it went is shown by <see cref="OnEnhancedSleepSetupFinished"/>, which every announced setup reaches.
        /// </summary>
        private async void RunEnhancedSleepSetup()
        {
            if (PowerButtonAccessService.SetupRunning) return;
            Host.ShowToast(L10n.Get("ApproveAdminPromptEnhancedSleep"), spinner: true, ms: 120000);
            try
            {
                if (await PowerButtonAccessService.SetupAsync() == null) Host.ShowToast(L10n.Get("ApproveAdminPromptEnhancedSleep"), ms: 3000);
            }
            catch (Exception ex)
            {
                DebugLogger.Log("[Sleep] Enhanced sleep setup crashed: " + ex.Message);
                Host.ShowToast(L10n.Get("EnhancedSleepSetupFailed"), ms: 6000);
            }
        }

        /// <summary>A setup for Enhanced sleep finished (from Settings or from first-run setup's answer): say how, and rebuild the rows.</summary>
        private void OnEnhancedSleepSetupFinished(PowerButtonAccessResult result, PowerButtonAccessState state) => _dispatcher.TryEnqueue(() =>
        {
            Host.ShowToast(PowerButtonAccessService.Message(result, state), ms: 7000);
            Settings.Rebuild();
            Shell.RefreshGameMenuPerformance();
        });

        /// <summary>Settings → Sleep summary: "Enhanced sleep off", or "Enhanced sleep on · Lights out".</summary>
        private static string SleepSummary()
        {
            var d = SettingsStore.Data;
            return d.EnhancedSleep
                ? L10n.Format("EnhancedSleepOn0", L10n.Get(SleepAnimations.FromId(d.SleepAnimation).NameKey()))
                : L10n.Get("EnhancedSleepOff");
        }

        /// <summary>
        /// One Hibernate choice spelled out: beside its option on the setting's choices page, and on the Hibernate page
        /// of setup and the update screen (FeatureSteps).
        /// </summary>
        internal static UIElement HibernateInfo(string mode) => new TextBlock
        {
            Text = L10n.Get(HibernateWhatKey(mode)), FontSize = TypeRamp.Subtitle, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Palette.Text),
        };

        private static string HibernateWhatKey(string mode) => mode switch
        {
            HibernatePlanner.Standard => "HibernateStandardWhat",
            HibernatePlanner.Adaptive => "HibernateAdaptiveWhat",
            _ => "HibernateOffWhat",
        };

        /// <summary>Beside the Hibernate row itself, under its description: what Standard and Adaptive each do, by name.</summary>
        private static UIElement HibernateChoicesInfo()
        {
            var panel = new StackPanel { Spacing = 12 };
            foreach (var (mode, name) in new[] { (HibernatePlanner.Standard, "HibernateStandard"), (HibernatePlanner.Adaptive, "HibernateAdaptive") })
            {
                var text = new TextBlock { FontSize = TypeRamp.BodyLarge, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Palette.Text) };
                text.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = L10n.Get(name), FontWeight = TypeRamp.SemiBold });
                text.Inlines.Add(new Microsoft.UI.Xaml.Documents.LineBreak());
                text.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = L10n.Get(HibernateWhatKey(mode)) });
                panel.Children.Add(text);
            }
            return panel;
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
                    FontSize = TypeRamp.Body, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Palette.Text),
                },
                SleepScreen.Preview(animation, _sleepPreviewDownload),
            },
        };
    }
}
