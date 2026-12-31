using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Hosting;
using Scarlett.Services;
using Scarlett.Theming;
using System;
using System.Numerics;

namespace Scarlett.Controls
{
    /// <summary>
    /// Draws what <see cref="LoadingBar"/> says on the loading screen's bar. Reported progress is the bar's own value, as
    /// anywhere else. The time and the moving line are one rectangle over its track that the compositor moves: the UI
    /// thread only says where to at each look, and nothing is laid out or drawn anew in between.
    /// </summary>
    internal sealed class LoadingBarMotion
    {
        private const string Place = "RelativeOffsetAdjustment.X";
        /// <summary>The line's part of the bar, and how long it takes from one end to the other.</summary>
        private const float LineLength = 0.22f;
        private const double LineMs = 3000;
        /// <summary>
        /// The moves are taken in steps, so many a second: between two of them the compositor has nothing to draw while the
        /// game loads. At the display's own rate the line took about a tenth of a core (measured in a virtual machine at
        /// 60 Hz), in steps a fifth of that. The filling bar is slow enough for few of them.
        /// </summary>
        private const int LineSteps = 30, FillSteps = 10;

        private readonly ProgressBar _bar;
        private ContainerVisual? _frame;
        private SpriteVisual? _fill;
        private CompositionColorBrush? _colour;
        private RectangleClip? _clip;
        private ScalarKeyFrameAnimation? _ahead, _across;
        private CompositionEasingFunction? _aheadSteps;
        private LoadingBarShows? _moving;
        /// <summary>Where the filling bar is on its way to.</summary>
        private double? _target;
        private bool _broken;

        public LoadingBarMotion(ProgressBar bar)
        {
            _bar = bar;
            _bar.SizeChanged += (_, _) => Fit();
        }

        /// <summary>Without motion there is no line, and an empty track would say that nothing is done.</summary>
        public static bool Shows(LoadingBarLook look) => look.Shows != LoadingBarShows.Line || Motion.Scale > 0;

        /// <summary>The bar as it is at this look, going on to where it will be at the next. A game starts without it, too.</summary>
        public void Show(LoadingBarLook look)
        {
            if (_broken) return;
            try { Draw(look); }
            catch (Exception ex)
            {
                _broken = true;
                DebugLogger.Log($"[Launch] the bar can't be drawn: {ex.Message}");
            }
        }

        private void Draw(LoadingBarLook look)
        {
            bool reported = look.Shows == LoadingBarShows.Progress;
            _bar.Value = reported ? look.At : 0;
            if (reported) { Stop(); return; }
            // The words above say what goes on. How full the time makes the bar isn't read out as a percentage.
            AutomationProperties.SetAccessibilityView(_bar, AccessibilityView.Raw);
            Build();
            _colour!.Color = (_bar.Foreground as SolidColorBrush)?.Color ?? Palette.OverlayLight;
            if (look.Shows == LoadingBarShows.Time) Fill(look);
            else MoveLine(look);
        }

        /// <summary>Nothing moves any more: the loading screen can't be seen, or is over.</summary>
        public void Stop()
        {
            AutomationProperties.SetAccessibilityView(_bar, AccessibilityView.Content);
            if (_fill == null || _moving == null || _broken) return;
            _fill.StopAnimation(Place);
            _fill.IsVisible = false;
            _moving = null;
        }

        private void Fill(LoadingBarLook look)
        {
            var fill = _fill!;
            // The first look since it was last seen: straight to where it is. From then on it only goes on from there.
            bool on = _moving == LoadingBarShows.Time;
            _moving = LoadingBarShows.Time;
            if (!on || Motion.Scale <= 0)
            {
                fill.StopAnimation(Place);
                fill.RelativeSizeAdjustment = Vector2.One;
                At((float)look.At - 1);
                fill.IsVisible = true;
                _target = null;
            }
            if (Motion.Scale <= 0) return;
            if (look.Still) { fill.StopAnimation(Place); _target = null; return; }
            // The end, where a long start waits: the last move finishes there, and no other is needed.
            if (_target == look.Next) return;
            _target = look.Next;
            var ahead = _ahead ??= fill.Compositor.CreateScalarKeyFrameAnimation();
            ahead.InsertKeyFrame(1, (float)look.Next - 1, _aheadSteps ??= Steps(fill.Compositor, LoadingBar.Ahead, FillSteps));
            ahead.Duration = LoadingBar.Ahead; // the time itself, so no theme's motionScale changes it
            fill.StartAnimation(Place, ahead);
        }

        private void MoveLine(LoadingBarLook look)
        {
            var fill = _fill!;
            if (look.Still || Motion.Scale <= 0) { Stop(); return; }
            if (_moving == LoadingBarShows.Line) return;
            _moving = LoadingBarShows.Line;
            fill.StopAnimation(Place);
            fill.RelativeSizeAdjustment = new Vector2(LineLength, 1);
            At(-LineLength);
            if (_across == null)
            {
                _across = fill.Compositor.CreateScalarKeyFrameAnimation();
                _across.InsertKeyFrame(0, -LineLength);
                _across.Duration = Motion.Scaled(LineMs);
                _across.InsertKeyFrame(1, 1, Steps(fill.Compositor, _across.Duration, LineSteps));
                _across.IterationBehavior = AnimationIterationBehavior.Forever;
            }
            fill.StartAnimation(Place, _across);
            fill.IsVisible = true;
        }

        private static CompositionEasingFunction Steps(Compositor compositor, TimeSpan time, int perSecond) =>
            compositor.CreateStepEasingFunction(Math.Max(1, (int)Math.Round(time.TotalSeconds * perSecond)));

        private void At(float x) => _fill!.RelativeOffsetAdjustment = new Vector3(x, 0, 0);

        private void Build()
        {
            if (_frame != null) return;
            var compositor = CompositionTarget.GetCompositorForCurrentThread();
            _frame = compositor.CreateContainerVisual();
            _frame.Clip = _clip = compositor.CreateRectangleClip();
            _fill = compositor.CreateSpriteVisual();
            _fill.Brush = _colour = compositor.CreateColorBrush();
            _fill.IsVisible = false;
            _frame.Children.InsertAtTop(_fill);
            Fit();
            ElementCompositionPreview.SetElementChildVisual(_bar, _frame);
        }

        /// <summary>
        /// Where the bar draws its own value: over its whole length, as thick as its least height, in the middle of the height
        /// it is given. With its corners.
        /// </summary>
        private void Fit()
        {
            if (_frame == null) return;
            double thick = _bar.MinHeight > 0 ? Math.Min(_bar.MinHeight, _bar.ActualHeight) : _bar.ActualHeight;
            var size = new Vector2((float)_bar.ActualWidth, (float)thick);
            _frame.Size = size;
            _frame.Offset = new Vector3(0, (float)(_bar.ActualHeight - thick) / 2, 0);
            _clip!.Right = size.X;
            _clip.Bottom = size.Y;
            _clip.TopLeftRadius = _clip.TopRightRadius = _clip.BottomLeftRadius = _clip.BottomRightRadius = new Vector2((float)_bar.CornerRadius.TopLeft);
        }
    }
}
