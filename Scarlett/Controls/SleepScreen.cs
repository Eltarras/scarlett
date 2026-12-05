using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI;

namespace Scarlett.Controls
{
    /// <summary>
    /// What the power button shows before the screen goes off: "Going to sleep", or download mode (a very dark
    /// screen with the current download and the queue). Only draws; the sleep flow decides what happens and when.
    /// </summary>
    internal sealed class SleepScreen : Grid
    {
        /// <summary>How long "Going to sleep" plays before the screen should turn off.</summary>
        public static readonly TimeSpan SleepTime = TimeSpan.FromMilliseconds(1600);

        /// <summary>How long "Entering download mode" plays before the download screen is readable.</summary>
        public static readonly TimeSpan DownloadIntroTime = TimeSpan.FromMilliseconds(1400);

        /// <summary>How long the download screen stays readable before the screen turns off.</summary>
        public static readonly TimeSpan DownloadScreenTime = TimeSpan.FromSeconds(10);

        /// <summary>How long <see cref="GoDark"/> takes to reach black.</summary>
        public static readonly TimeSpan DarkTime = TimeSpan.FromMilliseconds(450);

        private const int QueueRows = 3;

        // Black behind everything. A child, not the Background, so it can fade in over the game (and it takes touch).
        private readonly Rectangle _veil = new() { Fill = new SolidColorBrush(Colors.Black), Opacity = 0 };
        private readonly Grid _content = new();
        private readonly List<Storyboard> _running = new();

        // Download screen parts that change while it is up.
        private TextBlock? _title, _status, _countdown, _more;
        private ScaleTransform? _fill;
        // The power button hint's "held down" parts.
        private ScaleTransform? _press;
        private Ellipse? _pressGlow;
        private StackPanel? _queue, _upNext;
        private double _shownProgress;
        // The black is already up (one screen following another), so the next one doesn't fade it in from the game.
        private bool _covered;

        public SleepScreen()
        {
            RequestedTheme = ElementTheme.Dark;
            Children.Add(_veil);
            Children.Add(_content);
        }

        /// <summary>Play "Going to sleep". The screen should turn off <see cref="SleepTime"/> later.</summary>
        /// <param name="downloadsPaused">Download mode was skipped with a second press: say the downloads are paused.</param>
        public void ShowGoingToSleep(bool downloadsPaused = false)
        {
            var motion = Begin();

            // A pale disc that a shadow slides across until a crescent is left, with a few stars coming out.
            var disc = new Ellipse { Width = 84, Height = 84, Fill = Solid(0xFF, 0xDD, 0xE4, 0xDF) };
            var halo = new Ellipse
            {
                Width = 220, Height = 220, Opacity = 0,
                Fill = new RadialGradientBrush
                {
                    GradientStops =
                    {
                        new GradientStop { Color = Color.FromArgb(0x30, 0xDD, 0xE4, 0xDF), Offset = 0.25 },
                        new GradientStop { Color = Color.FromArgb(0x00, 0xDD, 0xE4, 0xDF), Offset = 1 },
                    },
                },
            };
            var shadowAt = new TranslateTransform { X = 96, Y = -96 };
            var shadow = new Ellipse { Width = 84, Height = 84, Fill = new SolidColorBrush(Colors.Black), RenderTransform = shadowAt, Opacity = 0 };
            // The glow goes over the shadow, or the shadow would show as a dark bite out of it.
            var moon = new Grid { Width = 220, Height = 220, Children = { disc, shadow, halo } };

            var stars = new[] { Star(62, -58, 5), Star(88, -8, 3.5), Star(-74, -44, 3) };
            foreach (var star in stars) moon.Children.Add(star);

            var label = new TextBlock
            {
                Text = L10n.Get("GoingToSleep"), FontSize = 24, FontWeight = FontWeights.SemiBold,
                Foreground = Solid(0xFF, 0xD5, 0xDB, 0xD7), HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0,
            };
            var rise = new TranslateTransform { Y = 14 };
            var scale = new ScaleTransform { CenterX = 110, CenterY = 150 };
            var group = new StackPanel
            {
                Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0, RenderTransform = new TransformGroup { Children = { scale, rise } },
                Children = { moon, label },
            };
            if (downloadsPaused)
                group.Children.Add(new TextBlock
                {
                    Text = L10n.Get("DownloadsPaused"), FontSize = 15, Foreground = Solid(0xFF, 0x74, 0x7F, 0x78),
                    HorizontalAlignment = HorizontalAlignment.Center,
                });
            _content.Children.Add(group);

            motion.Add(group, "Opacity", 0, 1, 60, 280);
            motion.Add(rise, "Y", 14, 0, 60, 420, easeOut: true);
            motion.Add(halo, "Opacity", 0, 1, 200, 500);
            motion.Add(label, "Opacity", 0, 1, 180, 300);
            // The shadow only shows once the black behind it is solid, so it is never seen as a disc of its own.
            motion.Add(shadow, "Opacity", 0, 1, 250, 1);
            motion.Add(shadowAt, "X", 96, 26, 260, 620, easeOut: true);
            motion.Add(shadowAt, "Y", -96, -18, 260, 620, easeOut: true);
            for (int i = 0; i < stars.Length; i++) motion.Add(stars[i], "Opacity", 0, 0.9, 560 + i * 110, 260);
            // Everything settles and dims away, leaving black for the screen to turn off on.
            motion.Add(group, "Opacity", 1, 0, 1140, 380);
            motion.Add(scale, "ScaleX", 1, 0.94, 1140, 380);
            motion.Add(scale, "ScaleY", 1, 0.94, 1140, 380);
            Run(motion.Story);

            Ellipse Star(double x, double y, double size) => new()
            {
                Width = size, Height = size, Opacity = 0, Fill = Solid(0xFF, 0xDD, 0xE4, 0xDF),
                RenderTransform = new TranslateTransform { X = x, Y = y },
            };
        }

        /// <summary>Play "Entering download mode", then settle on the download screen.</summary>
        public void ShowDownloadMode(IReadOnlyList<DownloadJob> jobs)
        {
            var motion = Begin();

            // Intro: an arrow dropping into a tray, twice, over the label.
            var drop = new TranslateTransform { Y = -16 };
            var arrow = new Grid
            {
                Width = 56, Height = 56, RenderTransform = drop, Opacity = 0,
                Children =
                {
                    new Line { X1 = 28, Y1 = 6, X2 = 28, Y2 = 34, Stroke = Solid(0xFF, 0x84, 0xE0, 0x8C), StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round },
                    Outline(Solid(0xFF, 0x84, 0xE0, 0x8C), (16, 23), (28, 35), (40, 23)),
                },
            };
            var tray = Outline(Solid(0xFF, 0xD5, 0xDB, 0xD7), (8, 38), (8, 50), (48, 50), (48, 38));
            var icon = new Grid { Width = 56, Height = 56, HorizontalAlignment = HorizontalAlignment.Center, Children = { tray, arrow } };
            var intro = new StackPanel
            {
                Spacing = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0,
                Children =
                {
                    icon,
                    new TextBlock
                    {
                        Text = L10n.Get("EnteringDownloadMode"), FontSize = 24, FontWeight = FontWeights.SemiBold,
                        Foreground = Solid(0xFF, 0xD5, 0xDB, 0xD7), HorizontalAlignment = HorizontalAlignment.Center,
                    },
                },
            };
            _content.Children.Add(intro);
            motion.Add(intro, "Opacity", 0, 1, 60, 260);
            for (int i = 0; i < 2; i++)
            {
                int at = 160 + i * 420;
                motion.Add(arrow, "Opacity", 0, 1, at, 140);
                motion.Add(drop, "Y", -16, 0, at, 320, easeOut: true);
                if (i == 0) motion.Add(arrow, "Opacity", 1, 0, at + 330, 80);
            }
            motion.Add(intro, "Opacity", 1, 0, 1000, 240);

            // The download screen itself: kept very dark, since it is on its way to a black screen.
            var details = BuildDownloads(out var remaining);
            var settle = new TranslateTransform { Y = 12 };
            details.RenderTransform = settle;
            details.Opacity = 0;
            _content.Children.Add(details);
            motion.Add(details, "Opacity", 0, 1, 1120, 280);
            motion.Add(settle, "Y", 12, 0, 1120, 360, easeOut: true);
            // The countdown line empties as the ten seconds run out.
            motion.Add(remaining, "ScaleX", 1, 0, (int)DownloadIntroTime.TotalMilliseconds, (int)DownloadScreenTime.TotalMilliseconds);
            // Until then a second press sleeps right away: point at the button.
            _content.Children.Add(BuildPowerButtonHint(motion, 1120, (int)(DownloadIntroTime + DownloadScreenTime).TotalMilliseconds));
            Run(motion.Story);

            UpdateDownloads(jobs, DownloadScreenTime);
        }

        /// <summary>Refresh the download bar, the queue and the countdown to the screen turning off.</summary>
        public void UpdateDownloads(IReadOnlyList<DownloadJob> jobs, TimeSpan untilScreenOff)
        {
            if (_title == null || _status == null || _countdown == null || _queue == null || _upNext == null || _more == null || _fill == null) return;

            // The one being worked on leads; the rest follow in queue order.
            var current = jobs.FirstOrDefault(j => j.State is DownloadState.Downloading or DownloadState.Installing or DownloadState.Starting)
                          ?? jobs.FirstOrDefault(j => j.Active);
            var rest = jobs.Where(j => j.Active && j != current).ToList();

            _title.Text = current?.Title ?? "";
            string status = current?.Status ?? "";
            if (current?.Remaining is TimeSpan left) status += " · " + DownloadJob.Eta(left);
            _status.Text = status;
            SetProgress(current == null ? 0 : current.State == DownloadState.Installing ? 1 : Math.Clamp(current.Progress, 0, 1));

            _queue.Children.Clear();
            foreach (var job in rest.Take(QueueRows)) _queue.Children.Add(QueueRow(job));
            _upNext.Visibility = rest.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _more.Text = rest.Count > QueueRows ? L10n.Format("DownloadModeMore", rest.Count - QueueRows) : "";
            _more.Visibility = rest.Count > QueueRows ? Visibility.Visible : Visibility.Collapsed;

            int seconds = (int)Math.Clamp(Math.Ceiling(untilScreenOff.TotalSeconds), 0, DownloadScreenTime.TotalSeconds);
            _countdown.Text = L10n.Format("DownloadModeScreenOffIn", seconds);
        }

        /// <summary>Fade everything to black: the screen is "off" from here on.</summary>
        public void GoDark()
        {
            var motion = new Motion();
            motion.Add(_veil, "Opacity", null, 1, 0, 1);
            motion.Add(_content, "Opacity", null, 0, 0, (int)DarkTime.TotalMilliseconds);
            Run(motion.Story);
        }

        /// <summary>Waking up or cancelled: fade the whole screen away. Completes when it is fully transparent.</summary>
        public async Task FadeOutAsync()
        {
            _covered = false;
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var motion = new Motion();
            motion.Add(this, "Opacity", null, 0, 0, 280);
            motion.Story.Completed += (_, _) => done.TrySetResult();
            Run(motion.Story);
            // A storyboard on a screen that never reached the display doesn't complete; don't wait on it for ever.
            await Task.WhenAny(done.Task, Task.Delay(450));
        }

        // ── Download screen ─────────────────────────────────────────────

        private const double ColumnWidth = 720;

        private FrameworkElement BuildDownloads(out ScaleTransform remaining)
        {
            var heading = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 10,
                Children =
                {
                    new FontIcon { Glyph = "", FontSize = 14, Foreground = Solid(0xFF, 0x4E, 0x9F, 0x5A), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = L10n.Get("DownloadModeHeading"), FontSize = 13, FontWeight = FontWeights.Bold, CharacterSpacing = 100, Foreground = Solid(0xFF, 0x4E, 0x9F, 0x5A), VerticalAlignment = VerticalAlignment.Center },
                },
            };

            _title = new TextBlock { FontSize = 34, FontWeight = FontWeights.SemiBold, Foreground = Solid(0xFF, 0xB4, 0xBD, 0xB7), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 22, 0, 0) };
            _status = new TextBlock { FontSize = 15, Foreground = Solid(0xFF, 0x74, 0x7F, 0x78), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 6, 0, 0) };

            // The bar grows by scaling, so progress glides between the once-a-second updates.
            _fill = new ScaleTransform { ScaleX = 0 };
            _shownProgress = 0;
            var bar = new Grid
            {
                Width = ColumnWidth, Height = 6, Margin = new Thickness(0, 18, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
                Children =
                {
                    new Rectangle { RadiusX = 3, RadiusY = 3, Fill = Solid(0x16, 0xFF, 0xFF, 0xFF) },
                    new Rectangle { RadiusX = 3, RadiusY = 3, Fill = Solid(0xFF, 0x3C, 0x9A, 0x4A), RenderTransform = _fill },
                },
            };

            _queue = new StackPanel { Spacing = 10 };
            _more = new TextBlock { FontSize = 13, Foreground = Solid(0xFF, 0x55, 0x5F, 0x58), Margin = new Thickness(0, 10, 0, 0) };
            _upNext = new StackPanel
            {
                Margin = new Thickness(0, 40, 0, 0),
                Children =
                {
                    new TextBlock { Text = L10n.Get("DownloadModeUpNext"), FontSize = 12, FontWeight = FontWeights.Bold, CharacterSpacing = 100, Foreground = Solid(0xFF, 0x55, 0x5F, 0x58), Margin = new Thickness(0, 0, 0, 12) },
                    _queue,
                    _more,
                },
            };

            remaining = new ScaleTransform { ScaleX = 1 };
            var countdownLine = new Grid
            {
                Width = ColumnWidth, Height = 2, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
                Children =
                {
                    new Rectangle { Fill = Solid(0x12, 0xFF, 0xFF, 0xFF) },
                    new Rectangle { Fill = Solid(0xFF, 0x6B, 0x75, 0x6E), RenderTransform = remaining },
                },
            };
            _countdown = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Solid(0xFF, 0x8A, 0x94, 0x8D) };
            var hint = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Children =
                {
                    PadButton("B"),
                    new TextBlock { Text = L10n.Get("DownloadModeCancelWithB"), FontSize = 13, Foreground = Solid(0xFF, 0x74, 0x7F, 0x78), VerticalAlignment = VerticalAlignment.Center },
                },
            };
            var footer = new StackPanel
            {
                Margin = new Thickness(0, 48, 0, 0),
                Children =
                {
                    new Grid { Children = { _countdown, hint } },
                    countdownLine,
                    new TextBlock { Text = L10n.Get("DownloadModeExplain"), FontSize = 13, Foreground = Solid(0xFF, 0x55, 0x5F, 0x58), TextWrapping = TextWrapping.WrapWholeWords, Margin = new Thickness(0, 14, 0, 0) },
                },
            };

            return new StackPanel
            {
                Width = ColumnWidth, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Children = { heading, _title, _status, bar, _upNext, footer },
            };
        }

        /// <summary>A controller face button, drawn: a ring with its letter.</summary>
        private static FrameworkElement PadButton(string letter) => new Grid
        {
            Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new Ellipse { Stroke = Solid(0xFF, 0x74, 0x7F, 0x78), StrokeThickness = 1.5 },
                new TextBlock
                {
                    Text = letter, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Solid(0xFF, 0x8A, 0x94, 0x8D),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            },
        };

        // ── Power button hint ───────────────────────────────────────────

        /// <summary>
        /// How far in from the screen's right edge the hint is centred, as a share of the screen's width. Every Ally
        /// has its power button on the top edge at the right: just past the screen's corner on the Xbox Ally models
        /// (so the hint sits in the corner), a little further in on the ROG Ally and Ally X.
        /// </summary>
        private static double PowerButtonInset =>
            Scarlett.Services.Power.AllyModel.Current?.BoardPrefix is "RC71L" or "RC72L" ? 0.09 : 0.058;

        /// <summary>
        /// The power button is held down (true) or let go: the hint's bulge dips a little further while it is held.
        /// Does nothing when the hint isn't up.
        /// </summary>
        public void SetPowerButtonPressed(bool pressed)
        {
            if (_press == null || _pressGlow == null) return;
            var motion = new Motion();
            motion.Add(_press, "ScaleY", null, pressed ? 1.5 : 1, 0, pressed ? 110 : 260, easeOut: true);
            motion.Add(_press, "ScaleX", null, pressed ? 1.06 : 1, 0, pressed ? 110 : 260, easeOut: true);
            motion.Add(_pressGlow, "Opacity", null, pressed ? 1 : 0, 0, pressed ? 110 : 400);
            Run(motion.Story);
        }

        /// <summary>
        /// The screen's top edge bulging in right under the power button, as if the button were pushing down on cloth,
        /// with what a press does written below it. It pops out of the button when the screen appears and swells
        /// gently now and then. Its animation goes into <paramref name="motion"/>, from <paramref name="fromMs"/>
        /// until <paramref name="untilMs"/>.
        /// </summary>
        private FrameworkElement BuildPowerButtonHint(Motion motion, int fromMs, int untilMs)
        {
            const double BulgeWidth = 136, BulgeDepth = 15;

            // The edge drops quickly on each side and runs flat along the bottom, the width of the button; every
            // turn is rounded, so it still reads as cloth being pushed in and not as a box.
            const double Side = 0.25; // each side's share of the width
            Windows.Foundation.Point At(double x, double y) => new(BulgeWidth * x, BulgeDepth * y);
            var dip = new PathFigure { StartPoint = At(0, 0), IsClosed = true };
            dip.Segments.Add(new BezierSegment { Point1 = At(Side * 0.5, 0), Point2 = At(Side * 0.5, 1), Point3 = At(Side, 1) });
            dip.Segments.Add(new LineSegment { Point = At(1 - Side, 1) });
            dip.Segments.Add(new BezierSegment { Point1 = At(1 - Side * 0.5, 1), Point2 = At(1 - Side * 0.5, 0), Point3 = At(1, 0) });
            var shape = new PathGeometry();
            shape.Figures.Add(dip);

            // Two scales from the edge: one for popping out and swelling, one for the button being held.
            var pop = new ScaleTransform { ScaleY = 0 };
            _press = new ScaleTransform();
            var bulge = new Path
            {
                Data = shape, Width = BulgeWidth, Height = BulgeDepth,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0), RenderTransform = new TransformGroup { Children = { pop, _press } },
                // Brightest at the edge it hangs from, softer towards its tip.
                Fill = new LinearGradientBrush
                {
                    StartPoint = new Windows.Foundation.Point(0.5, 0), EndPoint = new Windows.Foundation.Point(0.5, 1),
                    GradientStops =
                    {
                        new GradientStop { Color = Color.FromArgb(0xFF, 0xDD, 0xE4, 0xDF), Offset = 0 },
                        new GradientStop { Color = Color.FromArgb(0xFF, 0x9A, 0xA4, 0x9E), Offset = 1 },
                    },
                },
            };
            // Light spilling from the edge around it: faint all the time, and a flare while the button is held.
            Ellipse Glow(byte alpha) => new()
            {
                Width = 240, Height = 84, Opacity = 0, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-80, -42, -80, 0),
                Fill = new RadialGradientBrush
                {
                    GradientStops =
                    {
                        new GradientStop { Color = Color.FromArgb(alpha, 0xDD, 0xE4, 0xDF), Offset = 0 },
                        new GradientStop { Color = Color.FromArgb(0x00, 0xDD, 0xE4, 0xDF), Offset = 1 },
                    },
                },
            };
            var glow = Glow(0x30);
            _pressGlow = Glow(0x50);

            var label = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 46, 28, 0),
                Children =
                {
                    new FontIcon { Glyph = "\uE7E8", FontSize = 13, Foreground = Solid(0xFF, 0x8A, 0x94, 0x8D), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock
                    {
                        Text = L10n.Get("DownloadModeSleepNowHint"), FontSize = 13, Foreground = Solid(0xFF, 0x8A, 0x94, 0x8D),
                        MaxWidth = 330, TextWrapping = TextWrapping.WrapWholeWords, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                    },
                },
            };

            // Two columns put the bulge's centre the right share of the width in from the edge, whatever the screen's size.
            double inset = PowerButtonInset;
            var hint = new Grid { VerticalAlignment = VerticalAlignment.Top, Opacity = 0, IsHitTestVisible = false };
            hint.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - 2 * inset, GridUnitType.Star) });
            hint.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2 * inset, GridUnitType.Star) });
            foreach (var part in new FrameworkElement[] { glow, _pressGlow, bulge })
            {
                Grid.SetColumn(part, 1);
                hint.Children.Add(part);
            }
            Grid.SetColumnSpan(label, 2);
            hint.Children.Add(label);

            // Pops out of the button, a touch too far, and settles.
            motion.Add(hint, "Opacity", 0, 1, fromMs, 200);
            motion.Add(pop, "ScaleY", 0, 1.22, fromMs + 80, 300, easeOut: true);
            motion.Add(pop, "ScaleY", 1.22, 1, fromMs + 380, 260);
            motion.Add(glow, "Opacity", 0, 1, fromMs + 80, 500);
            // Then swells gently every few seconds, so the eye finds it.
            const int Every = 2400;
            for (int at = fromMs + 1500; at + 1000 <= untilMs; at += Every)
            {
                motion.Add(pop, "ScaleY", 1, 1.2, at, 380, easeOut: true);
                motion.Add(pop, "ScaleY", 1.2, 1, at + 380, 560);
            }
            return hint;
        }

        private static FrameworkElement QueueRow(DownloadJob job)
        {
            var row = new Grid { ColumnSpacing = 24 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var title = new TextBlock { Text = job.Title, FontSize = 16, Foreground = Solid(0xFF, 0x86, 0x90, 0x89), TextTrimming = TextTrimming.CharacterEllipsis };
            var status = new TextBlock { Text = job.Status, FontSize = 14, Foreground = Solid(0xFF, 0x55, 0x5F, 0x58), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(status, 1);
            row.Children.Add(title);
            row.Children.Add(status);
            return row;
        }

        private void SetProgress(double progress)
        {
            if (_fill == null || Math.Abs(progress - _shownProgress) < 0.0005) return;
            var motion = new Motion();
            motion.Add(_fill, "ScaleX", null, progress, 0, 700, easeOut: true);
            Run(motion.Story);
            _shownProgress = progress;
        }

        // ── Plumbing ────────────────────────────────────────────────────

        /// <summary>
        /// Start a new screen: empty it, and bring the black up, fading it in over the game unless a screen before
        /// this one already did. Returns the storyboard builder to put the rest of the screen's animation in.
        /// </summary>
        private Motion Begin()
        {
            bool covered = _covered;
            Reset();
            var motion = new Motion();
            if (covered) _veil.Opacity = 1;
            else motion.Add(_veil, "Opacity", 0, 1, 0, 240);
            _covered = true;
            return motion;
        }

        /// <summary>Back to an empty, fully visible screen, whatever the last flow left running.</summary>
        private void Reset()
        {
            // A finished animation still holds its last value; stop them all so the values set here apply.
            foreach (var story in _running) story.Stop();
            _running.Clear();
            _content.Children.Clear();
            _content.Opacity = 1;
            _veil.Opacity = 0;
            Opacity = 1;
            _title = _status = _countdown = _more = null;
            _queue = _upNext = null;
            _fill = null;
            _press = null;
            _pressGlow = null;
        }

        /// <summary>Start a storyboard now, or as soon as this screen is on the display.</summary>
        private void Run(Storyboard story)
        {
            _running.Add(story);
            if (IsLoaded) { story.Begin(); return; }
            RoutedEventHandler? begin = null;
            begin = (_, _) =>
            {
                Loaded -= begin;
                if (_running.Contains(story)) story.Begin();
            };
            Loaded += begin;
        }

        /// <summary>
        /// A storyboard built from "this property goes from A to B at this time" steps. Steps on the same property
        /// become key frames of one animation, since a storyboard can't hold two animations for one property.
        /// </summary>
        private sealed class Motion
        {
            private readonly Dictionary<(DependencyObject, string), DoubleAnimationUsingKeyFrames> _tracks = new();

            public Storyboard Story { get; } = new();

            /// <param name="from">The value to start this step at, or null to carry on from wherever the property is.</param>
            public void Add(DependencyObject target, string property, double? from, double to, int beginMs, int durationMs, bool easeOut = false)
            {
                if (!_tracks.TryGetValue((target, property), out var track))
                {
                    track = new DoubleAnimationUsingKeyFrames();
                    Storyboard.SetTarget(track, target);
                    Storyboard.SetTargetProperty(track, property);
                    Story.Children.Add(track);
                    _tracks[(target, property)] = track;
                }
                if (from is double start)
                    track.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = At(beginMs), Value = start });
                track.KeyFrames.Add(new EasingDoubleKeyFrame
                {
                    KeyTime = At(beginMs + durationMs), Value = to,
                    EasingFunction = easeOut ? new CubicEase { EasingMode = EasingMode.EaseOut } : null,
                });
            }

            private static KeyTime At(int ms) => KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms));
        }

        private static Polyline Outline(Brush brush, params (double X, double Y)[] points)
        {
            var line = new Polyline
            {
                Stroke = brush, StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            };
            foreach (var (x, y) in points) line.Points.Add(new Windows.Foundation.Point(x, y));
            return line;
        }

        private static SolidColorBrush Solid(byte a, byte r, byte g, byte b) => new(Color.FromArgb(a, r, g, b));
    }
}
