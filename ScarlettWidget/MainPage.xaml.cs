using Microsoft.Gaming.XboxGameBar;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Data.Json;
using Windows.System;
using Windows.UI;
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
    /// switch on top, then cards for operating mode (LB / RB step Silent → Performance → Turbo → Manual, like
    /// the in-game menu), display, and system, and a row of actions. Tiles and rows with › open an option sheet.
    /// Values come from Scarlett every second (state.json); changes go back as commands.
    /// </summary>
    public sealed partial class MainPage : Page
    {
        private static readonly (string Id, string Label, int Watts)[] Modes =
        {
            ("windows", "Windows", 0), ("silent", "Silent", 13), ("perf", "Performance", 17), ("turbo", "Turbo", 25), ("manual", "Manual", -1),
        };
        /// <summary>What LB / RB step through (same order as the in-game menu's StepPowerMode).</summary>
        private static readonly string[] QuickModes = { "silent", "perf", "turbo", "manual" };
        private const int MinWatts = 7;
        private int MaxWatts => _state?.Int("maxW") ?? 35; // per model, from the app

        private readonly DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly List<Action<JsonObject>> _updaters = new List<Action<JsonObject>>();
        private readonly Dictionary<string, (object Value, DateTime At)> _pending = new Dictionary<string, (object, DateTime)>();
        private XboxGameBarWidget _widget;
        private JsonObject _state;
        private string _layoutKey;
        private string _sheet;
        private bool _updating;

        private static readonly SolidColorBrush Muted = Rgba(0xFF, 0xA3, 0xAB, 0xA6);
        private static readonly SolidColorBrush Soft = Rgba(0xFF, 0xC4, 0xCA, 0xC6);
        private static readonly SolidColorBrush Caption = Rgba(0xFF, 0x8F, 0x98, 0x92);
        private static readonly SolidColorBrush CardBack = Rgba(0x0F, 0xFF, 0xFF, 0xFF);
        private static readonly SolidColorBrush TileBack = Rgba(0x12, 0xFF, 0xFF, 0xFF);
        private static readonly SolidColorBrush ActionBack = Rgba(0x1F, 0xFF, 0xFF, 0xFF);
        private static readonly SolidColorBrush ChipBack = Rgba(0x14, 0xFF, 0xFF, 0xFF);
        private static readonly SolidColorBrush Track = Rgba(0x2E, 0xFF, 0xFF, 0xFF);
        private static readonly SolidColorBrush StopOff = Rgba(0xFF, 0x3A, 0x3F, 0x3C);
        private static readonly SolidColorBrush Cover = Rgba(0xFF, 0x2A, 0x2E, 0x2C);
        private static readonly SolidColorBrush Surface = Rgba(0xFF, 0x14, 0x17, 0x16);
        private static readonly SolidColorBrush White = Rgba(0xFF, 0xFF, 0xFF, 0xFF);
        private static readonly SolidColorBrush Text = Rgba(0xFF, 0xEC, 0xEE, 0xED);
        private static readonly SolidColorBrush Ink = Rgba(0xFF, 0x11, 0x11, 0x11);
        private static readonly SolidColorBrush Clear = Rgba(0, 0, 0, 0);

        public MainPage()
        {
            InitializeComponent();
            KeyDown += OnKeyDown;
            SheetScrim.Tapped += (s, e) => CloseSheet();
            _timer.Tick += (s, e) => Refresh();
            Loaded += (s, e) =>
            {
                Log.Write("MainPage loaded " + ActualWidth + "x" + ActualHeight);
                Refresh();
                _timer.Start();
            };
            Unloaded += (s, e) => _timer.Stop();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e) => _widget = e.Parameter as XboxGameBarWidget;

        private static SolidColorBrush Rgba(byte a, byte r, byte g, byte b) => new SolidColorBrush(Color.FromArgb(a, r, g, b));

        // ── Input ───────────────────────────────────────────────────────

        private void OnKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (_sheet != null && (e.Key == VirtualKey.GamepadB || e.Key == VirtualKey.Escape))
            {
                CloseSheet();
                e.Handled = true;
            }
            else if (_sheet == null && (e.Key == VirtualKey.GamepadLeftShoulder || e.Key == VirtualKey.GamepadRightShoulder) && CanSetModes(_state))
            {
                StepMode(e.Key == VirtualKey.GamepadRightShoulder ? 1 : -1);
                e.Handled = true;
            }
        }

        // ── Refresh from Scarlett ───────────────────────────────────────────

        private void Refresh()
        {
            if (Window.Current == null || Window.Current.Visible) Bridge.Heartbeat();
            var s = Bridge.ReadState();
            _state = s;

            var game = s?.Obj("game");
            string key = s == null ? "none" : (s.Bool("supported") == false ? "unsupported" : (s.Bool("scarlett") == true ? "scarlett" : "ac") + "|" + (game?.Str("key") ?? ""));
            if (key != _layoutKey)
            {
                _layoutKey = key;
                Build();
            }
            if (s == null) { Status.Text = "Waiting for Scarlett…"; return; }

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
            _updating = true;
            try { foreach (var u in _updaters) u(s); }
            finally { _updating = false; }
        }

        private static string Duration(int minutes) => minutes >= 60 ? (minutes / 60) + " h " + (minutes % 60).ToString("00") : minutes + " min";

        /// <summary>The power source in use now: changes always go to the profile that's active.</summary>
        private static string EditSource(JsonObject s) => s?.Str("src") ?? "battery";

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
                // Manual keeps the current watts (or starts at 15 W) and stays Manual whatever the value.
                int cur = EditWatts(_state);
                SetWatts(cur > 0 ? cur : 15, true);
            }
            else SetWatts(Modes.First(m => m.Id == id).Watts, false);
        }

        /// <summary>LB / RB: one step along Silent → Performance → Turbo → Manual, applied right away; stops at the ends.</summary>
        private void StepMode(int dir)
        {
            int i = Array.IndexOf(QuickModes, EditMode(_state));
            int next = i < 0 ? (dir > 0 ? 0 : QuickModes.Length - 1) : Math.Max(0, Math.Min(QuickModes.Length - 1, i + dir));
            if (next == i) return;
            SetMode(QuickModes[next]);
        }

        private static void Action_(string name) => Bridge.Send(Bridge.Cmd("action").With("name", name));

        // ── Layout ──────────────────────────────────────────────────────

        private void Build()
        {
            _updaters.Clear();
            Body.Children.Clear();
            Hints.Children.Clear();
            CloseSheet();
            var s = _state;
            if (s == null)
            {
                Body.Children.Add(new Border { Padding = new Thickness(4, 14, 4, 0), Child = Note("Scarlett isn't running or hasn't answered yet. The Command Center works together with the Scarlett app.") });
                return;
            }

            Body.Children.Add(GameRow(s));
            Body.Children.Add(ModeCard(s));
            Body.Children.Add(DisplayCard());
            Body.Children.Add(SystemCard());
            Body.Children.Add(Actions());

            if (CanSetModes(s)) Hint("Mode", "LB", "RB");
            Hint("Select", "A");
            Hint("Close", "B");
            Apply(s);
        }

        private void Hint(string label, params string[] keys)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var k in keys) row.Children.Add(Glyph(k));
            row.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(1, 0, 0, 0) });
            Hints.Children.Add(row);
        }

        /// <summary>A controller button: round for A / B / X / Y, a rounded pill for LB / RB.</summary>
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

        /// <summary>Scarlett's focus: a 3 px white ring around whatever the controller is on.</summary>
        private static T Ring<T>(T c) where T : Control
        {
            c.UseSystemFocusVisuals = true;
            c.FocusVisualPrimaryBrush = White;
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

        private FrameworkElement ModeCard(JsonObject s)
        {
            var card = Card("Operating mode", out var panel);
            if (s.Bool("supported") == false)
            {
                panel.Children.Add(Note("This device doesn't support Scarlett's power control."));
                return card;
            }
            if (s.Bool("scarlett") != true)
            {
                panel.Children.Add(Note("Armoury Crate is in control, so modes and game profiles can't be set from here."));
                var b = Ring(new Button { Content = "Use Scarlett performance control", HorizontalAlignment = HorizontalAlignment.Stretch, Height = 44, CornerRadius = new CornerRadius(10), Background = White, Foreground = Ink, FontWeight = FontWeights.SemiBold });
                b.Click += (o, e) => Bridge.Send(Bridge.Cmd("scarlettControl").With("on", true));
                panel.Children.Add(b);
                return card;
            }

            // "Performance  17 W"
            var modeName = new TextBlock { FontSize = 26, FontWeight = FontWeights.ExtraBold, VerticalAlignment = VerticalAlignment.Bottom };
            var modeWatts = new TextBlock { FontSize = 15, Foreground = Muted, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) };
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { modeName, modeWatts } });

            panel.Children.Add(Ladder(out var setIndex));

            // Manual: power limit, one watt at a time
            var manual = new Grid { ColumnSpacing = 10, Padding = new Thickness(12, 8, 12, 8), CornerRadius = new CornerRadius(10), Background = TileBack };
            foreach (var w in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(44) })
                manual.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            manual.Children.Add(new TextBlock { Text = "Power limit", FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            var minus = SmallButton("−", () => SetWatts(Math.Max(MinWatts, EditWatts(_state) - 1), true));
            var plus = SmallButton("+", () => SetWatts(Math.Min(MaxWatts, EditWatts(_state) + 1), true));
            var bar = Bar(out var setBar);
            var value = new TextBlock { FontSize = 14, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(minus, 1); Grid.SetColumn(bar, 2); Grid.SetColumn(plus, 3); Grid.SetColumn(value, 4);
            manual.Children.Add(minus); manual.Children.Add(bar); manual.Children.Add(plus); manual.Children.Add(value);
            panel.Children.Add(manual);

            _updaters.Add(st =>
            {
                int w = EditWatts(st);
                string mode = EditMode(st);
                modeName.Text = Modes.First(x => x.Id == mode).Label;
                modeWatts.Text = w > 0 ? w + " W" : "Windows decides";
                setIndex(Array.IndexOf(QuickModes, mode));
                manual.Visibility = mode == "manual" ? Visibility.Visible : Visibility.Collapsed;
                value.Text = w + " W";
                setBar((w - MinWatts) / (double)(MaxWatts - MinWatts));
            });
            return card;
        }

        /// <summary>
        /// LB · a track with a stop per quick mode · RB, and the mode names under the stops (each one pickable with A).
        /// Stops sit at the centres of four equal columns so they line up with their names.
        /// </summary>
        private FrameworkElement Ladder(out Action<int> setIndex)
        {
            var g = new Grid { ColumnSpacing = 12, RowSpacing = 2 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var lb = Glyph("LB");
            var rb = Glyph("RB");
            Grid.SetColumn(rb, 2);
            g.Children.Add(lb);
            g.Children.Add(rb);

            var track = new Grid();
            var line = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Track, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            var fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            track.Children.Add(line);
            track.Children.Add(fill);
            var dots = new List<Border>();
            for (int i = 0; i < QuickModes.Length; i++)
            {
                var d = new Border { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
                dots.Add(d);
                track.Children.Add(d);
            }
            Grid.SetColumn(track, 1);
            g.Children.Add(track);

            var names = new Grid();
            var labels = new List<(TextBlock Name, TextBlock Watts)>();
            for (int i = 0; i < QuickModes.Length; i++)
            {
                var m = Modes.First(x => x.Id == QuickModes[i]);
                names.ColumnDefinitions.Add(new ColumnDefinition());
                var n = new TextBlock { Text = m.Label, FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center };
                var w = new TextBlock { Text = m.Watts > 0 ? m.Watts + " W" : "Custom", FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center };
                var b = Ring(new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
                    Padding = new Thickness(0, 4, 0, 5), Margin = new Thickness(2, 0, 2, 0), CornerRadius = new CornerRadius(8), Background = Clear, BorderThickness = new Thickness(0),
                    Content = new StackPanel { Spacing = 1, Children = { n, w } },
                });
                string id = m.Id;
                b.Click += (o, e) => SetMode(id);
                Grid.SetColumn(b, i);
                names.Children.Add(b);
                labels.Add((n, w));
            }
            Grid.SetColumn(names, 1);
            Grid.SetRow(names, 1);
            g.Children.Add(names);

            int sel = -1;
            void Layout()
            {
                double step = track.ActualWidth / QuickModes.Length, x0 = step / 2;
                if (step <= 0) return;
                line.Margin = fill.Margin = new Thickness(x0, 0, 0, 0);
                line.Width = step * (QuickModes.Length - 1);
                fill.Width = sel > 0 ? step * sel : 0;
                for (int i = 0; i < dots.Count; i++)
                {
                    double size = i == sel ? 20 : 12;
                    var d = dots[i];
                    d.Width = d.Height = size;
                    d.CornerRadius = new CornerRadius(size / 2);
                    d.Background = sel >= 0 && i <= sel ? White : StopOff;
                    d.Margin = new Thickness(x0 + step * i - size / 2, 0, 0, 0);
                }
            }
            track.SizeChanged += (o, e) => Layout();
            setIndex = i =>
            {
                sel = i;
                for (int k = 0; k < labels.Count; k++)
                {
                    bool on = k == i;
                    labels[k].Name.Foreground = on ? White : Muted;
                    labels[k].Name.FontWeight = on ? FontWeights.Bold : FontWeights.Medium;
                    labels[k].Watts.Foreground = on ? Soft : Caption;
                }
                Layout();
            };
            return g;
        }

        // ── Display ─────────────────────────────────────────────────────

        private FrameworkElement DisplayCard()
        {
            var card = Card("Display", out var panel);
            var grid = new Grid { ColumnSpacing = 8 };
            var tiles = new[]
            {
                Tile("", "Resolution", st => { var d = st.Obj("disp"); return d?.Int("w") is int w ? w + " × " + d.Int("h") : "—"; }, () => OpenSheet("display"), more: true),
                Tile("", "Refresh rate", st => (st.Obj("disp")?.Int("hz") ?? 0) + " Hz", ToggleRefresh),
                Tile("", "Overlay", st => OverlayName(Ov(st, "style") as string ?? "off"), () => OpenSheet("overlay"), more: true),
            };
            for (int i = 0; i < tiles.Length; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(tiles[i], i);
                grid.Children.Add(tiles[i]);
            }
            panel.Children.Add(grid);
            return card;
        }

        private Button Tile(string glyph, string label, Func<JsonObject, string> value, Action press, bool more = false)
        {
            var g = new Grid { RowSpacing = 6 };
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16, Foreground = Soft, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
            if (more) g.Children.Add(new FontIcon { Glyph = "", FontSize = 11, Foreground = Caption, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) });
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
            panel.Children.Add(Slider_("", "Brightness", "brightness", st => st.Obj("disp")?.Int("bright"), 10, v => v + "%",
                v => Bridge.Send(Bridge.Cmd("brightness").With("v", v))));
            panel.Children.Add(Slider_("", "Volume", "volume", st => st.Obj("sys")?.Int("vol"), 5, v => v.ToString(),
                v => Bridge.Send(Bridge.Cmd("volume").With("v", v))));

            // Charge limit: a row that opens its sheet
            var row = new Grid { ColumnSpacing = 12 };
            foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            row.Children.Add(new FontIcon { Glyph = "", FontSize = 16, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center });
            var label = new TextBlock { Text = "Charge limit", FontSize = 14.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            var value = new TextBlock { FontSize = 14, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            var chev = new FontIcon { Glyph = "", FontSize = 11, Foreground = Caption, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(label, 1); Grid.SetColumn(value, 2); Grid.SetColumn(chev, 3);
            row.Children.Add(label); row.Children.Add(value); row.Children.Add(chev);
            var b = Ring(new Button
            {
                Content = row, Height = 42, Margin = new Thickness(-8, 2, -8, 0), Padding = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(10),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
                Background = Clear, BorderThickness = new Thickness(0),
            });
            b.Click += (o, e) => OpenSheet("charge");
            _updaters.Add(st => value.Text = ChargeLimit(st) + "%");
            panel.Children.Add(b);
            return card;
        }

        private int ChargeLimit(JsonObject st) => Pending("charge") as int? ?? st.Obj("sys")?.Int("charge") ?? 100;

        private FrameworkElement Slider_(string glyph, string name, string key, Func<JsonObject, int?> get, int step, Func<int, string> format, Action<int> set)
        {
            var g = new Grid { ColumnSpacing = 10, Height = 36 };
            foreach (var w in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(40) })
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            g.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center });
            int Current() => Pending(key) as int? ?? get(_state) ?? 50;
            void Change(int d) { int v = Math.Max(0, Math.Min(100, Current() + d)); Hold(key, v); set(v); Apply(_state); }
            var minus = SmallButton("−", () => Change(-step));
            var plus = SmallButton("+", () => Change(step));
            AutomationProperties.SetName(minus, name + " down");
            AutomationProperties.SetName(plus, name + " up");
            var bar = Bar(out var setBar);
            var text = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(minus, 1); Grid.SetColumn(bar, 2); Grid.SetColumn(plus, 3); Grid.SetColumn(text, 4);
            g.Children.Add(minus); g.Children.Add(bar); g.Children.Add(plus); g.Children.Add(text);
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
            double fraction = 0;
            void Layout()
            {
                double w = host.ActualWidth;
                fillBar.Width = Math.Max(0, w * fraction);
                knob.Margin = new Thickness(Math.Max(0, Math.Min(w - 16, w * fraction - 8)), 0, 0, 0);
            }
            host.SizeChanged += (o, e) => Layout();
            setFraction = f => { fraction = Math.Max(0, Math.Min(1, f)); Layout(); };
            return host;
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

        private static string OverlayName(string id) => OverlayStyles.FirstOrDefault(x => x.Id == id).Label ?? "Off";

        /// <summary>An overlay setting, preferring a change the widget just made.</summary>
        private object Ov(JsonObject st, string key)
        {
            var p = Pending("ov." + key);
            if (p != null) return p;
            var o = st?.Obj("ov");
            if (key == "items") return o?.Arr("items")?.Select(x => x.GetString()).ToList() ?? new List<string>();
            return o?.Str(key);
        }

        private void SendOverlay(string key, object value)
        {
            Hold("ov." + key, value);
            var cmd = Bridge.Cmd("overlay");
            if (value is string str) cmd.With(key, str);
            else if (value is List<string> list)
            {
                var arr = new JsonArray();
                foreach (var i in list) arr.Add(JsonValue.CreateStringValue(i));
                cmd[key] = arr;
            }
            Bridge.Send(cmd);
            Apply(_state);
            if (_sheet == "overlay") FillSheet();
        }

        private void OpenSheet(string id)
        {
            _sheet = id;
            SheetHost.Visibility = Visibility.Visible;
            FillSheet();
            FindFirstButton(Sheet)?.Focus(FocusState.Programmatic);
        }

        private void CloseSheet()
        {
            if (_sheet == null) return;
            _sheet = null;
            SheetHost.Visibility = Visibility.Collapsed;
            Sheet.Children.Clear();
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
                    if (fps == "setup")
                    {
                        Sheet.Children.Add(Note("The frame counter needs a one-time setup: Windows asks for admin permission, then sign out and back in."));
                        var setup = Ring(new Button { Content = "Set up frame counter", Tag = "chip", HorizontalAlignment = HorizontalAlignment.Stretch, Height = 44, CornerRadius = new CornerRadius(10), Background = White, Foreground = Ink, FontWeight = FontWeights.SemiBold });
                        setup.Click += (o, e) => { Bridge.Send(Bridge.Cmd("fpsSetup")); Error.Text = "Approve the admin prompt on screen…"; };
                        Sheet.Children.Add(setup);
                    }
                    else if (fps == "signin")
                        Sheet.Children.Add(Note("Frame counter set up. Sign out and back in (or restart) to turn it on."));
                    string style = Ov(st, "style") as string ?? "off";
                    Group("Style", OverlayStyles.Select(x => Chip(x.Label, style == x.Id, () => SendOverlay("style", x.Id))));
                    if (style != "off")
                    {
                        string pos = Ov(st, "pos") as string ?? "top-right";
                        Group("Position", OverlayPositions.Select(x => Chip(x.Label, pos == x.Id, () => SendOverlay("pos", x.Id))));
                        if (style == "row" || style == "compact")
                        {
                            var items = (List<string>)Ov(st, "items");
                            Group("Shows", OverlayItems.Select(x => Chip(x.Label, items.Contains(x.Id), () =>
                            {
                                var next = new List<string>(items);
                                if (!next.Remove(x.Id)) next.Add(x.Id);
                                SendOverlay("items", OverlayItems.Select(i => i.Id).Where(next.Contains).ToList());
                            })));
                        }
                        string size = Ov(st, "size") as string ?? "M";
                        Group("Size", new[] { ("S", "Small"), ("M", "Medium"), ("L", "Large") }.Select(x => Chip(x.Item2, size == x.Item1, () => SendOverlay("size", x.Item1))));
                    }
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

        // ── Small pieces ────────────────────────────────────────────────

        private static TextBlock Caps(string text) => new TextBlock { Text = text.ToUpperInvariant(), FontSize = 11.5, FontWeight = FontWeights.Bold, CharacterSpacing = 80, Foreground = Caption };

        private static TextBlock Note(string text) => new TextBlock { Text = text, TextWrapping = TextWrapping.WrapWholeWords, Foreground = Muted, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 2) };
    }
}
