using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Scarlett.Services;
using Scarlett.Services.Devices;
using Scarlett.Services.Power;
using Scarlett.Surfaces.Themes;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;

namespace Scarlett.Controls
{
    /// <summary>
    /// The player's fan curve as a graph: a point for each temperature, the picked one ringed with its speed over it, the
    /// speeds that can't be gone below shaded, and a line at the temperature now. ←/→ pick a temperature, ↑/↓ change its
    /// speed; by touch or mouse a point is dragged (a press alone only picks it, so nothing changes by a stray tap).
    /// </summary>
    internal sealed class FanCurveGraph : Grid
    {
        private const double Dot = 14, PickedDot = 18, Ring = 36;
        /// <summary>How far a press moves before it is a drag.</summary>
        private const double DragStart = 6;
        private static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(2);

        private readonly IFanCurve _curve;
        private readonly Func<int?> _temperature;
        private readonly Canvas _canvas = new() { ManipulationMode = ManipulationModes.None, Background = new SolidColorBrush(Palette.Clear) };
        private readonly List<(Line Line, TextBlock Label, int Speed)> _levels = new();
        private readonly TextBlock[] _degrees;
        private readonly Polygon _under = new() { Fill = new SolidColorBrush(Palette.Accent) { Opacity = 0.14 } };
        private readonly Polygon _kept = new() { Fill = new SolidColorBrush(Palette.LightAt(Theming.Opacity.Subtle)) };
        private readonly Polyline _line = new() { Stroke = Palette.AccentBrush, StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round };
        private readonly Ellipse[] _dots;
        private readonly Ellipse _ring = new() { Width = Ring, Height = Ring, StrokeThickness = 3, Stroke = Palette.FocusRingBrush };
        private readonly TextBlock _said = new() { FontSize = TypeRamp.TitleSmall, FontWeight = TypeRamp.Bold, Foreground = Palette.SharedPaint(Palette.TextOnLight) };
        private readonly Border _bubble;
        private readonly Line _now = new() { Stroke = Palette.SharedPaint(Palette.TextTertiary), StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 3, 3 } };
        private readonly TextBlock _nowText = Small(Palette.TextSecondary);
        private readonly TextBlock _keptText = Small(Palette.TextDim);
        /// <summary>The speeds as drawn, on their way to the curve's (<see cref="SliderMotion"/>), and what each glides by.</summary>
        private readonly double[] _drawn;
        private readonly object[] _glides;
        private readonly DispatcherQueueTimer _timer;
        private FanCurvePlot _plot;
        private int? _degreesNow;
        private bool _active = true, _reading;
        private (uint Pointer, double Y, int From, int[] Curve, bool Moving)? _drag;

        /// <summary>The temperature picked, as its place in the curve.</summary>
        public int Picked { get; private set; }
        /// <summary>A speed was changed here: for whoever says so elsewhere.</summary>
        public Action? SpeedChanged { get; set; }
        /// <summary>The graph was touched: its page should have the controller focus.</summary>
        public Action? Touched { get; set; }
        /// <summary>Another temperature was picked, or the temperature was read again (what the device says may have changed too).</summary>
        public Action? Updated { get; set; }

        /// <param name="temperature">The chip's temperature now, or null. Read away from the screen's thread, every two seconds while the graph shows.</param>
        public FanCurveGraph(IFanCurve curve, Func<int?> temperature)
        {
            _curve = curve;
            _temperature = temperature;
            int count = curve.Temperatures.Count;
            Picked = count / 2;
            _drawn = curve.Speeds.Select(speed => (double)speed).ToArray();
            _glides = _drawn.Select(_ => new object()).ToArray();

            foreach (int speed in new[] { 0, 25, 50, 75, 100 })
            {
                var level = new Line { Stroke = Palette.SharedPaint(Palette.LightAt(Theming.Opacity.Subtle)), StrokeThickness = 1 };
                var label = Small(Palette.TextTertiary);
                label.Text = $"{speed}%";
                _levels.Add((level, label, speed));
                _canvas.Children.Add(level);
                _canvas.Children.Add(label);
            }
            _canvas.Children.Add(_under);
            _canvas.Children.Add(_kept);
            _keptText.Text = L10n.Get("LowestAllowed");
            _canvas.Children.Add(_keptText);
            _canvas.Children.Add(_now);
            _canvas.Children.Add(_nowText);
            _canvas.Children.Add(_line);
            _degrees = curve.Temperatures.Select(t =>
            {
                var label = Small(Palette.TextTertiary);
                label.Text = $"{t} °C";
                _canvas.Children.Add(label);
                return label;
            }).ToArray();
            _dots = curve.Temperatures.Select(_ =>
            {
                var dot = new Ellipse();
                _canvas.Children.Add(dot);
                return dot;
            }).ToArray();
            _canvas.Children.Add(_ring);
            _bubble = new Border
            {
                Background = Palette.SharedPaint(Palette.Selection), CornerRadius = Theming.Shape.CornerMedium,
                Padding = new Thickness(12, 4, 12, 5), Child = _said,
            };
            _canvas.Children.Add(_bubble);

            Background = Palette.SharedPaint(Palette.Alpha(Palette.OverlayLight, 10));
            CornerRadius = Theming.Shape.CornerXL;
            Children.Add(_canvas);
            AutomationProperties.SetName(this, L10n.Get("FanCurve"));

            _canvas.SizeChanged += (_, e) =>
            {
                _plot = FanCurvePlot.In(e.NewSize.Width, e.NewSize.Height, _curve.Temperatures);
                PlaceStill();
                Draw();
            };
            _canvas.PointerPressed += OnPressed;
            _canvas.PointerMoved += OnMoved;
            _canvas.PointerReleased += (_, e) => _canvas.ReleasePointerCapture(e.Pointer);
            _canvas.PointerCaptureLost += (_, e) => { if (_drag?.Pointer == e.Pointer.PointerId) _drag = null; };

            _timer = DispatcherQueue.CreateTimer();
            _timer.Interval = ReadEvery;
            _timer.Tick += (_, _) => Read();
            Loaded += (_, _) => { Read(); _timer.Start(); };
            Unloaded += (_, _) => _timer.Stop();
        }

        /// <summary>The page has the controller focus: only then is a point ringed.</summary>
        public void SetActive(bool active)
        {
            _active = active;
            Draw();
        }

        /// <summary>The D-pad: true when it was the graph's (all four directions are).</summary>
        public bool Handle(PadButton button)
        {
            switch (button)
            {
                case PadButton.Left: Move(-1); return true;
                case PadButton.Right: Move(+1); return true;
                case PadButton.Up: Step(+1); return true;
                case PadButton.Down: Step(-1); return true;
                default: return false;
            }
        }

        /// <summary>The curve as it is now, after something else changed it.</summary>
        public void Refresh()
        {
            var speeds = _curve.Speeds;
            for (int i = 0; i < _drawn.Length; i++)
            {
                int at = i;
                SliderMotion.To(_glides[at], speeds[at], value =>
                {
                    if (_drawn[at] == value) return;
                    _drawn[at] = value;
                    Draw();
                });
            }
            Draw();
        }

        private void Move(int dir)
        {
            int to = Math.Clamp(Picked + dir, 0, _drawn.Length - 1);
            if (to != Picked) Pick(to);
        }

        private void Pick(int index)
        {
            if (index == Picked) return;
            Picked = index;
            UiSound.Play(ElementSoundKind.Focus);
            Draw();
            Updated?.Invoke();
        }

        private void Step(int dir)
        {
            if (ThemePreview.Holds(PreviewGate.SaveSetting)) return;
            int before = _curve.Speeds[Picked];
            _curve.Step(Picked, dir);
            if (_curve.Speeds[Picked] == before) SliderMotion.Bump(_bubble, dir, upright: true);
            else
            {
                UiSound.Play(ElementSoundKind.Focus);
                Changed();
            }
        }

        private void Changed()
        {
            Refresh();
            SpeedChanged?.Invoke();
        }

        // ── Touch and mouse ─────────────────────────────────────────────

        private void OnPressed(object sender, PointerRoutedEventArgs e)
        {
            var point = e.GetCurrentPoint(_canvas);
            if (_drag != null || _plot.Empty || (MouseChoice.IsMouse(e.Pointer.PointerDeviceType) && !point.Properties.IsLeftButtonPressed)) return;
            Touched?.Invoke();
            Pick(_plot.Nearest(point.Position.X, _curve.Temperatures));
            e.Handled = true;
            if (ThemePreview.Holds(PreviewGate.SaveSetting) || !_canvas.CapturePointer(e.Pointer)) return;
            _drag = (e.Pointer.PointerId, point.Position.Y, _curve.Speeds[Picked], _curve.Speeds.ToArray(), false);
        }

        private void OnMoved(object sender, PointerRoutedEventArgs e)
        {
            if (_drag is not { } drag || drag.Pointer != e.Pointer.PointerId) return;
            e.Handled = true;
            double down = e.GetCurrentPoint(_canvas).Position.Y - drag.Y;
            if (!drag.Moving)
            {
                if (Math.Abs(down) < DragStart) return;
                _drag = drag with { Moving = true };
            }
            // From the curve as it was at the press: the points pushed along come back when the finger does.
            if (_curve.Set(drag.Curve, Picked, _plot.Dragged(drag.From, down, FanCurve.Step))) Changed();
        }

        // ── Drawing ─────────────────────────────────────────────────────

        private static TextBlock Small(Windows.UI.Color color) => new() { FontSize = TypeRamp.Body, Foreground = Palette.SharedPaint(color) };

        private static Size Measured(FrameworkElement element)
        {
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return element.DesiredSize;
        }

        private static void Place(UIElement element, double x, double y)
        {
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
        }

        /// <summary>What only moves with the size: the levels, the temperatures and the lowest speeds.</summary>
        private void PlaceStill()
        {
            foreach (var (level, label, speed) in _levels)
            {
                (level.X1, level.X2) = (_plot.Left, _plot.Right);
                level.Y1 = level.Y2 = _plot.Y(speed);
                var size = Measured(label);
                Place(label, _plot.Left - 26 - size.Width, _plot.Y(speed) - size.Height / 2);
            }
            var kept = new PointCollection();
            for (int i = 0; i < _degrees.Length; i++)
            {
                double x = _plot.X(_curve.Temperatures[i]);
                Place(_degrees[i], x - Measured(_degrees[i]).Width / 2, _plot.Bottom + 22);
                kept.Add(new Point(x, _plot.Y(_curve.Lowest[i])));
            }
            kept.Add(new Point(_plot.Right, _plot.Bottom));
            kept.Add(new Point(_plot.Left, _plot.Bottom));
            _kept.Points = kept;
            // Low in the shaded corner, where it is widest.
            Place(_keptText, _plot.Right - 16 - Measured(_keptText).Width, _plot.Bottom - 12 - Measured(_keptText).Height);
        }

        private void Draw()
        {
            if (_plot.Empty) return;
            var line = new PointCollection();
            var under = new PointCollection();
            for (int i = 0; i < _dots.Length; i++)
            {
                var at = new Point(_plot.X(_curve.Temperatures[i]), _plot.Y(_drawn[i]));
                line.Add(at);
                under.Add(at);
                bool picked = _active && i == Picked;
                var dot = _dots[i];
                dot.Width = dot.Height = picked ? PickedDot : Dot;
                dot.Fill = picked ? Palette.FocusRingBrush : Palette.AccentBrush;
                Place(dot, at.X - dot.Width / 2, at.Y - dot.Height / 2);
                _degrees[i].Foreground = Palette.SharedPaint(picked ? Palette.Text : Palette.TextTertiary);
                if (i != Picked) continue;
                Place(_ring, at.X - Ring / 2, at.Y - Ring / 2);
                _said.Text = $"{_curve.Speeds[i]}%";
                var size = Measured(_bubble);
                Place(_bubble, at.X - size.Width / 2, at.Y - Ring / 2 - 8 - size.Height);
            }
            under.Add(new Point(_plot.Right, _plot.Bottom));
            under.Add(new Point(_plot.Left, _plot.Bottom));
            _line.Points = line;
            _under.Points = under;
            _ring.Visibility = _bubble.Visibility = _active ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetItemStatus(this, $"{_curve.Temperatures[Picked]} °C, {_curve.Speeds[Picked]}%");
            DrawNow();
        }

        private void DrawNow()
        {
            _now.Visibility = _nowText.Visibility = _degreesNow == null ? Visibility.Collapsed : Visibility.Visible;
            if (_degreesNow is not { } degrees || _plot.Empty) return;
            double x = _plot.X(degrees);
            _now.X1 = _now.X2 = x;
            (_now.Y1, _now.Y2) = (_plot.Top, _plot.Bottom);
            _nowText.Text = L10n.Format("Now0Degrees", degrees);
            var size = Measured(_nowText);
            // Left of its line, where the curve is lower; right of it when there is no room.
            Place(_nowText, x - 10 - size.Width >= _plot.Left ? x - 10 - size.Width : x + 10, _plot.Top + 8);
        }

        private async void Read()
        {
            if (_reading) return;
            _reading = true;
            try
            {
                _degreesNow = await Task.Run(_temperature);
                if (!IsLoaded) return;
                DrawNow();
                Updated?.Invoke();
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Settings] fan curve: temperature not read: {ex.Message}");
            }
            finally { _reading = false; }
        }
    }
}
