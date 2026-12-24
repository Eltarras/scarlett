using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;
using Windows.Foundation;
using Windows.UI;

namespace Scarlett.Controls
{
    /// <summary>
    /// The Home row's focus ring, drawn and moved by the compositor so it can follow the growing tile without a layout
    /// pass: the line a Border of the same thickness and corner radius would draw, inside the bounds it is given.
    /// </summary>
    internal sealed class HomeRowRing
    {
        // The drawing area reaches past the ring: an edge of the line on the area's own edge would be smoothed twice and come out thin.
        private const float Margin = 2;
        // Its size on whole screen pixels, as XAML's layout rounded the ring it drew; its position is free, as it was.
        private const string Width = "(Floor(ring.rect.Z * ring.scale + 0.5) / ring.scale)";
        private const string Height = "(Floor(ring.rect.W * ring.scale + 0.5) / ring.scale)";

        private readonly CompositionPropertySet _ring;
        private readonly CompositionRoundedRectangleGeometry _outline;
        private readonly CompositionSpriteShape _line;
        private readonly CompositionColorBrush _brush;
        private float _thickness = float.NaN, _radius = float.NaN, _scale = float.NaN;
        // How far a finger has dragged the row since the ring was last put somewhere outright (see Carry).
        private double _carry;

        internal HomeRowRing(FrameworkElement host)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(host, true);
            var element = ElementCompositionPreview.GetElementVisual(host);
            var compositor = element.Compositor;
            _ring = compositor.CreatePropertySet();
            // Where the ring is: x, y, width, height. One value, so a move is one animation to start.
            _ring.InsertVector4("rect", Vector4.Zero);
            _ring.InsertScalar("line", 1);
            _ring.InsertScalar("scale", 1);
            _ring.InsertScalar("carry", 0);

            _outline = compositor.CreateRoundedRectangleGeometry();
            _brush = compositor.CreateColorBrush();
            _line = compositor.CreateSpriteShape(_outline);
            _line.StrokeBrush = _brush;
            var visual = compositor.CreateShapeVisual();
            visual.Offset = new Vector3(-Margin, -Margin, 0);
            visual.Shapes.Add(_line);
            ElementCompositionPreview.SetElementChildVisual(host, visual);

            ExpressionAnimation Expression(string text)
            {
                var expression = compositor.CreateExpressionAnimation(text);
                expression.SetReferenceParameter("ring", _ring);
                return expression;
            }
            string area = (Margin * 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
            element.StartAnimation("Translation", Expression("Vector3(ring.rect.X - ring.carry, ring.rect.Y, 0)"));
            visual.StartAnimation("Size", Expression("Vector2(" + Width + " + " + area + ", " + Height + " + " + area + ")"));
            // The line runs along the middle of the border, so its outer edge is the bounds and its outer corners have the radius.
            _outline.StartAnimation("Size", Expression("Vector2(Max(0, " + Width + " - ring.line), Max(0, " + Height + " - ring.line))"));
        }

        /// <summary>Whether the ring has been put anywhere yet: until it has, there is nowhere to glide from.</summary>
        internal bool Placed { get; private set; }

        /// <summary>The ring's colour, the line's thickness and the radius of its outer corners.</summary>
        internal void Look(Color color, double thickness, double radius)
        {
            if (_brush.Color != color) _brush.Color = color;
            if (_thickness == (float)thickness && _radius == (float)radius) return;
            _thickness = (float)thickness;
            _radius = (float)radius;
            float half = _thickness / 2;
            _line.StrokeThickness = _thickness;
            _outline.Offset = new Vector2(Margin + half);
            _outline.CornerRadius = new Vector2(System.MathF.Max(0, _radius - half));
            _ring.InsertScalar("line", _thickness);
        }

        /// <summary>Screen pixels per effective pixel.</summary>
        internal void Scale(double scale)
        {
            if (_scale == (float)scale) return;
            _ring.InsertScalar("scale", _scale = (float)scale);
        }

        /// <summary>Puts the ring there at once.</summary>
        internal void Jump(Rect to)
        {
            _ring.StopAnimation("rect");
            if (_carry != 0) _ring.InsertScalar("carry", (float)(_carry = 0));
            _ring.InsertVector4("rect", Whole(to));
            Placed = true;
        }

        /// <summary>
        /// Moves the ring left by this much at once, with the row a finger is dragging, on top of wherever it is and
        /// whatever glide it is in the middle of. A glide restarted on every move of the finger never caught up: the
        /// ring trailed the tile it belongs to for as long as the row kept moving.
        /// </summary>
        internal void Carry(double by)
        {
            if (by == 0) return;
            _ring.InsertScalar("carry", (float)(_carry += by));
        }

        /// <summary>
        /// Glides to where the focused tile will rest, from wherever the ring is now, along <paramref name="follow"/>
        /// (<see cref="HomeRowMotion.Follow"/>). <paramref name="tile"/> is how far the tile still has to go to get
        /// there (x, y, width, height); <paramref name="scroll"/> is how far the scroll still has to carry it.
        /// </summary>
        internal void Glide(Vector4KeyFrameAnimation follow, Rect to, Vector4 tile, double scroll)
        {
            follow.SetVector4Parameter("to", Whole(to));
            follow.SetVector4Parameter("tile", tile);
            follow.SetVector4Parameter("scroll", new Vector4((float)scroll, 0, 0, 0));
            _ring.StartAnimation("rect", follow);
            Placed = true;
        }

        // The ring is drawn "carry" to the left of its rectangle, so a place on screen is that much further right in it.
        private Vector4 Whole(Rect rect) => new((float)(rect.X + _carry), (float)rect.Y, (float)rect.Width, (float)rect.Height);
    }
}
