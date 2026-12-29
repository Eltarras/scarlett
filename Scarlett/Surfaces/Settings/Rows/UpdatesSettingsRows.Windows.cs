using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Drivers;
using Scarlett.Services.WindowsUpdates;
using Scarlett.Surfaces.Themes;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Settings → Updates and about → Windows updates (<see cref="WindowsUpdateService"/>), beside Drivers and built like it:
    /// normal updates with Install and Install all, optional ones each on its own, and what only Windows Settings can do as a
    /// link. Installs run in the background, and the restart is a row here that asks first.
    /// </summary>
    internal sealed partial class UpdatesSettingsRows
    {
        private const string GlyphWindows = "\uE7F8", GlyphOpen = "\uE8A7";
        private PadPanel? _windowsPage;
        private bool _windowsRefreshQueued;

        /// <summary>The Windows updates row: on the Experimental channel, where Windows Update exists.</summary>
        private PadRow[] WindowsUpdateRows() => !WindowsUpdateService.Supported ? [] :
        [
            new() { Label = L10n.Get("WindowsUpdates"), Glyph = GlyphWindows, Detail = L10n.Get("WindowsUpdatesDescription"),
                Value = WindowsStatus, OpensPage = true, Invoke = OpenWindowsPage },
        ];

        private static string WindowsStatus() =>
            WindowsUpdateService.Installing ? L10n.Get("DriverStateInstalling")
            : WindowsUpdateService.RestartPending ? L10n.Get("DriverStateRestart")
            : WindowsCheckStatus();

        private static string WindowsCheckStatus() =>
            WindowsUpdateService.Status switch
            {
                WindowsUpdateService.State.Checking => L10n.Get("CheckingForDriverUpdates"),
                // Paused or managed, nothing can be installed: the page says why.
                WindowsUpdateService.State.Available => L10n.Format("DriverUpdatesCount0", WindowsUpdateService.Offers.Count),
                WindowsUpdateService.State.UpToDate => L10n.Get("UpToDate"),
                WindowsUpdateService.State.Failed => L10n.Get("CouldntCheck"),
                _ => L10n.Get("NotCheckedYet"),
            };

        private void OpenWindowsPage()
        {
            var page = new PadPanel(PanelSide.Full, L10n.Get("UpdatesAndAbout"), L10n.Get("WindowsUpdates"), settingsRows: true);
            _windowsPage = page;
            Action changed = () => page.DispatcherQueue.TryEnqueue(() => { if (_windowsPage == page) FillWindowsPage(page, keepFocus: true); });
            Action progress = () =>
            {
                if (_windowsRefreshQueued) return;
                _windowsRefreshQueued = true;
                page.DispatcherQueue.TryEnqueue(() => { _windowsRefreshQueued = false; if (_windowsPage == page) page.List.RefreshValues(); });
            };
            WindowsUpdateService.Changed += changed;
            WindowsUpdateService.Progress += progress;
            page.Closed += () =>
            {
                WindowsUpdateService.Changed -= changed;
                WindowsUpdateService.Progress -= progress;
                if (_windowsPage == page) _windowsPage = null;
            };
            FillWindowsPage(page, keepFocus: false);
            Settings.OpenPage(page, L10n.Get("WindowsUpdates"), L10n.Get("WindowsUpdatesSource"));
            _ = Look();

            static async System.Threading.Tasks.Task Look()
            {
                await WindowsUpdateService.RefreshAsync();
                if (WindowsUpdateService.Status == WindowsUpdateService.State.NotChecked) await WindowsUpdateService.CheckAsync();
            }
        }

        private void FillWindowsPage(PadPanel page, bool keepFocus)
        {
            var rows = new List<PadRow>();
            if (WindowsUpdateService.RestartPending)
            {
                var waiting = SettingsStore.Data.WindowsUpdatesAwaitingRestart.Where(r => r.Boot == DriverUpdates.BootNow()).Select(r => r.Title).ToList();
                rows.Add(new()
                {
                    Label = L10n.Get("RestartToFinishWindowsUpdates"), Glyph = "\uE777",
                    Detail = waiting.Count > 0 ? string.Join(", ", waiting) : L10n.Get("WindowsHasUpdatesToFinish"),
                    Value = () => L10n.Get("RestartNow"), Invoke = Shell.AskToFinishWindowsUpdates,
                });
            }
            rows.Add(new()
            {
                Label = L10n.Get("CheckForWindowsUpdates"), Glyph = "\uE72C", Value = WindowsCheckStatus,
                Detail = WindowsUpdateService.CheckedAt is { } at ? L10n.Format("DriversLastChecked0", at.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)) : null,
                Blocked = () => WindowsUpdateService.Status == WindowsUpdateService.State.Checking ? L10n.Get("CheckingForDriverUpdates")
                    : WindowsUpdateService.Installing ? L10n.Get("WindowsUpdateBlockedBusy") : null,
                Invoke = () => _ = Again(),
            });
            if (WindowsUpdateService.Managed || WindowsUpdateService.PausedUntil != null)
                rows.Add(WindowsSettingsRow(L10n.Get(WindowsUpdateService.Managed ? "WindowsUpdatesManaged" : "WindowsUpdatesPaused"),
                    WindowsUpdateService.PausedUntil is { } until && !WindowsUpdateService.Managed
                        ? L10n.Format("WindowsUpdatesPausedUntil0", until.ToLocalTime().ToString("d", CultureInfo.CurrentCulture)) : L10n.Get("WindowsUpdatesManagedDetail")));

            foreach (var a in WindowsUpdateService.AfterRestart)
                rows.Add(new() { Label = a.Title, Glyph = a.Updated ? "\uE73E" : "\uE7BA", Fact = true, Detail = L10n.Get(a.Updated ? "WindowsUpdateDone" : "WindowsUpdateNotDone") });

            var normal = WindowsUpdateService.Normal;
            var done = WindowsUpdateService.Done;
            if (normal.Count + done.Count > 0)
            {
                rows.Add(PadRow.Section(L10n.Get("Updates")));
                if (normal.Count >= 2)
                    rows.Add(new()
                    {
                        Label = L10n.Get("InstallAll"), Glyph = GlyphDriver, Detail = L10n.Format("InstallAllWindowsDetail0", normal.Count),
                        Value = () => WindowsUpdateService.Installing ? L10n.Get("DriverStateInstalling") : "",
                        Busy = () => WindowsUpdateService.Installing,
                        Blocked = () => WindowsUpdateService.Installing ? null : WindowsBlockText(WindowsUpdateService.Block()),
                        Invoke = () => { if (!WindowsUpdateService.Installing) StartWindowsInstall(WindowsUpdateService.Normal); },
                    });
                foreach (var offer in normal) rows.Add(WindowsOfferRow(offer));
                foreach (var offer in done)
                    rows.Add(new()
                    {
                        Label = offer.Title, Glyph = "\uE73E", Fact = true, Detail = offer.Kb,
                        Value = () => WindowsStepText(WindowsUpdateService.InstallOf(offer.Id), L10n.Get("DriverStateInstalled")),
                    });
            }
            Group("WindowsUpdatesOptional", WindowsUpdateGroup.Optional, WindowsOfferRow);
            Group("InWindowsSettings", WindowsUpdateGroup.InWindowsSettings, offer => WindowsSettingsRow(offer.Title, L10n.Get(offer.Reason switch
            {
                WindowsSettingsReason.NewVersion => "WindowsUpdateNewVersion",
                WindowsSettingsReason.FailedTwice => "WindowsUpdateFailedTwice",
                _ => "WindowsUpdateHasTerms",
            })));

            rows.Add(new() { Label = L10n.Get("WindowsUpdatesNote"), Glyph = "\uE946", Fact = true });
            rows.Add(new() { Label = L10n.Get("WindowsUpdatesNoteMessages"), Glyph = "\uE946", Fact = true });
            // By name: the restart row comes in at the top, and A must not land on another update than the one just read.
            int same = keepFocus && page.List.Current is { } on ? rows.FindIndex(r => !r.Header && r.Label == on.Label) : -1;
            page.List.SetRows(rows, same >= 0 ? same : keepFocus ? Math.Max(0, page.List.Index) : WindowsUpdateService.RestartPending ? 1 : 0);

            static async System.Threading.Tasks.Task Again()
            {
                await WindowsUpdateService.RefreshAsync();
                await WindowsUpdateService.CheckAsync(force: true);
            }

            void Group(string title, WindowsUpdateGroup group, Func<WindowsUpdateOffer, PadRow> row)
            {
                var offers = WindowsUpdateService.Offers.Where(o => o.Group == group).ToList();
                if (offers.Count == 0) return;
                rows.Add(PadRow.Section(L10n.Get(title)));
                rows.AddRange(offers.Select(row));
            }
        }

        /// <summary>What Scarlett leaves to Windows Settings, with why.</summary>
        private PadRow WindowsSettingsRow(string label, string why) => new()
        {
            Label = label, Glyph = GlyphOpen, Detail = why, Value = () => L10n.Get("Open"), Invoke = () => Host.OpenUri(WindowsUpdateService.SettingsPage),
        };

        /// <summary>An update: Install, or where its install is, with a spinner while it runs.</summary>
        private PadRow WindowsOfferRow(WindowsUpdateOffer offer)
        {
            WindowsUpdateInstall? Now() => WindowsUpdateService.InstallOf(offer.Id);
            static bool Running(WindowsUpdateInstall? now) => now?.Step is InstallStep.Waiting or InstallStep.Downloading or InstallStep.Approve or InstallStep.Installing;
            static string? Failed(WindowsUpdateInstall? now) => now is { Step: InstallStep.Failed, Result: { } result } ? WindowsResultText(result) : null;
            var detail = new List<string>();
            if (offer.Kb != null) detail.Add(offer.Kb);
            if (offer.Restart != RestartNeed.No) detail.Add(L10n.Get(offer.Restart == RestartNeed.Yes ? "RestartNeeded" : "MayNeedRestart"));
            if (offer.Group == WindowsUpdateGroup.Optional) detail.Add(L10n.Get("NotInInstallAll"));
            return new()
            {
                Label = offer.Title, Glyph = GlyphWindows, Detail = string.Join(" · ", detail),
                Value = () => WindowsStepText(Now(), L10n.Get("Install")),
                Busy = () => Running(Now()) && Now()!.Step != InstallStep.Waiting,
                Note = () => Failed(Now()),
                Blocked = () => Running(Now()) ? null : Reason(Failed(Now()), WindowsBlockText(WindowsUpdateService.Block())),
                Invoke = () => { if (!Running(Now())) StartWindowsInstall([offer]); },
            };
        }

        private async void StartWindowsInstall(IReadOnlyList<WindowsUpdateOffer> offers)
        {
            if (ThemePreview.Holds(PreviewGate.Install)) return;
            // Updates can have been paused in Windows Settings with this page open.
            await WindowsUpdateService.RefreshAsync();
            if (WindowsBlockText(WindowsUpdateService.Block()) is { } reason) { Host.ShowToast(reason); return; }
            // No question first: Windows' administrator prompt is the one, and the restart is asked about by itself.
            if (!WindowsUpdateService.Install(offers)) Host.ShowToast(L10n.Get("WindowsUpdateBlockedBusy"));
        }

        private static string WindowsStepText(WindowsUpdateInstall? install, string idle) =>
            install is { Step: InstallStep.Installing, Fraction: double done } ? L10n.Format("WindowsUpdateInstalling0", (int)Math.Round(done * 100))
            : StepText(install == null ? null : new InstallState(install.Step, install.Fraction), idle);

        /// <summary>Why an update didn't install, for its row and the toast.</summary>
        internal static string WindowsResultText(WindowsUpdateResult result) => L10n.Get(result switch
        {
            WindowsUpdateResult.Declined => "WindowsUpdateDeclined",
            WindowsUpdateResult.NotOffered => "WindowsUpdateNotOffered",
            WindowsUpdateResult.Terms => "WindowsUpdateHasTerms",
            WindowsUpdateResult.DownloadFailed => "WindowsUpdateDownloadFailed",
            WindowsUpdateResult.RestartFirst => "WindowsUpdateRestartFirst",
            WindowsUpdateResult.WindowsBusy => "WindowsUpdateWindowsBusy",
            WindowsUpdateResult.Busy => "WindowsUpdateBlockedBusy",
            _ => "WindowsUpdateInstallFailed",
        });

        private static string? WindowsBlockText(WindowsUpdateBlock block) => block switch
        {
            WindowsUpdateBlock.Busy => L10n.Get(DriverUpdates.Installing ? "DriverBlockedBusy" : "WindowsUpdateBlockedBusy"),
            WindowsUpdateBlock.Managed => L10n.Get("WindowsUpdatesManaged"),
            WindowsUpdateBlock.Paused => L10n.Get("WindowsUpdatesPaused"),
            WindowsUpdateBlock.GameRunning => L10n.Get("DriverBlockedGameRunning"),
            WindowsUpdateBlock.OnBattery => L10n.Get("DriverBlockedOnBattery"),
            WindowsUpdateBlock.BatteryLow => L10n.Format("DriverBlockedBatteryLow0", WindowsUpdateRules.MinBatteryPercent),
            WindowsUpdateBlock.Metered => L10n.Get("WindowsUpdateBlockedMetered"),
            WindowsUpdateBlock.Downloading => L10n.Get("DriverBlockedDownloading"),
            _ => null,
        };
    }
}
