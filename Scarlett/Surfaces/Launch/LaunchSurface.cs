using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Services.MouseControls;
using Scarlett.Services.Power;
using Scarlett.Services.SaveBackups;
using Scarlett.Services.Updates;
using Scarlett.Surfaces.Themes;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The loading screen's elements in ShellPage.xaml: the game page's overlay it lifts into a window of its own over the
    /// game, the root it comes from, and the stages and prompts inside the page's GpLaunch.
    /// </summary>
    internal sealed class LaunchParts
    {
        public required Grid Root, GamePageOverlay;
        public required TextBlock GpStageText, GpTimeText, GpCloudText;
        public required ProgressBar GpStageBar;
        public required Border GpPromptCard;
        public required TextBlock GpPromptOwner, GpPromptTitle, GpPromptText;
        public required ScrollViewer GpPromptScroll;
        public required StackPanel GpPromptButtons;
        public required TextBlock GpHint;
    }

    /// <summary>
    /// Launching from the game page: the page becomes the loading screen, kept on top of everything until the game's own
    /// window is up, then the screen is handed over. The view for <see cref="LaunchViewModel"/>. It sits behind the game
    /// page rather than on the surface stack: the page is the loading screen, and hands it its presses (through
    /// <see cref="IShellHost.LoadingScreenInput"/>) while it is one, so input reaches it as before. MainWindow asks whether
    /// a game is starting and closes the loading window through ShellPage.
    /// </summary>
    internal sealed partial class LaunchSurface
    {
        private static SolidColorBrush RingBrush => Palette.FocusRingBrush;
        private static readonly SolidColorBrush NoRing = new(Colors.Transparent);

        private readonly IShellHost _host;
        private readonly GamePageSurface _gamePage;
        private readonly HomeFeed _homeFeed;
        private readonly LaunchParts _ui;
        private readonly LaunchViewModel _model;
        private readonly LaunchWindows _windows;
        private readonly LaunchPlacement _placement;

        public LaunchSurface(IShellHost host, GamePageSurface gamePage, HomeFeed homeFeed, LaunchParts ui)
        {
            _host = host;
            _gamePage = gamePage;
            _homeFeed = homeFeed;
            _ui = ui;
            _windows = new LaunchWindows(host, ui.Root, ui.GamePageOverlay);
            _placement = new LaunchPlacement(_windows, text => DebugLogger.Log($"[Launch] {_gamePage.LaunchGame?.Name}: {text}"));
            _model = new LaunchViewModel(
                () => _asked?.Card ?? (_relayed is { } p ? new LaunchPromptInfo(p.Native, p.Owner, p.Title, p.Text, p.Buttons.Select(b => b.Label).ToList()) { Start = p.Start, OnItsWay = p.OnItsWay } : null),
                () => LauncherShown, () => _pendingWindow != null, () => Offering, Press, () => Leaves, () => HasDetails);
            // "… is open and may need you. Press Y to show it": a click on the line shows it too.
            GpHint.Tapped += (_, e) =>
            {
                e.Handled = true;
                if (_pendingWindow != null && !LauncherShown && GpHint.Text != _offerText) HandleInput(PadButton.Y);
            };
        }

        // ShellPage.xaml's elements, by their names there.
        private TextBlock GpStageText => _ui.GpStageText;
        private TextBlock GpTimeText => _ui.GpTimeText;
        private TextBlock GpCloudText => _ui.GpCloudText;
        private ProgressBar GpStageBar => _ui.GpStageBar;
        private Border GpPromptCard => _ui.GpPromptCard;
        private TextBlock GpPromptOwner => _ui.GpPromptOwner;
        private TextBlock GpPromptTitle => _ui.GpPromptTitle;
        private TextBlock GpPromptText => _ui.GpPromptText;
        private ScrollViewer GpPromptScroll => _ui.GpPromptScroll;
        private StackPanel GpPromptButtons => _ui.GpPromptButtons;
        private TextBlock GpHint => _ui.GpHint;

        // ── Launching: the page becomes the loading screen ──────────────

        /// <summary>The game page is the loading screen.</summary>
        private bool _launching;
        /// <summary>The start that goes on, with its loading screen or without; null for none, and for a stream.</summary>
        private OngoingStart? _start;
        private LaunchMonitor? _monitor;
        private LaunchPrompt? _relayed;
        /// <summary>A question Scarlett asks itself, before the start or after a store refused it (<see cref="AskAsync"/>).</summary>
        private (LaunchPromptInfo Card, TaskCompletionSource<int> Answer)? _asked;
        private readonly List<Border> _promptButtons = new();
        /// <summary>What Steam asks in the window that is shown, and when it had its answer.</summary>
        private SteamQuestion _surfacedAsks;
        private bool _surfacedTakesPad;
        private DateTime? _answeredAt;
        /// <summary>Windows' administrator prompt during this launch.</summary>
        private AdminPrompt? _admin;
        private LaunchPrompt? _pendingWindow;   // a launcher window the player can choose to show (Y)
        /// <summary>A launcher's window has the screen in place of the loading screen.</summary>
        private bool LauncherShown => _placement.Launcher != IntPtr.Zero;

        /// <summary>Play was pressed: the game page is the loading screen until the game's window is up (or B).</summary>
        public bool Launching => _launching;

        /// <summary>A start goes on, also while the player is on Home or in another program. One that failed is over, though its tile still says so.</summary>
        public bool Starting => _start is { Failed: false };

        /// <summary>The loading screen is kept on top while a game starts.</summary>
        public bool GameStarting => _placement.Place is not (LaunchPlace.Gone or LaunchPlace.Away);

        /// <summary>The loading screen can be seen: no launcher's window is shown in its place.</summary>
        public bool LoadingScreenShown => GameStarting && !LauncherShown;

        /// <summary>
        /// This window is shown in the loading screen's place for the player to answer what Steam asks in it, so it gets the
        /// pointer. Not Steam's Big Picture, which takes the controller itself.
        /// </summary>
        public bool SteamAsksIn(IntPtr window) => _surfacedAsks != SteamQuestion.None && !_surfacedTakesPad && _placement.IsPutUp(window);

        /// <summary>
        /// The loading screen is up in its own window while something else (the game, Xbox's launch screen, a launcher) has
        /// the focus: only the controller's raw reports reach Scarlett then.
        /// </summary>
        public bool LoadingOverGame => _windows.Surface != IntPtr.Zero && !GameSession.IsForeground(App.MainHwnd);

        /// <summary>
        /// Start the game and keep this page (now the loading screen) on top of everything (store clients,
        /// intermediate launchers) with real stages until the game's own window is ready, then hand over.
        /// Windows dialogs are relayed here; custom launcher windows that wait for input are shown on top.
        /// </summary>
        public async void Launch()
        {
            var g = _gamePage.LaunchGame;
            if (g == null) return;
            // Play on the game whose start goes on: its loading screen again.
            if (_start is { Away: true } on && on.Game.Key == g.Key) { ComeBack(); return; }
            if (_launching && (!Leaves || _start!.Game.Key == g.Key)) return;
            // A theme preview starts, wakes or returns to nothing: the page stays as it is (docs/theme-packages.md, section 4).
            if (ThemePreview.Holds(HomeFeed.RunState(g) == GameRunState.Closed ? PreviewGate.Launch : PreviewGate.Resume)) return;
            // What is listed as running or suspended but has ended since is dropped first: it starts as usual then.
            HomeFeed.ConfirmOpen();
            if (QuickResume.IsSuspended(g.Key)) { await _host.ResumeSuspendedAsync(g); return; }
            if (HomeFeed.RunState(g) == GameRunState.Running)
            {
                if (_homeFeed.TryReturnToRunning(g)) { _gamePage.Close(); return; }
                DebugLogger.Log($"[Launch] {g.Name} has no window left: starting it");
            }
            // Not while its update is at its files. One that was cut off has some new files and some old ones: finish it first.
            if (KeptByItsUpdate(g, refused: false)) return;
            // Rockstar's launcher closes again for a game Epic doesn't have: say so instead, and offer to hand it over.
            if (EpicHandovers.StopsPlay(g)) { EpicHandoverPanel.Open(_host, g); return; }
            // Not while its saves are being put back: it would read half of them. A backup of them is cut off instead.
            if (!SaveBackupService.MayStart(g))
            {
                _host.ShowToast(L10n.Format("SavesOf0AreBeingRestored", g.Name), NoticeKind.Error);
                return;
            }
            // Steam must switch to this game's own account (its Options → Steam account), and another Steam game would end
            // with Steam: ask first, and start this one once that has closed.
            if (SteamAccountSwitch.SwitchForOrNull(g) is { } account && SteamAccountSwitch.GameInTheWay(g) is { } inTheWay)
            {
                AskToCloseForAccount(g, account, inTheWay);
                return;
            }
            // A Steam game in more than one version: Steam would ask which in a window behind the loading screen.
            var versions = SteamVersionChoice.Question(g);
            var version = SteamVersionChoice.Always(g, versions);
            var sincePlay = System.Diagnostics.Stopwatch.StartNew();
            if (Leaves) DropStart(g); // one start at a time: the one the player left ends for this one
            var starting = _model.Note();
            _launching = true;
            var start = _start = new OngoingStart(g, () => sincePlay.Elapsed);
            _relayed = null;
            _pendingWindow = null;
            _offer = null;
            _awayPrompt = null;
            _toldAbout.Clear();
            _gamePage.ShowLoadingScreen(home: Leaves, quiet: Quiet);
            _steps = new StartSteps();
            _detailsOpen = false;
            ShowDetails();
            ShowTime(null);
            _bar = new LoadingBar(LoadingTime.Usual(LastStarts(g)));
            HideCard();
            GpHint.Visibility = Visibility.Collapsed;
            ShowCloudSaves(CloudSaves.Unknown);
            _model.Start(L10n.Get("Starting"));
            GpStageText.Text = _model.Stage;
            ShowBar(start, LaunchDoing.GettingReady);
            _model.Tell(starting);
            _gamePage.Refresh();
            // Asked on the loading screen, before anything is started or suspended.
            bool askedVersion = version == null && versions.Asks;
            if (askedVersion && (version = await AskVersionAsync(start, versions.Choices)) == null) return;
            if (askedVersion) _bar.Skip(start.Elapsed);
            _homeFeed.SuspendRunningOtherThan(g); // another game in the background is suspended first
            var hwnd = App.MainHwnd;
            _placement.Open(holdFront: !g.IsApp); // an app must be free to come to the front
            int launchId = ++_launchId;
            OfferMouseControls(g, launchId);
            bool handedOver = false, begun = false;
            string? failure = null;
            LegendaryRefusal? refusal = null;
            bool showSteam = false; // Steam needs its sign-in for the game's account: its window comes up once the page is back
            int refusedAs = -1;     // a LegendaryRefusal once Epic's downloader said it won't start the game (from its own thread)
            string lastStep = "", cloudStep = "";
            var switched = new LauncherSwitch();
            LaunchMonitor? monitor = null;
            // This game was cancelled a moment ago and is starting all the same: that start is followed on, and no second one sent.
            var going = TakeLeft(g);
            if (going != null) _bar = new LoadingBar(null); // it began before this Play: its usual time doesn't fit
            var timing = g.IsApp ? null : new LaunchTiming(PowerService.AppliedWatts);
            // Apps have no launchers or anti-cheat to hide, so their loading screen never holds the front: it steps aside
            // for whatever the player (or the app) brings up, and gives up soon if nothing shows.
            bool app = g.IsApp;
            var limit = app ? TimeSpan.FromSeconds(30) : TimeSpan.FromMinutes(10);
            IntPtr otherFront = IntPtr.Zero;
            try
            {
                UiSound.Play(ElementSoundKind.Invoke);
                if (timing != null) NotePlay(g);
                PowerService.LaunchStarted(g);
                // Keep enough memory free for this game. Old games closed for it get time to save, so this can take a
                // while: don't start the game if the player backed out meanwhile.
                foreach (var closed in await QuickResume.MakeRoomAsync()) NoteStep(start, L10n.Format("0ClosedToMakeRoom", closed));
                // Compare by key: the library refreshes while a game starts (last played changes), which
                // replaces the Game objects; that must not end the loading screen.
                bool Still() => launchId == _launchId && Goes(start);
                if (!Still()) return;
                var launchedAt = DateTime.UtcNow;
                // Started now (a resume never comes here): a preset's Battery life counts its play time from this moment.
                GamePresets.Launching(g);
                if (going != null) (monitor, begun) = (going, true);
                var windowsBefore = LaunchMonitor.WindowsNow();
                var steamLog = LaunchMonitor.SteamLogNow(g);
                var cloudLog = SteamCloudSaves.Starting(g);
                if (versions.SteamAsks) DebugLogger.Log($"[Launch] {g.Name}: more than one version, and Scarlett can't tell them apart; Steam asks");
                var admin = _admin = going?.Admin ?? new AdminPrompt();
                var started = going != null ? Task.FromResult<int?>(null) : LibraryService.LaunchAsync(g, step =>
                {
                    _model.Advance(step, _model.Progress);
                    GpStageText.Text = start.Stage = _model.Stage;
                    NoteStep(start, step);
                }, reason => Volatile.Write(ref refusedAs, (int)reason), version, wanted: () => launchId == _launchId && (_launching || start.Away));
                _monitor = monitor ??= new LaunchMonitor(g, launchedAt: launchedAt) { SteamLog = steamLog, CloudLog = cloudLog, WindowsBefore = windowsBefore, Admin = admin, Early = true,
                    SteamAnswers = steamLog != null && ExperimentalFeatures.IsOn(ExperimentalFeature.LoadingScreenAnswers) ? new SteamWindowAnswer(g.Name) : null };
                // Starting can take a while in itself: a program that needs administrator rights has started only once the
                // player has answered Windows, Steam may have to change its account first, and Legendary may have to sign in.
                // What needs the player meanwhile is shown as later on; whether the start goes well isn't judged yet.
                while (await Task.WhenAny(started, Task.Delay(350)) != started)
                {
                    if (!Still()) continue;
                    bool asked = admin.Waiting;
                    var early = await Task.Run(monitor.Poll);
                    if (!Still() || started.IsCompleted) continue;
                    ShowBar(start, early.Doing, early.Done);
                    if (asked || admin.Waiting)
                    {
                        if (admin.Waiting)
                        {
                            _model.Advance(L10n.Get("WindowsAsksForPermission"), _model.Progress);
                            GpStageText.Text = start.Stage = _model.Stage;
                        }
                        FollowPermission(admin, asked);
                        if (admin.Waiting) continue;
                    }
                    if (!g.IsApp) FollowLaunchers(g, monitor, early.Prompt, switched);
                }
                var process = await started;
                if (!begun) monitor.Begin(process);
                begun = true;
                double left = going?.Elapsed.TotalSeconds ?? 0; // the time it had already doesn't count again
                while (Still() && monitor.Elapsed.TotalSeconds - left < limit.TotalSeconds)
                {
                    await Task.Delay(350);
                    bool askedBefore = admin.Waiting;
                    var stage = await Task.Run(monitor.Poll);
                    if (!Still()) break;
                    // Its preset and power limit come on now, not at PowerService's next scan.
                    PowerService.LaunchSaw(monitor.GameProcesses);
                    timing?.Look(sincePlay.Elapsed.TotalSeconds, monitor.GameProcesses.Count > 0, monitor.StartedLaunchers, PowerService.AppliedWatts);
                    if (Volatile.Read(ref refusedAs) is int reason and >= 0)
                    {
                        refusal = (LegendaryRefusal)reason;
                        break;
                    }
                    if (stage.Failure != null)
                    {
                        failure = stage.Failure;
                        DebugLogger.Log($"[Launch] {g.Name} failed: {failure}");
                        break;
                    }
                    _model.Advance(stage.Text, stage.Progress);
                    GpStageText.Text = start.Stage = _model.Stage;
                    ShowBar(start, stage.Doing, stage.Done);
                    bool held = monitor.Held || askedVersion || going != null;
                    ShowTime(start, held);
                    ShowCloudSaves(monitor.CloudSaves);
                    if (GpCloudText.Text != cloudStep) NoteStep(start, cloudStep = GpCloudText.Text);
                    NoteStep(start, _model.Prompt != null && GpPromptTitle.Text.Length > 0 ? GpPromptTitle.Text : stage.Text); // a question by its heading
                    var step = new string(stage.Text.Where(c => !char.IsDigit(c)).ToArray());
                    if (step != lastStep) { lastStep = step; DebugLogger.Log($"[Launch] {g.Name}: {stage.Text}"); }

                    if (stage.GameWindow != IntPtr.Zero)
                    {
                        handedOver = true;
                        KeepStart(start, held);
                        var now = LaunchMonitor.Foreground;
                        bool front = _placement.HandOver(stage.GameWindow, monitor.IsGames(now) || monitor.LauncherWindows.Contains(now));
                        CloseLoadingScreen();
                        DebugLogger.Log($"[Launch] {g.Name} is up; {(front ? "handing over" : "the player is in another program, so it is only told")}");
                        if (!front) _host.ShowToast(L10n.Format("0IsReadyToPlay", g.Name));
                        NoteProgram(g, monitor.GameProgram);
                        ReturnHomeWhenClosed(monitor, g, launchId, playerIn: front);
                        await Task.Delay(300);
                        break;
                    }

                    // Windows' prompt has the screen until it is answered: nothing is raised above it or pushed behind.
                    if (askedBefore || admin.Waiting)
                    {
                        FollowPermission(admin, askedBefore);
                        if (admin.Waiting) continue;
                    }

                    if (app)
                    {
                        if (start.Away) continue; // its own window is still looked for; another one is the player's
                        // Another window in front for two polls in a row (the app, under a process we couldn't match, or one
                        // the player picked in the app switcher): hand over to it. It can't be watched, so no return to Home.
                        var front = LaunchMonitor.Foreground;
                        bool other = front != hwnd && front != _windows.Surface && LaunchMonitor.IsOtherAppWindow(front);
                        if (other && front == otherFront)
                        {
                            handedOver = true;
                            CloseLoadingScreen();
                            DebugLogger.Log($"[Launch] {g.Name}: another window came to the front; handing over");
                            break;
                        }
                        otherFront = other ? front : IntPtr.Zero;
                        continue;
                    }

                    FollowLaunchers(g, monitor, stage.Prompt, switched);
                }
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == ProgramStart.Cancelled)
            {
                DebugLogger.Log($"[Launch] {g.Key}: Windows wasn't given permission to start it");
                failure = L10n.Format("0NotStartedNoPermission", g.Name);
            }
            catch (SteamSignInNeededException ex)
            {
                // Nothing was started: the game would have opened on the wrong account. The message says what to do.
                DebugLogger.Log($"[Launch] {g.Key}: Steam isn't signed in to the game's account; not starting it");
                failure = ex.Message;
                showSteam = true;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Launch] {g.Key} failed: {ex.Message}");
                failure = L10n.Format("CouldNotStartGame", g.Name, ex.Message);
            }
            finally
            {
                bool mine = _start == start, away = start.Away, goes = Goes(start);
                if (mine) _monitor = null;
                var end = handedOver ? LaunchEnd.Up : failure != null || refusal != null ? LaunchEnd.Failed
                    : goes ? LaunchEnd.NoWindow : LaunchEnd.Left;
                if (launchId == _launchId)
                {
                    PowerService.LaunchOver(handedOver);
                    if (timing != null)
                    {
                        double at = sincePlay.Elapsed.TotalSeconds;
                        double? window = monitor?.WindowSince is DateTime since ? at - (DateTime.UtcNow - since).TotalSeconds : null;
                        DebugLogger.Log($"[LaunchTime] {g.Name}: {timing.Summary(at, end, window)}");
                    }
                }
                // Cancelled, or left for another game's start: what the store was asked for can't be taken back.
                if (monitor != null && LaunchTable.StillWatched(begun, end, g.IsApp)) WatchLeft(g, monitor);
                if (launchId == _launchId && !mine) CloseLoadingScreen(); // cancelled, and the next one asks its first question already
                if (launchId == _launchId && mine)
                {
                    var ending = _model.Note();
                    CloseLoadingScreen();
                    bool wasLaunching = _launching;
                    _launching = false;
                    _relayed = null;
                    _start = null;
                    start.ComeBack();
                    _model.Tell(ending);
                    string? went = failure ?? (goes ? L10n.Format("Message0DidnOpenWindowCheckApp", g.Name) : null);
                    if (handedOver && _gamePage.LaunchGame?.Key == g.Key) _gamePage.Close();
                    else if (away)
                    {
                        // The player is elsewhere: a question waits on the game's tile, anything else is told.
                        if (handedOver || (refusal is { } asks && AskAboutRefusal(g, asks, away))) { }
                        else if (refusal is { } said) TellRefusal(g, said);
                        else if (went != null) StayWithFailure(g, went, away, monitor);
                    }
                    // Epic's downloader refused: what to do about it is asked on the loading screen.
                    else if (_gamePage.IsOpen && !(refusal is { } refused && wasLaunching && AskAboutRefusal(g, refused, away)))
                    {
                        // Cancelled: the game's page again. It didn't work: the reason stays where the player is looking.
                        if (failure == null && goes) DebugLogger.Log($"[Launch] {g.Name}: no game window after {monitor?.Elapsed.TotalSeconds:0} s");
                        if (refusal == null && went != null && wasLaunching) StayWithFailure(g, went, away, monitor);
                        else
                        {
                            _gamePage.ShowPageAgain();
                            if (refusal is { } why) TellRefusal(g, why);
                            else if (went != null) _host.ShowToast(went, NoticeKind.Error);
                        }
                        if (showSteam) SteamAccountSwitch.ShowSteam();
                    }
                }
            }
        }

        /// <summary>One look at what the launchers show: a question or a window that needs the player, and where the screen belongs then.</summary>
        private void FollowLaunchers(Game g, LaunchMonitor monitor, LaunchPrompt? prompt, LauncherSwitch switched)
        {
            if (monitor.CancelledInSteam)
            {
                DebugLogger.Log($"[Launch] {g.Name}: cancelled in Steam's question");
                if (_start is { Away: true }) CancelStart();
                else _model.Run(LaunchViewModel.Cancel);
                return;
            }
            var ahead = LaunchMonitor.Foreground;
            bool leaves = Leaves;
            LaunchFront FrontNow(LaunchPrompt? launcher) => LaunchMonitor.FrontFor(ahead, launcher != null,
                ours: !leaves || monitor.IsGames(ahead) || monitor.OtherWindows.Contains(ahead));
            if (_start is { Away: true })
            {
                HandlePrompt(prompt);
                if (switched.Went(FrontNow(monitor.ShownLaunchers.FirstOrDefault(w => w.Hwnd == ahead)))) _placement.WentToLauncher();
                _placement.Keep(monitor.OtherWindows, monitor.LauncherWindows, monitor.MinimizedGameWindow);
                return;
            }
            // What a launcher shows changes the prompt and the window the model reports.
            var prompting = _model.Note();
            try
            {
                if (LauncherShown && !_placement.LookAtLauncher()) LauncherAway();
                if (LauncherShown && _surfacedAsks != SteamQuestion.None) ReturnOnceAnswered(g, monitor.SteamAsks);

                HandlePrompt(prompt);
                RefreshOffer();

                // The game's own launcher in its folder (REDprelauncher, and its like) waits for the player's Play: bring it
                // to the front by itself, instead of keeping it behind the loading screen. Not one the player has already
                // been back from — they may want to cancel instead.
                if (_pendingWindow is { FolderLauncher: true } pending && !LauncherShown
                    && !_placement.BeenBackFrom(pending.Hwnd) && LaunchMonitor.IsAlive(pending.Hwnd))
                    ShowPendingWindow();

                // Y asked a launcher for its window: it is shown once it is there.
                if (_launcherAsked is { } until && !LauncherShown)
                {
                    if (monitor.ShownLaunchers.FirstOrDefault() is { } came) { _launcherAsked = null; ShowPendingWindow(came); }
                    else if (DateTime.UtcNow > until) { _launcherAsked = null; TellNoLauncher(); }
                }

                // The player went to the launcher themselves (Task View, Alt+Tab): it stays in front, as if they had pressed
                // Y, instead of the loading screen covering it again.
                var front = ahead;
                var there = monitor.ShownLaunchers.FirstOrDefault(w => w.Hwnd == front)
                    ?? (_pendingWindow?.Hwnd == front ? _pendingWindow : null);
                bool went = switched.Went(FrontNow(there));
                if (went && !LauncherShown)
                {
                    DebugLogger.Log($"[Launch] {g.Name}: the player went to {there!.Owner}; leaving it in front");
                    ShowPendingWindow(there);
                }
                else if (leaves && switched.WentElsewhere) Leave(home: false, "the player went to another program");
            }
            finally { _model.Tell(prompting); }
            FollowLauncherName();
            FollowKeys();
            _placement.Keep(monitor.OtherWindows, monitor.LauncherWindows, monitor.MinimizedGameWindow);
        }

        /// <summary>The small line under the stage: how the game's cloud saves are, as far as Steam said. It holds nothing up.</summary>
        private void ShowCloudSaves(CloudSaves saves)
        {
            string? key = saves switch
            {
                CloudSaves.Checking => "CloudSavesChecking",
                CloudSaves.UpToDate => "CloudSavesUpToDate",
                CloudSaves.NotChecked => "CloudSavesNotChecked",
                CloudSaves.NotSynced => "CloudSavesNotSynced",
                _ => null,
            };
            string text = key == null ? "" : L10n.Get(key);
            if (GpCloudText.Text == text) return;
            if (key != null) DebugLogger.Log($"[Cloud] at this start: {saves}");
            GpCloudText.Text = text;
            GpCloudText.Visibility = key == null ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>
        /// Play, to the log: what the launch starts from (power, and the launchers that were there already). Read on the
        /// pool, so it holds nothing up.
        /// </summary>
        private static void NotePlay(Game g)
        {
            int watts = PowerService.AppliedWatts;
            _ = Task.Run(() =>
            {
                try
                {
                    var launchers = LaunchMonitor.LaunchersRunning();
                    string power = PowerService.Source == PowerSource.Battery ? $"battery {Windows.System.Power.PowerManager.RemainingChargePercent} %" : "plugged in";
                    string boost = CpuBoost.Get() switch { true => "on", false => "off", _ => "unknown" };
                    DebugLogger.Log($"[LaunchTime] {g.Name}: play, {power}, {(watts > 0 ? $"{watts} W" : "no power limit set")}, CPU boost {boost}{(QuickLaunch.Offered ? $", Quick launch {(QuickLaunch.On ? "on" : "off")}" : "")}; "
                        + $"already running: {(launchers.Count > 0 ? string.Join(", ", launchers) : "no launcher")}");
                }
                catch (Exception ex) { DebugLogger.Log($"[LaunchTime] {g.Name}: play; what it started from can't be read: {ex.Message}"); }
            });
        }

        /// <summary>
        /// Legendary didn't start the game, for a reason the player can do something about: that is asked on the loading
        /// screen, which stays. False when there is nothing to ask (or an update of the game's is in the way already).
        /// </summary>
        /// <param name="away">The player is on Home: the question waits on the game's tile.</param>
        private bool AskAboutRefusal(Game g, LegendaryRefusal why, bool away)
        {
            if (why == LegendaryRefusal.OutOfDate)
            {
                // One that was cut off has some new files and some old ones, and one that is under way has the game's files.
                if (GameUpdates.Job(g) != null || GameUpdates.For(g) is { Phase: GameUpdatePhase.Interrupted }) return false;
                GameUpdates.EpicRefused(g);
            }
            if (EpicStart.Ask(why, why == LegendaryRefusal.SignIn && EpicOffline.Allowed(g)) is not { } ask) return false;
            Follow();
            return true;

            async void Follow()
            {
                // async void: an error escaping here would end the app.
                try
                {
                    var start = _start = new OngoingStart(g, () => TimeSpan.Zero);
                    if (away) start.Leave();
                    else _launching = true;
                    var answer = await AskAsync(start, new LaunchPromptInfo(true, "Epic Games", L10n.Format(ask.Title, g.Name), string.Format(L10n.Get(ask.Text), g.Name),
                        ask.Answers.Select(a => L10n.Get(EpicStart.Label(a))).ToList()));
                    if (answer is not int picked) return;
                    _launching = false;
                    _start = null;
                    _gamePage.ShowPageAgain();
                    DebugLogger.Log($"[Launch] {g.Name}: Epic said {why}; the player picked {ask.Answers[picked]}");
                    switch (ask.Answers[picked])
                    {
                        case EpicAnswer.Update: _host.UpdateGame(g); break;
                        case EpicAnswer.PlayAsItIs: GameUpdates.PlayAnyway(g); Launch(); break;
                        case EpicAnswer.PlayOffline: EpicOffline.PlayNext(g); Launch(); break;
                        case EpicAnswer.TryAgain: Launch(); break;
                        case EpicAnswer.SignIn: _host.OpenEpicSignIn(() => { if (_gamePage.IsOpen && _gamePage.LaunchGame?.Key == g.Key) Launch(); }); break;
                    }
                }
                catch (Exception ex)
                {
                    DebugLogger.Log($"[Launch] {g.Key}: the question about Epic's answer failed: {ex.Message}");
                    _launching = false;
                    _start?.ComeBack();
                    _start = null;
                    if (_gamePage.IsOpen) _gamePage.ShowPageAgain();
                }
            }
        }

        /// <summary>Legendary didn't start the game, and there is nothing to choose: say why, or what its update is at.</summary>
        private void TellRefusal(Game g, LegendaryRefusal why)
        {
            if (why == LegendaryRefusal.OutOfDate) KeptByItsUpdate(g, refused: true);
            else _host.ShowToast(why is LegendaryRefusal.SignIn or LegendaryRefusal.SignedOut
                ? L10n.Format("EpicSignInKept0FromStarting", g.Name) : L10n.Format("EpicCouldntStart0", g.Name), NoticeKind.Error);
        }

        /// <summary>
        /// The game can't start for its update: says that it is still updating, or asks to start it, finish it or go on with
        /// it. False when nothing keeps the game from starting.
        /// </summary>
        /// <param name="refused">Its store has just refused to start it, as it is out of date.</param>
        private bool KeptByItsUpdate(Game g, bool refused)
        {
            switch (GameUpdates.WhenPlayed(g, refused))
            {
                case PlayAnswer.StillUpdating:
                    _host.ShowToast(L10n.Format("0IsStillUpdating", g.Name), NoticeKind.Error);
                    return true;
                case PlayAnswer.AskToContinue:
                    _host.AskToContinueUpdate(g);
                    return true;
                case PlayAnswer.AskToFinish when !refused:
                    _host.Confirm(PanelSide.Full, L10n.Format("TheUpdateOf0WasCutOff", g.Name), L10n.Get("ContinueUpdate"), () => _host.UpdateGame(g));
                    return true;
                case PlayAnswer.AskToFinish:
                    _host.Confirm(PanelSide.Full, L10n.Format("0NeedsAnUpdateBeforeItStarts", g.Name), L10n.Get("UpdateNow"), () => _host.UpdateGame(g));
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// "Close X and switch Steam to Y?": the game that ends with Steam goes on yes (no save), then this one starts. One
        /// Scarlett doesn't know (started outside it) can't be closed here: the player is told to close it.
        /// </summary>
        private void AskToCloseForAccount(Game g, SteamAccount account, (string Name, Game? Game) inTheWay)
        {
            if (inTheWay.Game == null)
            {
                _host.ShowToast(L10n.Format("Close0FirstToSwitchSteam", inTheWay.Name), NoticeKind.Error);
                return;
            }
            _host.Confirm(PanelSide.Full, L10n.Format("Close0AndSwitchSteamTo1", inTheWay.Name, account.Shown), L10n.Get("CloseAndSwitch"), async () =>
            {
                if (!await SteamAccountSwitch.CloseAsync(inTheWay.Game))
                {
                    _host.ShowToast(L10n.Format("WindowsDidntLetScarlettClose0", inTheWay.Name), NoticeKind.Error);
                    return;
                }
                if (_gamePage.LaunchGame?.Key == g.Key) Launch();
            });
        }

        /// <summary>
        /// "Which version do you want to play?": the one picked starts, and is kept with "Always start the one I pick" on.
        /// Null: the player went back.
        /// </summary>
        private async Task<SteamVersion?> AskVersionAsync(OngoingStart start, IReadOnlyList<SteamVersion> versions)
        {
            var labels = versions.Select(v => v.Label).Append(L10n.Get("AlwaysUseThisVersion")).ToList();
            var card = new LaunchPromptInfo(true, L10n.Format("0Asks", "Steam"), L10n.Get("WhichVersionDoYouWantToPlay"), "", labels) { Ticked = false };
            bool always = false;
            if (await AskAsync(start, card, ticked => always = ticked) is not int picked) return null;
            if (always) SteamVersionChoice.Choose(start.Game, versions[picked]);
            return versions[picked];
        }

        /// <summary>
        /// Asks a question on the loading screen while nothing is being started, and waits for the answer. Null when the
        /// player went back or left the page; the page is a page again then. The question waits while the player is on Home.
        /// </summary>
        private async Task<int?> AskAsync(OngoingStart start, LaunchPromptInfo card, Action<bool>? ticked = null)
        {
            var g = start.Game;
            var answer = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var before = _model.Note();
            _asked = (card, answer);
            _tickedTo = ticked;
            GpHint.Visibility = Visibility.Collapsed;
            if (!start.Away) DrawAsked();
            else if (!start.Failed) TellNeeds(start, AskedBy(g), card.Title);
            _model.Tell(before);
            DebugLogger.Log($"[Launch] {g.Name}: asking the player ({card.Buttons.Count} choices)");
            bool Here() => Goes(start);
            while (Here() && await Task.WhenAny(answer.Task, Task.Delay(350)) != answer.Task) { }
            bool answered = Here() && answer.Task.IsCompleted;
            before = _model.Note();
            if (_start == start || _start == null)
            {
                _asked = null;
                _tickedTo = null;
                HideCard();
            }
            if (!answered && _start == start)
            {
                _launching = false;
                _start = null;
                start.ComeBack();
                if (_gamePage.IsOpen) _gamePage.ShowPageAgain();
            }
            _model.Tell(before);
            return answered ? answer.Task.Result : null;
        }

        private Action<bool>? _tickedTo;

        private void DrawAsked() => DrawCard(_asked!.Value.Card, () => _model.Run(LaunchViewModel.Answer));

        /// <summary>A on the question's button picked: the answer, or its tick box switched.</summary>
        private void AnswerAsked()
        {
            var (card, answer) = _asked!.Value;
            int picked = _model.PromptIndex;
            UiSound.Play(ElementSoundKind.Invoke);
            if (!card.IsTick(picked)) { answer.TrySetResult(picked); return; }
            card = card with { Ticked = card.Ticked != true };
            _asked = (card, answer);
            _tickedTo?.Invoke(card.Ticked == true);
            ShowTick(card);
        }

        /// <summary>The loading screen goes, and a launcher's window it showed is a normal one again.</summary>
        private void CloseLoadingScreen()
        {
            _detailsOpen = false;
            if (_details != null) _details.Visibility = Visibility.Collapsed;
            _barMotion?.Stop();
            _placement.Close();
            _keys?.Hold(Array.Empty<LoadingKey>());
            _launcherAsked = null;
            if (_surfacedAsks != SteamQuestion.None || GpHint.Visibility == Visibility.Visible) LauncherAway();
        }

        /// <summary>The loading screen's own window goes for good (Scarlett is closing).</summary>
        public void CloseLoadingSurface()
        {
            CloseLoadingScreen();
            _keys?.Dispose();
            _windows.Dispose();
        }

        private int _launchId;

        /// <summary>The titles <see cref="ReturnHomeWhenClosed"/> watches, with the launch each watch belongs to: it ends with the next one.</summary>
        private readonly Dictionary<string, int> _watched = new();

        /// <summary>
        /// A game woken from Quick Resume has the screen: it is watched as one started here is, unless its watch from then
        /// still runs. The watch on another game goes on beside it: only the one the player is in returns to Home.
        /// </summary>
        public async void WatchResumed(Game g, Func<bool> alive)
        {
            int launchId = _launchId;
            if (_watched.TryGetValue(g.Key, out int watching) && watching == launchId) return;
            _watched[g.Key] = launchId;
            try
            {
                var monitor = await Task.Run(() => new LaunchMonitor(g));
                ReturnHomeWhenClosed(monitor, g, launchId, alive);
            }
            catch (Exception ex)
            {
                _watched.Remove(g.Key);
                DebugLogger.Log($"[Launch] {g.Name} can't be watched after its resume: {ex.Message}");
            }
        }

        /// <summary>
        /// When the game closes, come back to the Home screen (not the page you launched from), if it is what the player
        /// was in (<see cref="ReturnHomeRules"/>): another game may be played by then, or Scarlett used with it behind.
        /// </summary>
        /// <param name="alive">For a game woken from Quick Resume: the process it was frozen with is still running.</param>
        /// <param name="playerIn">It has the screen. Not when it came up while the player was in another program.</param>
        private async void ReturnHomeWhenClosed(LaunchMonitor monitor, Game g, int launchId, Func<bool>? alive = null, bool playerIn = true)
        {
            _watched[g.Key] = launchId;
            long lastInFront = Environment.TickCount64;
            await Task.Delay(TimeSpan.FromSeconds(10));
            int notRunning = 0;
            while (launchId == _launchId)
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
                bool running, held = false, menuOverGame = _host.MenuOverGame;
                var front = TitleFront.Unclear;
                try
                {
                    (running, front, held) = await Task.Run(() =>
                    {
                        bool still = alive?.Invoke() == true || monitor.GameRunning();
                        try
                        {
                            var (inFront, there) = monitor.InFront(menuOverGame);
                            return (still, inFront, there);
                        }
                        catch (Exception ex)
                        {
                            DebugLogger.Log($"[Launch] {g.Name}: what is in front can't be read: {ex.Message}");
                            return (still, TitleFront.Unclear, false);
                        }
                    });
                }
                catch { running = true; }
                playerIn = ReturnHomeRules.StillIn(playerIn, front, held);
                if (front == TitleFront.Title) lastInFront = Environment.TickCount64;
                // The window handed over may have been a launcher's; the game it starts is noted once it's in front.
                if (running && launchId == _launchId) NoteProgram(g, monitor.ForegroundProgram());
                notRunning = running ? 0 : notRunning + 1;
                if (notRunning < 2) continue; // gone for ~4 s (not just restarting into another process)
                if (launchId != _launchId) return;
                _watched.Remove(g.Key);
                if (!ReturnHomeRules.GoHome(playerIn, front, _host.UsedSince(lastInFront)))
                {
                    DebugLogger.Log($"[Launch] {g.Name} closed; the player wasn't in it (in front: {front}): staying there");
                    return;
                }
                if (WindowMode.Active)
                {
                    DebugLogger.Log($"[Launch] {g.Name} closed; Scarlett is in its window and stays where it is");
                    return;
                }
                DebugLogger.Log($"[Launch] {g.Name} closed; returning to Home");
                _host.GoTo("home");
                App.ForceForeground();
                return;
            }
        }

        /// <summary>
        /// A game is often not the program that was started: that one is a launcher, a batch file or a shortcut, or a
        /// store client's link, and the game is what it starts. Keep the program the game really runs as, so the
        /// in-game menu, time played and closing the game recognise it from now on.
        /// </summary>
        internal static void NoteProgram(Game g, string? program)
        {
            if (g.IsApp || program == null || !GameIdentity.CanRunAs(program)) return;
            if (GameIdentity.Programs(g).Contains(program, StringComparer.OrdinalIgnoreCase)) return;
            LibraryService.RememberProgram(g, program);
        }

        /// <summary>A press while the game page is the loading screen: the model says what it does (<see cref="Press(string)"/>).</summary>
        public void HandleInput(PadButton b) => _model.Press(b);

        /// <summary>What an action does, by its ID, once the model has moved its own state.</summary>
        private bool Press(string action)
        {
            switch (action)
            {
                case LaunchViewModel.PreviousButton or LaunchViewModel.NextButton: UpdatePromptFocus(); break;
                case LaunchViewModel.ShowWindow: ShowPendingWindow(); break;
                case LaunchViewModel.Answer when _asked != null: AnswerAsked(); break;
                case LaunchViewModel.Answer: AnswerPrompt(_relayed!.Buttons[_model.PromptIndex]); break;
                case LaunchViewModel.BackToLoading:
                    BackToLoadingScreen();
                    break;
                case LaunchViewModel.MouseControls: NextMouseLayout(); break;
                case LaunchViewModel.GoHome: GoHome(); break;
                case LaunchViewModel.ShowLauncher: ShowLauncher(); break;
                case LaunchViewModel.Details: ToggleDetails(); break;
                case LaunchViewModel.Cancel:
                    // Stop covering the screen and go back to the game page (the game may still start; a stream is stopped).
                    if (_streamStop is { } stream) stream.Cancel();
                    else UpdateInstaller.LaunchCancelled();
                    _launching = false;
                    CloseLoadingScreen();
                    _gamePage.ShowPageAgain();
                    break;
                default: return false;
            }
            return true;
        }

        // ── Mouse controls, offered once for a game Steam lists no controller support for ──

        private Game? _offer;
        private DateTime _offerShownAt;
        private string _offerText = "";

        /// <summary>The hint is free for the offer: nothing a launcher shows needs the player.</summary>
        private bool Offering => _launching && _offer != null && _asked == null && _relayed == null && _pendingWindow == null && !LauncherShown;

        private async void OfferMouseControls(Game g, int launchId)
        {
            // async void: an error escaping here would end the app.
            try
            {
                if (!await GameControlsService.ShouldOffer(g) || launchId != _launchId || !_launching) return;
                _offer = g;
                _offerShownAt = default;
                _offerText = L10n.Get("MouseControlsOffer");
                DebugLogger.Log($"[Launch] {g.Name}: offering Mouse controls");
                RefreshOffer();
            }
            catch (Exception ex) { DebugLogger.Log($"[Launch] {g.Name}: no offer of Mouse controls: {ex.Message}"); }
        }

        /// <summary>The offer on the hint line, or off it while a launcher needs the line. Once it could be read it is not made again.</summary>
        private void RefreshOffer()
        {
            if (_offer == null) return;
            if (!Offering)
            {
                if (GpHint.Text == _offerText) GpHint.Visibility = Visibility.Collapsed;
                return;
            }
            GpHint.Text = _offerText;
            GpHint.Visibility = Visibility.Visible;
            if (_offerShownAt == default) _offerShownAt = DateTime.UtcNow;
            else if (_offerShownAt != DateTime.MaxValue && DateTime.UtcNow - _offerShownAt > TimeSpan.FromSeconds(2)) NoteOffered();
        }

        private void NoteOffered()
        {
            GameControlsService.Offered(_offer!);
            _offerShownAt = DateTime.MaxValue;
        }

        /// <summary>X on the offer: Mouse controls on with the first layout, then the next one, then off again.</summary>
        private void NextMouseLayout()
        {
            var g = _offer!;
            if (_offerShownAt != DateTime.MaxValue) NoteOffered();
            string? next = GameControlsService.Chosen(g.Key) != GameControls.Mouse ? MouseLayouts.CityBuilder
                : MouseLayouts.Get(GameControlsService.Saved(g.Key)?.Layout).Id == MouseLayouts.CityBuilder ? MouseLayouts.TopDown : null;
            if (next != null) GameControlsService.Change(g.Key, controls => MouseLayouts.WithLayout(controls, next));
            GameControlsService.Choose(g, next != null ? GameControls.Mouse : GameControls.Own);
            _offerText = next != null ? L10n.Format("MouseControlsOfferOn0", DesktopMapNames.Layout(next)) : L10n.Get("MouseControlsOfferOff");
            UiSound.Play(ElementSoundKind.Invoke);
            RefreshOffer();
        }

        /// <summary>
        /// While Windows asks for administrator permission: the loading screen says so, and the prompt is brought forward if
        /// Windows left it in the background. Once it is gone the loading screen carries on.
        /// </summary>
        /// <param name="asked">Windows asked at the last look already.</param>
        private void FollowPermission(AdminPrompt admin, bool asked)
        {
            var before = _model.Note();
            try
            {
                if (admin.Waiting)
                {
                    if (!asked) _placement.PromptOpened();
                    HandlePrompt(AdminPrompt.Card);
                    if (_start is { Away: true }) return; // from Home the player goes to it with the tile
                    RefreshOffer();
                    if (admin.ShouldBringForward()) BringPromptForward(admin);
                    else _placement.Prompt(admin.InFront);
                    return;
                }
                _placement.PromptAnswered();
                HandlePrompt(null);
            }
            finally { _model.Tell(before); }
        }

        /// <summary>The loading screen makes way first: the prompt then comes up over it.</summary>
        private void BringPromptForward(AdminPrompt admin)
        {
            _placement.Prompt(true);
            admin.BringForward();
        }

        /// <summary>Put the window that may need the player above the loading screen (Y returns).</summary>
        /// <param name="picked">The launcher's window the player went to themselves, shown in place of the one offered.</param>
        private void ShowPendingWindow(LaunchPrompt? picked = null)
        {
            if (picked == null && _pendingWindow is { Permission: true })
            {
                if (_admin != null) BringPromptForward(_admin);
                return;
            }
            if ((picked ?? _pendingWindow) is not LaunchPrompt w || !LaunchMonitor.IsAlive(w.Hwnd)) return;
            // The player may have gone to the window of the question themselves.
            _surfacedAsks = _pendingWindow is { } asking && LaunchMonitor.SameProcess(asking.Hwnd, w.Hwnd) ? asking.Asks : w.Asks;
            _surfacedTakesPad = SteamQuestionWindow.IsBigPicture(w.Title);
            _answeredAt = null;
            if (_relayed is { Native: false } or { Answer: not null }) { _relayed = null; HideCard(); }
            _placement.Show(w.Hwnd);
            GpHint.Text = L10n.Format("Message0UseTouchControllerYReturns", w.Owner);
            GpHint.Visibility = Visibility.Visible;
            _host.ShowToast(GpHint.Text); // the line itself is on the loading screen, which has just gone
            DebugLogger.Log($"[Launch] showing {w.Owner} window \"{w.Title}\" (in front: {LaunchMonitor.SameProcess(LaunchMonitor.Foreground, w.Hwnd)})");
        }

        /// <summary>
        /// A question of Steam's can be inside its main window, which stays open once it is answered: the loading screen comes
        /// back by itself then. A moment later than the answer, as Steam may ask the next thing right after.
        /// </summary>
        private void ReturnOnceAnswered(Game g, SteamQuestion asks)
        {
            if (asks != SteamQuestion.None) { _answeredAt = null; return; }
            _answeredAt ??= DateTime.UtcNow;
            if (DateTime.UtcNow - _answeredAt < TimeSpan.FromSeconds(3)) return;
            DebugLogger.Log($"[Launch] {g.Name}: Steam has its answer; showing the loading screen again");
            BackToLoadingScreen();
        }

        /// <summary>The player, or Steam having its answer, brings the loading screen back over the launcher's window.</summary>
        private void BackToLoadingScreen()
        {
            _placement.Return(takeFront: true);
            LauncherAway();
        }

        /// <summary>No launcher's window has the screen any more: what was noted about it goes, and the line about it.</summary>
        private void LauncherAway()
        {
            _surfacedAsks = SteamQuestion.None;
            GpHint.Visibility = Visibility.Collapsed;
            DesktopControlsService.LoadingScreenChanged();
        }

        /// <summary>Show / update / clear whatever needs the player right now.</summary>
        private void HandlePrompt(LaunchPrompt? p)
        {
            if (_start is { Away: true } away)
            {
                // Nothing is drawn: the game's tile says so, and one notice. The question is on the screen once it shows again.
                _awayPrompt = p;
                bool needs = p is { OnItsWay: not null } ? false : p is { Native: true } or { Alert: true } or { FolderLauncher: true } or { Permission: true };
                TellNeeds(away, needs ? p!.Owner : null, $"{p?.Hwnd}{p?.Heading}{p?.Title}");
                return;
            }
            if (p == null || p is { Native: true, Answer: null }) _pendingWindow = null;
            if (p == null)
            {
                if (_relayed != null) { _relayed = null; HideCard(); }
                if (!LauncherShown) GpHint.Visibility = Visibility.Collapsed;
                return;
            }

            if (p.Answer != null)
            {
                // Steam's question with its options: Y shows it in Steam all the same, and the card isn't drawn behind that.
                bool same = _relayed is { Answer: not null } shown && shown.Question == p.Question;
                if (same && p.OnItsWay == null && _relayed!.OnItsWay != null) return; // looked at just before it was answered
                _pendingWindow = p;
                NoteAskedInShown(p);
                if (!LauncherShown && !(same && _relayed!.OnItsWay == p.OnItsWay)) ShowRelayedPrompt(p);
                return;
            }
            if (p.Native)
            {
                if (_relayed?.Hwnd != p.Hwnd || _relayed.Buttons.Count != p.Buttons.Count) ShowRelayedPrompt(p);
                return;
            }

            // A launcher's own window has been up a while: it may want input (sign-in, update), or it may
            // just be its normal UI. Never cover the loading screen with it; offer it instead.
            _pendingWindow = p;
            NoteAskedInShown(p);
            if (p.Alert)
            {
                // Probably an error or a question (from the game itself, or Xbox): say so on the loading screen.
                if (!LauncherShown && (_relayed?.Hwnd != p.Hwnd || _relayed.Heading != p.Heading)) ShowRelayedPrompt(p);
                return;
            }
            if (_relayed is { Native: false }) { _relayed = null; HideCard(); }
            if (!LauncherShown)
            {
                ButtonGlyph.Say(GpHint, p.Hint ?? L10n.FormatMarked("0IsOpenAndMayNeedYouPressY", p.Owner));
                GpHint.Visibility = Visibility.Visible;
            }
        }

        /// <summary>Steam asks in the window the player opened before it did.</summary>
        private void NoteAskedInShown(LaunchPrompt p)
        {
            if (p.Hwnd != _placement.Launcher || p.Asks == SteamQuestion.None || _surfacedAsks != SteamQuestion.None) return;
            _surfacedAsks = p.Asks;
            DesktopControlsService.LoadingScreenChanged();
        }

        private void ShowRelayedPrompt(LaunchPrompt p)
        {
            _relayed = p;
            string title = p.Native ? (p.Title.Length > 0 ? p.Title : p.Owner)
                : p.Heading ?? L10n.Format("0OpenedAWindow", p.Title.Length > 0 && p.Title != p.Owner ? p.Title : p.Owner);
            string owner = L10n.Format(p.Asks != SteamQuestion.None ? "0Asks" : p.Native ? "0RelayedByScarlett" : "0NeedsYou", p.Owner);
            // What can't be read here is said to be so, with the way to the window.
            string text = p.Native || p.Text.Length > 0 ? p.Text : L10n.Get("ItMayBeAnErrorSignInOrAQuestion");
            DrawCard(new LaunchPromptInfo(p.Native, owner, title, text, p.Native ? p.Buttons.Select(b => b.Label).ToList() : new[] { p.Asks != SteamQuestion.None ? L10n.Format("Show0", p.Owner) : L10n.Get("ShowIt") }) { Start = p.Start, OnItsWay = p.OnItsWay },
                () => { if (p.Native) AnswerPrompt(p.Buttons[_model.PromptIndex]); else ShowPendingWindow(); });
            if (p.OnItsWay != null) return;
            UiSound.Play(ElementSoundKind.Show);
            if (p.Answer != null) DebugLogger.Log($"[Launch] Steam's question is on the card: {p.Asks}");
            else DebugLogger.Log(p.Native
                ? $"[Launch] relaying dialog from {p.Owner}: \"{p.Title}\" ({p.Buttons.Count} buttons)"
                : $"[Launch] {p.Owner} window may need the player: \"{p.Title}\"");
        }

        /// <summary>The one card: who asks, the question, and its options below each other, on the one the question starts on.</summary>
        /// <param name="press">A tap on an option, once it is the one picked.</param>
        private void DrawCard(LaunchPromptInfo card, Action press)
        {
            _model.NewPrompt();
            GpPromptOwner.Text = card.Owner;
            GpPromptOwner.Visibility = card.Owner.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            GpPromptTitle.Text = card.Title;
            GpPromptText.Text = card.Text;
            GpPromptText.Visibility = card.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            GpPromptButtons.Children.Clear();
            _promptButtons.Clear();
            for (int i = 0; i < card.Buttons.Count; i++)
            {
                int index = i;
                bool tick = card.IsTick(i);
                // A second line is a note on the option (a command link's).
                var lines = card.Buttons[i].Split('\n', 2);
                var label = new TextBlock { Text = lines[0], FontSize = TypeRamp.BodyLarge, FontWeight = tick ? TypeRamp.Regular : TypeRamp.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.WrapWholeWords };
                if (lines.Length > 1)
                {
                    label.Inlines.Add(new Microsoft.UI.Xaml.Documents.LineBreak());
                    label.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = lines[1], FontSize = TypeRamp.BodySmall, FontWeight = TypeRamp.Regular });
                }
                bool quiet = Quiet;
                var line = new Grid { ColumnSpacing = 12 };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                line.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(label, 1);
                line.Children.Add(label);
                if (quiet && !tick)
                {
                    var a = PadPanel.Glyph("A", ink: PickedInk, dark: true);
                    a.Visibility = Visibility.Collapsed;
                    line.Children.Add(a);
                }
                if (tick) line.Children.Add(new FontIcon { Glyph = TickGlyph(card), FontSize = TypeRamp.BodyLarge });
                var b = new Border
                {
                    MinHeight = 44, Padding = new Thickness(18, 8, 18, 8), CornerRadius = Shape.CornerMedium,
                    Background = tick ? NoRing : new SolidColorBrush(Palette.LightAt(Theming.Opacity.Fill)),
                    BorderThickness = Shape.FocusRingThickness, BorderBrush = NoRing,
                    Child = line,
                };
                if (card.OnItsWay is { } picked && picked != i) b.Opacity = 0.4;
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, card.Buttons[i]);
                b.Tapped += (_, e) =>
                {
                    e.Handled = true;
                    if (card.OnItsWay != null) return;
                    var before = _model.Note();
                    _model.Pick(index);
                    UpdatePromptFocus();
                    press();
                    _model.Tell(before);
                };
                _promptButtons.Add(b);
                GpPromptButtons.Children.Add(b);
            }
            if (card.OnItsWay is { } sent)
                GpPromptButtons.Children.Add(new TextBlock { Text = L10n.Format("Telling01", _relayed?.Owner ?? "", card.Buttons[sent].Split('\n')[0]), FontSize = TypeRamp.BodyLarge,
                    Foreground = GpHint.Foreground, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.WrapWholeWords });
            UpdatePromptFocus();
            // The options scroll past what fits under the title.
            GpPromptScroll.MaxHeight = card.Text.Length > 0 ? 172 : 268;
            _gamePage.MakeRoomForCard(true);
            FollowKeys();
            // While a question waits for its answer, nothing else goes on. Beside a window that may need the player, it may.
            ShowStage(!card.Native);
            GpPromptCard.Visibility = Visibility.Visible;
            ShowDetails();
            _host.RefreshPageHints();
        }

        private void HideCard()
        {
            FollowKeys();
            GpPromptCard.Visibility = Visibility.Collapsed;
            ShowStage(true);
            _gamePage.MakeRoomForCard(false);
            ShowDetails();
            _host.RefreshPageHints();
        }

        private static string TickGlyph(LaunchPromptInfo card) => card.Ticked == true ? "\uE73A" : "\uE739";

        private void ShowTick(LaunchPromptInfo card)
        {
            if (_promptButtons.LastOrDefault()?.Child is Grid line && line.Children.OfType<FontIcon>().FirstOrDefault() is { } icon) icon.Glyph = TickGlyph(card);
        }

        private void UpdatePromptFocus()
        {
            for (int i = 0; i < _promptButtons.Count; i++)
            {
                bool picked = i == _model.PromptIndex && _model.Prompt is not { OnItsWay: not null };
                _promptButtons[i].BorderBrush = picked ? RingBrush : NoRing;
                if (Quiet) PaintOption(_promptButtons[i], picked);
            }
            if (_model.PromptIndex >= 0 && _model.PromptIndex < _promptButtons.Count)
                _promptButtons[_model.PromptIndex].StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
        }

        private void AnswerPrompt(PromptButton button)
        {
            if (_relayed is { Answer: { } pass } asked)
            {
                // The card stays until Steam shows that it has the answer.
                int option = _model.PromptIndex;
                if (!pass(option)) return;
                UiSound.Play(ElementSoundKind.Invoke);
                _pendingWindow = asked with { OnItsWay = option };
                ShowRelayedPrompt(_pendingWindow);
                return;
            }
            DebugLogger.Log($"[Launch] answering dialog: {button.Label}");
            LaunchMonitor.Click(button);
            UiSound.Play(ElementSoundKind.Invoke);
            _relayed = null;
            HideCard();
        }
    }
}
