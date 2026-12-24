using Microsoft.UI.Dispatching;
using Scarlett.Services.FrameLimiter;
using Scarlett.Services.Power;
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// Quicker trackpad (Settings → Controller, experimental, Legion Go 2): Windows leaves out the first tenth of a second
    /// of every stroke on the trackpad, and Scarlett sends it instead (<see cref="TrackpadStartRules"/>). This decides when:
    /// <see cref="TrackpadStartGate"/>, asked again at each change of the window in front, of the settings and of desktop
    /// controls, and when a game starts, never on a timer. What takes a look at other programs (administrator, anti-cheat) is found out off the UI
    /// thread, and nothing is sent until it is known. UI thread unless said otherwise.
    /// </summary>
    internal static class TrackpadStart
    {
        private static DispatcherQueue? _dispatcher;
        private static bool _on, _lent;
        private static int _ask;
        private static string _state = "";
        private static int _heardX, _heardY, _heardPlace, _heardPosted;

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
            ForegroundMonitor.Changed += Refresh;
            SettingsStore.Changed += OnSettingsChanged;
            Refresh();
        }

        /// <summary>Scarlett is closing.</summary>
        internal static void Stop()
        {
            if (_dispatcher == null) return;
            _dispatcher = null;
            ForegroundMonitor.Changed -= Refresh;
            SettingsStore.Changed -= OnSettingsChanged;
            _ask++;
            TrackpadStartInput.Stop();
            WindowsPalmRejection.Close();
        }

        private static void OnSettingsChanged() => _dispatcher?.TryEnqueue(Refresh);

        private static bool? _windowsPalm;

        /// <summary>Windows' own palm rejection off while desktop controls are on; the first time also what a run that crashed left behind.</summary>
        private static void Palm()
        {
            bool off = WindowsPalmRules.OffNow(SettingsStore.Data.TrackpadPalmRejection, PalmOffered, DesktopControlsService.Active);
            if (_dispatcher == null || _windowsPalm == off) return;
            _windowsPalm = off;
            WindowsPalmRejection.Set(off, Windows.Storage.ApplicationData.Current.LocalFolder.Path);
        }

        /// <summary>Look again at whether movement may be sent: also after desktop controls went on or off.</summary>
        internal static void Refresh()
        {
            Palm();
            // While Scarlett's window is put away for a moment, who is in front says nothing; the news comes afterwards.
            if (_dispatcher is not { } dispatcher || ForegroundMonitor.Holding) return;
            int ask = ++_ask;
            var front = GetForegroundWindow();
            uint pid = 0;
            if (front != IntPtr.Zero) GetWindowThreadProcessId(front, out pid);
            bool own = pid == (uint)Environment.ProcessId;
            TrackpadStartInput.ScarlettInFront = own;
            var facts = new TrackpadStartFacts(SettingsStore.Data.QuickerTrackpad, ExperimentalFeatures.Channel, Device,
                ScarlettScreens.IsScreen(front), DesktopControlsService.Active, own ? false : null, null);
            if (!TrackpadStartGate.Here(facts) && !TrackpadStartGate.Here(Counting(facts)))
            {
                Apply(facts);
                return;
            }
            // Another program in front: nothing over it before it has been looked at. Over Scarlett it may go on meanwhile.
            if (!own) Apply(facts);
            var games = PowerService.RunningGames().Where(game => !game.IsApp).ToArray();
            Task.Run(() =>
            {
                try
                {
                    if (!own) facts = facts with { FrontIsAdministrator = pid == 0 ? null : ProcessElevation.Of(pid) };
                    facts = facts with
                    {
                        AntiCheat = TrackpadStartGate.AntiCheatNear(games.Select(game =>
                        {
                            string? folder = GameIdentity.Folder(game);
                            return new AntiCheatFacts { Source = game.Source, SourceId = game.SourceId, Folder = folder, Files = AntiCheatCheck.ScanFolder(folder) };
                        }), LaunchMonitor.RunningProcesses().Select(process => process.Name).ToHashSet(StringComparer.OrdinalIgnoreCase)),
                    };
                }
                catch (Exception ex) { DebugLogger.Log($"[Trackpad] what is running can't be told: {ex.Message}"); }
                dispatcher.TryEnqueue(() => { if (ask == _ask) Apply(facts); });
            });
        }

        /// <summary>The same moment, asked for counting unwanted touches (PalmWatch) instead of sending movement: the same places, a switch of its own.</summary>
        private static TrackpadStartFacts Counting(TrackpadStartFacts facts) =>
            facts with { Chosen = SettingsStore.Data.TrackpadPalmRejection, Feature = ExperimentalFeature.TrackpadPalmRejection };

        private static void Apply(TrackpadStartFacts facts)
        {
            string? why = TrackpadStartGate.Why(facts);
            _on = why == null;
            // Lent before the listener registers, and back once it has let go (MouseLeft).
            if (_on) Lend(true);
            TrackpadStartInput.Set(_on, count: TrackpadStartGate.On(Counting(facts)));
            string state = why == null ? "on" : $"off ({why})";
            // Known only a moment later: not worth a line.
            if (state == _state || (!_on && TrackpadStartGate.Here(facts) && facts.AntiCheat == null)) return;
            _state = state;
            DebugLogger.Log($"[Trackpad] Quicker trackpad {state}");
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
