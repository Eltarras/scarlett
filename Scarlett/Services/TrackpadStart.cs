using Microsoft.UI.Dispatching;
using Scarlett.Models;
using Scarlett.Services.FrameLimiter;
using Scarlett.Services.Library;
using Scarlett.Services.MouseControls;
using Scarlett.Services.Power;
using Scarlett.Services.Sleep;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// Enhanced trackpad (Settings → Controller, experimental, Legion Go 2): Windows leaves out the first tenth of a second
    /// of every stroke on the trackpad, and Scarlett sends it instead (<see cref="TrackpadStartRules"/>). This decides when:
    /// <see cref="TrackpadStartGate"/>, asked again at each change of the window in front, of the settings and of desktop
    /// controls, when a game starts and when Quick Resume suspends one or lets it go, never on a timer. What takes a look at other
    /// programs (administrator, anti-cheat) is found out off the UI thread, and nothing is sent until it is known.
    /// While a game with anti-cheat is suspended nothing is sent at all; over Scarlett's own screens the pointer is put in its
    /// new place instead (<see cref="TrackpadPlaceRules"/>), and before such a game runs again that has stopped
    /// (<see cref="LettingGo"/>). UI thread unless said otherwise.
    /// </summary>
    internal static class TrackpadStart
    {
        private static DispatcherQueue? _dispatcher;
        private static bool _on, _lent;
        private static int _ask;
        private const long LookAgainMs = 1000;
        private static string _state = "";
        private static long _lookedAt;
        private static int _heardX, _heardY, _heardPlace, _heardPosted;
        private static string? _game; // the key of the one in front

        private static string? Device => LegionModel.Current?.Id;

        /// <summary>Whether the setting is there on this device and channel.</summary>
        internal static bool Offered => TrackpadStartGate.Offered(ExperimentalFeatures.Channel, Device);
        internal static bool PalmOffered => TrackpadStartGate.Offered(ExperimentalFeatures.Channel, Device, ExperimentalFeature.TrackpadPalmRejection);

        /// <summary>Start with the UI thread's dispatcher (MainWindow).</summary>
        internal static void Start(DispatcherQueue dispatcher)
        {
            // Known for the whole run; elsewhere this costs nothing at all.
            if (Device != TrackpadStartGate.Go2) return;
            _dispatcher = dispatcher;
            TrackpadStartInput.MouseHeard = Heard;
            TrackpadStartInput.MouseLeft = () => dispatcher.TryEnqueue(() => { if (!_on) Lend(false); });
            TrackpadStartInput.PointerHidden = () => PointerHider.Parked;
            TrackpadStartInput.Landed = Landed;
            TrackpadStartInput.RightStick = () => BackgroundGamepad.RightHand.Stick;
            WindowsTouchpad.Changed = TrackpadStartInput.ReadAgain;
            WindowsTouchpad.PlayersAgain = (asked, speed, acceleration) => dispatcher.TryEnqueue(() => { if (_dispatcher != null) RowsBack(asked, speed, acceleration); });
            ForegroundMonitor.Changed += Refresh;
            SettingsStore.Changed += Later;
            QuickResume.Changed += Later;
            OverlayService.DisplayChanged += Display;
            SleepCoordinator.ActiveChanged += Sleeping;
            GameControlsService.Checked += CheckedGame;
            Refresh();
        }

        /// <summary>Scarlett is closing.</summary>
        internal static void Stop()
        {
            if (_dispatcher == null) return;
            _dispatcher = null;
            ForegroundMonitor.Changed -= Refresh;
            SettingsStore.Changed -= Later;
            QuickResume.Changed -= Later;
            OverlayService.DisplayChanged -= Display;
            SleepCoordinator.ActiveChanged -= Sleeping;
            GameControlsService.Checked -= CheckedGame;
            Interlocked.Increment(ref _ask);
            TrackpadStartInput.Stop();
            BackgroundGamepad.SetGlideWatch(false);
            var (speed, acceleration) = WindowsTouchpad.Close();
            RowsBack(TrackpadWants.Nothing, speed, acceleration);
        }

        private static void Later() => _dispatcher?.TryEnqueue(Refresh);
        private static void CheckedGame(string key) { if (GameTrackpads.Of(key).Enhanced) Later(); }

        private static void Display(bool on) { if (!on) TrackpadStartInput.EndGlide(GlideEnd.Sleep); }
        private static void Sleeping() { if (SleepCoordinator.Active) TrackpadStartInput.EndGlide(GlideEnd.Sleep); }

        /// <summary>How far a flick glides on in a game, by its key (Game.Key). Its own choice: Scarlett's and the desktop's doesn't count there.</summary>
        internal static TrackpadGlideLength GameTrackball(string? gameKey) => TrackpadGlideRules.LengthOf(GameTrackpads.Of(gameKey).Trackball);

        /// <summary>
        /// Quick Resume is about to let a suspended game run again, which may have anti-cheat: once this returns, the pointer
        /// isn't placed any more. Looked at again afterwards, also for when the game couldn't be let go. Any thread.
        /// </summary>
        internal static void LettingGo()
        {
            if (_dispatcher == null) return;
            TrackpadStartInput.LettingGo();
            Later();
        }

        private static bool? _windowsPalm;

        /// <summary>Windows' own palm rejection off while desktop controls are on; the first time also what a run that crashed left behind.</summary>
        private static void Palm()
        {
            bool off = WindowsPalmRules.OffNow(SettingsStore.Data.TrackpadPalmRejection, PalmOffered, DesktopControlsService.Active);
            if (_dispatcher == null || _windowsPalm == off) return;
            _windowsPalm = off;
            WindowsTouchpad.SetPalm(off, Windows.Storage.ApplicationData.Current.LocalFolder.Path);
        }

        /// <summary>Trackpad speed and Pointer acceleration, while Enhanced trackpad is on: in Windows' own settings, everywhere.</summary>
        private static void Pointer()
        {
            if (_dispatcher == null) return;
            var data = SettingsStore.Data;
            WindowsTouchpad.Want(data.EnhancedTrackpad && Offered
                ? new TrackpadWants(WindowsTouchpadRules.Speed(data.TrackpadSpeed), data.TrackpadAcceleration) : TrackpadWants.Nothing,
                Windows.Storage.ApplicationData.Current.LocalFolder.Path);
        }

        /// <summary>The player changed it in Windows meanwhile: "As in Windows" or On again, unless the row was moved since.</summary>
        private static void RowsBack(TrackpadWants asked, bool speed, bool acceleration)
        {
            var data = SettingsStore.Data;
            speed &= data.TrackpadSpeed != null && (asked.Speed == null || asked.Speed == data.TrackpadSpeed);
            acceleration &= !data.TrackpadAcceleration;
            if (!speed && !acceleration) return;
            if (speed) data.TrackpadSpeed = null;
            if (acceleration) data.TrackpadAcceleration = true;
            SettingsStore.Save();
        }

        /// <summary>Look again at whether movement may be sent: also after desktop controls went on or off.</summary>
        internal static void Refresh() => Refresh(waits: false);

        /// <summary>A game started: nothing is sent until it is known whether it has anti-cheat, over Scarlett neither.</summary>
        internal static void GameStarted()
        {
            AntiCheatCheck.Forget();
            Refresh(waits: false, started: true);
        }

        /// <param name="waits">Movement already waits for the answer (<see cref="Landed"/>), so it needn't be stopped first.</param>
        private static void Refresh(bool waits, bool started = false)
        {
            Palm();
            Pointer();
            // While Scarlett's window is put away for a moment, who is in front says nothing; the news comes afterwards.
            if (_dispatcher is not { } dispatcher || ForegroundMonitor.Holding) return;
            int ask = Interlocked.Increment(ref _ask);
            var front = GetForegroundWindow();
            uint pid = 0;
            if (front != IntPtr.Zero) GetWindowThreadProcessId(front, out pid);
            bool own = pid == (uint)Environment.ProcessId;
            TrackpadStartInput.ScarlettInFront = own;
            if (own) WindowsTouchpad.Look();
            var facts = new TrackpadStartFacts(SettingsStore.Data.EnhancedTrackpad, ExperimentalFeatures.Channel, Device,
                SettingsStore.Data.EnhancedTrackpad ? Front(front) : ScarlettScreens.IsScreen(front) ? TrackpadFront.Scarlett : TrackpadFront.Unknown,
                DesktopControlsService.Active, own ? false : null, null);
            // The process inside a Store game's frame, as Front goes by.
            int gamePid = facts.Front == TrackpadFront.Game ? DesktopControlsService.WindowProcessId(front) : 0;
            var inFront = gamePid != 0 ? DesktopControlsService.LibraryGame(gamePid) : null;
            // As for Mouse controls, looked at afresh as it runs; until that is known (GameControlsService.Checked) it isn't on.
            facts = facts with
            {
                ChosenInGame = inFront != null && GameTrackpads.Of(inFront.Key).Enhanced
                    && GameControlsService.KnownRunning(inFront, gamePid)?.Allowed == MouseControlsAllowed.Yes,
            };
            _game = inFront?.Key;
            if (!TrackpadStartGate.Here(facts) && !TrackpadStartGate.Here(Counting(facts)))
            {
                Apply(facts);
                return;
            }
            // Another program in front: nothing over it before it has been looked at. Over Scarlett it may go on meanwhile.
            if (started || (!own && !waits)) Apply(facts);
            Interlocked.Exchange(ref _lookedAt, Environment.TickCount64);
            // The one in front among them even if Scarlett hasn't noticed its start yet.
            var games = PowerService.RunningGames().Where(game => !game.IsApp).Concat(inFront != null ? [inFront] : []).DistinctBy(game => game.Key).ToArray();
            // Before the look, so that a game let go meanwhile makes it worthless.
            int ticket = TrackpadStartInput.Ticket;
            Func<bool>? suspended = null;
            Task.Run(() =>
            {
                try
                {
                    if (!own) facts = facts with { FrontIsAdministrator = pid == 0 ? null : ProcessElevation.Of(pid) };
                    var running = games.Select(game =>
                    {
                        string? folder = GameIdentity.Folder(game);
                        string? app = GameControlsService.SteamApp(game); // also of a game added by hand that Steam starts
                        return new AntiCheatFacts { Source = app != null ? GameSource.Steam : BattleNetClient.SourceOf(game), SourceId = app ?? game.SourceId, Folder = folder, Files = AntiCheatCheck.ScanFolder(folder) };
                    }).ToArray();
                    bool vac = games.Any(HasVac);
                    facts = facts with
                    {
                        AntiCheat = TrackpadStartGate.AntiCheatNear(running,
                            LaunchMonitor.RunningProcesses().Select(process => process.Name).ToHashSet(StringComparer.OrdinalIgnoreCase), vac),
                    };
                    if (!vac && TrackpadStartGate.Places(facts with { AntiCheatSuspended = true }))
                    {
                        suspended = () => OnlySuspended(running);
                        facts = facts with { AntiCheatSuspended = suspended() };
                    }
                }
                catch (Exception ex) { DebugLogger.Log($"[Trackpad] what is running can't be told: {ex.Message}"); }
                dispatcher.TryEnqueue(() => { if (ask == Volatile.Read(ref _ask)) Apply(facts, ticket, suspended); });
            });
        }

        /// <summary>Steam lists the game with Valve's anti-cheat (kept in memory; read from Steam's file the first time). Any thread.</summary>
        private static bool HasVac(Models.Game game) =>
            GameControlsService.SteamApp(game) is { } app && GameDisplayName.Apps()?.TryGetValue(app, out var record) == true && record.Controls.Vac;

        /// <summary>What the window in front is. A lookup and a few questions to Windows, as desktop controls ask them on every change.</summary>
        private static TrackpadFront Front(IntPtr window)
        {
            bool screen = ScarlettScreens.IsScreen(window);
            var facts = screen ? new DesktopFacts() : DesktopControlsService.WindowFacts(window);
            return TrackpadStartGate.FrontOf(screen, !screen && DesktopControlsService.IsGame(facts.ProcessId), facts);
        }

        /// <summary>
        /// A finger landed over another program. One that goes full screen, or starts something with anti-cheat, needn't
        /// change what is in front: looked at again, at most every <see cref="LookAgainMs"/>, and the touch's movement waits
        /// for the answer. On the listener's thread.
        /// </summary>
        /// <returns>Whether it has to wait.</returns>
        private static bool Landed()
        {
            if (TrackpadStartInput.ScarlettInFront || _dispatcher is not { } dispatcher) return false;
            long now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lookedAt) < LookAgainMs) return false;
            Interlocked.Exchange(ref _lookedAt, now);
            Interlocked.Increment(ref _ask); // the answer of a look from before says nothing any more
            dispatcher.TryEnqueue(() => Refresh(waits: true));
            return true;
        }

        /// <summary>The same moment, asked for counting unwanted touches (PalmWatch) instead of sending movement: the same places, a switch of its own.</summary>
        private static TrackpadStartFacts Counting(TrackpadStartFacts facts) =>
            facts with { Chosen = SettingsStore.Data.TrackpadPalmRejection, Feature = ExperimentalFeature.TrackpadPalmRejection };

        /// <summary>
        /// One look at every process there is: whether all anti-cheat near belongs to games that are suspended. No game is
        /// opened for more than when it started, as Quick Resume does every few seconds. Off the UI thread.
        /// </summary>
        private static bool OnlySuspended(AntiCheatFacts[] running)
        {
            var held = QuickResume.HeldByGame();
            if (held.Count == 0) return false;
            var pids = held.SelectMany(game => game).ToHashSet();
            var programs = new List<SeenProgram>();
            foreach (var process in Process.GetProcesses())
                using (process)
                {
                    int threads = 0, suspended = 0;
                    if (pids.Contains(process.Id))
                        foreach (ProcessThread thread in process.Threads)
                            using (thread)
                            {
                                threads++;
                                if (thread.ThreadState == System.Diagnostics.ThreadState.Wait && thread.WaitReason == ThreadWaitReason.Suspended) suspended++;
                            }
                    programs.Add(new SeenProgram(process.Id, process.ProcessName, threads, suspended));
                }
            return TrackpadPlaceRules.OnlySuspended(running, held, programs);
        }

        private static void Apply(TrackpadStartFacts facts, int ticket = 0, Func<bool>? suspended = null)
        {
            string? why = TrackpadStartGate.Why(facts);
            var place = suspended != null && TrackpadStartGate.Places(facts)
                ? new TrackpadStartInput.PlaceLeave(ticket, suspended, ScarlettScreens.IsScreen, Later) : null;
            _on = why == null || place != null;
            // Lent before the listener registers, and back once it has let go (MouseLeft).
            if (_on) Lend(true);
            var length = facts.Front == TrackpadFront.Game ? GameTrackball(_game) : TrackpadGlideRules.LengthOf(SettingsStore.Data.TrackpadTrackball);
            TrackpadStartInput.Trackball = length;
            BackgroundGamepad.SetGlideWatch(why == null && length != TrackpadGlideLength.Off);
            TrackpadStartInput.Set(send: why == null, count: TrackpadStartGate.On(Counting(facts)), place, inGame: facts.Front == TrackpadFront.Game);
            string state = why == null ? "on" : place != null ? "on over Scarlett only, without sending anything (a game with anti-cheat is suspended)" : $"off ({why})";
            // Known only a moment later: not worth a line.
            if (state == _state || (!_on && TrackpadStartGate.Here(facts) && facts.AntiCheat == null)) return;
            _state = state;
            DebugLogger.Log($"[Trackpad] Enhanced trackpad {state}");
        }

        private static void Lend(bool lent)
        {
            if (_lent == lent) return;
            _lent = lent;
            RawMouse.Lent(lent);
        }

        /// <summary>
        /// Movement over Scarlett, for the pointer it hides. On the listener's thread, a few hundred times a second: added
        /// up, and the UI thread is asked once at a time.
        /// </summary>
        private static void Heard(int dx, int dy, bool place)
        {
            Interlocked.Add(ref _heardX, dx);
            Interlocked.Add(ref _heardY, dy);
            if (place) Interlocked.Exchange(ref _heardPlace, 1);
            if (Interlocked.Exchange(ref _heardPosted, 1) != 0) return;
            if (_dispatcher?.TryEnqueue(PassOn) != true) Interlocked.Exchange(ref _heardPosted, 0);
        }

        private static void PassOn()
        {
            Interlocked.Exchange(ref _heardPosted, 0);
            int x = Interlocked.Exchange(ref _heardX, 0), y = Interlocked.Exchange(ref _heardY, 0);
            RawMouse.Heard(x, y, Interlocked.Exchange(ref _heardPlace, 0) != 0);
        }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
    }
}
