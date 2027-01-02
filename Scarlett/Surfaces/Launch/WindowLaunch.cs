using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using Scarlett.Services.SaveBackups;
using Scarlett.Services.Updates;
using Scarlett.Models;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>What <see cref="WindowLaunch"/> tells the window that starts a game through it.</summary>
    internal sealed class WindowLaunchParts
    {
        /// <summary>The line at the window's bottom while a game starts; null when it is over.</summary>
        public required Action<string?> Progress;
        public required Action<string, NoticeKind> Say;
        /// <summary>A question, the word for yes, and what yes does.</summary>
        public required Action<string, string, Action> Ask;
        /// <summary>Plays the game from its page in full screen, which has the pages for what must be settled before it starts.</summary>
        public required Action<Game> PlayThere;
    }

    /// <summary>
    /// Play from Scarlett's window. The same steps as <see cref="LaunchSurface"/>, without its loading screen: on the desktop
    /// a store's own window may be seen, and answered with the mouse, so nothing is covered, relayed or kept in front.
    /// </summary>
    internal sealed class WindowLaunch
    {
        private readonly HomeFeed _feed;
        private readonly WindowLaunchParts _window;
        private bool _stopped;

        public WindowLaunch(HomeFeed feed, WindowLaunchParts window)
        {
            _feed = feed;
            _window = window;
        }

        /// <summary>The game being started, until its window is up.</summary>
        public Game? Starting { get; private set; }

        /// <summary>The window goes: a game that is starting goes on by itself.</summary>
        public void Stop() => _stopped = true;

        /// <summary>Back to the game when it runs, out of Quick Resume when it is suspended, and started otherwise.</summary>
        public async void Play(Game g)
        {
            if (Starting != null) return;
            HomeFeed.ConfirmOpen(); // what has ended since it was shown starts as usual
            switch (HomeFeed.RunState(g))
            {
                case GameRunState.Suspended: await ResumeAsync(g); return;
                case GameRunState.Running when _feed.TryReturnToRunning(g): return;
            }
            // As LaunchSurface.Launch, in its order.
            switch (GameUpdates.WhenPlayed(g))
            {
                case PlayAnswer.StillUpdating: _window.Say(L10n.Format("0IsStillUpdating", g.Name), NoticeKind.Error); return;
                case PlayAnswer.AskToContinue or PlayAnswer.AskToFinish: _window.PlayThere(g); return;
            }
            if (EpicHandovers.StopsPlay(g)) { _window.PlayThere(g); return; }
            if (!SaveBackupService.MayStart(g)) { _window.Say(L10n.Format("SavesOf0AreBeingRestored", g.Name), NoticeKind.Error); return; }
            if (SteamAccountSwitch.SwitchForOrNull(g) is { } account && SteamAccountSwitch.GameInTheWay(g) is { } inTheWay)
            {
                if (inTheWay.Game is not { } other) { _window.Say(L10n.Format("Close0FirstToSwitchSteam", inTheWay.Name), NoticeKind.Error); return; }
                _window.Ask(L10n.Format("Close0AndSwitchSteamTo1", inTheWay.Name, account.Shown), L10n.Get("CloseAndSwitch"), async () =>
                {
                    if (await SteamAccountSwitch.CloseAsync(other)) Play(g);
                    else _window.Say(L10n.Format("WindowsDidntLetScarlettClose0", inTheWay.Name), NoticeKind.Error);
                });
                return;
            }
            await StartAsync(g);
        }

        private async Task ResumeAsync(Game g)
        {
            Starting = g;
            _window.Progress(L10n.Get("Starting"));
            long? took = null;
            try
            {
                _feed.SuspendRunningOtherThan(g);
                took = await QuickResume.ResumeAsync(g.Key);
            }
            catch (Exception ex) { DebugLogger.Log($"[QuickResume] resuming {g.Name} from the window failed: {ex}"); }
            Over();
            if (took == null) _window.Say(L10n.Format("CouldntBring0Back", g.Name), NoticeKind.Error);
        }

        private async Task StartAsync(Game g)
        {
            Starting = g;
            _window.Progress(L10n.Get("Starting"));
            bool up = false;
            string? failure = null;
            int refusedAs = -1; // a LegendaryRefusal, from its own thread
            var since = Stopwatch.StartNew();
            try
            {
                _feed.SuspendRunningOtherThan(g);
                PowerService.LaunchStarted(g);
                await QuickResume.MakeRoomAsync();
                var at = DateTime.UtcNow;
                GamePresets.Launching(g);
                PreloadLaunchers.PlayerOpens();
                // The version the player always wants. Without one Steam asks, in a window of its own that nothing covers here.
                var versions = SteamVersionChoice.Question(g);
                var windowsBefore = LaunchMonitor.WindowsNow();
                var steamLog = LaunchMonitor.SteamLogNow(g);
                var cloudLog = SteamCloudSaves.Starting(g); // followed on after the game closes, for an upload that fails
                int? started = await LibraryService.LaunchAsync(g, step => { if (!_stopped) _window.Progress(step); }, reason => Volatile.Write(ref refusedAs, (int)reason),
                    SteamVersionChoice.Always(g, versions));
                var monitor = new LaunchMonitor(g, started, at) { SteamLog = steamLog, CloudLog = cloudLog, WindowsBefore = windowsBefore };
                var limit = TimeSpan.FromMinutes(g.IsApp ? 0.5 : 10);
                while (!_stopped && monitor.Elapsed < limit) // without updates, questions and sleep
                {
                    await Task.Delay(500);
                    PreloadLaunchers.PlayerOpens(); // a launcher started ahead may come to the front for this game
                    var stage = await Task.Run(monitor.Poll);
                    PowerService.LaunchSaw(monitor.GameProcesses);
                    if (Volatile.Read(ref refusedAs) is int reason and >= 0) { Refused(g, (LegendaryRefusal)reason); break; }
                    failure = stage.Failure;
                    if (failure != null) break;
                    if (stage.GameWindow != IntPtr.Zero)
                    {
                        up = true;
                        LaunchMonitor.BringToFront(stage.GameWindow);
                        LaunchSurface.NoteProgram(g, monitor.GameProgram);
                        break;
                    }
                    if (!_stopped) _window.Progress(stage.Text);
                }
                if (!up && !_stopped && failure == null && refusedAs < 0 && !g.IsApp) failure = L10n.Format("Message0DidnOpenWindowCheckApp", g.Name);
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == ProgramStart.Cancelled)
            {
                failure = L10n.Format("0NotStartedNoPermission", g.Name);
            }
            catch (SteamSignInNeededException ex)
            {
                failure = ex.Message;
                SteamAccountSwitch.ShowSteam();
            }
            catch (Exception ex) { failure = L10n.Format("CouldNotStartGame", g.Name, ex.Message); }
            PowerService.LaunchOver(up);
            DebugLogger.Log($"[Window] {g.Name}: {(up ? "is up" : failure ?? "left to start by itself")} after {since.Elapsed.TotalSeconds:0} s");
            Over();
            if (failure != null) _window.Say(failure, NoticeKind.Error);
        }

        private void Over()
        {
            Starting = null;
            _window.Progress(null);
        }

        private void Refused(Game g, LegendaryRefusal why)
        {
            if (why != LegendaryRefusal.OutOfDate)
            {
                _window.Say(L10n.Format(why is LegendaryRefusal.SignIn or LegendaryRefusal.SignedOut ? "EpicSignInKept0FromStarting" : "EpicCouldntStart0", g.Name), NoticeKind.Error);
                return;
            }
            var item = new StoreItem { Id = g.SourceId, Title = g.Name, Source = g.Source, CoverUrl = g.LocalCover, HeroUrl = g.LocalHero };
            if (DownloadManager.Find(item) is { Active: true }) _window.Say(L10n.Format("0IsStillUpdating", g.Name), NoticeKind.Error);
            else _window.Ask(L10n.Format("0NeedsAnUpdateBeforeItStarts", g.Name), L10n.Get("UpdateNow"), () => DownloadManager.Start(item));
        }
    }
}
