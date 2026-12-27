using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Pages
{
    // The window's picked game (details on the right, its options on a right click) and the one that runs (the bar at the
    // bottom). ≡ Options' own list is the menu's: what opens a panel opens it in full screen, over the game's page.
    public sealed partial class WindowPage
    {
        /// <summary>Under this width the list needs the room: a game's details are a double click or right click away.</summary>
        private const double DetailsFrom = 1080;

        /// <summary>Options that do their work without a panel, so the window stays.</summary>
        private static readonly HashSet<string> InPlace = new(StringComparer.Ordinal) { "hide", "installFolder", "refreshArtwork", "storePage", "storePageStore" };

        private WindowLaunch? _launch;
        private WindowGame? _detailed;
        private Game? _barGame;
        private Action<string, NoticeKind>? _toastBefore;
        private Microsoft.UI.Dispatching.DispatcherQueueTimer? _barClock, _noticeOver;

        private void StartGameParts()
        {
            _launch = new WindowLaunch(_session.HomeFeed, new WindowLaunchParts
            {
                Progress = text => { if (!_closed) ShowBar(text); },
                Say = Say,
                Ask = (question, yes, then) => Ask(question, "", yes, L10n.Get("Cancel"), then),
                PlayThere = game => _openThere(shell => ((IShellHost)shell).StartGame(game)),
            });
            // Notices about games meant for full screen's toasts, which nobody sees behind the window.
            _toastBefore = _session.ShowToast;
            _session.ShowToast = Say;
            WindowMode.Say = Say;
            PowerService.Changed += RunningChanged;
            QuickResume.Changed += RunningChanged;
            StorageService.SizeMeasured += SizeMeasured;
            _barClock = DispatcherQueue.CreateTimer();
            _barClock.Interval = TimeSpan.FromSeconds(30);
            _barClock.Tick += OnBarClock;
            ReturnButton.Content = L10n.Get("ReturnToGame");
            SuspendButton.Content = L10n.Get("Suspend");
            CloseGameButton.Content = L10n.Get("CloseGame");
            OptionsButton.Content = L10n.Get("Options");
            ShowBar(null);
        }

        private void StopGameParts()
        {
            _launch?.Stop();
            _session.ShowToast = _toastBefore;
            WindowMode.Say = null;
            PowerService.Changed -= RunningChanged;
            QuickResume.Changed -= RunningChanged;
            StorageService.SizeMeasured -= SizeMeasured;
            if (_barClock != null) { _barClock.Stop(); _barClock.Tick -= OnBarClock; _barClock = null; }
            if (_noticeOver != null) { _noticeOver.Stop(); _noticeOver.Tick -= OnNoticeOver; _noticeOver = null; }
        }

        private void OnBarClock(Microsoft.UI.Dispatching.DispatcherQueueTimer timer, object args) => ShowBar(null);

        private void OnNoticeOver(Microsoft.UI.Dispatching.DispatcherQueueTimer timer, object args) => Notice.IsOpen = false;

        /// <summary>A game started, closed, was suspended or came back. Told on any thread, and by PowerService often for other things.</summary>
        private void RunningChanged() => DispatcherQueue.TryEnqueue(() =>
        {
            if (_closed) return;
            string now = $"{PowerService.ForegroundGame?.Key}|{string.Join('|', QuickResume.Games.Select(g => g.Key))}";
            if (now == _runningShown) return;
            _runningShown = now;
            Fill();
            ShowBar(null);
        });

        private string? _runningShown;

        private static Game? GameOf(WindowGame? game) => game?.Tag switch { Game only => only, LibraryEntry entry => entry.Primary, _ => null };

        // ── Details ─────────────────────────────────────────────────────

        private void OnPicked(object sender, SelectionChangedEventArgs e)
        {
            if (ReferenceEquals(sender, GamesView)) ShowDetails();
        }

        private async void ShowDetails()
        {
            if (_closed) return;
            var picked = GamesView.SelectedItem as WindowGame;
            bool room = ActualWidth >= DetailsFrom && picked != null && !OnDownloads && !OnStores && !OnFriends;
            Details.Visibility = room ? Visibility.Visible : Visibility.Collapsed;
            if (!room) { _detailed = null; DetailsArt.Source = null; return; }
            bool same = _detailed?.Key == picked!.Key;
            _detailed = picked;
            DetailsName.Text = picked.Name;
            DetailsPlayed.Text = string.Join(" · ", new[] { picked.Store, picked.Played }.Where(t => t.Length > 0));
            var game = GameOf(picked);
            PlayButton.Content = PlayLabel(picked);
            var facts = new List<string>();
            if (game != null)
            {
                if (!SettingsStore.Data.HidePlayStats && PlayStats.AchievementSummary(game) is { } earned)
                    facts.Add($"{L10n.Get("Achievements")}: {L10n.Format("AchievementsSummary", earned.Unlocked, earned.Total)}");
                if (game.InstallDir is { Length: > 0 } folder && Path.GetPathRoot(folder) is { Length: > 0 } drive)
                    facts.Add(L10n.Format("WindowInstalledOn0", drive.TrimEnd('\\').ToUpperInvariant())
                        + (StorageService.SizeOf(game) is long bytes ? " · " + DownloadJob.Size(bytes) : ""));
                if (!game.IsApp)
                {
                    facts.Add($"{L10n.Get("GamePreset")}: {GamePresetText.RowValue(game)}");
                    if (GameLaunchOptions.Get(game) is { } options) facts.Add($"{L10n.Get("LaunchOptions")}: {options}");
                }
            }
            DetailsFacts.Text = string.Join("\n", facts);
            if (game != null && !same) MeasureSoon(picked, game);
            if (same && DetailsArt.Source != null) return;
            DetailsArt.Source = null;
            try
            {
                string? path = game != null ? await ArtworkService.GetAsync(game, ArtKind.Hero) ?? await LibraryFeed.TileArtAsync(game)
                    : picked.Art == null ? null : await picked.Art();
                if (path == null || _closed || _detailed?.Key != picked.Key) return;
                DetailsArt.Source = new BitmapImage { DecodePixelWidth = 560, UriSource = new Uri(path) };
            }
            catch (Exception ex) { DebugLogger.Log($"[Window] a game's picture failed: {ex.Message}"); }
        }

        /// <summary>The picked game's size, where it isn't known yet: once it stays picked, so going down the list doesn't read every folder.</summary>
        private async void MeasureSoon(WindowGame picked, Game game)
        {
            if (game.InstallDir is not { Length: > 0 } || StorageService.SizeOf(game) != null) return;
            await Task.Delay(700);
            if (!_closed && _detailed?.Key == picked.Key) StorageService.Measure([game]);
        }

        private void SizeMeasured() => DispatcherQueue.TryEnqueue(() => { if (!_closed && _detailed != null) ShowDetails(); });

        private static string PlayLabel(WindowGame picked)
        {
            if (GameOf(picked) is not { } game) return L10n.Get("GamePage");
            return L10n.Get(HomeFeed.RunState(game) switch
            {
                GameRunState.Running => "ReturnToGame", GameRunState.Suspended => "Resume", _ => game.IsApp ? "Open" : "Play",
            });
        }

        private void OnPlay(object sender, RoutedEventArgs e) => PlayOrOpen(_detailed);

        /// <summary>Double click, Enter and Play: starts an installed game. One that isn't has its page, where it can be installed.</summary>
        private void PlayOrOpen(WindowGame? picked)
        {
            if (GameOf(picked) is { } game) _launch?.Play(game);
            else if (picked != null) Open(picked);
        }

        // ── Options, on a right click, Shift+F10 or the button ──────────

        private void OnOptions(object sender, RoutedEventArgs e)
        {
            if (_detailed != null) MenuFor(_detailed).ShowAt(OptionsButton);
        }

        private void OnContext(UIElement sender, ContextRequestedEventArgs e)
        {
            var picked = (e.OriginalSource as FrameworkElement)?.DataContext as WindowGame
                ?? (e.OriginalSource as ContentControl)?.Content as WindowGame ?? GamesView.SelectedItem as WindowGame;
            if (picked == null) return;
            e.Handled = true;
            GamesView.SelectedItem = picked;
            var menu = MenuFor(picked);
            if (e.TryGetPosition(sender, out var at)) menu.ShowAt(sender, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = at });
            else menu.ShowAt(GamesView.ContainerFromItem(picked) as FrameworkElement ?? GamesView);
        }

        private MenuFlyout MenuFor(WindowGame picked)
        {
            var menu = new MenuFlyout { XamlRoot = XamlRoot };
            void Add(string text, Action run)
            {
                var item = new MenuFlyoutItem { Text = text };
                item.Click += (_, _) => run();
                menu.Items.Add(item);
            }
            var game = GameOf(picked);
            if (game != null)
            {
                Add(PlayLabel(picked), () => _launch?.Play(game));
                if (HomeFeed.RunState(game) != GameRunState.Closed) Add(L10n.Get(game.IsApp ? "Close" : "CloseGame"), () => AskToClose(game));
            }
            Add(L10n.Get(game?.IsApp == true ? "AppPage" : "GamePage"), () => Open(picked));
            if (game == null) return menu;
            var target = new GameActionTarget(game, null, null, null);
            bool line = false;
            foreach (var action in _session.Contributions.Visible(ShellContributions.GameActions, target))
            {
                if (action.Id is "play" or "page") continue;
                if (!line) { menu.Items.Add(new MenuFlyoutSeparator()); line = true; }
                try
                {
                    var row = action.Value.Row(target);
                    if (row.Invoke is not { } invoke) continue;
                    if (InPlace.Contains(action.Id)) Add(row.Label, invoke);
                    else Add(row.Label + "…", () => _openThere(shell => { ((IShellHost)shell).OpenGame(game); invoke(); }));
                }
                catch (Exception ex) { DebugLogger.Log($"[Window] {action.Owner}'s option {action.Id} failed: {ex.Message}"); }
            }
            return menu;
        }

        // ── The bar at the bottom: a game that starts, and the one that runs ──

        private void ShowBar(string? starting)
        {
            var game = _launch?.Starting ?? PowerService.ForegroundGame;
            if (game?.IsApp == true && _launch?.Starting == null) game = null;
            _barGame = game;
            RunningBar.Visibility = game == null ? Visibility.Collapsed : Visibility.Visible;
            if (game == null) { _barClock?.Stop(); return; }
            bool running = _launch?.Starting == null;
            RunningName.Text = running ? L10n.Format("Window0IsRunning", game.Name) : game.Name;
            RunningText.Text = running
                ? (GameSession.StartedAt(game) is { } at ? L10n.Format("PlayingFor0", Surfaces.GameMenuSurface.Duration(DateTime.Now - at)) + " · " : "") + L10n.Get("WindowKeepsRunning")
                : starting ?? RunningText.Text;
            ReturnButton.Visibility = SuspendButton.Visibility = CloseGameButton.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            if (running) _barClock?.Start();
            else _barClock?.Stop();
        }

        private void OnReturn(object sender, RoutedEventArgs e) { if (_barGame is { } game) _launch?.Play(game); }

        private void OnSuspend(object sender, RoutedEventArgs e)
        {
            if (_barGame is not { } game || HomeFeed.RunState(game) != GameRunState.Running) return;
            var error = QuickResume.Suspend(game, paused: false);
            Say(error != null ? L10n.Format("CantSuspend0", error) : L10n.Format("0Suspended", game.Name), error != null ? NoticeKind.Error : NoticeKind.Info);
        }

        private void OnCloseGame(object sender, RoutedEventArgs e) { if (_barGame is { } game) AskToClose(game); }

        private void AskToClose(Game game) => Ask(L10n.Get("CloseGame"), L10n.Format("Close0ClosesRightAwayAnything", game.Name), L10n.Get("CloseGame"), L10n.Get("Cancel"), async () =>
        {
            bool closed = QuickResume.Games.FirstOrDefault(x => x.Key == game.Key) is { } entry
                ? await QuickResume.ForceCloseSuspendedAsync(entry) : await GameSession.ForceClose(game);
            Say(L10n.Format(closed ? "0Closed" : "WindowsDidntLetScarlettClose0", game.Name), closed ? NoticeKind.Info : NoticeKind.Error);
        });

        // ── Notices ─────────────────────────────────────────────────────

        private void Say(string text, NoticeKind kind) => Say(text, kind, null, null);

        /// <param name="action">A button on it, and what it does; null for none.</param>
        private void Say(string text, NoticeKind kind, string? action, Action? then) => DispatcherQueue.TryEnqueue(() =>
        {
            if (_closed) return;
            Notice.ActionButton = null;
            if (action != null)
            {
                var button = new Button { Content = action };
                button.Click += (_, _) => { Notice.IsOpen = false; then?.Invoke(); };
                Notice.ActionButton = button;
            }
            Notice.Severity = kind == NoticeKind.Error ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
            Notice.Message = text;
            Notice.IsOpen = true;
            _noticeOver ??= NewNoticeTimer();
            _noticeOver.Stop();
            _noticeOver.Start();
        });

        private Microsoft.UI.Dispatching.DispatcherQueueTimer NewNoticeTimer()
        {
            var timer = DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(6);
            timer.IsRepeating = false;
            timer.Tick += OnNoticeOver;
            return timer;
        }
    }
}
