using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Power;
using Scarlett.Services.WindowsUpdates;
using Scarlett.Surfaces;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Pages
{
    // Windows' updates: the daily check and its message, how an install went, and the restart that finishes them, which is
    // only ever offered (WindowsUpdateService, WindowsRestart). Nothing here runs on the Stable channel.
    public sealed partial class ShellPage
    {
        private Microsoft.UI.Dispatching.DispatcherQueueTimer? _windowsRestartTimer;
        private bool _announcingWindows;

        private void FollowWindowsUpdates()
        {
            Action changed = () => DispatcherQueue.TryEnqueue(() => { UpdateUpdateDot(); ActiveSettings?.Refresh(); WatchForRestartQuestion(); });
            WindowsUpdateService.Changed += changed;
            Lifetime.Defer(() => WindowsUpdateService.Changed -= changed, "the Windows updates");
            Action<WindowsUpdateOutcome> ended = o => DispatcherQueue.TryEnqueue(() => WindowsInstallEnded(o));
            WindowsUpdateService.InstallEnded += ended;
            Lifetime.Defer(() => WindowsUpdateService.InstallEnded -= ended, "the Windows update installs");
            // Only runs while the question is due and waits for a good moment.
            _windowsRestartTimer = DispatcherQueue.CreateTimer();
            _windowsRestartTimer.Interval = TimeSpan.FromSeconds(30);
            _windowsRestartTimer.Tick += (_, _) => OfferWindowsRestart();
            Lifetime.Defer(_windowsRestartTimer.Stop, "the restart question");
        }

        /// <summary>Settings' dot: a normal update to install, or a restart that finishes one (a driver's too).</summary>
        private static bool WindowsUpdatesWaiting => WindowsUpdateService.Supported
            && (WindowsUpdateService.Normal.Count > 0 || WindowsUpdateService.RestartPending || Services.Drivers.DriverUpdates.RestartPending);

        /// <summary>One after the other: both ask Windows Update, which is slow with two questions at once.</summary>
        private async Task AnnounceDriversAndWindowsAsync()
        {
            await AnnounceDriversAsync();
            await AnnounceWindowsUpdatesAsync();
        }

        /// <summary>
        /// Looks whether a restart is due, says how the updates of the last one went, and asks Windows Update once a day. Each
        /// normal update is mentioned once; optional ones never. Nothing is asked by itself while updates are paused, managed
        /// by somebody else, or a game runs.
        /// </summary>
        private async Task AnnounceWindowsUpdatesAsync()
        {
            if (!WindowsUpdateService.Supported || _announcingWindows) return;
            _announcingWindows = true;
            try
            {
                await WindowsUpdateService.RefreshAsync();
                WatchForRestartQuestion();
                if (PowerService.Playing) return;
                SayWindowsAfterRestart(await WindowsUpdateService.AfterRestartAsync());
                if (WindowsUpdateService.Managed || WindowsUpdateService.PausedUntil != null) return;
                await WindowsUpdateService.CheckAsync();
                WatchForRestartQuestion();
#if DEBUG
                if (WindowsUpdateService.Pretending) return; // nothing is saved for made-up updates
#endif
                var d = SettingsStore.Data;
                var fresh = WindowsUpdateService.Normal.Where(o => !d.WindowsUpdatesAnnounced.Contains(o.Id)).ToList();
                if (fresh.Count == 0) return;
                d.WindowsUpdatesAnnounced = d.WindowsUpdatesAnnounced.Concat(fresh.Select(o => o.Id)).TakeLast(50).ToList();
                SettingsStore.Save();
                if (!d.UpdateNotify) return;
                ShowToast(fresh.Count == 1 ? L10n.Format("WindowsUpdateAvailable0", fresh[0].Title) : L10n.Format("WindowsUpdatesAvailable0", fresh.Count));
            }
            finally { _announcingWindows = false; }
        }

        /// <summary>After the restart: said even with update messages off, as the end of something the player started.</summary>
        private void SayWindowsAfterRestart(IReadOnlyList<WindowsUpdateAfterRestart> updates)
        {
            if (updates.Count == 0) return;
            var failed = updates.Where(u => !u.Updated).ToList();
            ShowToast(failed.Count > 0 ? L10n.Format("WindowsUpdateAfterRestartFailed0", string.Join(", ", failed.Select(u => u.Title)))
                : updates.Count == 1 ? L10n.Format("WindowsUpdateAfterRestartDone0", updates[0].Title)
                : L10n.Format("WindowsUpdatesAfterRestartDone0", updates.Count), failed.Count > 0 ? NoticeKind.Error : NoticeKind.Info);
        }

        /// <summary>
        /// An install ended in the background: one toast for how it went, and the restart question at once while Settings is
        /// open. Elsewhere it comes on Home, when nothing is in its way. Asked already today, or with update messages off, only
        /// the toast says that a restart is due.
        /// </summary>
        private void WindowsInstallEnded(WindowsUpdateOutcome o)
        {
            static bool Ok(WindowsUpdateResult r) => r is WindowsUpdateResult.Installed or WindowsUpdateResult.InstalledNeedsRestart;
            int ok = o.Results.Count(r => Ok(r.Result));
            var failed = o.Results.Where(r => !Ok(r.Result) && r.Result != WindowsUpdateResult.Declined).ToList();
            var parts = new List<string>();
            if (o.Results.Count > 0 && o.Results.All(r => r.Result == WindowsUpdateResult.Declined)) parts.Add(L10n.Get("WindowsUpdateDeclined"));
            else if (failed.Count > 0) parts.Add(o.Results.Count == 1 ? UpdatesSettingsRows.WindowsResultText(failed[0].Result) : L10n.Format("WindowsUpdatesPartlyInstalled01", ok, o.Results.Count));
            else if (ok == 1) parts.Add(L10n.Format("DriverInstalled0", o.Results.First(r => Ok(r.Result)).Title));
            else if (ok > 1) parts.Add(L10n.Format("WindowsUpdatesInstalled0", ok));
            if (o.Held > 0) parts.Add(L10n.Format("WindowsUpdatesHeld0", o.Held));
            bool due = SettingsStore.Data.UpdateNotify && WindowsRestart.AskDue();
            bool ask = o.RestartNeeded && due && ActiveSettings != null && (LauncherIsActive || _settings.Window != null) && !PowerService.Playing && !LaunchUnderWay;
            if (o.RestartNeeded && !ask) parts.Add(L10n.Get(due && !WindowMode.Active ? "WindowsUpdatesRestartLater" : "WindowsHasUpdatesToFinish"));
            if (parts.Count > 0) ShowToast(string.Join(" ", parts), failed.Count > 0 ? NoticeKind.Error : NoticeKind.Info);
            if (ask) AskToFinishWindowsUpdates();
        }

        // ── The restart question ────────────────────────────────────────────────────────────────────────────────

        /// <summary>Asks now if the question is due and this is a good moment, or keeps looking for one while it is due.</summary>
        private void WatchForRestartQuestion()
        {
            if (_windowsRestartTimer is not { } timer) return;
            bool due = SettingsStore.Data.UpdateNotify && WindowsRestart.AskDue();
            if (!due) { timer.Stop(); return; }
            if (!timer.IsRunning) timer.Start();
            OfferWindowsRestart();
        }

        /// <summary>
        /// The question on Home: only with nothing else open, no game running or starting (a start goes on while the player
        /// is on Home) and nothing installing, so it is never in the way of anything. Until then it waits.
        /// </summary>
        private void OfferWindowsRestart()
        {
            if (!SettingsStore.Data.UpdateNotify || !WindowsRestart.AskDue()) { _windowsRestartTimer?.Stop(); return; }
            IShellHost host = this;
            if (!_shellActive || !SettingsStore.Data.OnboardingCompleted || !LauncherIsActive || ShowingTab != _homeSurface || _tour.TourActive
                || host.TopPanel != null || _panels.Count > 0 || _gameMenu.IsOpen || _gamePage.IsOpen || _controlSwitch.Window != null || _updating
                || PowerService.Playing || LaunchUnderWay || WindowsUpdateService.Installing || Services.Drivers.DriverUpdates.Installing || WindowsUpdateService.ScriptRunning()
                || Surfaces.Themes.ThemeChange.TrialOn) return;
            AskToFinishWindowsUpdates();
        }

        /// <summary>
        /// Later (which has the focus, and is B), Update and restart, Update and shut down: what closes, by name, and what else
        /// to know. On Home a panel at the side, in Settings a page.
        /// </summary>
        private void AskToFinishWindowsUpdates()
        {
            WindowsRestart.Asked();
            _windowsRestartTimer?.Stop();
            var games = WindowsRestart.Games();
            var texts = new List<string>();
            if (games.Count > 0) texts.Add(L10n.Format("WindowsRestartClosesGames0", WindowsUpdateTexts.Names(games)));
            if (WindowsUpdateTexts.Rest() is { Length: > 0 } rest) texts.Add(rest);
            PadRow Way(UpdateRestartWay way, string glyph) => new()
            {
                Label = WindowsUpdateTexts.Yes(way), Glyph = glyph, Detail = L10n.Get("UpdateCanTakeMinutes"),
                Invoke = () => { CloseWindowsQuestion(); _ = FinishWindowsUpdatesAsync(way, games.Select(g => g.Key).ToList(), force: false); },
            };
            OpenWindowsQuestion(L10n.Get("FinishWindowsUpdatesQuestion"), texts, L10n.Get("Later"), L10n.Get("WindowsRestartLaterDetail"),
                Way(UpdateRestartWay.Restart, "\uE777"), Way(UpdateRestartWay.ShutDown, "\uE7E8"));
        }

        private PadPanel? _windowsQuestion;

        private void CloseWindowsQuestion()
        {
            var p = _windowsQuestion;
            _windowsQuestion = null;
            p?.Back?.Invoke();
        }

        private void OpenWindowsQuestion(string title, IReadOnlyList<string> texts, string no, string? noDetail, params PadRow[] ways)
        {
            bool inSettings = ActiveSettings != null;
            var p = inSettings ? new PadPanel(PanelSide.Full, L10n.Get("WindowsUpdates"), title, 360, settingsRows: true)
                : new PadPanel(PanelSide.Right, L10n.Get("WindowsUpdates"), title, 480);
            _windowsQuestion = p;
            p.Closed += () => { if (_windowsQuestion == p) _windowsQuestion = null; };
            var rows = new List<PadRow>();
            // A row that can't be chosen shows only its first line on Home's panel: the text stands above the rows there.
            if (inSettings) rows.AddRange(texts.Select(t => new PadRow { Label = t, Glyph = "\uE946", Fact = true }));
            else if (texts.Count > 0)
            {
                var stack = new StackPanel { Spacing = 10, Margin = new Thickness(16, 0, 16, 16) };
                for (int i = 0; i < texts.Count; i++)
                    stack.Children.Add(new TextBlock { Text = texts[i], FontSize = TypeRamp.BodyLarge, TextWrapping = TextWrapping.WrapWholeWords, Foreground = new SolidColorBrush(i == 0 ? Palette.Text : Palette.TextSecondary) });
                p.Extra = stack;
            }
            int first = rows.Count;
            rows.Add(new() { Label = no, Glyph = "\uE711", Detail = noDetail, Invoke = () => p.Back?.Invoke() });
            rows.AddRange(ways);
            p.List.SetRows(rows, first);
            p.List.HoldTaps();
            if (inSettings) { PushSettingsPage(p, title); return; }
            IShellHost host = this;
            p.Back = host.ClosePanel;
            p.SetHints(("A", L10n.Get("Select")), ("B", no));
            host.OpenPanel(p);
        }

        /// <summary>The player chose to finish the updates: the named games close, then Windows restarts or shuts down (WindowsRestart).</summary>
        private async Task FinishWindowsUpdatesAsync(UpdateRestartWay way, IReadOnlyCollection<string> named, bool force)
        {
            var result = await WindowsRestart.FinishAsync(way, named, running: null, force, name => ShowToast(L10n.Format("Closing0", name), NoticeKind.Working));
            switch (result.Step)
            {
                case UpdateRestartStep.Going:
                    ShowToast(L10n.Get(way == UpdateRestartWay.Restart ? "RestartingForUpdates" : "ShuttingDownForUpdates"), NoticeKind.Working);
                    break;
                case UpdateRestartStep.AskAgain: // a game was suspended since: it is named first
                    AskToFinishWindowsUpdates();
                    break;
                case UpdateRestartStep.DidntClose:
                    string names = WindowsUpdateTexts.Names(result.Games);
                    ShowToast(L10n.Format("GameDidntClose0", names), NoticeKind.Error);
                    OpenWindowsQuestion(L10n.Format("GameDidntClose0", names), [L10n.Format("GameDidntCloseDetail0", names)], L10n.Get("Cancel"), null, new PadRow
                    {
                        Label = WindowsUpdateTexts.Anyway(way), Glyph = "\uE7BA",
                        Invoke = () => { CloseWindowsQuestion(); _ = FinishWindowsUpdatesAsync(way, result.Games.Select(g => g.Key).ToList(), force: true); },
                    });
                    break;
                default:
                    if (WindowsUpdateTexts.Stopped(result) is { } why) ShowToast(why, NoticeKind.Error);
                    break;
            }
        }
    }
}
