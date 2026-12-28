using Microsoft.UI.Dispatching;
using Scarlett.Models;
using Scarlett.Services.Devices;
using Scarlett.Services.Power;
using Scarlett.Services.Sleep;
using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.ScreenLights
{
    /// <summary>
    /// Match the screen in games (Settings → System → Lights): while a game of the library is in front, the stick lights
    /// take their colours from the picture, each stick those of its half or both one, calmly and about half a second behind.
    /// Everywhere else they show what the player chose. <see cref="ScreenLightRules"/> says when, <see cref="ScreenReader"/>
    /// reads the screen, <see cref="CalmLights"/> turns that into light that never flashes, and the controller's
    /// <see cref="IScreenLights"/> shows it.
    /// <para>Switched off, all there is of this is one look at the settings when they are saved: no timer, no thread, and
    /// no other news listened to. Switched on, a check every two seconds waits for a game; in one, a thread of its own
    /// looks at the screen about ten times a second and changes the lights at most twenty times, only while they differ.</para>
    /// <para>The lights must never cost a button. The controller's chip has both, so changes give way to everything else
    /// sent to it, and anything that looks like trouble (<see cref="LightsGuard"/>) switches this off for good, puts the
    /// chosen lights back and says so in Settings.</para>
    /// </summary>
    internal sealed class ScreenLightsService : IDisposable
    {
        /// <summary>Between two steps of the lights while they are on their way: at most twenty a second.</summary>
        private const int StepMs = 50;
        /// <summary>Between two looks at the screen, and two steps while the lights stand still.</summary>
        private const int LookMs = 100;
        /// <summary>The lights haven't changed for this long: the controller is let go of until they do.</summary>
        private const long RestAfterMs = 2000;
        /// <summary>A screen that can't be read for this long isn't going to be: the chosen lights until another window has been in front.</summary>
        private const long UnreadableMs = 10_000;
        /// <summary>Back in the game sooner than this, the lights wait: going to and fro is no way to have them flash either.</summary>
        private const long AgainAfterMs = 1000;

        private static ScreenLightsService? _instance;
        /// <summary>When Scarlett last switched the controller off or on itself (TickCount64; 0: never).</summary>
        private static long _switchedAt;

        private readonly DispatcherQueue _dispatcher;
        private readonly DispatcherQueueTimer _maintenance;
        private readonly Func<bool> _menuOpen;
        private readonly StickLightsCostTest _cost = new();
        private bool _listening, _disposed;
        private string _state = Off("switched off");
        private int _resolvedPid = -1, _unreadablePid = -1;
        private Game? _resolvedGame;
        private Session? _session;
        private long _stoppedAt = long.MinValue / 2;
        /// <summary>Starts and ends, one after another, off the UI thread (which alone adds to it).</summary>
        private Task _chain = Task.CompletedTask;

        public ScreenLightsService(DispatcherQueue dispatcher, Func<bool> menuOpen)
        {
            _dispatcher = dispatcher;
            _menuOpen = menuOpen;
            _instance = this;
            _maintenance = dispatcher.CreateTimer();
            _maintenance.Interval = TimeSpan.FromSeconds(2);
            _maintenance.Tick += (_, _) => Maintain();
            SettingsStore.Changed += OnSettingsChanged;
            Refresh();
        }

        /// <summary>The in-game menu opened or closed: the chosen lights while it is open.</summary>
        internal static void MenuContextChanged() => _instance?.Refresh();

        /// <summary>The test of what it costs, for the hidden row in Settings. Null before the main window made the service.</summary>
        internal static StickLightsCostTest? CostTest => _instance?._cost;

        /// <summary>Scarlett is about to switch the controller off or on: it going and coming back is no trouble then. Any thread.</summary>
        internal static void ControllerSwitched() => Interlocked.Exchange(ref _switchedAt, Environment.TickCount64);

        /// <summary>An Xbox-compatible controller arrived in Windows, by its device path. Any thread, and not often.</summary>
        internal static void PadArrived(string path)
        {
            if (_instance is not { } service || Volatile.Read(ref service._session) == null) return;
            if (PadArrivals.Parse(path)?.Model.Split(':') is not [var vendor, var product]
                || !ushort.TryParse(vendor, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort vendorId)
                || !ushort.TryParse(product, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort productId)
                || !Handheld.IsBuiltInGamepad(vendorId, productId)) return;
            service._dispatcher.TryEnqueue(() =>
            {
                if (service._session is not { } session) return;
                long now = Environment.TickCount64, switched = Interlocked.Read(ref _switchedAt), changed = Interlocked.Read(ref session.ChangedAt);
                if (LightsGuard.LostByLights(now, changed == 0 ? null : changed, switched == 0 ? null : switched, PadArrivals.Current.AfterWake(now)))
                    service.Trouble("the controller went away and came back in the middle of the game");
            });
        }

        private void OnSettingsChanged()
        {
            if (_dispatcher.HasThreadAccess) Refresh();
            else _dispatcher.TryEnqueue(() => { if (_instance == this) Refresh(); });
        }

        private void Maintain()
        {
            // The library may have learned the game in front since the last look; battery, sleep and download mode are seen here too.
            if (_resolvedGame == null) _resolvedPid = -1;
            Refresh();
            _cost.Sample(_session != null, _resolvedPid);
        }

        // ── Whether to run ──────────────────────────────────────

        /// <summary>Decide whether to follow the screen now. UI thread.</summary>
        private void Refresh()
        {
            if (_disposed) return;
            try { RefreshNow(); }
            catch (Exception ex)
            {
                DebugLogger.Log($"[ScreenLights] off after an error: {ex.Message}");
                Stop("error");
            }
        }

        private void RefreshNow()
        {
            var d = SettingsStore.Data;
            bool wanted = ScreenLightRules.Wanted(d) && ExperimentalFeatures.IsOn(ExperimentalFeature.StickLightsMatchScreen)
                && !SafeStart.Active && AllyLighting.ForScreen != null;
            Listen(wanted);
            if (!wanted)
            {
                Stop("switched off");
                return;
            }
            int pid = GameSession.ForegroundProcessId;
            if (pid != _unreadablePid) _unreadablePid = -1;
            bool menu = _menuOpen();
            var game = menu ? null : GameInFront(pid);
            bool battery = AllyLighting.OnBattery;
            var lighting = LightsBySource.Rings(d, battery);
            string? why = ScreenLightRules.WhyNot(new ScreenLightsState
            {
                Offered = true, Supported = true, Lighting = lighting, HeldBy = AllyLighting.HeldBy()?.Name, Path = AllyLighting.WritePath,
                InGame = game != null, MenuOpen = menu, Asleep = SleepCoordinator.Active, ScreenOff = AllyLighting.Dark,
                OnBattery = battery, BatteryPercent = battery ? BatteryPercent() : 100, EnergySaver = EnergySaver.On, Unreadable = _unreadablePid != -1,
            });
            if (why != null || game == null || lighting == null)
            {
                _cost.Left(why ?? "not in a game");
                Stop(why ?? "not in a game");
                return;
            }
            if (_cost.WithoutNow)
            {
                Stop("the cost test's part without");
                return;
            }
            if (_session is { } running && running.Pid != pid) Stop("another game is in front");
            if (_session is { } session)
            {
                session.Window = GameSession.PlayerForeground;
                session.Look(StickLightingReports.Level(lighting), lighting.ScreenOneColour);
                return;
            }
            if (Environment.TickCount64 - _stoppedAt < AgainAfterMs) return; // the next check starts it
            Start(pid, game, lighting);
        }

        private static int BatteryPercent()
        {
            try { return Windows.System.Power.PowerManager.RemainingChargePercent; }
            catch { return 100; }
        }

        /// <summary>The news and the timer that tell when a game comes and goes: only while switched on.</summary>
        private void Listen(bool on)
        {
            if (on == _listening) return;
            _listening = on;
            if (on)
            {
                ForegroundMonitor.Changed += Refresh;
                PowerService.ControlStatusChanged += Refresh;
                SleepCoordinator.ActiveChanged += OnSleepChanged;
                AllyLighting.ScreenColoursDue += OnColoursDue;
                _maintenance.Start();
                return;
            }
            ForegroundMonitor.Changed -= Refresh;
            PowerService.ControlStatusChanged -= Refresh;
            SleepCoordinator.ActiveChanged -= OnSleepChanged;
            AllyLighting.ScreenColoursDue -= OnColoursDue;
            _maintenance.Stop();
            _cost.Left("switched off");
            _resolvedPid = -1;
            _resolvedGame = null;
        }

        /// <summary>A sleep begins: the chosen lights go back first, so that Lights while asleep finds them.</summary>
        private void OnSleepChanged()
        {
            if (_dispatcher.HasThreadAccess) Refresh();
            else _dispatcher.TryEnqueue(Refresh);
        }

        private void OnColoursDue()
        {
            if (Volatile.Read(ref _session) is { } session) session.Due = true;
        }

        /// <summary>The game whose window is in front, looked up again only when the window's process changes.</summary>
        private Game? GameInFront(int pid)
        {
            if (pid != _resolvedPid)
            {
                _resolvedPid = pid;
                _resolvedGame = PowerService.GameForForegroundProcess(pid);
            }
            return _resolvedGame;
        }

        private static string Off(string why) => $"off ({why})";

        /// <summary>Log when the state changes, not at every check.</summary>
        private void Announce(string state)
        {
            if (state == _state) return;
            _state = state;
            DebugLogger.Log("[ScreenLights] " + state);
        }

        // ── Starting and stopping ───────────────────────────────

        private void Start(int pid, Game game, StickLighting lighting)
        {
            if (AllyLighting.ForScreen is not { } lights) return;
            var session = new Session(pid, lights) { Window = GameSession.PlayerForeground };
            session.Look(StickLightingReports.Level(lighting), lighting.ScreenOneColour);
            Volatile.Write(ref _session, session);
            Announce($"on for {game.Name}{(lighting.ScreenOneColour && lights.SidesApart ? ", both sticks in one colour" : "")}");
            Enqueue(() =>
            {
                if (session.Stopping.WaitOne(0)) return;
                session.Thread = new Thread(() => Run(session)) { IsBackground = true, Name = "ScreenLights", Priority = ThreadPriority.BelowNormal };
                session.Thread.Start();
            });
        }

        private void Stop(string why)
        {
            if (_session is { } session)
            {
                Volatile.Write(ref _session, null);
                _stoppedAt = Environment.TickCount64;
                session.Stopping.Set();
                Enqueue(() => End(session, why));
            }
            Announce(Off(why));
        }

        private void Enqueue(Action work) => _chain = _chain.ContinueWith(_ =>
        {
            try { work(); }
            catch (Exception ex) { DebugLogger.Log($"[ScreenLights] {ex.Message}"); }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);

        /// <summary>The chosen lights go back, once the thread is done with the controller. Off the UI thread.</summary>
        private static void End(Session session, string why)
        {
            bool ended = session.Thread?.Join(1000) ?? true;
            if (!ended) DebugLogger.Log("[ScreenLights] the thread didn't stop in time"); // what it still writes is left out (WriteScreen)
            if (session.Thread != null) AllyLighting.ScreenEnds($"the screen's colours ended: {why}");
            session.Lights.Rest();
            if (session.Thread != null) DebugLogger.Log("[ScreenLights] " + session.Summary());
            if (ended) session.Dispose();
        }

        /// <summary>
        /// The lights may have got in the controller's way: off for good, the chosen lights back, and Settings says why
        /// until the player switches it on again. UI thread.
        /// </summary>
        private void Trouble(string what)
        {
            DebugLogger.Log($"[ScreenLights] switched itself off: {what}");
            ScreenLightRules.SwitchOffForTrouble(SettingsStore.Data);
            Stop("trouble with the controller");
            SettingsStore.Save();
        }

        // ── A game's thread ─────────────────────────────────────

        private void Run(Session session)
        {
            var calm = new CalmLights();
            var guard = new LightsGuard();
            (LightBytes Left, LightBytes Right)? shown = null;
            var seen = default(SideColours);
            bool everSeen = false;
            long looked = long.MinValue / 2, lostSince = 0, changed = Environment.TickCount64;
            try
            {
                using var reader = new ScreenReader();
                AllyLighting.ScreenBegins();
                while (!session.Stopping.WaitOne(calm.Moving ? StepMs : LookMs))
                {
                    long now = Environment.TickCount64;
                    if (now - looked >= LookMs - StepMs / 4)
                    {
                        looked = now;
                        long began = Stopwatch.GetTimestamp();
                        var look = reader.Look(session.Window, out var colours);
                        session.Looked(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
                        if (look == ScreenLook.Lost)
                        {
                            if (lostSince == 0) lostSince = now;
                            if (now - lostSince >= UnreadableMs)
                            {
                                _dispatcher.TryEnqueue(() => GiveUp(session));
                                return;
                            }
                        }
                        else lostSince = 0;
                        if (look == ScreenLook.Picture) (seen, everSeen) = (colours, true);
                        // A picture that stays counts again: the lights would otherwise stop at a mix of it and the last.
                        if (everSeen) calm.See(session.OneColour ? seen.Shared() : seen);
                    }
                    calm.Tick(now / 1000.0);
                    if (!calm.Started) continue;

                    int level = session.Level;
                    var (left, right) = (ScreenColours.At(calm.Now.Left, level), ScreenColours.At(calm.Now.Right, level));
                    bool first = shown == null || session.Due;
                    if (!first && shown == (left, right))
                    {
                        if (now - changed < RestAfterMs) continue;
                        session.Lights.Rest();
                        changed = long.MaxValue; // once
                        continue;
                    }
                    session.Due = false;
                    long started = Stopwatch.GetTimestamp();
                    var before = shown;
                    var result = AllyLighting.WriteScreen(() =>
                        first ? session.Lights.Start(left, right) : session.Lights.Change(before!.Value, left, right));
                    double took = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    session.Changed(result, took);
                    if (result == LightWrite.Taken)
                    {
                        shown = (left, right);
                        changed = now;
                        Interlocked.Exchange(ref session.ChangedAt, Environment.TickCount64);
                    }
                    else if (first) session.Due = shown != null;
                    // Part of it may have been taken: everything again.
                    if (result is LightWrite.Refused or LightWrite.Missing) shown = null;
                    if (guard.Wrote(result, first ? 0 : took, Environment.TickCount64) is { } trouble)
                    {
                        _dispatcher.TryEnqueue(() => { if (_session == session) Trouble(trouble); });
                        return;
                    }
                    // Not there: asked again in a second, not twenty times.
                    if (result == LightWrite.Missing && session.Stopping.WaitOne(1000)) return;
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[ScreenLights] stopped after an error: {ex.Message}");
                _dispatcher.TryEnqueue(() => GiveUp(session));
            }
        }

        /// <summary>This game's screen can't be read: the chosen lights until another window has been in front. UI thread.</summary>
        private void GiveUp(Session session)
        {
            if (_session != session) return;
            _unreadablePid = session.Pid;
            Stop("the screen can't be read in this game");
        }

        public void Dispose()
        {
            _disposed = true;
            SettingsStore.Changed -= OnSettingsChanged;
            Listen(false);
            Stop("Scarlett is closing");
            // The chosen lights go back before Scarlett is gone: a few milliseconds, and not longer than this if the chip hangs.
            try { _chain.Wait(2000); } catch { }
            if (_instance == this) _instance = null;
        }

        /// <summary>One game's run.</summary>
        private sealed class Session(int pid, IScreenLights lights) : IDisposable
        {
            internal readonly int Pid = pid;
            internal readonly IScreenLights Lights = lights;
            internal readonly ManualResetEvent Stopping = new(false);
            internal Thread? Thread;
            /// <summary>When the lights last changed (TickCount64; 0: not yet).</summary>
            internal long ChangedAt;
            /// <summary>The colours must be sent again: something else may have changed the lights.</summary>
            internal volatile bool Due;

            private volatile nint _window;
            private volatile int _level;
            private volatile bool _oneColour;
            // The thread's own, read once it has ended.
            private int _looks, _changes, _busy, _refused, _missing;
            private double _lookMs, _changeMs, _slowestLook, _slowestChange;
            private readonly long _began = Stopwatch.GetTimestamp();

            internal IntPtr Window { get => _window; set => _window = value; }
            internal int Level => _level;
            internal bool OneColour => _oneColour;

            /// <summary>What the player chose for it, also when that changes in the middle of a game (the widget).</summary>
            internal void Look(int level, bool oneColour)
            {
                _level = level;
                _oneColour = oneColour || !Lights.SidesApart;
            }

            internal void Looked(double ms)
            {
                _looks++;
                _lookMs += ms;
                _slowestLook = Math.Max(_slowestLook, ms);
            }

            internal void Changed(LightWrite result, double ms)
            {
                if (result == LightWrite.Busy) { _busy++; return; }
                if (result == LightWrite.Refused) _refused++;
                if (result == LightWrite.Missing) _missing++;
                _changes++;
                _changeMs += ms;
                _slowestChange = Math.Max(_slowestChange, ms);
            }

            internal string Summary() => FormattableString.Invariant(
                $"{Stopwatch.GetElapsedTime(_began).TotalSeconds:0} s: {_looks} looks ({_lookMs / Math.Max(1, _looks):0.00} ms each, slowest {_slowestLook:0.0}), ")
                + FormattableString.Invariant($"{_changes} changes ({_changeMs / Math.Max(1, _changes):0.0} ms each, slowest {_slowestChange:0.0}), {_busy} left out for the buttons, {_refused} refused, {_missing} with no controller");

            public void Dispose() => Stopping.Dispose();
        }
    }
}
