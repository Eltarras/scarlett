using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Services.Streaming;
using Scarlett.Surfaces.Themes;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Streaming a title from the game page, or remote play without one from the Library: the same loading screen as a
    /// game's, over a way of its own. There is no launcher to watch and no library game: a console is made ready and Xbox's web player
    /// is opened (XboxPlayerWindow), or a PC is, which starts the game, and Moonlight shows it (PcHostStreams), or the player's own
    /// PlayStation app is opened (PlayStationRemote), or GeForce NOW in NVIDIA's app or on its website (GeForceNowPlayer), and the screen is handed over once its window is up. B stops all of it, and nothing opens afterwards.
    /// </summary>
    internal sealed partial class LaunchSurface
    {
        /// <summary>How long a stream gets to open, a console's waking up included, and the player's window on its own.</summary>
        private static readonly TimeSpan StreamLimit = TimeSpan.FromSeconds(100), PlayerWindowLimit = TimeSpan.FromSeconds(30);
        /// <summary>How long the loading screen says why the console couldn't be made ready, before remote play opens all the same.</summary>
        private static readonly TimeSpan NoteTime = TimeSpan.FromSeconds(3.5);

        /// <summary>Stops the stream being opened; null while none is.</summary>
        private CancellationTokenSource? _streamStop;

        public async void Stream(StreamRoute route, StreamTitle title)
        {
            if (_launching || !_gamePage.IsOpen || ThemePreview.Holds(PreviewGate.Launch)) return;
            // Remote play without a game, on Xbox's own page, is named by its title alone: it is the route's name too.
            bool playStation = route.Kind == PlayRoute.PlayStation; // named by the app, which is what is open
            string name = playStation ? route.TargetName : title.Name == route.TargetName ? title.Name : L10n.Format("Game0On1", title.Name, StreamRoutes.Describe(route));
            var game = StreamSession.GameFor(route, title, name);
            if (StreamSession.ReturnTo(game)) { _gamePage.Close(); return; }
            // Said before a console is woken for nothing.
            bool pc = route.Kind == PlayRoute.PcHost, geForceNow = route.Kind == PlayRoute.GeForceNow;
            bool website = geForceNow && route.TargetId == GeForceNow.WebTargetId;
            bool app = playStation || geForceNow && !website; // one of the player's own
            string? cant = !pc && !app && XboxPlayerWindow.EdgePath() == null ? website ? "GeForceNowNeedsEdge" : "StreamNeedsEdge" : !NetworkInterface.GetIsNetworkAvailable() ? "StreamNeedsInternet" : null;
            if (cant != null) { _host.ShowToast(L10n.Get(cant), NoticeKind.Error); return; }

            _homeFeed.SuspendRunningOtherThan(game); // a game in the background is suspended first, as for another game
            if (_start != null) DropStart(null); // a game the player left while it was starting ends for the stream
            var starting = _model.Note();
            _launching = true;
            _relayed = null;
            _pendingWindow = null;
            _offer = null;
            _gamePage.ShowLoadingScreen();
            GpPromptCard.Visibility = Visibility.Collapsed;
            GpStageText.Visibility = GpStageBar.Visibility = Visibility.Visible; // a game's start may have hidden them
            ShowTime(null);
            GpHint.Visibility = Visibility.Collapsed;
            ShowCloudSaves(CloudSaves.Unknown);
            _model.Start(L10n.Get("Starting"));
            GpStageText.Text = _model.Stage;
            GpStageBar.Value = _model.Progress;
            _model.Tell(starting);
            _gamePage.Refresh();
            _placement.Open();
            int launchId = ++_launchId;
            bool handedOver = false, opened = false;
            string? failure = null;
            var stop = _streamStop = new CancellationTokenSource(pc ? PcHostStreams.StartLimit : StreamLimit);
            bool Still() => launchId == _launchId && _launching && _gamePage.IsOpen;
            void Say(string stage, double progress)
            {
                if (!Still()) return;
                _model.Advance(stage, progress);
                GpStageText.Text = _model.Stage;
                GpStageBar.Value = _model.Progress;
            }
            // From another thread.
            void SaySoon(string stage, double progress) => GpStageText.DispatcherQueue.TryEnqueue(() => Say(stage, progress));
            // Waits for one step with the loading screen kept up, and stops it when the player has left meanwhile.
            async Task<T> Step<T>(Task<T> step)
            {
                while (!step.IsCompleted)
                {
                    await Task.WhenAny(step, Task.Delay(350));
                    if (!Still()) stop.Cancel();
                    else _placement.Keep(Array.Empty<IntPtr>(), Array.Empty<IntPtr>(), IntPtr.Zero);
                }
                return await step;
            }
            try
            {
                UiSound.Play(ElementSoundKind.Invoke);
                DebugLogger.Log($"[Stream] {title.Name}: starting on {route.Kind} ({route.Reach})");
                await StreamSession.CloseAsync(); // one stream at a time: another title's, or one left from before
                if (route.Kind == PlayRoute.XboxConsole
                    && await Step(StreamRoutes.Consoles.PrepareAsync(route, title, step => Say(step, Math.Min(0.6, _model.Progress + 0.15)), stop.Token)) is string note)
                {
                    DebugLogger.Log($"[Stream] {title.Name}: the console isn't ready ({note}); opening remote play all the same");
                    Say(note, 0.6);
                    await Step(DelayAsync(NoteTime, stop.Token));
                }
                stop.Token.ThrowIfCancellationRequested();
                if (!Still()) return; // the page was closed some other way
                if (playStation || geForceNow) Say(L10n.Format("Opening0", route.TargetName), 0.7);
                else if (!pc) Say(L10n.Get(route.Kind == PlayRoute.XboxCloud ? "OpeningXboxCloudGaming" : "OpeningXboxRemotePlay"), 0.7);
                IntPtr window;
                if (pc)
                {
                    // Taken as the stream's before anything can stop this, so that it is closed with it.
                    var moonlight = await Step(Task.Run(() => StreamRoutes.Pcs.StartAsync(route, title, SaySoon, stop.CancelAfter, stop.Token), stop.Token));
                    opened = true;
                    StreamSession.Started(moonlight);
                    Say(L10n.Format("OpeningStreamFrom0", StreamRoutes.Describe(route)), 0.85);
                    window = await Step(PictureAsync(moonlight, stop.Token));
                    if (window == IntPtr.Zero)
                    {
                        PcHostStreams.StreamDidntOpen(route);
                        string how = moonlight.HasExited ? $"Moonlight ended ({moonlight.ExitCode})" : "Moonlight is still there";
                        DebugLogger.Log($"[Stream] {title.Name}: no picture came; {how}; {await Task.Run(Moonlight.Problems)}");
                        failure = L10n.Format("NoPictureFrom0", route.TargetName);
                    }
                }
                else if (app)
                {
                    string program = (geForceNow ? GeForceNowPlayer.Program : PlayStationRemote.Installed.FirstOrDefault(i => i.App.Id == route.TargetId)?.Program) is { } found && File.Exists(found)
                        ? found : throw new StreamRefusedException(L10n.Format("Launcher0NotInstalled", route.TargetName));
                    var programs = geForceNow ? GeForceNow.Programs(program) : [program];
                    // One that is open already is brought up instead: a second one would want the same console.
                    bool running = await Step(Task.Run(() => GameSession.MainWindow(StreamSession.ProcessIdsOf(programs).ToHashSet()) != IntPtr.Zero, stop.Token));
                    opened = !running; // one the player had open isn't closed when they go back
                    StreamSession.Started(programs, running ? null : await Step(Task.Run(() => geForceNow ? GeForceNowPlayer.Start(program) : PlayStationRemote.Start(program), stop.Token)), lingers: geForceNow);
                    window = await Step(PlayerWindowAsync(stop.Token));
                    if (window == IntPtr.Zero) failure = L10n.Format("CouldnTOpen0", route.TargetName);
                }
                else
                {
                    opened = true;
                    if (website) GeForceNowPlayer.OpenWebsite();
                    else XboxPlayerWindow.Open(route.Kind == PlayRoute.XboxCloud && route.TitleRef is { } product
                        ? XboxWebPlayer.CloudLaunchUrl(product, title.Name, CultureInfo.CurrentUICulture.Name)
                        : XboxWebPlayer.RemotePlayUrl(CultureInfo.CurrentUICulture.Name));
                    window = await Step(PlayerWindowAsync(stop.Token));
                }
                if (Still() && window != IntPtr.Zero)
                {
                    handedOver = true;
                    StreamSession.Opened(game, window);
                    LaunchMonitor.LockForeground(false);
                    LaunchMonitor.BringToFront(window);
                    CloseLoadingScreen();
                    DebugLogger.Log($"[Stream] {title.Name} is up; handing over");
                    if (!playStation && !geForceNow) StreamRoutes.Remember(title, route); // their picks are kept on their own, and only made by the player
                    ReturnHomeWhenStreamCloses(title.Name, launchId, pc);
                    await Task.Delay(300);
                }
            }
            catch (OperationCanceledException) { } // the player left, or it took too long: told apart below
            catch (StreamRefusedException ex)
            {
                DebugLogger.Log($"[Stream] {title.Name}: {ex.Message.Replace(route.TargetName, "the PC")}"); // no names of the player's PCs in the log
                failure = ex.Message;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Stream] {title.Name} failed: {ex.GetType().Name} {ex.Message}");
                failure = L10n.Format("CouldNotStartGame", title.Name, ex.Message);
            }
            finally
            {
                if (_streamStop == stop) _streamStop = null;
                stop.Dispose();
                if (opened && !handedOver) _ = StreamSession.CloseAsync();
                if (launchId == _launchId)
                {
                    var ending = _model.Note();
                    CloseLoadingScreen();
                    bool wasLaunching = _launching;
                    _launching = false;
                    _model.Tell(ending);
                    if (handedOver) _gamePage.Close();
                    else if (_gamePage.IsOpen && wasLaunching)
                    {
                        _gamePage.ShowPageAgain();
                        _host.ShowToast(failure ?? L10n.Format("StreamOf0DidntOpen", title.Name), NoticeKind.Error);
                    }
                }
            }
        }

        private static async Task<bool> DelayAsync(TimeSpan time, CancellationToken ct)
        {
            await Task.Delay(time, ct);
            return true;
        }

        /// <summary>The player's window once it is up and has had a moment to draw; zero when none came.</summary>
        private static async Task<IntPtr> PlayerWindowAsync(CancellationToken ct)
        {
            for (var until = DateTime.UtcNow + PlayerWindowLimit; DateTime.UtcNow < until;)
            {
                await Task.Delay(350, ct);
                if (await Task.Run(StreamSession.FindWindow, ct) == IntPtr.Zero) continue;
                await Task.Delay(900, ct);
                // The one there now: Edge may have replaced the first one going full screen.
                if (await Task.Run(StreamSession.FindWindow, ct) is var window && window != IntPtr.Zero) return window;
            }
            return IntPtr.Zero;
        }

        /// <summary>Moonlight's window with the PC's picture once it is up; zero when none came, or Moonlight ended.</summary>
        private static async Task<IntPtr> PictureAsync(Process moonlight, CancellationToken ct)
        {
            for (var until = DateTime.UtcNow + PlayerWindowLimit; DateTime.UtcNow < until && !moonlight.HasExited;)
            {
                await Task.Delay(350, ct);
                if (await Task.Run(() => StreamSession.PictureWindow(moonlight), ct) is var window && window != IntPtr.Zero) return window;
            }
            return IntPtr.Zero;
        }

        /// <summary>When the stream's window closes, Scarlett comes up at Home if it is what the player was in, as after a game (<see cref="ReturnHomeRules"/>).</summary>
        private async void ReturnHomeWhenStreamCloses(string name, int launchId, bool pc)
        {
            try
            {
                bool playerIn = true;
                long lastInFront = Environment.TickCount64;
                while (launchId == _launchId)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2));
                    bool menuOverGame = _host.MenuOverGame;
                    var (open, front) = await Task.Run(() => StreamSession.Look(menuOverGame));
                    if (launchId != _launchId) return;
                    playerIn = ReturnHomeRules.StillIn(playerIn, front, held: open);
                    if (front == TitleFront.Title) lastInFront = Environment.TickCount64;
                    if (open) continue;
                    if (pc) DebugLogger.Log($"[Stream] {name}: Moonlight has closed; {await Task.Run(Moonlight.Problems)}");
                    bool home = ReturnHomeRules.GoHome(playerIn, front, _host.UsedSince(lastInFront));
                    DebugLogger.Log($"[Stream] {name} closed; {(home ? "returning to Home" : $"the player wasn't in it (in front: {front}): staying there")}");
                    if (!home) return;
                    _host.GoTo("home");
                    App.ForceForeground();
                    return;
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Stream] {name}: the watch on its window ended: {ex.GetType().Name} {ex.Message}"); }
        }
    }
}
