using Microsoft.Gaming.XboxGameBar;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Data.Json;
using Windows.System;
using Windows.UI;
using Scarlett.Theming;
using OpacityStep = Scarlett.Theming.Opacity;
using Windows.UI.Text;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace ScarlettWidget
{
    /// <summary>
    /// Scarlett Command Center: quick, on-the-fly changes in Scarlett's own look. The game and its profile
    /// switch on top, then the operating mode card (a button per mode; LT / RT step Silent → Performance → Turbo →
    /// Manual), quick-setting tiles (A turns desktop controls on or off for the app behind Game Bar, steps resolution,
    /// refresh rate, overlay style, FSR, frame generation, then, where the device and Scarlett have them, fan mode and CPU boost (while Scarlett controls performance), Lossless Scaling
    /// (A asks it to scale the game) and stick lighting (A turns the lights on or off); the Menu button opens a tile's
    /// options), system sliders and a row of actions.
    /// Values come from Scarlett every second (state.json); changes go back as commands.
    /// </summary>
    public sealed partial class MainPage : Page
    {
        private static readonly (string Id, string Label, int Watts)[] Modes =
        {
            ("windows", "Windows", 0), ("silent", "Silent", 13), ("perf", "Performance", 17), ("turbo", "Turbo", 25), ("manual", "Manual", -1),
        };
        /// <summary>What LT / RT step through (same order as the in-game menu's StepPowerMode).</summary>
        private static readonly string[] QuickModes = { "silent", "perf", "turbo", "manual" };
        /// <summary>
        /// Fan mode choices, in the app's order. The ids are what the "fanMode" command takes and the state reports; they and
        /// the labels must match FanProfiles.Choices in the app (Scarlett/Services/Power/PerformanceControls.cs).
        /// </summary>
        private static readonly (string Id, string Label)[] FanModes = { ("auto", "Automatic"), ("silent", "Silent"), ("performance", "Performance"), ("turbo", "Turbo") };
        /// <summary>
        /// Stick lighting colours, in Settings' order: the ids are what the "lighting" command takes and the state reports;
        /// they, the labels and the swatches must match StickLightingReports.Palette in the app (Scarlett/Services/StickLightingReports.cs)
        /// and its en-US names (StickColour*).
        /// </summary>
        private static readonly (string Id, string Label, byte R, byte G, byte B)[] StickColours =
        {
            ("red", "Red", 255, 0, 0), ("orange", "Orange", 255, 64, 0), ("yellow", "Yellow", 255, 180, 0), ("green", "Green", 0, 255, 0),
            ("cyan", "Cyan", 0, 255, 255), ("blue", "Blue", 0, 0, 255), ("purple", "Purple", 128, 0, 255), ("pink", "Pink", 255, 0, 96),
            ("white", "White", 255, 255, 255),
        };
        /// <summary>Stick lighting effects, as StickLightingReports.Effects in the app (ids) and its en-US names (StickEffect*).</summary>
        private static readonly (string Id, string Label)[] StickEffects = { ("static", "Static"), ("breathing", "Breathing"), ("colour-cycle", "Colour cycle"), ("rainbow", "Rainbow") };
        /// <summary>Stick lighting brightness, 1 to 3 (StickLightingLow / Medium / High in the app).</summary>
        private static readonly string[] StickLevels = { "Low", "Medium", "High" };
        /// <summary>Resolution steps by height ("720p", "1080p", …): the tile steps through the ones the display offers.</summary>
        private static readonly int[] ResolutionSteps = { 720, 800, 1080, 1200, 1440, 1600, 2160 };
        private const int MinWatts = 7;
        private int MaxWatts => _state?.Int("maxW") ?? 35; // per model, from the app

        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly List<Action<JsonObject>> _updaters = new List<Action<JsonObject>>();
        private readonly Dictionary<string, (object Value, DateTime At)> _pending = new Dictionary<string, (object, DateTime)>();
        private XboxGameBarWidget _widget;
        private JsonObject _state;
        private string _layoutKey;
        private string _sheet;
        private readonly Dictionary<Button, string> _tileSheets = new Dictionary<Button, string>();

        // Brushes are made fresh for each use: Game Bar opens the widget in a new view, on a new UI thread, each time,
        // and a brush made on an earlier view's thread can't be used there (InvalidComObjectException, RPC_E_WRONG_THREAD).
        // Static ones crashed the widget when it was opened a second time.
        // The colors are Scarlett's own tokens (Scarlett/Theming/Palette.cs), so the widget matches the launcher.
        private static SolidColorBrush Muted => Paint(Palette.TextTertiary);
        private static SolidColorBrush Soft => Paint(Palette.TextSecondary);
        private static SolidColorBrush Caption => Paint(Palette.TextDim);
        private static SolidColorBrush CardBack => Paint(Palette.LightAt(OpacityStep.Subtle));
        private static SolidColorBrush TileBack => Paint(Palette.LightAt(OpacityStep.Subtle));
        private static SolidColorBrush ActionBack => Paint(Palette.LightAt(OpacityStep.Fill));
        private static SolidColorBrush ChipBack => Paint(Palette.LightAt(OpacityStep.Subtle));
        private static SolidColorBrush Track => Paint(Palette.LightAt(OpacityStep.Strong));
        private static SolidColorBrush Cover => Paint(Palette.ArtPlaceholder);
        private static SolidColorBrush Surface => Paint(Palette.Surface);
        private static SolidColorBrush White => Paint(Palette.Text);
        private static SolidColorBrush Text => Paint(Palette.TextStrong);
        private static SolidColorBrush Ink => Paint(Palette.TextOnLight);
        private static SolidColorBrush Clear => Rgba(0, 0, 0, 0); // tokens: local (transparent: no fill, not a color)

        public MainPage()
        {
            InitializeComponent();
            ApplyPalette();
            // LT / RT are taken in the preview (tunnelling) phase: the scroll viewer would otherwise page with them.
            // (LB / RB belong to Game Bar, which uses them to switch widgets.)
            PreviewKeyDown += OnPreviewKeyDown;
            AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), true);
            SheetScrim.Tapped += (s, e) => CloseSheet();
            _timer.Tick += (s, e) => Refresh();
            Loaded += (s, e) =>
            {
                Log.Write("MainPage loaded " + Log.Since() + " " + ActualWidth + "x" + ActualHeight);
                if (Window.Current != null) Window.Current.VisibilityChanged += OnWindowVisibilityChanged;
                BeginOpen("opened");
                _timer.Start();
            };
            Unloaded += (s, e) =>
            {
                _timer.Stop();
                if (Window.Current != null) Window.Current.VisibilityChanged -= OnWindowVisibilityChanged;
            };
        }

        /// <summary>Game Bar hid the widget with itself and now shows it again: start over as on opening.</summary>
        private void OnWindowVisibilityChanged(object sender, Windows.UI.Core.VisibilityChangedEventArgs e)
        {
            if (e.Visible) BeginOpen("shown again");
        }

        protected override void OnNavigatedTo(NavigationEventArgs e) => _widget = e.Parameter as XboxGameBarWidget;

        private static SolidColorBrush Rgba(byte a, byte r, byte g, byte b) => new SolidColorBrush(Color.FromArgb(a, r, g, b));
        private static SolidColorBrush Paint(Color color) => new SolidColorBrush(color);

        // The page's own colors, set here rather than in MainPage.xaml so they come from the palette.
        private void ApplyPalette()
        {
            Root.Background = Paint(Palette.Alpha(Palette.Surface, 0xF2));
            Header.BorderBrush = Paint(Palette.LightAt(OpacityStep.Subtle));
            Footer.BorderBrush = Paint(Palette.LightAt(OpacityStep.Subtle));
            Status.Foreground = Soft;
            Error.Foreground = Paint(Palette.Warning);
            SheetScrim.Background = Paint(Palette.ShadeAt(OpacityStep.Scrim));
            SheetPanel.Background = Paint(Palette.SurfaceRaised);
            SheetPanel.BorderBrush = Paint(Palette.LightAt(OpacityStep.Hairline));
            // Read by the buttons' templates when they are built, which is after this.
            Resources["ButtonBackgroundPointerOver"] = Paint(Palette.LightAt(OpacityStep.Fill));
            Resources["ButtonBackgroundPressed"] = Paint(Palette.LightAt(OpacityStep.Stronger));
            Resources["ButtonForegroundPointerOver"] = Paint(Palette.Text);
            Resources["ButtonForegroundPressed"] = Paint(Palette.Text);
        }

        // ── Input ───────────────────────────────────────────────────────

        private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (_editingPower)
            {
                switch (e.Key)
                {
                    case VirtualKey.GamepadDPadLeft: case VirtualKey.GamepadLeftThumbstickLeft: case VirtualKey.Left:
                        NudgePower(-1); e.Handled = true; return;
                    case VirtualKey.GamepadDPadRight: case VirtualKey.GamepadLeftThumbstickRight: case VirtualKey.Right:
                        NudgePower(+1); e.Handled = true; return;
                    case VirtualKey.GamepadDPadUp: case VirtualKey.GamepadDPadDown: case VirtualKey.GamepadLeftThumbstickUp:
                    case VirtualKey.GamepadLeftThumbstickDown: case VirtualKey.Up: case VirtualKey.Down:
                        e.Handled = true; return; // stay on the slider while adjusting
                    case VirtualKey.GamepadB: case VirtualKey.Escape:
                        SetEditingPower(false); e.Handled = true; return;
                }
            }
            if (e.Key != VirtualKey.GamepadLeftTrigger && e.Key != VirtualKey.GamepadRightTrigger) return;
            e.Handled = true; // never let the triggers page the scroll viewer
            if (e.KeyStatus.WasKeyDown || _sheet != null || !CanSetModes(_state)) return; // one step per press, not while held
            StepMode(e.Key == VirtualKey.GamepadRightTrigger ? 1 : -1);
        }

        private void OnKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (_sheet != null && (e.Key == VirtualKey.GamepadB || e.Key == VirtualKey.Escape))
            {
                CloseSheet();
                e.Handled = true;
            }
            else if (_sheet == null && (e.Key == VirtualKey.GamepadMenu || e.Key == VirtualKey.Application || e.Key == VirtualKey.GamepadView)
                     && FocusManager.GetFocusedElement() is Button b && _tileSheets.TryGetValue(b, out var sheet))
            {
                OpenSheet(sheet);
                e.Handled = true;
            }
        }

        // ── Refresh from Scarlett ───────────────────────────────────────────

        // ── Opening ──
        private DateTime _openedUtc;        // when the widget was opened or shown again
        private DateTime _lastHeartbeat;
        private DateTime _stateWritten;     // when Scarlett wrote the state shown
        private bool _freshSinceOpen;       // Scarlett has written state since the widget opened
        private bool _paintedSinceOpen;
        private bool _fast;                 // looking at state.json every 100 ms while opening
        private bool _waiting;              // no state at all yet, a moment after opening

        /// <summary>
        /// The widget was opened or shown again. Scarlett only writes state while the widget is open, so what's on disk is
        /// old: show it at once anyway, say hello so Scarlett's command watcher writes fresh state straight away, and look
        /// for it every 100 ms until it arrives. (It used to wait for both sides' 1 s timers and show "Waiting for Scarlett".)
        /// </summary>
        private void BeginOpen(string why)
        {
            _openedUtc = DateTime.UtcNow;
            _freshSinceOpen = false;
            _paintedSinceOpen = false;
            Log.Write(why + " " + Log.Since());
            Bridge.Heartbeat(); // first, so Scarlett counts the widget as open when the hello arrives
            _lastHeartbeat = _openedUtc;
            Bridge.Send(Bridge.Cmd("hello"));
            SetFast(true);
            Refresh();
        }

        private void SetFast(bool fast)
        {
            if (_fast == fast) return;
            _fast = fast;
            _timer.Interval = TimeSpan.FromMilliseconds(fast ? 100 : 1000);
        }

        private void Refresh()
        {
            if (Window.Current != null && !Window.Current.Visible)
            {
                SetFast(false);
                return; // hidden with Game Bar: nothing to show, and no heartbeat (Scarlett stops writing)
            }
            var now = DateTime.UtcNow;
            if (now - _lastHeartbeat >= TimeSpan.FromMilliseconds(900))
            {
                Bridge.Heartbeat();
                _lastHeartbeat = now;
            }
            bool opening = !_freshSinceOpen && now - _openedUtc < TimeSpan.FromSeconds(3);
            // While opening, read the state again only once Scarlett has written it.
            if (_fast && opening && _state != null && Bridge.StateWritten() == _stateWritten) return;

            var s = Bridge.ReadState(out var written);
            if (s != null && !_freshSinceOpen && written >= _openedUtc)
            {
                _freshSinceOpen = true;
                Log.Write("first fresh state " + Log.Since() + " (" + (long)(now - _openedUtc).TotalMilliseconds + " ms after opening)");
            }
            if (_fast && (_freshSinceOpen || !opening)) SetFast(false);
            // Old state is shown while opening (Scarlett answers within a moment); after that only state Scarlett wrote
            // in the last 6 s counts, else Scarlett isn't running.
            bool fresh = s != null && now - written <= TimeSpan.FromSeconds(6);
            if (!fresh && !(opening && s != null)) s = null;
            _state = s;
            _stateWritten = written;
            _waiting = s == null && opening;
            // Scarlett's color choices: the focus ring is the highlight the user picked (Settings → System → Colors).
            // Older Scarlett versions don't send them, which counts as the defaults.
            if (s != null) Palette.ApplyChoices(s.Str("accent"), s.Str("highlight"));

            var game = s?.Obj("game");
            string key = s == null ? (_waiting ? "waiting" : "none") :(s.Bool("supported") == false ? "unsupported" : (s.Bool("scarlett") == true ? "scarlett" : "ac") + "|" + (game?.Str("key") ?? ""));
            // Who is in control and who else runs are shown in the mode card: rebuild it when they change.
            if (s != null) key += "|" + s.Str("owner") + "|" + string.Join(",", AlsoRunning(s));
            if (s?.Obj("disp")?.Int("bright") != null) key += "|brightness";
            // Fan mode and CPU boost are only there on devices (and power plans) that have them.
            if (s?.Obj("sys")?.Str("fanMode") != null) key += "|fan";
            if (s?.Obj("sys")?.Bool("boost") != null) key += "|boost";
            // Stick lighting where Scarlett can set it on this device; Lossless Scaling where it's installed.
            if (s?.Obj("lighting") != null) key += "|lighting";
            if (s?.Obj("lossless") != null) key += "|lossless";
            // Desktop controls, while there is an app behind Game Bar they can be turned on or off for.
            if (s?.Obj("desk") != null) key += "|desk";
            if (DisplayLocked(s)) key += "|displayLocked";
            // The rings are built with the highlight's color: rebuild when it changes.
            key += "|" + Palette.FocusRing;
            if (key != _layoutKey)
            {
                _layoutKey = key;
                Build();
            }
            if (s == null) { Status.Text = _waiting ? "Connecting to Scarlett…" : ""; return; }
            if (!_paintedSinceOpen)
            {
                _paintedSinceOpen = true;
                Log.Write("first paint (" + (fresh && written >= _openedUtc ? "fresh" : "stale, " + (long)(now - written).TotalSeconds + " s old") + ") " + Log.Since());
            }

            var m = s.Obj("m");
            var parts = new List<string>();
            if (m.Num("apu") is double apu) parts.Add("APU " + apu.ToString("0.0") + " W");
            if (m.Int("bat") is int bat)
                parts.Add(bat + "%" + (m.Bool("charging") == true ? " · charging" : m.Int("leftMin") is int left ? " · " + Duration(left) : ""));
            Status.Text = string.Join("    ", parts);
            Error.Text = s.Str("err") ?? "";
            Apply(s);
        }

        private void Apply(JsonObject s)
        {
            if (s == null) return;
            foreach (var u in _updaters) u(s);
        }

        private static string Duration(int minutes) => minutes >= 60 ? (minutes / 60) + " h " + (minutes % 60).ToString("00") : minutes + " min";

        /// <summary>The power source in use now: changes always go to the profile that's active.</summary>
        private static string EditSource(JsonObject s) => s?.Str("src") ?? "battery";

        /// <summary>On a living-room PC Scarlett changes the display only from its in-game menu, where unconfirmed modes revert.</summary>
        private static bool DisplayLocked(JsonObject s) => s?.Obj("disp")?.Bool("locked") == true;

        private static bool CanSetModes(JsonObject s) => s != null && s.Bool("supported") != false && s.Bool("scarlett") == true;

        private static bool HasGame(JsonObject s) => s?.Obj("game") != null;

        /// <summary>True when the running game has its own settings (for either power source).</summary>
        private bool ProfileOn(JsonObject s)
        {
            if (Pending("profile") is bool p) return p;
            var g = s.Obj("watts")?.Obj("game");
            return g != null && ((g.Int("battery") ?? -1) >= 0 || (g.Int("plugged") ?? -1) >= 0);
        }

        /// <summary>The watts in effect for the profile being edited (0 = Windows decides).</summary>
        private int EditWatts(JsonObject s)
        {
            if (Pending("watts") is int p) return p;
            var src = EditSource(s);
            var w = s.Obj("watts");
            if (HasGame(s) && ProfileOn(s) && w?.Obj("game")?.Int(src) is int gw && gw >= 0) return gw;
            return w?.Obj("default")?.Int(src) ?? 0;
        }

        /// <summary>The edited profile is in Manual mode (kept even when its watts match a preset).</summary>
        private bool EditManual(JsonObject s)
        {
            if (Pending("manual") is bool p) return p;
            var man = s.Obj("watts")?.Obj("manual");
            var scope = HasGame(s) && ProfileOn(s) ? "game" : "default";
            return man?.Obj(scope)?.Bool(EditSource(s)) == true;
        }

        /// <summary>The last Manual watts of the profile being edited (0 if never set), remembered by Scarlett.</summary>
        private int LastManual(JsonObject s)
        {
            if (Pending("lastManual") is int p) return p;
            string scope = HasGame(s) && ProfileOn(s) ? "game" : "default";
            return s?.Obj("watts")?.Obj("lastManual")?.Obj(scope)?.Int(EditSource(s)) ?? 0;
        }

        private string EditMode(JsonObject s)
        {
            int w = EditWatts(s);
            return w > 0 && EditManual(s) ? "manual" : ModeOf(w);
        }

        private static string ModeOf(int watts)
        {
            foreach (var m in Modes) if (m.Watts == watts) return m.Id;
            return "manual";
        }

        private object Pending(string key) =>
            _pending.TryGetValue(key, out var v) && DateTime.UtcNow - v.At < TimeSpan.FromSeconds(2.5) ? v.Value : null;

        private void Hold(string key, object value) => _pending[key] = (value, DateTime.UtcNow);

        // ── Commands ────────────────────────────────────────────────────

        private void SetWatts(int watts, bool manual)
        {
            Hold("watts", watts);
            Hold("manual", manual);
            if (manual && watts > 0) Hold("lastManual", watts);
            string scope = HasGame(_state) && ProfileOn(_state) ? "game" : "default";
            Bridge.Send(Bridge.Cmd("watts").With("scope", scope).With("src", EditSource(_state)).With("w", watts).With("manual", manual));
            Apply(_state);
        }

        private void SetProfile(bool on)
        {
            Hold("profile", on);
            var d = _state.Obj("watts")?.Obj("default");
            foreach (var src in new[] { "battery", "plugged" })
                Bridge.Send(Bridge.Cmd("watts").With("scope", "game").With("src", src).With("w", on ? (d?.Int(src) ?? 0) : -1)
                    .With("manual", on && _state.Obj("watts")?.Obj("manual")?.Obj("default")?.Bool(src) == true));
            Apply(_state);
        }

        private void SetMode(string id)
        {
            if (id == "manual")
            {
                // Manual goes back to the last Manual watts of this profile (the game's, or your defaults),
                // else keeps the current watts (or 15 W). It stays Manual whatever the value.
                int last = LastManual(_state), cur = EditWatts(_state);
                SetWatts(last > 0 ? last : cur > 0 ? cur : 15, true);
            }
            else SetWatts(Modes.First(m => m.Id == id).Watts, false);
        }

        /// <summary>LT / RT: one step along Silent → Performance → Turbo → Manual, applied right away; stops at the ends.</summary>
        private void StepMode(int dir)
        {
            int i = Array.IndexOf(QuickModes, EditMode(_state));
            int next = i < 0 ? (dir > 0 ? 0 : QuickModes.Length - 1) : Math.Max(0, Math.Min(QuickModes.Length - 1, i + dir));
            if (next == i) return;
            SetMode(QuickModes[next]);
        }

        /// <summary>The display's resolutions at the standard steps (720p, 1080p, 1440p, 4K…), smallest first.</summary>
        private static List<(int W, int H)> ResolutionCycle(JsonObject s)
        {
            var modes = s?.Obj("disp")?.Arr("modes")?.Select(x => x.GetString().Split('x')).Select(p => (W: int.Parse(p[0]), H: int.Parse(p[1]))).ToList()
                        ?? new List<(int W, int H)>();
            return modes.Where(m => ResolutionSteps.Contains(m.H)).GroupBy(m => m.H).Select(g => g.OrderByDescending(m => m.W).First()).OrderBy(m => m.H).ToList();
        }

        private (int W, int H)? CurrentResolution(JsonObject s)
        {
            if (Pending("res") is string p) { var a = p.Split('x'); return (int.Parse(a[0]), int.Parse(a[1])); }
            var d = s?.Obj("disp");
            return d?.Int("w") is int w && d.Int("h") is int h ? (w, h) : ((int, int)?)null;
        }

        /// <summary>Resolution tile: next step up, wrapping to the smallest (720p ↔ 1080p on the Ally, more on a bigger display).</summary>
        private void CycleResolution()
        {
            var steps = ResolutionCycle(_state);
            if (steps.Count < 2) { OpenSheet("display"); return; }
            var cur = CurrentResolution(_state);
            int i = cur.HasValue ? steps.FindIndex(m => m.H == cur.Value.H) : -1;
            var next = i < 0 ? steps.FirstOrDefault(m => cur == null || m.H > cur.Value.H) : steps[(i + 1) % steps.Count];
            if (next.H == 0) next = steps[0];
            Hold("res", next.W + "x" + next.H);
            Bridge.Send(Bridge.Cmd("display").With("w", next.W).With("h", next.H).With("hz", _state.Obj("disp")?.Int("hz") ?? 0));
            Apply(_state);
        }

        /// <summary>Overlay tile: Off → Minimal → Row → Compact → Full → Off.</summary>
        private void CycleOverlay()
        {
            string cur = Ov(_state, "style") as string ?? "off";
            int i = Array.FindIndex(OverlayStyles, x => x.Id == cur);
            SendOverlay("style", OverlayStyles[(i + 1) % OverlayStyles.Length].Id);
        }

        /// <summary>An AMD driver feature ("fsr", "framegen", "sharpen") from Scarlett, preferring a change just made here.</summary>
        private (bool Supported, bool On, int Sharp, int Min, int Max) Gfx(JsonObject s, string what)
        {
            var f = s?.Obj("gfx")?.Obj(what);
            bool on = Pending("gfx." + what) as bool? ?? f?.Bool("on") == true;
            int sharp = Pending("gfx." + what + ".sharp") as int? ?? f?.Int("sharp") ?? 0;
            return (f?.Bool("sup") == true, on, sharp, f?.Int("min") ?? 0, f?.Int("max") ?? 100);
        }

        private void SetGfx(string what, bool? on = null, int? sharp = null)
        {
            var cmd = Bridge.Cmd("gfx").With("what", what);
            if (on is bool o) { Hold("gfx." + what, o); cmd.With("on", o); }
            if (sharp is int v) { Hold("gfx." + what + ".sharp", v); cmd.With("sharp", v); }
            Bridge.Send(cmd);
            Apply(_state);
            if (_sheet != null) FillSheet();
        }

        private void SetFrameLimit(int fps)
        {
            Hold("gfx.frtc", fps);
            var cmd = Bridge.Cmd("gfx").With("what", "frtc").With("on", fps > 0);
            if (fps > 0) cmd.With("fps", fps);
            Bridge.Send(cmd);
            Apply(_state);
            if (_sheet != null) FillSheet();
        }

        /// <summary>The fan mode id in force ("auto" when Scarlett doesn't say), preferring a change just made here.</summary>
        private string FanMode(JsonObject s) => Pending("fanMode") as string ?? s?.Obj("sys")?.Str("fanMode") ?? "auto";

        private static string FanModeLabel(string id) => FanModes.FirstOrDefault(x => x.Id == id).Label ?? "Automatic";

        private void SetFanMode(string id)
        {
            Hold("fanMode", id);
            Bridge.Send(Bridge.Cmd("fanMode").With("v", id));
            Apply(_state);
            if (_sheet != null) FillSheet();
        }

        /// <summary>Whether CPU boost is on, preferring a change just made here.</summary>
        private bool Boost(JsonObject s) => Pending("boost") as bool? ?? s?.Obj("sys")?.Bool("boost") == true;

        /// <summary>Fan mode tile: Automatic → Silent → Performance → Turbo → Automatic.</summary>
        private void StepFanMode()
        {
            int i = Array.FindIndex(FanModes, x => x.Id == FanMode(_state));
            SetFanMode(FanModes[(i + 1) % FanModes.Length].Id);
        }

        // ── Desktop controls ──

        /// <summary>Whether desktop controls are on for the app behind Game Bar, preferring a change just made here.</summary>
        private bool DesktopOn(JsonObject s) => Pending("desk") as bool? ?? s?.Obj("desk")?.Bool("on") == true;

        /// <summary>The app desktop controls are turned on or off for ("Microsoft Edge").</summary>
        private static string DesktopApp(JsonObject s) => s?.Obj("desk")?.Str("app") ?? "";

        /// <summary>Turn desktop controls on or off for that app (Scarlett saves it and says so on screen).</summary>
        private void ToggleDesktop()
        {
            Hold("desk", !DesktopOn(_state));
            Bridge.Send(Bridge.Cmd("desktop"));
            Apply(_state);
            if (_sheet != null) FillSheet();
        }

        private void SetBoost(bool on)
        {
            Hold("boost", on);
            Bridge.Send(Bridge.Cmd("boost").With("on", on));
            Apply(_state);
            if (_sheet != null) FillSheet();
        }

        // ── Stick lighting ──

        /// <summary>The stick lighting setting ("on", "brightness", "colour", "effect"), preferring a change just made here.</summary>
        private object Light(JsonObject s, string key)
        {
            var p = Pending("lighting." + key);
            if (p != null) return p;
            var l = s?.Obj("lighting");
            if (key == "on") return l?.Bool("on") ?? true;
            if (key == "brightness") return l?.Int("brightness") ?? StickLevels.Length;
            return l?.Str(key) ?? (key == "colour" ? "white" : "static");
        }

        /// <summary>The app that sets the lights instead of Scarlett, or null when Scarlett may set them.</summary>
        private static string LightingHeldBy(JsonObject s) => s?.Obj("lighting")?.Str("heldBy");

        private static string StickColourLabel(string id) => StickColours.FirstOrDefault(x => x.Id == id).Label ?? "White";

        private static string StickEffectLabel(string id) => StickEffects.FirstOrDefault(x => x.Id == id).Label ?? "Static";

        /// <summary>Colour cycle and rainbow choose their own colours: only static and breathing use the one chosen.</summary>
        private static bool EffectUsesColour(string effect) => effect == "static" || effect == "breathing";

        /// <summary>Off, the colour (static) or the effect; the app that has the lights while another app sets them.</summary>
        private string LightingValue(JsonObject s)
        {
            if (LightingHeldBy(s) is string held) return held;
            if (!(bool)Light(s, "on")) return "Off";
            string effect = (string)Light(s, "effect");
            return effect == "static" ? StickColourLabel((string)Light(s, "colour")) : StickEffectLabel(effect);
        }

        /// <summary>Lighting tile: lights on or off. While another app has the lights, the sheet says who instead.</summary>
        private void ToggleLighting()
        {
            if (LightingHeldBy(_state) != null) { OpenSheet("lighting"); return; }
            SetLighting("on", !(bool)Light(_state, "on"));
        }

        private void SetLighting(string key, object value)
        {
            Hold("lighting." + key, value);
            var cmd = Bridge.Cmd("lighting");
            if (value is bool b) cmd.With(key, b);
            else if (value is int n) cmd.With(key, n);
            else cmd.With(key, (string)value);
            Bridge.Send(cmd);
            Apply(_state);
            if (_sheet != null) FillSheet();
        }

        // ── Lossless Scaling ──

        /// <summary>"Scale when the game starts", for the game in front (kept per game by Scarlett).</summary>
        private void SetScaleOnStart(bool on)
        {
            Hold("lossless.scaleOnStart", on);
            Bridge.Send(Bridge.Cmd("lossless").With("op", "scaleOnStart").With("on", on));
            if (_sheet != null) FillSheet();
        }

        /// <summary>Lossless Scaling frame generation choices: off, then LSFG 3 at a fixed multiplier.</summary>
        private static readonly int[] FrameGens = { 0, 2, 3, 4 };

        private static string Times(int x) => x > 0 ? x + "×" : "Off";

        /// <summary>
        /// Lossless Scaling frame generation for the game in front: a choice just made here, the one Scarlett is switching
        /// to (shown as the value while it works), else what Scarlett has on for the game (0: off, as far as it knows).
        /// </summary>
        private int LosslessFrameGen(JsonObject s)
        {
            if (Pending("lossless.fg") is int p) return p;
            var l = s?.Obj("lossless");
            if (l?.Str("fgStatus") == "switching") return l.Int("fgTarget") ?? 0;
            return l?.Int("fg") ?? 0;
        }

        /// <summary>
        /// Frame generation for the game in front ("Off", "2×"): the choice itself from the moment it is made, while
        /// Scarlett switches in the background, or how the last switch failed (for a minute); else what Scarlett last did
        /// with the Scale shortcut (the in-game menu's wording), or whether Lossless Scaling runs.
        /// </summary>
        private string LosslessValue(JsonObject s)
        {
            var l = s?.Obj("lossless");
            int target = -1;
            if (Pending("lossless.fg") is int p) target = p;
            else if (l?.Str("fgStatus") == "switching") target = l.Int("fgTarget") ?? 0;
            if (target >= 0) return Times(target);
            switch (l?.Str("fgStatus"))
            {
                case "could-not-close": return "Couldn't close it";
                case "settings-unchanged": return "Settings not changed";
                case "did-not-start": return "Didn't start";
                case "not-in-front": return "Game wasn't in front";
                case "no-shortcut": return "Can't press its shortcut";
            }
            int fg = l?.Int("fg") ?? 0;
            if (fg > 0) return Times(fg);
            switch (l?.Str("status"))
            {
                case "asked-scale": return "Asked to scale";
                case "did-not-start": return "Didn't start";
                case "not-in-front": return "Game wasn't in front";
                case "no-shortcut": return "Can't press its shortcut";
                case "looks-scaled": return "Looked scaled already";
            }
            if (HasGame(s) && l?.Bool("editable") == true) return "Off";
            return l?.Bool("running") == true ? "Running" : "Not running";
        }

        /// <summary>
        /// Lossless Scaling tile: A switches frame generation from Off to 2×, and from any multiplier to Off. Each change
        /// restarts Lossless Scaling, so A doesn't step through 3× and 4×; the sheet has every choice.
        /// With no game, a settings file Scarlett can't change, or a shortcut it can't press, the sheet says why.
        /// </summary>
        private void LosslessScale()
        {
            var l = _state?.Obj("lossless");
            if (!HasGame(_state) || l == null || l.Bool("editable") != true) { OpenSheet("lossless"); return; }
            int next = LosslessFrameGen(_state) > 0 ? 0 : 2;
            if (next > 0 && l.Bool("canPress") == false) { OpenSheet("lossless"); return; }
            SetLosslessFrameGen(next);
        }

        /// <summary>Frame generation for the game in front: Scarlett applies it once the choices stop (it restarts Lossless Scaling).</summary>
        private void SetLosslessFrameGen(int x)
        {
            Hold("lossless.fg", x);
            Bridge.Send(Bridge.Cmd("lossless").With("op", "frameGen").With("x", x));
            Apply(_state);
            if (_sheet != null) FillSheet();
        }

        /// <summary>
        /// "Scale this game": Scarlett starts Lossless Scaling if needed, puts the game back in front (Game Bar goes) and
        /// presses its shortcut, with its settings as they are (for upscaling alone).
        /// </summary>
        private void LosslessScalePlain()
        {
            if (!HasGame(_state) || _state.Obj("lossless")?.Bool("canPress") == false) return;
            if (_sheet != null) CloseSheet();
            Bridge.Send(Bridge.Cmd("lossless").With("op", "scale"));
        }

        private void ToggleGfx(string what)
        {
            var g = Gfx(_state, what);
            if (!g.Supported) { OpenSheet("gfx"); return; }
            SetGfx(what, on: !g.On);
        }

        private static void Action_(string name) => Bridge.Send(Bridge.Cmd("action").With("name", name));

        // ── Layout ──────────────────────────────────────────────────────

        private void Build()
        {
            // A rebuild (a game starts or ends, an app comes in behind Game Bar, Scarlett answers...) used to drop you back
            // at the top with any option sheet closed. Remember where you were, to put you back there.
            string focusName = FocusManager.GetFocusedElement() is Control had && IsInside(had, Body) ? AutomationProperties.GetName(had) : null;
            string sheet = _sheet;
            if (sheet != null) focusName = _sheetOpener != null ? AutomationProperties.GetName(_sheetOpener) : null;
            double offset = Scroll.VerticalOffset;

            _updaters.Clear();
            _editingPower = false;
            _showEditing = null;
            Body.Children.Clear();
            Hints.Children.Clear();
            CloseSheet();
            var s = _state;
            if (s == null)
            {
                Body.Children.Add(new Border { Padding = new Thickness(4, 14, 4, 0), Child = Note(_waiting
                    ? "Connecting to Scarlett…"
                    : "Scarlett isn't running or hasn't answered yet. The Command Center works together with the Scarlett app.") });
                return;
            }

            _tileSheets.Clear();
            Body.Children.Add(GameRow(s));
            if (s.Bool("supported") == true) Body.Children.Add(ModeCard(s));
            Body.Children.Add(QuickCard(s));
            Body.Children.Add(SystemCard());
            Body.Children.Add(Actions());

            if (CanSetModes(s)) Hint("Mode", "LT", "RT");
            Hint("Change", "A");
            Hint("Options", "☰");
            Hint("Close", "B");
            Apply(s);

            // Once the new controls are laid out: the same scroll position, focus on the same control, and its sheet
            // open again if one was (only if the control that opened it is still there).
            if (focusName == null && sheet == null && offset <= 0) return;
            _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () =>
            {
                if (_state == null) return;
                Scroll.ChangeView(null, offset, null, true);
                var again = focusName == null ? null : FindByName(Body, focusName);
                if (again == null || !again.Focus(FocusState.Keyboard)) return;
                if (sheet != null && _sheet == null) OpenSheet(sheet);
            });
        }

        private void Hint(string label, params string[] keys)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var k in keys) row.Children.Add(Glyph(k));
            row.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(1, 0, 0, 0) });
            Hints.Children.Add(row);
        }

        /// <summary>A controller button: round for A / B / X / Y, a rounded pill for LT / RT.</summary>
        private static Border Glyph(string key) => new Border
        {
            MinWidth = key.Length > 1 ? 30 : 21, Height = 21, CornerRadius = new CornerRadius(key.Length > 1 ? 6 : 11),
            BorderBrush = Muted, BorderThickness = new Thickness(1.5), Padding = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = key, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };

        /// <summary>A card: rounded, faintly lit, with a spaced-caps title.</summary>
        private static Border Card(string title, out StackPanel content, double spacing = 12)
        {
            content = new StackPanel { Spacing = spacing };
            content.Children.Add(Caps(title));
            return new Border { CornerRadius = new CornerRadius(16), Background = CardBack, Padding = new Thickness(16, 14, 16, 14), Child = content };
        }

        /// <summary>Scarlett's focus: a 3 px ring in the highlight color (white by default) around whatever the controller is on.</summary>
        private static T Ring<T>(T c) where T : Control
        {
            c.UseSystemFocusVisuals = true;
            c.FocusVisualPrimaryBrush = Paint(Palette.FocusRing);
            c.FocusVisualPrimaryThickness = new Thickness(3);
            c.FocusVisualSecondaryThickness = new Thickness(0);
            c.FocusVisualMargin = new Thickness(-3);
            return c;
        }

        // ── Game and its profile switch ─────────────────────────────────

        private FrameworkElement GameRow(JsonObject s)
        {
            var g = new Grid { Padding = new Thickness(4, 12, 4, 4), ColumnSpacing = 14 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = s.Obj("game")?.Str("name");
            g.Children.Add(new Border
            {
                Width = 44, Height = 44, CornerRadius = new CornerRadius(10), Background = Cover,
                Child = new TextBlock { Text = string.IsNullOrEmpty(name) ? "—" : name.Substring(0, 1).ToUpperInvariant(), FontSize = 19, FontWeight = FontWeights.ExtraBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });

            var title = new TextBlock { Text = name ?? "No game running", FontSize = 16, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
            var sub = new TextBlock { FontSize = 12.5, Foreground = Muted, TextTrimming = TextTrimming.CharacterEllipsis };
            var text = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { title, sub } };
            Grid.SetColumn(text, 1);
            g.Children.Add(text);

            if (name == null || !CanSetModes(s))
            {
                sub.Text = name == null ? "Changes apply to your default settings" : "Game profiles need Scarlett performance control";
                return g;
            }

            var sw = Switch("Use game profile", () => SetProfile(!ProfileOn(_state)), out var setOn);
            Grid.SetColumn(sw, 2);
            g.Children.Add(sw);
            _updaters.Add(st =>
            {
                bool on = ProfileOn(st);
                setOn(on);
                sub.Text = on ? "Game profile on · saved for this game" : "Game profile off · using your defaults";
            });
            return g;
        }

        /// <summary>An on / off switch drawn in Scarlett's style: white track and dark knob when on, outlined when off.</summary>
        private static Button Switch(string name, Action toggle, out Action<bool> setOn)
        {
            var knob = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Center };
            var b = Ring(new Button
            {
                Width = 44, Height = 24, Padding = new Thickness(0), CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                BorderThickness = new Thickness(1.5), Content = knob,
            });
            AutomationProperties.SetName(b, name);
            b.Click += (o, e) => toggle();
            setOn = on =>
            {
                b.Background = on ? White : Clear;
                b.BorderBrush = on ? White : Caption;
                knob.Background = on ? Surface : Muted;
                knob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                knob.Margin = new Thickness(on ? 0 : 2.5, 0, on ? 2.5 : 0, 0);
            };
            return b;
        }

        // ── Operating mode ──────────────────────────────────────────────

        /// <summary>The other device control apps Scarlett reports running (G-Helper...); empty from an older Scarlett.</summary>
        private static List<string> AlsoRunning(JsonObject s) =>
            s?.Arr("also")?.Where(x => x.ValueType == JsonValueType.String).Select(x => x.GetString()).ToList() ?? new List<string>();

        private FrameworkElement ModeCard(JsonObject s)
        {
            var card = Card("Operating mode", out var panel);
            if (s.Bool("scarlett") != true)
            {
                // Whatever has the device: Armoury Crate, or an app run in its place (G-Helper...).
                string owner = s.Str("owner");
                if (string.IsNullOrEmpty(owner)) owner = "Armoury Crate"; // an older Scarlett doesn't say
                var others = AlsoRunning(s);
                panel.Children.Add(Note(owner + " is in control, so modes and game profiles can't be set from here."
                    + (others.Count > 0 ? " Also running: " + string.Join(", ", others) + "." : "")));
                var b = Ring(new Button { Content = "Use Scarlett performance control", HorizontalAlignment = HorizontalAlignment.Stretch, Height = 44, CornerRadius = new CornerRadius(10), Background = White, Foreground = Ink, FontWeight = FontWeights.SemiBold });
                b.Click += (o, e) => Bridge.Send(Bridge.Cmd("scarlettControl").With("on", true));
                panel.Children.Add(b);
                return card;
            }

            // Another control app running under Scarlett control can change power or the controls behind its back.
            var alsoRunning = AlsoRunning(s);
            if (alsoRunning.Count > 0)
                panel.Children.Add(Note("Also running: " + string.Join(", ", alsoRunning) + "." + (alsoRunning.Count == 1 ? " It" : " They") + " can change what Scarlett sets."));

            // "Performance  17 W"
            var modeName = new TextBlock { FontSize = 26, FontWeight = FontWeights.ExtraBold, VerticalAlignment = VerticalAlignment.Bottom };
            var modeWatts = new TextBlock { FontSize = 15, Foreground = Muted, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) };
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { modeName, modeWatts } });

            panel.Children.Add(PowerSlider());

            // LT · a button per mode (the one in use is white) · RT
            var modes = new Grid { ColumnSpacing = 6 };
            modes.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var modeButtons = new List<(string Id, Button B, TextBlock Name, TextBlock Watts)>();
            for (int k = 0; k < QuickModes.Length; k++)
            {
                var m = Modes.First(x => x.Id == QuickModes[k]);
                modes.ColumnDefinitions.Add(new ColumnDefinition());
                var n = new TextBlock { Text = m.Label, FontSize = 12.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                var wt = new TextBlock { Text = m.Watts > 0 ? m.Watts + " W" : "Custom", FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center };
                var b = Ring(new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
                    Height = 50, Padding = new Thickness(4, 0, 4, 0), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(0),
                    Content = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { n, wt } },
                });
                AutomationProperties.SetName(b, m.Label);
                string id = m.Id;
                b.Click += (o, e) => SetMode(id);
                Grid.SetColumn(b, k + 1);
                modes.Children.Add(b);
                modeButtons.Add((id, b, n, wt));
            }
            modes.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var lt = Glyph("LT");
            var rt = Glyph("RT");
            Grid.SetColumn(rt, QuickModes.Length + 1);
            modes.Children.Add(lt);
            modes.Children.Add(rt);
            panel.Children.Add(modes);

            _updaters.Add(st =>
            {
                int w = EditWatts(st);
                string mode = EditMode(st);
                modeName.Text = Modes.First(x => x.Id == mode).Label;
                modeWatts.Text = w > 0 ? w + " W" : "Windows decides";
                foreach (var mb in modeButtons)
                {
                    bool on = mb.Id == mode;
                    mb.B.Background = on ? White : ChipBack;
                    mb.Name.Foreground = on ? Ink : Text;
                    mb.Watts.Foreground = on ? Surface : Caption;
                }
            });
            return card;
        }

        // ── Power limit slider ──────────────────────────────────────────

        private bool _editingPower;
        private Action _showEditing;

        private double Fraction(int watts) => (watts - MinWatts) / (double)(MaxWatts - MinWatts);

        /// <summary>
        /// The power limit: a track from MinWatts to MaxWatts with a dot where each preset mode sits, a dot at the last
        /// Manual watts, and a knob at the current watts. Focus it and press A to adjust: left / right change it 1 W at a time (switching to Manual),
        /// A or B finish. With touch or a mouse, tapping the track sets the watts there.
        /// </summary>
        private FrameworkElement PowerSlider()
        {
            const double knobSize = 18, dotSize = 8, edge = knobSize / 2;
            var host = new Grid { Height = 24 };
            var track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Track, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(edge, 0, edge, 0) };
            var fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            host.Children.Add(track);
            host.Children.Add(fill);
            var presets = Modes.Where(m => m.Watts > 0).ToList();
            var dots = presets.Select(_ => new Border { Width = dotSize, Height = dotSize, CornerRadius = new CornerRadius(dotSize / 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center }).ToList();
            foreach (var d in dots) host.Children.Add(d);
            // Manual's dot sits at the last Manual watts for this profile, so it moves as you adjust.
            var manualDot = new Border { Width = dotSize, Height = dotSize, CornerRadius = new CornerRadius(dotSize / 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            host.Children.Add(manualDot);
            var knob = new Border { Width = knobSize, Height = knobSize, CornerRadius = new CornerRadius(knobSize / 2), Background = White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            host.Children.Add(knob);

            int watts = 0, manualWatts = 0;
            double X(double f) => edge + Math.Max(0, host.ActualWidth - knobSize) * Math.Max(0, Math.Min(1, f));
            // The knob and fill glide to the new watts; the dots and labels follow the value straight away.
            Glider glide = null;
            glide = new Glider(_ => LayoutNow());
            void Layout() => glide.To(watts > 0 ? Fraction(watts) : 0);
            _powerTrack = host;
            void LayoutNow()
            {
                if (host.ActualWidth <= 0) return;
                double f = glide.Current;
                fill.Margin = new Thickness(edge, 0, 0, 0);
                fill.Width = Math.Max(0, X(f) - edge);
                knob.Margin = new Thickness(X(f) - knobSize / 2, 0, 0, 0);
                knob.Visibility = watts > 0 ? Visibility.Visible : Visibility.Collapsed;
                for (int k = 0; k < dots.Count; k++)
                {
                    double df = Fraction(presets[k].Watts);
                    dots[k].Margin = new Thickness(X(df) - dotSize / 2, 0, 0, 0);
                    dots[k].Background = watts > 0 && presets[k].Watts <= watts ? Surface : Caption; // dark on the white fill
                }
                manualDot.Visibility = manualWatts > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (manualWatts > 0)
                {
                    manualDot.Margin = new Thickness(X(Fraction(manualWatts)) - dotSize / 2, 0, 0, 0);
                    manualDot.Background = watts > 0 && manualWatts <= watts ? Surface : Caption;
                }
            }
            host.SizeChanged += (o, e) => Layout();

            var caption = new TextBlock { FontSize = 11.5, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed, Text = "◀ ▶  1 W at a time   ·   A  done" };
            var b = Ring(new Button
            {
                Content = new StackPanel { Spacing = 4, Children = { host, caption } },
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(10, 8, 10, 8), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(0), Background = Clear,
            });
            AutomationProperties.SetName(b, "Power limit");

            // A tap on the track sets the watts at that point; it doesn't toggle adjusting.
            bool tapped = false;
            host.AddHandler(PointerReleasedEvent, new PointerEventHandler((o, e) =>
            {
                var point = e.GetCurrentPoint(host);
                if (e.Pointer.PointerDeviceType == Windows.Devices.Input.PointerDeviceType.Mouse && point.Properties.PointerUpdateKind != Windows.UI.Input.PointerUpdateKind.LeftButtonReleased) return;
                double f = (point.Position.X - edge) / Math.Max(1, host.ActualWidth - knobSize);
                int w = (int)Math.Round(MinWatts + Math.Max(0, Math.Min(1, f)) * (MaxWatts - MinWatts));
                SetWatts(w, true);
                tapped = true;
            }), true);
            b.Click += (o, e) =>
            {
                if (tapped) { tapped = false; return; }
                SetEditingPower(!_editingPower);
            };
            b.LostFocus += (o, e) => SetEditingPower(false);

            _showEditing = () =>
            {
                caption.Visibility = _editingPower ? Visibility.Visible : Visibility.Collapsed;
                b.Background = _editingPower ? ActionBack : Clear;
                knob.Width = knob.Height = _editingPower ? knobSize + 4 : knobSize;
                knob.CornerRadius = new CornerRadius(knob.Width / 2);
                Layout();
            };
            _updaters.Add(st => { watts = EditWatts(st); manualWatts = LastManual(st); Layout(); });
            return b;
        }

        private void SetEditingPower(bool on)
        {
            if (_editingPower == on) return;
            _editingPower = on;
            _showEditing?.Invoke();
        }

        /// <summary>While adjusting: one watt left or right, switching to Manual (from Windows mode it starts at 15 W).</summary>
        private void NudgePower(int dir)
        {
            int w = EditWatts(_state);
            int from = w > 0 ? w : 15;
            int to = Math.Max(MinWatts, Math.Min(MaxWatts, from + dir));
            if (to == from && w > 0) { Bump(_powerTrack, dir); return; }
            SetWatts(to, true);
        }

        // ── Quick settings ──────────────────────────────────────────────

        private FrameworkElement QuickCard(JsonObject s)
        {
            var card = Card("Quick settings", out var panel);
            var tiles = new List<Button>();
            // Desktop controls first: the controller as mouse and keyboard in the app behind Game Bar.
            if (s.Obj("desk") != null)
                tiles.Add(Tile("\uE962", "Desktop controls", st => DesktopOn(st) ? "On" : "Off", ToggleDesktop, "desk"));
            if (!DisplayLocked(s))
            {
                tiles.Add(Tile("\uE7F4", "Resolution", st => CurrentResolution(st)?.H is int h ? h + "p" : "—", CycleResolution, "display"));
                tiles.Add(Tile("\uE916", "Refresh rate", st => (st.Obj("disp")?.Int("hz") ?? 0) + " Hz", ToggleRefresh, "display"));
            }
            tiles.Add(Tile("\uE9D9", "Overlay", st => OverlayName(Ov(st, "style") as string ?? "off"), CycleOverlay, "overlay"));
            tiles.Add(Tile("\uE740", "FSR", st => GfxValue(st, "fsr"), () => ToggleGfx("fsr"), "gfx"));
            tiles.Add(Tile("\uE8B2", "Frame gen", st => GfxValue(st, "framegen"), () => ToggleGfx("framegen"), "gfx"));
            // Fan mode and CPU boost: Scarlett's only while it controls performance (as the mode card's controls), each one
            // choice for the device, not per game. Only where Scarlett reports them.
            var sys = s.Obj("sys");
            if (CanSetModes(s) && sys?.Str("fanMode") != null)
                tiles.Add(Tile("\uEC4A", "Fan mode", st => FanModeLabel(FanMode(st)), StepFanMode, "fan"));
            if (CanSetModes(s) && sys?.Bool("boost") != null)
                tiles.Add(Tile("\uE945", "CPU boost", st => Boost(st) ? "On" : "Off", () => SetBoost(!Boost(_state)), "boost"));
            if (s.Obj("lossless") != null)
                tiles.Add(Tile("\uE9A6", "Lossless Scaling", LosslessValue, LosslessScale, "lossless"));
            if (s.Obj("lighting") != null)
                tiles.Add(Tile("\uEA80", "Stick lighting", LightingValue, ToggleLighting, "lighting"));

            var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
            for (int c = 0; c < 3; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < tiles.Count; i++)
            {
                if (i % 3 == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetColumn(tiles[i], i % 3);
                Grid.SetRow(tiles[i], i / 3);
                grid.Children.Add(tiles[i]);
            }
            panel.Children.Add(grid);
            return card;
        }

        private string GfxValue(JsonObject st, string what)
        {
            var g = Gfx(st, what);
            return !g.Supported ? "Not available" : g.On ? "On" : "Off";
        }

        /// <summary>A quick-setting tile: A runs press (step to the next value); Menu (or right-click) opens its options sheet.</summary>
        private Button Tile(string glyph, string label, Func<JsonObject, string> value, Action press, string sheet)
        {
            var g = new Grid { RowSpacing = 6 };
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16, Foreground = Soft, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
            g.Children.Add(new FontIcon { Glyph = "\uE700", FontSize = 11, Foreground = Caption, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) });
            var val = new TextBlock { FontSize = 14.5, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis };
            var text = new StackPanel { Children = { new TextBlock { Text = label, FontSize = 12, Foreground = Muted, TextTrimming = TextTrimming.CharacterEllipsis }, val } };
            Grid.SetRow(text, 1);
            g.Children.Add(text);
            var b = Ring(new Button
            {
                Content = g, Height = 72, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                Padding = new Thickness(12, 10, 12, 10), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(0),
                Background = TileBack, Foreground = Text,
            });
            AutomationProperties.SetName(b, label);
            b.Click += (o, e) => press();
            b.RightTapped += (o, e) => { OpenSheet(sheet); e.Handled = true; };
            _tileSheets[b] = sheet;
            _updaters.Add(st => val.Text = value(st));
            return b;
        }

        private void ToggleRefresh()
        {
            var d = _state?.Obj("disp");
            var rates = d?.Arr("rates")?.Select(x => (int)x.GetNumber()).ToList() ?? new List<int>();
            if (rates.Count < 2) return;
            int cur = d.Int("hz") ?? rates[0];
            int next = cur == rates.Max() ? rates.Min() : rates.Max();
            Bridge.Send(Bridge.Cmd("display").With("hz", next));
        }

        // ── System ──────────────────────────────────────────────────────

        private FrameworkElement SystemCard()
        {
            var card = Card("System", out var panel, 6);
            if (_state?.Obj("disp")?.Int("bright") != null)
                panel.Children.Add(Slider_("", "Brightness", "brightness", st => st.Obj("disp")?.Int("bright"), 10, v => v + "%",
                    v => Bridge.Send(Bridge.Cmd("brightness").With("v", v))));
            panel.Children.Add(Slider_("", "Volume", "volume", st => st.Obj("sys")?.Int("vol"), 5, v => v.ToString(),
                v => Bridge.Send(Bridge.Cmd("volume").With("v", v))));

            if (_state?.Bool("supported") != true) return card;

            // Charge limit: a row that opens its sheet
            panel.Children.Add(SheetRow("\uE83E", "Charge limit", st => ChargeLimit(st) + "%", "charge"));
            return card;
        }

        /// <summary>A setting row in a card (icon, name, value, chevron) that opens its sheet.</summary>
        private Button SheetRow(string glyph, string label, Func<JsonObject, string> value, string sheet)
        {
            var row = new Grid { ColumnSpacing = 12 };
            foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center });
            var name = new TextBlock { Text = label, FontSize = 14.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            var val = new TextBlock { FontSize = 14, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            var chev = new FontIcon { Glyph = "\uE76C", FontSize = 11, Foreground = Caption, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(name, 1); Grid.SetColumn(val, 2); Grid.SetColumn(chev, 3);
            row.Children.Add(name); row.Children.Add(val); row.Children.Add(chev);
            var b = Ring(new Button
            {
                Content = row, Height = 42, Margin = new Thickness(-8, 2, -8, 0), Padding = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(10),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
                Background = Clear, BorderThickness = new Thickness(0),
            });
            AutomationProperties.SetName(b, label);
            b.Click += (o, e) => OpenSheet(sheet);
            _updaters.Add(st => val.Text = value(st));
            return b;
        }

        private int ChargeLimit(JsonObject st) => Pending("charge") as int? ?? st.Obj("sys")?.Int("charge") ?? 100;

        private FrameworkElement Slider_(string glyph, string name, string key, Func<JsonObject, int?> get, int step, Func<int, string> format, Action<int> set)
        {
            var g = new Grid { ColumnSpacing = 6, Height = 38 };
            foreach (var w in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(40) })
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            g.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center });
            int Current() => Pending(key) as int? ?? get(_state) ?? 50;
            FrameworkElement bar = null;
            void Change(int d)
            {
                int cur = Current();
                int v = Math.Max(0, Math.Min(100, cur + d));
                if (v == cur) { Bump(bar, d); return; }
                SetTo(v);
            }
            void SetTo(int v)
            {
                if (v == Current()) return;
                Hold(key, v); set(v); Apply(_state);
            }
            var minus = SmallButton("−", () => Change(-step));
            var plus = SmallButton("+", () => Change(step));
            AutomationProperties.SetName(minus, name + " down");
            AutomationProperties.SetName(plus, name + " up");
            bar = Bar(out var setBar);
            // The bar itself can be selected (moving down from the row above lands on it): left / right move it, and
            // tapping or dragging it sets the value where you touch. − and + still step it.
            var track = Ring(new Button
            {
                Content = bar, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 4, 6, 4), CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(0), Background = Clear, MinHeight = 30,
            });
            AutomationProperties.SetName(track, name);
            track.PreviewKeyDown += (o, e) =>
            {
                switch (e.Key)
                {
                    case VirtualKey.GamepadDPadLeft: case VirtualKey.GamepadLeftThumbstickLeft: case VirtualKey.Left:
                        Change(-step); e.Handled = true; break;
                    case VirtualKey.GamepadDPadRight: case VirtualKey.GamepadLeftThumbstickRight: case VirtualKey.Right:
                        Change(step); e.Handled = true; break;
                }
            };
            bool dragging = false;
            void SetFromPointer(PointerRoutedEventArgs e)
            {
                double w = bar.ActualWidth;
                if (w <= 0) return;
                double f = Math.Max(0, Math.Min(1, e.GetCurrentPoint(bar).Position.X / w));
                SetTo((int)Math.Round(f * 100));
            }
            track.AddHandler(PointerPressedEvent, new PointerEventHandler((o, e) => { dragging = true; track.CapturePointer(e.Pointer); SetFromPointer(e); }), true);
            track.AddHandler(PointerMovedEvent, new PointerEventHandler((o, e) => { if (dragging) SetFromPointer(e); }), true);
            track.AddHandler(PointerReleasedEvent, new PointerEventHandler((o, e) => { if (dragging) SetFromPointer(e); dragging = false; track.ReleasePointerCapture(e.Pointer); }), true);
            track.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((o, e) => dragging = false), true);
            var text = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(minus, 1); Grid.SetColumn(track, 2); Grid.SetColumn(plus, 3); Grid.SetColumn(text, 4);
            g.Children.Add(minus); g.Children.Add(track); g.Children.Add(plus); g.Children.Add(text);
            _updaters.Add(st =>
            {
                int? v = Pending(key) as int? ?? get(st);
                text.Text = v is int x ? format(x) : "—";
                setBar((v ?? 0) / 100.0);
            });
            return g;
        }

        /// <summary>A track with a white fill and knob; setFraction moves it (0…1).</summary>
        private static FrameworkElement Bar(out Action<double> setFraction)
        {
            var host = new Grid { Height = 18, VerticalAlignment = VerticalAlignment.Center };
            var track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Track, VerticalAlignment = VerticalAlignment.Center };
            var fillBar = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            var knob = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = White, HorizontalAlignment = HorizontalAlignment.Left };
            host.Children.Add(track); host.Children.Add(fillBar); host.Children.Add(knob);
            Glider glide = null;
            void Layout()
            {
                double w = host.ActualWidth, fraction = glide.Current;
                fillBar.Width = Math.Max(0, w * fraction);
                knob.Margin = new Thickness(Math.Max(0, Math.Min(w - 16, w * fraction - 8)), 0, 0, 0);
            }
            glide = new Glider(_ => Layout());
            host.SizeChanged += (o, e) => Layout();
            setFraction = f => glide.To(Math.Max(0, Math.Min(1, f)));
            return host;
        }

        private FrameworkElement _powerTrack;

        /// <summary>Pushed past an end: the slider knocks against it and springs back.</summary>
        private static void Bump(UIElement el, int dir)
        {
            if (el == null) return;
            if (el.TranslationTransition == null) el.TranslationTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(90) };
            el.Translation = new System.Numerics.Vector3(dir * 6, 0, 0);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(95) };
            timer.Tick += (o, e) => { timer.Stop(); el.Translation = System.Numerics.Vector3.Zero; };
            timer.Start();
            ElementSoundPlayer.Play(ElementSoundKind.Hide);
        }

        /// <summary>
        /// Moves a 0–1 value towards its target a little every frame (most of the way in about 80 ms), so sliders
        /// glide but keep up with held buttons. The first value is shown straight away.
        /// </summary>
        private sealed class Glider
        {
            private readonly Action<double> _apply;
            private double _target;
            private bool _started, _running;
            private TimeSpan _last;
            public double Current { get; private set; }

            public Glider(Action<double> apply) { _apply = apply; }

            public void To(double target)
            {
                _target = target;
                if (!_started || Math.Abs(target - Current) < 0.002)
                {
                    _started = true;
                    Current = target;
                    _apply(Current);
                    return;
                }
                if (_running) return;
                _running = true;
                _last = TimeSpan.Zero;
                CompositionTarget.Rendering += Frame;
            }

            private void Frame(object sender, object e)
            {
                var now = e is RenderingEventArgs r ? r.RenderingTime : TimeSpan.Zero;
                double dt = _last == TimeSpan.Zero || now <= _last ? 1 / 60.0 : Math.Min(0.05, (now - _last).TotalSeconds);
                _last = now;
                Current += (_target - Current) * (1 - Math.Exp(-dt / 0.035));
                if (Math.Abs(_target - Current) < 0.002)
                {
                    Current = _target;
                    CompositionTarget.Rendering -= Frame;
                    _running = false;
                }
                _apply(Current);
            }
        }

        private static Button SmallButton(string glyph, Action click)
        {
            var b = Ring(new Button { Content = glyph, Width = 30, Height = 28, Padding = new Thickness(0), CornerRadius = new CornerRadius(7), Background = ChipBack, BorderThickness = new Thickness(0), FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
            b.Click += (o, e) => click();
            return b;
        }

        // ── Actions ─────────────────────────────────────────────────────

        private FrameworkElement Actions()
        {
            var grid = new Grid { ColumnSpacing = 8 };
            var items = new[] { ("", "Keyboard", "keyboard"), ("", "Screenshot", "screenshot"), ("", "Task Manager", "taskmgr") };
            for (int i = 0; i < items.Length; i++)
            {
                var (glyph, label, action) = items[i];
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                var b = Ring(new Button
                {
                    Height = 44, HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(10), Background = ActionBack, BorderThickness = new Thickness(0), Padding = new Thickness(6, 0, 6, 0),
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 8,
                        Children = { new FontIcon { Glyph = glyph, FontSize = 15, VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = label, FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } },
                    },
                });
                b.Click += (o, e) => Action_(action);
                Grid.SetColumn(b, i);
                grid.Children.Add(b);
            }
            return grid;
        }

        // ── Sheets ──────────────────────────────────────────────────────

        private static readonly (string Id, string Label)[] OverlayStyles = { ("off", "Off"), ("minimal", "Minimal"), ("row", "Row"), ("compact", "Compact"), ("full", "Full") };
        private static readonly (string Id, string Label)[] OverlayPositions = { ("top-left", "Top left"), ("top", "Top"), ("top-right", "Top right"), ("bottom-left", "Bottom left"), ("bottom-right", "Bottom right") };
        private static readonly (string Id, string Label)[] OverlayItems =
            { ("fps", "FPS"), ("cpu", "CPU"), ("gpu", "GPU"), ("temp", "Temps"), ("apu", "APU power"), ("draw", "Total draw"), ("ram", "RAM"), ("bat", "Battery"), ("fan", "Fan") };
        private string _overlayEdit; // which style's items the overlay sheet edits

        private static string OverlayName(string id) => OverlayStyles.FirstOrDefault(x => x.Id == id).Label ?? "Off";

        /// <summary>An overlay setting, preferring a change the widget just made.</summary>
        private object Ov(JsonObject st, string key)
        {
            var p = Pending("ov." + key);
            if (p != null) return p;
            return st?.Obj("ov")?.Str(key);
        }

        /// <summary>What an overlay style shows, preferring a change the widget just made.</summary>
        private List<string> OvItems(JsonObject st, string style) =>
            Pending("ov.items." + style) as List<string>
            ?? st?.Obj("ov")?.Obj("styleItems")?.Arr(style)?.Select(x => x.GetString()).ToList()
            ?? new List<string>();

        private void SendOverlay(string key, string value)
        {
            Hold("ov." + key, value);
            Bridge.Send(Bridge.Cmd("overlay").With(key, value));
            Apply(_state);
            if (_sheet == "overlay") FillSheet();
        }

        private void ToggleOverlayItem(string style, string item)
        {
            var next = new List<string>(OvItems(_state, style));
            if (!next.Remove(item)) next.Add(item);
            Hold("ov.items." + style, OverlayItems.Select(i => i.Id).Where(next.Contains).ToList());
            Bridge.Send(Bridge.Cmd("overlay").With("toggle", item).With("for", style));
            if (_sheet == "overlay") FillSheet();
        }

        private Control _sheetOpener;

        private void OpenSheet(string id)
        {
            _sheetOpener = FocusManager.GetFocusedElement() as Control;
            _sheet = id;
            SheetHost.Visibility = Visibility.Visible;
            // Everything behind the sheet is off limits until it closes, so focus can't wander out of it.
            Scroll.IsEnabled = false;
            FillSheet();
            FindFirstButton(Sheet)?.Focus(FocusState.Programmatic);
        }

        private void CloseSheet()
        {
            if (_sheet == null) return;
            _sheet = null;
            SheetHost.Visibility = Visibility.Collapsed;
            Sheet.Children.Clear();
            Scroll.IsEnabled = true;
            // Back to the tile that opened it (if it's still there), so B returns you where you were.
            if (_sheetOpener != null && _sheetOpener.IsLoaded && _sheetOpener.Focus(FocusState.Keyboard)) { }
            else FindFirstFocusable(Body)?.Focus(FocusState.Keyboard);
            _sheetOpener = null;
        }

        /// <summary>Every button in the sheet, in order (to put focus back on the same one after the sheet is rebuilt).</summary>
        private static List<Button> SheetButtons(Panel p, List<Button> into = null)
        {
            into = into ?? new List<Button>();
            foreach (var c in p.Children)
            {
                if (c is Button b) into.Add(b);
                else if (c is Panel inner) SheetButtons(inner, into);
                else if (c is Border border && border.Child is Panel bp) SheetButtons(bp, into);
                else if (c is ContentControl cc && cc.Content is Panel cp) SheetButtons(cp, into);
            }
            return into;
        }

        private static bool IsInside(DependencyObject d, DependencyObject ancestor)
        {
            for (var p = d; p != null; p = VisualTreeHelper.GetParent(p))
                if (p == ancestor) return true;
            return false;
        }

        /// <summary>The visible, focusable control under root with this accessible name (tiles, rows and sliders all have one).</summary>
        private static Control FindByName(DependencyObject root, string name)
        {
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is Control c && c.IsEnabled && c.IsTabStop && c.Visibility == Visibility.Visible && AutomationProperties.GetName(c) == name) return c;
                if (FindByName(child, name) is Control found) return found;
            }
            return null;
        }

        private static Control FindFirstFocusable(Panel p)
        {
            foreach (var c in p.Children)
            {
                if (c is Control ctl && ctl.IsEnabled && ctl.IsTabStop && ctl.Visibility == Visibility.Visible) return ctl;
                if (c is Panel inner && FindFirstFocusable(inner) is Control found) return found;
            }
            return null;
        }

        private static Button FindFirstButton(Panel p)
        {
            foreach (var c in p.Children)
            {
                if (c is Button b && b.IsEnabled && b.Tag as string == "chip") return b;
                if (c is Panel inner && FindFirstButton(inner) is Button found) return found;
            }
            return null;
        }

        private void FillSheet()
        {
            // Rebuilding throws away the button you just pressed: remember where focus was, and put it back after.
            int focused = -1;
            if (FocusManager.GetFocusedElement() is Button had) focused = SheetButtons(Sheet).IndexOf(had);
            FillSheetContent();
            if (_sheet == null) return;
            var buttons = SheetButtons(Sheet).Where(b => b.IsEnabled).ToList();
            if (focused >= 0 && buttons.Count > 0) buttons[Math.Min(focused, buttons.Count - 1)].Focus(FocusState.Keyboard);
        }

        private void FillSheetContent()
        {
            Sheet.Children.Clear();
            var st = _state;
            if (st == null) { CloseSheet(); return; }
            switch (_sheet)
            {
                case "overlay":
                {
                    SheetHeader("", "Performance overlay");
                    Sheet.Children.Add(Note("Drawn on top of the game by Scarlett, so it shows up in screenshots and recordings too."));
                    string fps = st.Obj("ov")?.Str("fps");
                    if (fps == "setup" || fps == "signin")
                    {
                        // An earlier setup still waiting for a sign-out is finished by the same button, at once.
                        Sheet.Children.Add(Note(fps == "setup"
                            ? "The frame counter needs a one-time setup: Windows asks for admin permission once."
                            : "Frame counter set up. Sign out and back in (or restart) to turn it on, or approve once more to turn it on now."));
                        var setup = Ring(new Button { Content = "Set up frame counter", Tag = "chip", HorizontalAlignment = HorizontalAlignment.Stretch, Height = 44, CornerRadius = new CornerRadius(10), Background = White, Foreground = Ink, FontWeight = FontWeights.SemiBold });
                        setup.Click += (o, e) => { Bridge.Send(Bridge.Cmd("fpsSetup")); Error.Text = "Approve the admin prompt on screen…"; };
                        Sheet.Children.Add(setup);
                    }
                    string style = Ov(st, "style") as string ?? "off";
                    Group("Style", OverlayStyles.Select(x => Chip(x.Label, style == x.Id, () => SendOverlay("style", x.Id))));
                    string pos = Ov(st, "pos") as string ?? "top-right";
                    Group("Position", OverlayPositions.Select(x => Chip(x.Label, pos == x.Id, () => SendOverlay("pos", x.Id))));
                    string size = Ov(st, "size") as string ?? "M";
                    Group("Size", new[] { ("S", "Small"), ("M", "Medium"), ("L", "Large") }.Select(x => Chip(x.Item2, size == x.Item1, () => SendOverlay("size", x.Item1))));
                    // What each style shows: pick the style to edit (the current one first), then its items.
                    var editable = OverlayStyles.Where(x => x.Id != "off").ToArray();
                    if (_overlayEdit == null || _overlayEdit == "off") _overlayEdit = style != "off" ? style : "row";
                    Group("Edit what a style shows", editable.Select(x => Chip(x.Label, _overlayEdit == x.Id, () => { _overlayEdit = x.Id; FillSheet(); })));
                    var items = OvItems(st, _overlayEdit);
                    Group(OverlayName(_overlayEdit) + " shows", OverlayItems.Select(x => Chip(x.Label, items.Contains(x.Id), () => ToggleOverlayItem(_overlayEdit, x.Id))));
                    break;
                }
                case "gfx":
                {
                    SheetHeader("\uE740", "AMD graphics");
                    var fsr = Gfx(st, "fsr");
                    var fg = Gfx(st, "framegen");
                    var ris = Gfx(st, "sharpen");
                    var frtc = st.Obj("gfx")?.Obj("frtc");
                    bool limits = frtc?.Bool("sup") == true;
                    if (!fsr.Supported && !fg.Supported && !ris.Supported && !limits)
                    {
                        Sheet.Children.Add(Note("These need an AMD Radeon graphics driver with ADLX support."));
                        break;
                    }
                    if (fsr.Supported)
                    {
                        Sheet.Children.Add(Note("FSR (Radeon Super Resolution) upscales games that run full screen at a lower resolution than the display. Lower the game's resolution, or use the Resolution tile."));
                        Group("FSR", new[] { Chip("On", fsr.On, () => SetGfx("fsr", on: true)), Chip("Off", !fsr.On, () => SetGfx("fsr", on: false)) });
                        if (fsr.On) Group("FSR sharpness", Levels(fsr.Min, fsr.Max).Select(v => Chip(Percent(v, fsr.Min, fsr.Max) + "%", Near(fsr.Sharp, v, fsr.Min, fsr.Max), () => SetGfx("fsr", sharp: v))));
                    }
                    if (fg.Supported)
                        Group("Frame generation (AFMF)", new[] { Chip("On", fg.On, () => SetGfx("framegen", on: true)), Chip("Off", !fg.On, () => SetGfx("framegen", on: false)) });
                    if (ris.Supported)
                    {
                        Group("Image sharpening", new[] { Chip("On", ris.On, () => SetGfx("sharpen", on: true)), Chip("Off", !ris.On, () => SetGfx("sharpen", on: false)) });
                        if (ris.On) Group("Sharpening amount", Levels(ris.Min, ris.Max).Select(v => Chip(Percent(v, ris.Min, ris.Max) + "%", Near(ris.Sharp, v, ris.Min, ris.Max), () => SetGfx("sharpen", sharp: v))));
                    }
                    if (limits)
                    {
                        // The driver's frame rate limit: Off, the usual handheld caps and the screen's refresh rate, inside the driver's range.
                        int cur = Pending("gfx.frtc") as int? ?? (frtc.Bool("on") == true ? frtc.Int("fps") ?? 0 : 0);
                        int min = frtc.Int("min") ?? 0, max = frtc.Int("max") ?? 0, hz = st.Obj("disp")?.Int("hz") ?? 0;
                        var caps = new[] { 30, 40, 45, 60, hz, cur }.Where(v => v > 0 && (max <= 0 || (v >= min && v <= max))).Distinct().OrderBy(v => v);
                        Group("Frame rate limit", new[] { 0 }.Concat(caps).Select(v => Chip(v == 0 ? "Off" : v + " FPS", v == cur, () => SetFrameLimit(v))));
                    }
                    break;
                }
                case "fan":
                {
                    SheetHeader("", "Cooling");
                    Sheet.Children.Add(Note("Automatic follows the power limit. Silent, Performance or Turbo keeps the fans on that profile at any limit."));
                    string cur = FanMode(st);
                    Group("Fan mode", FanModes.Select(x => Chip(x.Label, x.Id == cur, () => SetFanMode(x.Id))));
                    break;
                }
                case "desk":
                {
                    SheetHeader("\uE962", "Desktop controls");
                    string app = DesktopApp(st);
                    Sheet.Children.Add(Note("The controller works as a mouse and keyboard" + (app.Length > 0 ? " in " + app : "") + ": the right stick moves the pointer, the left one scrolls. Hold Menu there to see the layout."));
                    bool on = DesktopOn(st);
                    Group(app.Length > 0 ? "In " + app : "Desktop controls", new[] { Chip("On", on, () => { if (!DesktopOn(_state)) ToggleDesktop(); }), Chip("Off", !on, () => { if (DesktopOn(_state)) ToggleDesktop(); }) });
                    break;
                }
                case "boost":
                {
                    SheetHeader("\uE945", "CPU boost");
                    Sheet.Children.Add(Note("Lets the processor run above its base clock. Off runs cooler and quieter, and saves battery."));
                    bool on = Boost(st);
                    Group("CPU boost", new[] { Chip("On", on, () => SetBoost(true)), Chip("Off", !on, () => SetBoost(false)) });
                    break;
                }
                case "lighting":
                {
                    SheetHeader("\uEA80", "Stick lighting");
                    var l = st.Obj("lighting");
                    if (l == null) { Sheet.Children.Add(Note("Scarlett can't set the stick lighting on this device.")); break; }
                    if (LightingHeldBy(st) is string held)
                    {
                        // As Settings → System → Stick lighting says it: Scarlett leaves the lights to that app.
                        Sheet.Children.Add(Note(l.Bool("heldInControl") == true
                            ? "Set by " + held + ". Needs Scarlett performance control."
                            : "Set by " + held + ", which is running beside Scarlett."));
                        break;
                    }
                    Sheet.Children.Add(Note("The light rings around the sticks."
                        + (l.Bool("set") == false && Pending("lighting.on") == null ? " Left as it is until you change something here." : "")));
                    bool on = (bool)Light(st, "on");
                    int level = (int)Light(st, "brightness");
                    string colour = (string)Light(st, "colour"), effect = (string)Light(st, "effect");
                    Group("Stick lighting", new[] { Chip("On", on, () => SetLighting("on", true)), Chip("Off", !on, () => SetLighting("on", false)) });
                    Group("Brightness", StickLevels.Select((x, i) => Chip(x, i + 1 == level, () => SetLighting("brightness", i + 1))));
                    if (!EffectUsesColour(effect)) Sheet.Children.Add(Note("Colour cycle and Rainbow choose their own colours."));
                    Group("Colour", StickColours.Select(x => Swatch(Chip(x.Label, x.Id == colour, () => SetLighting("colour", x.Id)), x.R, x.G, x.B)));
                    Group("Effect", StickEffects.Select(x => Chip(x.Label, x.Id == effect, () => SetLighting("effect", x.Id))));
                    break;
                }
                case "lossless":
                {
                    SheetHeader("\uE9A6", "Lossless Scaling");
                    var l = st.Obj("lossless");
                    if (l == null) { Sheet.Children.Add(Note("Lossless Scaling wasn't found.")); break; }
                    var game = st.Obj("game")?.Str("name");
                    bool canPress = l.Bool("canPress") != false;
                    bool editable = l.Bool("editable") == true;
                    if (game == null) Sheet.Children.Add(Note("Start a game to use Lossless Scaling with it. Scarlett starts Lossless Scaling if it isn't running, goes back to the game and presses its shortcut."));
                    else if (!canPress) Sheet.Children.Add(Note("Scarlett can't press Lossless Scaling's shortcut (" + l.Str("shortcut") + "). Set a letter, number or F key for it in Lossless Scaling."));
                    else
                    {
                        if (editable)
                        {
                            int fg = LosslessFrameGen(st);
                            Sheet.Children.Add(Note("Frame generation for " + game + ". Each change restarts Lossless Scaling with it, which takes a few seconds. "
                                + "Its own frame counter is turned off: the overlay shows the game's frame rate and the one on screen."));
                            Group("Frame generation", FrameGens.Select(x => Chip(Times(x), x == fg, () => SetLosslessFrameGen(x))));
                            string now = LosslessValue(st);
                            if (now == "Couldn't close it" || now == "Settings not changed" || now == "Didn't start" || now == "Game wasn't in front")
                                Sheet.Children.Add(Note(now));
                        }
                        else Sheet.Children.Add(Note("Scarlett can't change Lossless Scaling's settings file, so choose frame generation in its own window. Open Lossless Scaling once, then try again."));
                        Sheet.Children.Add(Note("Scale this game presses its shortcut (" + l.Str("shortcut") + ") with its settings as they are, for upscaling. Choose again to stop."));
                        Sheet.Children.Add(Wide("Scale this game", LosslessScalePlain, primary: !editable));
                    }
                    if (game != null)
                    {
                        bool auto = Pending("lossless.scaleOnStart") as bool? ?? l.Bool("scaleOnStart") == true;
                        Group("Scale when " + game + " starts", new[] { Chip("On", auto, () => SetScaleOnStart(true)), Chip("Off", !auto, () => SetScaleOnStart(false)) });
                    }
                    // Driver frame generation on top of Lossless Scaling's generates frames twice over (as the in-game menu warns).
                    if (Gfx(st, "framegen").On)
                        Sheet.Children.Add(Note("AMD Fluid Motion Frames is on as well. Generating frames with both at once usually looks worse: turn one of them off."));
                    Sheet.Children.Add(Wide("Open Lossless Scaling", () => { CloseSheet(); Bridge.Send(Bridge.Cmd("lossless").With("op", "open")); }, primary: false));
                    break;
                }
                case "display":
                {
                    SheetHeader("", "Display");
                    var d = st.Obj("disp");
                    string cur = d?.Int("w") + "x" + d?.Int("h");
                    var modes = d?.Arr("modes")?.Select(x => x.GetString()).ToList() ?? new List<string>();
                    Group("Resolution", modes.Select((m, i) => Chip(m.Replace("x", " × ") + (i == 0 ? " (native)" : ""), m == cur, () =>
                    {
                        var p = m.Split('x');
                        Bridge.Send(Bridge.Cmd("display").With("w", int.Parse(p[0])).With("h", int.Parse(p[1])).With("hz", d.Int("hz") ?? 0));
                        CloseSheet();
                    }, wide: true)));
                    var rates = d?.Arr("rates")?.Select(x => (int)x.GetNumber()).ToList() ?? new List<int>();
                    Group("Refresh rate", rates.Select(r => Chip(r + " Hz", r == d.Int("hz"), () => { Bridge.Send(Bridge.Cmd("display").With("hz", r)); CloseSheet(); })));
                    break;
                }
                case "charge":
                {
                    SheetHeader("", "Battery care");
                    Sheet.Children.Add(Note("Stops charging at this level to keep the battery healthy when you play plugged in."));
                    int cur = ChargeLimit(st);
                    Group("Charge limit", new[] { 100, 80, 60 }.Select(v => Chip(v + "%", v == cur, () =>
                    {
                        Hold("charge", v);
                        Bridge.Send(Bridge.Cmd("charge").With("v", v));
                        Apply(_state);
                        FillSheet();
                    })));
                    break;
                }
            }
        }

        /// <summary>Five evenly spaced values across a driver range (for sharpness chips).</summary>
        private static int[] Levels(int min, int max) => Enumerable.Range(0, 5).Select(i => min + (max - min) * i / 4).ToArray();

        private static int Percent(int v, int min, int max) => max > min ? (int)Math.Round(100.0 * (v - min) / (max - min)) : 0;

        private static bool Near(int current, int level, int min, int max) => Math.Abs(current - level) <= Math.Max(1, (max - min) / 8);

        private void SheetHeader(string glyph, string title)
        {
            var g = new Grid();
            g.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 9, VerticalAlignment = VerticalAlignment.Center,
                Children = { new FontIcon { Glyph = glyph, FontSize = 18 }, new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.Bold } },
            });
            var done = Ring(new Button
            {
                HorizontalAlignment = HorizontalAlignment.Right, Height = 30, CornerRadius = new CornerRadius(6), Background = ChipBack, Padding = new Thickness(8, 0, 10, 0),
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Glyph("B"), new TextBlock { Text = "Done", FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center } } },
            });
            done.Click += (o, e) => CloseSheet();
            g.Children.Add(done);
            Sheet.Children.Add(g);
        }

        private void Group(string label, IEnumerable<Button> chips)
        {
            var list = chips.ToList();
            bool wide = list.Any(c => c.Tag as string == "chip" && (c.Content as string)?.Length > 12);
            var wrap = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemHeight = 40, ItemWidth = wide ? 150 : 113 };
            foreach (var c in list) wrap.Children.Add(c);
            Sheet.Children.Add(new StackPanel { Spacing = 7, Children = { Caps(label), wrap } });
        }

        private static Button Chip(string label, bool on, Action pick, bool wide = false)
        {
            var b = Ring(new Button
            {
                Content = label, Tag = "chip", HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(0, 0, 6, 6),
                CornerRadius = new CornerRadius(8), FontSize = 12.5, FontWeight = FontWeights.SemiBold, Padding = new Thickness(6, 0, 6, 0),
                Background = on ? White : ChipBack, Foreground = on ? Ink : Text, BorderThickness = new Thickness(0),
            });
            b.Click += (o, e) => pick();
            return b;
        }

        /// <summary>A chip with a dot of its colour before the label (the stick lighting palette).</summary>
        private static Button Swatch(Button chip, byte r, byte g, byte b)
        {
            var label = chip.Content as string;
            chip.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 7, HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = Rgba(0xFF, r, g, b), BorderBrush = Caption, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center },
                },
            };
            AutomationProperties.SetName(chip, label);
            return chip;
        }

        /// <summary>A full-width action button in a sheet: white for the main action, like "Set up frame counter".</summary>
        private static Button Wide(string label, Action click, bool primary = true)
        {
            var b = Ring(new Button
            {
                Content = label, Tag = "chip", HorizontalAlignment = HorizontalAlignment.Stretch, Height = 44, CornerRadius = new CornerRadius(10),
                Background = primary ? White : ActionBack, Foreground = primary ? Ink : Text, FontWeight = FontWeights.SemiBold, BorderThickness = new Thickness(0),
            });
            b.Click += (o, e) => click();
            return b;
        }

        // ── Small pieces ────────────────────────────────────────────────

        private static TextBlock Caps(string text) => new TextBlock { Text = text.ToUpperInvariant(), FontSize = 11.5, FontWeight = FontWeights.Bold, CharacterSpacing = 80, Foreground = Caption };

        private static TextBlock Note(string text) => new TextBlock { Text = text, TextWrapping = TextWrapping.WrapWholeWords, Foreground = Muted, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 2) };
    }
}
