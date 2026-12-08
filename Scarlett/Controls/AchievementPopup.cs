using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace Scarlett.Controls
{
    /// <summary>
    /// The pop-up over a game when an achievement unlocks, in the style and at the spot chosen in Settings
    /// (<see cref="AchievementPopupLook"/>): a capsule that grows out of a dot, a card with the game's progress, a one-line
    /// chip, or a tile with a bar that runs down. Several unlocks show one after another, with how many more are waiting.
    /// It never takes focus or input from the game (a non-activating, click-through <see cref="GameSurfaceWindow"/>), and
    /// waits while Scarlett's in-game menu is open. When Scarlett itself is in front, its own toast says it instead.
    /// UI thread only.
    /// </summary>
    internal sealed class AchievementPopup
    {
        // Design units (the Interface size scales them): distance from the top or bottom edge, and from the side.
        private static double Edge => Metrics.AchievementPopup.Edge;
        private static double Side => Metrics.AchievementPopup.Side;
        private static TimeSpan Open => Motion.Scaled(320); // choreographed with the capsule text fade
        private static TimeSpan Close => Motion.Scaled(240);
        private static readonly TimeSpan OnScreen = TimeSpan.FromSeconds(5), OnScreenQueued = TimeSpan.FromSeconds(3),
            Between = TimeSpan.FromMilliseconds(400), GiveUp = TimeSpan.FromMinutes(10);

        // Home's colours: near-black glass, a lighter well for art, white type, grey detail, the Quick Resume green.
        private static readonly Windows.UI.Color Green = Palette.Accent,
            Glass = Palette.Alpha(Palette.Surface, 0xF0), Well = Palette.SurfaceRaised,
            Edging = Palette.LightAt(Opacity.Fill), Grey = Palette.TextTertiary;

        /// <param name="Progress">A sample's made-up progress for the card (<see cref="Sample"/>); null: the game's own.</param>
        private sealed record Item(Game Game, Achievement Achievement, DateTime Queued, Task<string?>? Icon, (int Unlocked, int Total)? Progress = null);

        /// <summary>A pop-up on screen: what the window holds, what moves, and its size in design units.</summary>
        private sealed record Shown(string Style, bool AtTop, UIElement Root, FrameworkElement Body, UIElement? Text, ScaleTransform? Bar,
            double Width, double Height);

        private readonly Func<bool> _menuOpen, _scarlettInFront;
        private readonly Action<string> _toast;
        private readonly LinkedList<Item> _queue = new();
        private readonly DispatcherQueueTimer _timer;
        private GameSurfaceWindow? _window;
        private Item? _current;
        private Shown? _shown;
        private DateTime _shownAt, _closingAt, _nextAt;
        private TimeSpan _stay;

        /// <param name="menuOpen">Scarlett's in-game menu is open: nothing is shown over it.</param>
        /// <param name="scarlettInFront">Scarlett's own window is in front: <paramref name="toast"/> says it there.</param>
        public AchievementPopup(DispatcherQueue dispatcher, Func<bool> menuOpen, Func<bool> scarlettInFront, Action<string> toast)
        {
            _menuOpen = menuOpen;
            _scarlettInFront = scarlettInFront;
            _toast = toast;
            _timer = dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(100);
            _timer.Tick += (_, _) => Pump();
        }

        public void Enqueue(Game game, Achievement achievement)
        {
            // The icon is fetched while it waits, so it's there when the pop-up shows.
            var icon = achievement.IconUrl is string url ? ArtworkService.GetUrlAsync(url, "achievement_" + Hash(url)) : null;
            _queue.AddLast(new Item(game, achievement, DateTime.UtcNow, icon));
            if (!_timer.IsRunning) _timer.Start();
            Pump();
        }

        private void Pump()
        {
            var now = DateTime.UtcNow;
            if (_current is { } current)
            {
                // The menu came up over the game: step aside at once and show this one again once it closes.
                if (_menuOpen())
                {
                    _window?.Hide();
                    _current = null;
                    _shown = null;
                    _closingAt = default;
                    _queue.AddFirst(current);
                    return;
                }
                if (_closingAt == default)
                {
                    if (now - _shownAt < _stay) return;
                    _closingAt = now;
                    if (_shown != null) Animate(_shown, open: false, _stay);
                    return;
                }
                if (now - _closingAt < Close) return;
                _window?.Hide();
                _current = null;
                _shown = null;
                _closingAt = default;
                _nextAt = now + Between;
            }
            if (_queue.First is not { } first)
            {
                _timer.Stop();
                return;
            }
            if (now < _nextAt || _menuOpen()) return;
            var item = first.Value;
            if (now - item.Queued > GiveUp)
            {
                _queue.RemoveFirst();
                DebugLogger.Log($"[Achievements] pop-up for \"{item.Achievement.Name}\" dropped: the game wasn't in front for {GiveUp.TotalMinutes:0} min");
                return;
            }
            if (_scarlettInFront())
            {
                _queue.RemoveFirst();
                _toast(L10n.Format("AchievementUnlockedToast", item.Achievement.Name));
                _nextAt = now + Between;
                return;
            }
            var target = GameSession.MainWindow(item.Game);
            if (!GameSession.IsForeground(target)) return; // shown once the game is in front again
            _queue.RemoveFirst();
            try
            {
                var d = SettingsStore.Data;
                string style = AchievementPopupLook.StyleFor(d.AchievementPopupStyle), position = AchievementPopupLook.PositionFor(d.AchievementPopupPosition);
                // A burst of unlocks shouldn't sit over the game for long: shorter while more are waiting.
                _stay = (_queue.Count > 0 ? OnScreenQueued : OnScreen) + Open;
                var shown = Build(item, style, position, waiting: _queue.Count);
                _window ??= new GameSurfaceWindow(clickThrough: true);
                _window.Content = shown.Root;
                _window.ShowPopup(target, shown.Width, shown.Height, position, Edge, Side);
                Animate(shown, open: true, _stay);
                _current = item;
                _shown = shown;
                _shownAt = now;
                _closingAt = default;
                DebugLogger.Log($"[Achievements] pop-up shown over {item.Game.Name}: \"{item.Achievement.Name}\" ({style}, {position}"
                    + $"{(_queue.Count > 0 ? $", {_queue.Count} more waiting" : "")})");
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Achievements] pop-up unavailable: {ex.Message}");
                _nextAt = now + Between;
            }
        }

        // ── A still, for previews ──────────────────────────────────────

        /// <summary>
        /// The pop-up as it looks fully open, for a preview of a 1280 × 720 screen (the update screen's and first-run
        /// setup's Achievement pop-ups page): built as over a game, in <paramref name="style"/>, aligned and kept from the
        /// edges as <paramref name="position"/> puts it, without its window or motion. The art is the star it shows
        /// until an achievement's picture loads; the card shows <paramref name="progress"/> as the game's.
        /// </summary>
        internal static FrameworkElement Sample(string style, string position, string gameName, string name, (int Unlocked, int Total) progress)
        {
            var achievement = new Achievement("sample", name, "", Unlocked: true, UnlockedAt: null, Hidden: false);
            var shown = Build(new Item(new Game { Name = gameName }, achievement, DateTime.UtcNow, null, progress), style, position, waiting: 0);
            // Where Animate leaves it open: the capsule at its full width, its words shown.
            shown.Body.Width = shown.Width;
            if (shown.Text != null) shown.Text.Opacity = 1;
            var root = (FrameworkElement)shown.Root;
            root.Width = shown.Width;
            root.Height = shown.Height;
            bool atTop = AchievementPopupLook.AtTop(position);
            int side = AchievementPopupLook.Side(position);
            root.VerticalAlignment = atTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            root.HorizontalAlignment = side switch { -1 => HorizontalAlignment.Left, 1 => HorizontalAlignment.Right, _ => HorizontalAlignment.Center };
            // As GameSurfaceWindow.ShowPopup keeps it from the edges.
            root.Margin = new Thickness(side == -1 ? Side : 0, atTop ? Edge : 0, side == 1 ? Side : 0, atTop ? 0 : Edge);
            root.IsHitTestVisible = false;
            return root;
        }

        // ── The four styles ────────────────────────────────────────────

        private static Shown Build(Item item, string style, string position, int waiting)
        {
            bool atTop = AchievementPopupLook.AtTop(position);
            var align = AchievementPopupLook.Side(position) switch { -1 => HorizontalAlignment.Left, 1 => HorizontalAlignment.Right, _ => HorizontalAlignment.Center };
            var shown = style switch
            {
                AchievementPopupLook.Card => Card(item, waiting, atTop),
                AchievementPopupLook.Chip => Chip(item, waiting, atTop),
                AchievementPopupLook.Tile => Tile(item, waiting, atTop),
                _ => Capsule(item, waiting, atTop),
            };
            shown.Body.HorizontalAlignment = align;
            return shown;
        }

        /// <summary>A: round art, "Achievement unlocked" over the name. Grows out of a dot.</summary>
        private static Shown Capsule(Item item, int waiting, bool atTop)
        {
            const double height = 72, dot = 52;
            var text = Lines(Label(item), TypeRamp.BodySmall, item.Achievement.Name, TypeRamp.TitleSmall, null);
            text.Opacity = 0;
            var row = Row(14, Art(item, dot, round: true), text);
            AddWaiting(row, waiting);
            double width = Fit(10 + dot + 14 + TextWidth(text, item) + WaitingWidth(waiting) + 28, 260, 620);
            var body = Pill(row, height, new Thickness(10, 0, 28, 0));
            body.Width = height; // the dot it grows from (see Animate)
            return new Shown(AchievementPopupLook.Capsule, atTop, Strip(body), body, text, null, width, height);
        }

        /// <summary>B: square art, the name, then the game and how far along it is (a hidden one: what it was).</summary>
        private static Shown Card(Item item, int waiting, bool atTop)
        {
            const double width = 460, height = 92, art = 64;
            string detail = item.Achievement.Hidden && item.Achievement.Description.Length > 0
                ? item.Achievement.Description
                : (item.Progress ?? PlayStats.AchievementSummary(item.Game)) is { } s ? $"{item.Game.Name} · {L10n.Format("AchievementsCount", s.Unlocked, s.Total)}" : item.Game.Name;
            var text = Lines(Label(item), TypeRamp.BodySmall, item.Achievement.Name, TypeRamp.TitleSmall, detail);
            var row = Row(16, Art(item, art, round: false, radius: Theming.Shape.RadiusLarge), text);
            text.Width = width - 14 - art - 16 - 20 - WaitingWidth(waiting) - 2;
            AddWaiting(row, waiting);
            var body = Panel(row, width, height, Theming.Shape.RadiusXL, new Thickness(14, 0, 20, 0));
            return new Shown(AchievementPopupLook.Card, atTop, Strip(body), body, null, null, width, height);
        }

        /// <summary>C: one line, like Home's top-bar labels: small round art, the green dot, the name, "unlocked".</summary>
        private static Shown Chip(Item item, int waiting, bool atTop)
        {
            const double height = 48, art = 36;
            var name = new TextBlock { Text = item.Achievement.Name, FontSize = TypeRamp.Subtitle, FontWeight = TypeRamp.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 420 };
            var word = new TextBlock { Text = L10n.Get(item.Achievement.Hidden ? "HiddenAchievementUnlocked" : "AchievementChipUnlocked"), FontSize = TypeRamp.BodyLarge, Foreground = new SolidColorBrush(Grey), VerticalAlignment = VerticalAlignment.Center };
            var dot = new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Green), VerticalAlignment = VerticalAlignment.Center };
            var row = Row(10, Art(item, art, round: true), dot, name, word);
            AddWaiting(row, waiting);
            name.Measure(new Windows.Foundation.Size(420, height));
            word.Measure(new Windows.Foundation.Size(double.PositiveInfinity, height));
            double nameWidth = name.DesiredSize.Width > 0 ? name.DesiredSize.Width : Math.Min(420, item.Achievement.Name.Length * 9.5);
            double wordWidth = word.DesiredSize.Width > 0 ? word.DesiredSize.Width : word.Text.Length * 8;
            double width = Fit(6 + art + 10 + 8 + 10 + nameWidth + 10 + wordWidth + WaitingWidth(waiting) + 20, 200, 680);
            var body = Pill(row, height, new Thickness(6, 0, 20, 0));
            body.Background = new SolidColorBrush(Palette.Alpha(Palette.Background, 0xEB));
            return new Shown(AchievementPopupLook.Chip, atTop, Strip(body), body, null, null, width, height);
        }

        /// <summary>D: a small tile with square art and a thin green bar that runs down while it stays.</summary>
        private static Shown Tile(Item item, int waiting, bool atTop)
        {
            const double width = 320, height = 72, art = 44, barHeight = 3;
            var text = Lines(Label(item), TypeRamp.Label, item.Achievement.Name, TypeRamp.Subtitle, null);
            text.Width = width - 14 - art - 12 - 14 - WaitingWidth(waiting) - 2;
            var row = Row(12, Art(item, art, round: false, radius: Theming.Shape.RadiusMedium), text);
            AddWaiting(row, waiting);
            row.Margin = new Thickness(14, 0, 14, 0);
            var scale = new ScaleTransform { ScaleX = 1 };
            var fill = new Rectangle { Height = barHeight, RadiusX = Theming.Shape.Pill(barHeight), RadiusY = Theming.Shape.Pill(barHeight), Fill = new SolidColorBrush(Green), RenderTransform = scale };
            // Inset from the tile's rounded corners, so nothing has to be clipped to them.
            var bar = new Grid { Height = barHeight, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 0, 14, 7) };
            bar.Children.Add(new Rectangle { RadiusX = Theming.Shape.Pill(barHeight), RadiusY = Theming.Shape.Pill(barHeight), Fill = new SolidColorBrush(Well) });
            bar.Children.Add(fill);
            var grid = new Grid();
            grid.Children.Add(row);
            grid.Children.Add(bar);
            var body = Panel(grid, width, height, Theming.Shape.RadiusXL, new Thickness(0));
            return new Shown(AchievementPopupLook.Tile, atTop, Strip(body), body, null, scale, width, height);
        }

        // ── Parts ──────────────────────────────────────────────────────

        private static string Label(Item item) => L10n.Get(item.Achievement.Hidden ? "HiddenAchievementUnlocked" : "AchievementUnlocked");

        /// <summary>The achievement's own art, round or square, over a plain well with a star until it loads.</summary>
        private static FrameworkElement Art(Item item, double size, bool round, double radius = 0)
        {
            var art = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
            Microsoft.UI.Xaml.Shapes.Shape MakeShape(Brush fill) => round ? new Ellipse { Fill = fill } : new Rectangle { Fill = fill, RadiusX = radius, RadiusY = radius };
            art.Children.Add(MakeShape(new SolidColorBrush(Well)));
            art.Children.Add(new FontIcon { Glyph = "", FontSize = size * 0.46, Foreground = new SolidColorBrush(Green) });
            string? source = item.Icon is { IsCompletedSuccessfully: true } fetched && fetched.Result is string file ? file : item.Achievement.IconUrl;
            if (source != null && Uri.TryCreate(source, UriKind.Absolute, out var uri))
                art.Children.Add(MakeShape(new ImageBrush { ImageSource = new BitmapImage(uri) { DecodePixelWidth = (int)(size * 2) }, Stretch = Stretch.UniformToFill }));
            return art;
        }

        /// <summary>A green label over a white title, and an optional grey line under them.</summary>
        private static StackPanel Lines(string label, double labelSize, string title, double titleSize, string? detail)
        {
            var lines = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            lines.Children.Add(new TextBlock { Text = label, FontSize = labelSize, FontWeight = TypeRamp.SemiBold, Foreground = new SolidColorBrush(Green), TextTrimming = TextTrimming.CharacterEllipsis });
            lines.Children.Add(new TextBlock { Text = title, FontSize = titleSize, FontWeight = TypeRamp.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            if (detail != null)
                lines.Children.Add(new TextBlock { Text = detail, FontSize = TypeRamp.Body, Foreground = new SolidColorBrush(Grey), TextTrimming = TextTrimming.CharacterEllipsis });
            return lines;
        }

        private static StackPanel Row(double spacing, params UIElement[] children)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing, VerticalAlignment = VerticalAlignment.Center };
            foreach (var c in children) row.Children.Add(c);
            return row;
        }

        /// <summary>"+2": more unlocks are waiting their turn.</summary>
        private static void AddWaiting(StackPanel row, int waiting)
        {
            if (waiting <= 0) return;
            row.Children.Add(new Border
            {
                Height = 26, Padding = new Thickness(10, 0, 10, 0), CornerRadius = Theming.Shape.PillCorner(26), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Well),
                Child = new TextBlock { Text = "+" + waiting, FontSize = TypeRamp.BodySmall, FontWeight = TypeRamp.SemiBold, VerticalAlignment = VerticalAlignment.Center },
            });
        }

        private static double WaitingWidth(int waiting) => waiting > 0 ? 14 + 20 + 9 * waiting.ToString().Length : 0;

        private static Border Pill(UIElement child, double height, Thickness padding) => new()
        {
            Height = height, CornerRadius = Theming.Shape.PillCorner(height), Padding = padding,
            Background = new SolidColorBrush(Glass), BorderBrush = new SolidColorBrush(Edging), BorderThickness = new Thickness(1),
            RequestedTheme = ElementTheme.Dark, Child = child,
        };

        private static Border Panel(UIElement child, double width, double height, double radius, Thickness padding) => new()
        {
            Width = width, Height = height, CornerRadius = new CornerRadius(radius), Padding = padding,
            Background = new SolidColorBrush(Glass), BorderBrush = new SolidColorBrush(Edging), BorderThickness = new Thickness(1),
            RequestedTheme = ElementTheme.Dark, Child = child,
        };

        /// <summary>The window's content: the pop-up on a transparent ground, so only its own shape shows.</summary>
        private static Grid Strip(FrameworkElement body)
        {
            var strip = new Grid { Background = new SolidColorBrush(Colors.Transparent) };
            strip.Children.Add(body);
            return strip;
        }

        /// <summary>The width the two lines need: measured, or from their length if measuring gives nothing.</summary>
        private static double TextWidth(StackPanel text, Item item)
        {
            text.Measure(new Windows.Foundation.Size(double.PositiveInfinity, 100));
            return text.DesiredSize.Width > 0 ? text.DesiredSize.Width : Math.Max(Label(item).Length * 7.5, item.Achievement.Name.Length * 10.5);
        }

        private static double Fit(double width, double min, double max) => Math.Clamp(Math.Ceiling(width), min, max);

        // ── Motion ─────────────────────────────────────────────────────

        /// <summary>
        /// Capsule: the dot widens, then the words fade in (and the reverse). The others slide a little in from the edge
        /// they sit at and fade; the tile's bar runs down over the time it stays.
        /// </summary>
        private static void Animate(Shown s, bool open, TimeSpan stay)
        {
            var board = new Storyboard();
            void Add(Timeline t, DependencyObject target, string property)
            {
                Storyboard.SetTarget(t, target);
                Storyboard.SetTargetProperty(t, property);
                board.Children.Add(t);
            }
            var ease = new CubicEase { EasingMode = open ? EasingMode.EaseOut : EasingMode.EaseIn };
            if (s.Style == AchievementPopupLook.Capsule)
            {
                Add(new DoubleAnimation
                {
                    From = open ? s.Height : s.Width, To = open ? s.Width : s.Height, Duration = open ? Open : Close,
                    EasingFunction = ease, EnableDependentAnimation = true, BeginTime = open ? TimeSpan.Zero : Motion.Scaled(60),
                }, s.Body, "Width");
                if (s.Text != null)
                    Add(new DoubleAnimation
                    {
                        From = open ? 0 : 1, To = open ? 1 : 0, Duration = Motion.Scaled(open ? 180 : 100),
                        BeginTime = open ? Motion.Scaled(140) : TimeSpan.Zero,
                    }, s.Text, "Opacity");
            }
            else
            {
                var move = s.Body.RenderTransform as TranslateTransform ?? (TranslateTransform)(s.Body.RenderTransform = new TranslateTransform());
                double away = s.AtTop ? -16 : 16;
                Add(new DoubleAnimation { From = open ? away : 0, To = open ? 0 : away, Duration = open ? Open : Close, EasingFunction = ease }, move, "Y");
                Add(new DoubleAnimation { From = open ? 0 : 1, To = open ? 1 : 0, Duration = open ? Open : Close }, s.Body, "Opacity");
                if (open && s.Bar != null)
                    Add(new DoubleAnimation { From = 1, To = 0, Duration = stay, BeginTime = Open }, s.Bar, "ScaleX");
            }
            board.Begin();
        }

        private static string Hash(string url) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url)))[..20];
    }
}
