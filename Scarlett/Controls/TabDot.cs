using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Scarlett.Theming;
using System;
using System.Numerics;
using Windows.Foundation;

namespace Scarlett.Controls
{
    /// <summary>
    /// The dot under the current tab's icon, as the in-game menu and the menu over Home have it. On a tab change its
    /// leading edge sets off first and the trailing edge follows a moment later, so the dot draws out into a short line
    /// on the way and closes back up. Both edges are compositor animations and the dot a composition shape, so it moves
    /// at the display's rate whatever the UI thread is doing, such as showing the next tab.
    /// </summary>
    internal sealed class TabDot
    {
        internal const float Size = 6;
        private static TimeSpan Lead => Motion.Scaled(260);        // the leading edge's move
        private static TimeSpan TrailDelay => Motion.Scaled(55);
        private static TimeSpan Trail => Motion.Scaled(300);       // the trailing edge's move

        private readonly Canvas _host;
        private readonly CompositionPropertySet _edges;
        private FrameworkElement? _at;
        private float _center;

        /// <summary>Draws the dot in <paramref name="host"/>, a canvas as wide as the tabs and <see cref="Size"/> high.</summary>
        internal TabDot(Canvas host)
        {
            _host = host;
            var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
            var shape = compositor.CreateRoundedRectangleGeometry();
            shape.CornerRadius = new Vector2((float)Shape.Pill(Size));
            var sprite = compositor.CreateSpriteShape(shape);
            sprite.FillBrush = compositor.CreateColorBrush(Palette.Text);
            var visual = compositor.CreateShapeVisual();
            visual.RelativeSizeAdjustment = Vector2.One;
            visual.Shapes.Add(sprite);
            _edges = compositor.CreatePropertySet();
            // Far out of sight until the tabs have a size and Move places it.
            _edges.InsertScalar("L", -10000);
            _edges.InsertScalar("R", -10000 + Size);
            var offset = compositor.CreateExpressionAnimation("Vector2(e.L, 0)");
            offset.SetReferenceParameter("e", _edges);
            shape.StartAnimation("Offset", offset);
            var size = compositor.CreateExpressionAnimation("Vector2(Max(e.R - e.L, n), n)");
            size.SetReferenceParameter("e", _edges);
            size.SetScalarParameter("n", Size);
            shape.StartAnimation("Size", size);
            ElementCompositionPreview.SetElementChildVisual(host, visual);
        }

        /// <summary>
        /// Puts the dot under the middle of <paramref name="tab"/>: drawn out into a line on the way when
        /// <paramref name="animate"/> and it was under another tab, straight there otherwise (the first time, or after
        /// the tabs were laid out anew).
        /// </summary>
        internal void Move(FrameworkElement tab, bool animate)
        {
            if (tab.ActualWidth <= 0) return;
            Point mid;
            try { mid = tab.TransformToVisual(_host).TransformPoint(new Point(tab.ActualWidth / 2, 0)); }
            catch (ArgumentException) { return; } // not in the same tree (yet)
            float center = (float)mid.X, left = center - Size / 2, right = center + Size / 2;
            bool slide = animate && _at != null && !ReferenceEquals(_at, tab);
            _at = tab;
            // A move under way stops where it is (StopAnimation keeps the current value) and the next starts from there.
            _edges.StopAnimation("L");
            _edges.StopAnimation("R");
            if (!slide)
            {
                _edges.InsertScalar("L", left);
                _edges.InsertScalar("R", right);
                _center = center;
                return;
            }
            bool toRight = center > _center;
            _center = center;
            var compositor = _edges.Compositor;
            var lead = compositor.CreateScalarKeyFrameAnimation();
            lead.InsertKeyFrame(1, toRight ? right : left, compositor.CreateCubicBezierEasingFunction(new(0.3f, 0f), new(0.1f, 1f)));
            lead.Duration = Lead;
            var trail = compositor.CreateScalarKeyFrameAnimation();
            trail.InsertKeyFrame(1, toRight ? left : right, compositor.CreateCubicBezierEasingFunction(new(0.45f, 0f), new(0.15f, 1f)));
            trail.Duration = Trail;
            trail.DelayTime = TrailDelay;
            _edges.StartAnimation(toRight ? "R" : "L", lead);
            _edges.StartAnimation(toRight ? "L" : "R", trail);
        }
    }
}
