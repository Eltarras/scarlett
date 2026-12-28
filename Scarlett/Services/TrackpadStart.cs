using Microsoft.UI.Dispatching;
using Scarlett.Models;
using Scarlett.Services.FrameLimiter;
using Scarlett.Services.Library;
using Scarlett.Services.MouseControls;
using Scarlett.Services.Power;
using Scarlett.Services.Sleep;
using System;
using System.Collections.Concurrent;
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
    /// of every stroke on the trackpad, and Scarlett fills it in (<see cref="TrackpadStartRules"/>). This decides when, and by
    /// what: <see cref="TrackpadStartGate"/>, asked again at each change of the window in front, of the settings and of desktop
    /// controls, when a game starts or ends, when Quick Resume suspends one or lets it go, and after a sleep; and every few
    /// seconds only while anti-cheat that runs keeps it off (<see cref="TrackpadStartGate.LookAgainIn"/>).
    /// Looking for anti-cheat takes a moment, off the UI thread. Over Scarlett nothing depends on it; over another program what
    /// was seen last counts until the answer is there, so that nothing is left out after a switch; in a game nothing is sent
    /// before it. A game Quick Resume lets go takes all of that away at once (<see cref="LettingGo"/>). UI thread unless said
    /// otherwise.
    /// </summary>
    internal static class TrackpadStart
    {
        private static DispatcherQueue? _dispatcher;
        private static bool _on, _lent;
        private static int _ask, _looks;
        private const long LookAgainMs = 1000;
        private static string _state = "";
        private static long _lookedAt;
        private static int _heardX, _heardY, _heardPlace, _heardPosted;
        private static IntPtr _window; // the one in front when it was last looked at
        private static volatile bool _sending, _nextToSuspended;

        /// <summary>What was found near, and what tells whether it is still so.</summary>
        /// <param name="Ticket"><see cref="TrackpadStartInput.Ticket"/> from before the look: a game let go since makes it worthless.</param>
        private sealed record Seen(TrackpadNear Near, int Ticket, Func<bool> StillSuspended, Func<uint, bool> IsSuspended);
        private static volatile Seen? _seen;

        /// <summary>What was in front last that isn't Scarlett's.</summary>
        private sealed record Front(TrackpadStartFacts Facts, string Name, string? GameKey);
        private static Front? _behind;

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
        private static void CheckedGame(string key) { if (GameTrackpads.Enhanced(key)) Later(); }

        // What was in front may have changed during a sleep, without a word.
        private static void Display(bool on) => Slept(!on);
        private static void Sleeping() => Slept(SleepCoordinator.Active);
        private static void Slept(bool sleeps) { if (sleeps) TrackpadStartInput.EndGlide(GlideEnd.Sleep); else Later(); }

        /// <summary>How far a flick glides on in a game, by its key (Game.Key). Its own choice: Scarlett's and the desktop's doesn't count there.</summary>
        internal static TrackpadGlideLength GameTrackball(string? gameKey) => TrackpadGlideRules.LengthOf(GameTrackpads.Of(gameKey).Trackball);

        /// <summary>
        /// Quick Resume is about to let a suspended game run again, which may have anti-cheat: once this returns, the pointer
        /// isn't placed any more, and nothing glides. Looked at again afterwards, also for when the game couldn't be let go. Any thread.
        /// </summary>
        internal static void LettingGo()
        {
            if (_dispatcher == null) return;
            _seen = null;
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

        /// <summary>Look again at where the pointer may be moved: also after desktop controls went on or off.</summary>
        internal static void Refresh() => Refresh(waits: false);

        /// <summary>A game started: over anything but Scarlett nothing is moved until it is known whether it has anti-cheat.</summary>
        internal static void GameStarted()
        {
            AntiCheatCheck.Forget();
            _seen = null;
            Refresh(waits: false);
        }

        /// <summary>A game ended: with it goes what kept the trackpad to fewer places. UI thread.</summary>
        internal static void GameEnded()
        {
            _looks = 0;
            Later();
        }

        /// <param name="waits">A touch in a game waits for the answer (<see cref="Landed"/>): it isn't switched off first.</param>
        private static void Refresh(bool waits)
        {
            Palm();
            Pointer();
            if (_dispatcher is not { } dispatcher) return;
            // While Scarlett's window is put away for a moment, who is in front says nothing; the news comes afterwards.
            if (ForegroundMonitor.Holding)
            {
                ForegroundMonitor.AskAgain();
                return;
            }
            int ask = Interlocked.Increment(ref _ask);
            var front = GetForegroundWindow();
            uint pid = 0;
            if (front != IntPtr.Zero) GetWindowThreadProcessId(front, out pid);
            bool own = pid == (uint)Environment.ProcessId;
            TrackpadStartInput.ScarlettInFront = own;
            Volatile.Write(ref _window, front);
            if (own) WindowsTouchpad.Look();
            bool chosen = SettingsStore.Data.EnhancedTrackpad, screen = ScarlettScreens.IsScreen(front);
            var window = screen || !chosen ? new DesktopFacts() : DesktopControlsService.WindowFacts(front);
            // The process inside a Store game's frame.
            bool game = chosen && !screen && DesktopControlsService.IsGame(window.ProcessId);
            var facts = new TrackpadStartFacts(chosen, ExperimentalFeatures.Channel, Device,
                screen ? TrackpadFront.Scarlett : chosen ? TrackpadStartGate.FrontOf(screen, game, window) : TrackpadFront.Unknown,
                DesktopControlsService.Active, own ? false : pid == 0 ? null : ProcessElevation.Of(pid), new TrackpadNear(null));
            var inFront = facts.Front == TrackpadFront.Game ? DesktopControlsService.LibraryGame(window.ProcessId) : null;
            if (facts.Front == TrackpadFront.Game) facts = facts with { Game = GameOf(inFront, window.ProcessId) };
            string name = facts.Front == TrackpadFront.Scarlett ? "Scarlett" : inFront?.Name ?? DesktopMap.AppName(window.ProgramPath) ?? "?";
            // In a game nothing is sent on an answer from before it was in front.
            var seen = facts.Front == TrackpadFront.Game ? null : _seen;
            if (seen?.Ticket != TrackpadStartInput.Ticket) seen = null;
            if (seen != null) facts = facts with { Near = seen.Near };
            if (!waits || facts.Front != TrackpadFront.Game) Apply(facts, front, name, inFront?.Key, seen);
            if (!TrackpadStartGate.NeedsLook(facts) && !TrackpadStartGate.CountsHere(Counting(facts))) return;

            Interlocked.Exchange(ref _lookedAt, Environment.TickCount64);
            // The one in front among them even if Scarlett hasn't noticed its start yet.
            var games = PowerService.RunningGames().Where(game => !game.IsApp).Concat(inFront != null ? [inFront] : []).DistinctBy(game => game.Key).ToArray();
            var library = LibraryService.Games;
            // Before the look, so that a game let go meanwhile makes it worthless.
            int ticket = TrackpadStartInput.Ticket;
            var took = Stopwatch.StartNew();
            Task.Run(() =>
            {
                Seen? found = null;
                try
                {
                    var running = games.Select(NearGame).ToArray();
                    var held = Held(library);
                    var programs = LaunchMonitor.RunningProcesses().Select(process => process.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var near = TrackpadStartGate.NearOf([.. running, .. held.Select(game => game.Game)], programs);
                    bool Still() => OnlySuspended(running, library);
                    if (near.AntiCheat == true && held.Count > 0) near = near with { Suspended = Still() };
                    var pids = held.SelectMany(game => game.Pids).Select(id => (uint)id).ToHashSet();
                    found = new Seen(near, ticket, Still, pids.Contains);
                    if (facts is { Front: TrackpadFront.Game, Game: TrackpadGame.Unknown } && inFront == null)
                        facts = facts with { Game = OfProgram(window.ProcessId, window.ProgramPath, programs) };
                }
                catch (Exception ex) { DebugLogger.Log($"[Trackpad] what is running can't be told: {ex.Message}"); }
                dispatcher.TryEnqueue(() =>
                {
                    if (took.ElapsedMilliseconds > SlowMs) DebugLogger.Log($"[Trackpad] looking at what runs took {took.ElapsedMilliseconds} ms");
                    if (found?.Ticket != TrackpadStartInput.Ticket) found = null; // let go since: looked at again already
                    if (ask != Volatile.Read(ref _ask)) return;
                    _seen = found;
                    facts = facts with { Near = found?.Near ?? new TrackpadNear(null) };
                    Apply(facts, front, name, inFront?.Key, found);
                    if (TrackpadStartGate.LookAgainIn(facts, _looks) is not { } wait) { _looks = 0; return; }
                    _looks++;
                    // Any other look meanwhile takes its place.
                    Task.Delay(wait).ContinueWith(_ => dispatcher.TryEnqueue(() => { if (ask == Volatile.Read(ref _ask)) Refresh(waits: false); }));
                });
            });
        }

        /// <summary>Longer than this and the first strokes in a game are lost: worth a line in the log.</summary>
        private const long SlowMs = 500;

        /// <summary>The game in front, of the library or a stream. As for Mouse controls, it is looked at afresh as it runs (GameControlsService.Checked says when).</summary>
        private static TrackpadGame GameOf(Models.Game? game, int pid)
        {
            if (game == null) return Streaming.StreamSession.Of(pid) != null ? TrackpadGame.Stream : TrackpadGame.Unknown;
            return GameControlsService.KnownRunning(game, pid)?.Allowed switch
            {
                MouseControlsAllowed.AntiCheat => TrackpadGame.AntiCheat,
                MouseControlsAllowed.Unchecked => TrackpadGame.Unchecked,
                _ when !GameTrackpads.Enhanced(game.Key) => TrackpadGame.TurnedOff,
                MouseControlsAllowed.Yes => TrackpadGame.Fine,
                _ => TrackpadGame.Unknown,
            };
        }

        private static readonly ConcurrentDictionary<(int Pid, string Path), FolderScan> Programs = new();

        /// <summary>A full-screen program that isn't in the library, looked at as a game. Its folder once for each time it runs. Off the UI thread.</summary>
        private static TrackpadGame OfProgram(int pid, string? path, IReadOnlyCollection<string> running)
        {
            if (path == null || TrackpadStartGate.OwnFolder(path, GameIdentity.IsShared) is not { } folder) return TrackpadGame.Unchecked;
            if (Programs.Count > 50) Programs.Clear();
            var files = Programs.GetOrAdd((pid, path), _ => AntiCheatCheck.ScanUncached(folder));
            return TrackpadStartGate.OfProgram(new AntiCheatFacts { Source = GameSource.Manual, Program = path, Folder = folder, Files = files, Processes = running });
        }

        /// <summary>A game as it is looked at for anti-cheat. Any thread.</summary>
        private static TrackpadNearGame NearGame(Models.Game game)
        {
            string? folder = GameIdentity.Folder(game);
            string? app = GameControlsService.SteamApp(game); // also of a game added by hand that Steam starts
            return new TrackpadNearGame(game.Name, new AntiCheatFacts
            {
                Source = app != null ? GameSource.Steam : BattleNetClient.SourceOf(game), SourceId = app ?? game.SourceId, Folder = folder, Files = AntiCheatCheck.ScanFolder(folder),
            }, HasVac(game));
        }

        /// <summary>The games Quick Resume holds, looked at like the running ones. One that has left the library can't be told. Any thread.</summary>
        private static List<TrackpadHeldGame> Held(IReadOnlyList<Models.Game> library) =>
            QuickResume.HeldByGame().Select(held => new TrackpadHeldGame(
                library.FirstOrDefault(game => game.Key == held.Key) is { } game ? NearGame(game) : new TrackpadNearGame(held.Name, new AntiCheatFacts()), held.Pids)).ToList();

        /// <summary>Steam lists the game with Valve's anti-cheat (kept in memory; read from Steam's file the first time). Any thread.</summary>
        private static bool HasVac(Models.Game game) =>
            GameControlsService.SteamApp(game) is { } app && GameDisplayName.Apps()?.TryGetValue(app, out var record) == true && record.Controls.Vac;

        /// <summary>
        /// A finger landed over another program. One that goes full screen, or starts something with anti-cheat, needn't
        /// change what is in front: looked at again, at most every <see cref="LookAgainMs"/>. Only where movement is sent
        /// does the touch wait for that, and then no longer than for the names of what runs: a game's start is told
        /// (<see cref="GameStarted"/>). On the listener's thread.
        /// </summary>
        /// <returns>Whether it has to wait.</returns>
        private static bool Landed()
        {
            if (_dispatcher is not { } dispatcher) return false;
            var front = GetForegroundWindow();
            if (!_sending && ScarlettScreens.IsScreen(front)) return false;
            if (front != Volatile.Read(ref _window))
            {
                // Just switched, and the news of it is still on its way.
                dispatcher.TryEnqueue(() => Refresh(waits: true));
                return true;
            }
            long now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lookedAt) < LookAgainMs) return false;
            Interlocked.Exchange(ref _lookedAt, now);
            if (!_sending)
            {
                // Next to suspended games every touch is looked at by itself (TrackpadStartInput.LookAgain).
                if (!_nextToSuspended) dispatcher.TryEnqueue(() => Refresh(waits: false));
                return false;
            }
            Task.Run(() =>
            {
                bool found = true;
                try { found = LaunchMonitor.RunningProcesses().Any(process => TrackpadStartGate.AntiCheatNamed(process.Name) != null); }
                catch (Exception ex) { DebugLogger.Log($"[Trackpad] what is running can't be told: {ex.Message}"); }
                if (!found) TrackpadStartInput.Looked();
                else dispatcher.TryEnqueue(() => Refresh(waits: true));
            });
            return true;
        }

        /// <summary>The same moment, asked for counting unwanted touches (PalmWatch) instead of sending movement: the same places, a switch of its own.</summary>
        private static TrackpadStartFacts Counting(TrackpadStartFacts facts) =>
            facts with { Chosen = SettingsStore.Data.TrackpadPalmRejection };

        /// <summary>
        /// One look at every process there is: whether all anti-cheat near belongs to games that are suspended. No game is
        /// opened for more than when it started, as Quick Resume does every few seconds. Off the UI thread.
        /// </summary>
        private static bool OnlySuspended(TrackpadNearGame[] running, IReadOnlyList<Models.Game> library)
        {
            var held = Held(library);
            if (held.Count == 0) return false;
            var pids = held.SelectMany(game => game.Pids).ToHashSet();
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

        private static void Apply(TrackpadStartFacts facts, IntPtr window, string name, string? gameKey, Seen? seen)
        {
            var way = TrackpadStartGate.WayOf(facts);
            var near = TrackpadStartGate.PlaceNear(facts.Near);
            var place = way == TrackpadWay.Place
                ? new TrackpadStartInput.PlaceLeave(seen?.Ticket ?? TrackpadStartInput.Ticket, window, near, ScarlettScreens.IsScreen, seen?.StillSuspended, seen?.IsSuspended, Lost) : null;
            _on = way != TrackpadWay.Off;
            (_sending, _nextToSuspended) = (way == TrackpadWay.Send, near == TrackpadPlaceNear.Suspended);
            // Lent before the listener registers, and back once it has let go (MouseLeft).
            if (_on) Lend(true);
            bool game = facts.Front == TrackpadFront.Game;
            var length = game ? GameTrackball(gameKey) : TrackpadGlideRules.OverPrograms(SettingsStore.Data.TrackpadTrackball, DesktopControlsService.SteamAsksIn(window));
            TrackpadStartInput.Trackball = length;
            BackgroundGamepad.SetGlideWatch(_on && length != TrackpadGlideLength.Off);
            string where = (game ? "in " : "over ") + name;
            TrackpadStartInput.Set(way, count: TrackpadStartGate.Counts(Counting(facts)), place, inGame: game, where);
            if (facts.Front is TrackpadFront.Game or TrackpadFront.Program) _behind = new Front(facts, name, gameKey);
            // Known only a moment later: not worth a line.
            if (TrackpadStartGate.Why(facts) == TrackpadOff.Looking) return;
            string state = TrackpadStatus.Line(facts, where);
            if (state == _state) return;
            _state = state;
            DebugLogger.Log($"[Trackpad] Enhanced trackpad {state}");
        }

        /// <summary>A suspended game runs, or something with anti-cheat started next to it. Any thread.</summary>
        private static void Lost()
        {
            _seen = null;
            Later();
        }

        /// <summary>Settings → Controller, under Enhanced trackpad: what keeps it to fewer places right now; null: nothing.</summary>
        internal static string? NearNote()
        {
            if (!SettingsStore.Data.EnhancedTrackpad || _seen is not { } seen || TrackpadStatus.Near(seen.Near) is not { } note) return null;
            return L10n.Format(note.Key, note.Name);
        }

        /// <summary>Quick access over a game or program: whether Enhanced trackpad works there, and why not; null with the setting off.</summary>
        internal static string? BehindNote()
        {
            if (!Offered || !SettingsStore.Data.EnhancedTrackpad || _behind is not { } behind) return null;
            var facts = behind.Facts with { Chosen = true };
            if (_seen is { } seen) facts = facts with { Near = seen.Near };
            // Turned on or off for the game since, in its Controls.
            if (behind.GameKey != null && facts.Game is TrackpadGame.Fine or TrackpadGame.TurnedOff)
                facts = facts with { Game = GameTrackpads.Enhanced(behind.GameKey) ? TrackpadGame.Fine : TrackpadGame.TurnedOff };
            return TrackpadStatus.Behind(facts, behind.Name) is { } note ? L10n.Format(note.Key, note.Names) : null;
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
