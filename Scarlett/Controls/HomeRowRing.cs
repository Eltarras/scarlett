using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;
using Windows.Foundation;
using Windows.UI;

namespace Scarlett.Controls
{
    /// <summary>
    /// The Home row's focus ring, drawn by the compositor so it can follow the growing tile without a layout pass: the
    /// line a Border of the same thickness and corner radius would draw, inside the bounds it is given.
    /// </summary>
    internal sealed class HomeRowRing
    {
        private readonly HomeRowMotion _motion;
        private readonly ShapeVisual _visual;
        private readonly CompositionRoundedRectangleGeometry _outline;
        private readonly CompositionSpriteShape _line;
        private readonly CompositionColorBrush _brush;
        private float _thickness = 1, _radius;
        // The drawing area reaches past the ring: an edge of the line on the area's own edge would be smoothed twice and come out thin.
        private const float Margin = 2;
        private Vector2 _size = new(-1);

        internal HomeRowRing(FrameworkElement host)
        {
            _motion = new HomeRowMotion(host);
            var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
            _outline = compositor.CreateRoundedRectangleGeometry();
            _brush = compositor.CreateColorBrush();
            _line = compositor.CreateSpriteShape(_outline);
            _line.StrokeBrush = _brush;
            _visual = compositor.CreateShapeVisual();
            _visual.Offset = new Vector3(-Margin, -Margin, 0);
            _visual.Shapes.Add(_line);
            ElementCompositionPreview.SetElementChildVisual(host, _visual);
        }

        /// <summary>The ring's colour, the line's thickness and the radius of its outer corners.</summary>
        internal void Look(Color color, double thickness, double radius)
        {
            if (_brush.Color != color) _brush.Color = color;
            if (_thickness == (float)thickness && _radius == (float)radius) return;
            _thickness = (float)thickness;
            _radius = (float)radius;
            _line.StrokeThickness = _thickness;
            Shape();
        }

        internal void Place(Rect bounds)
        {
            _motion.Move(bounds.X, bounds.Y);
            var size = new Vector2((float)bounds.Width, (float)bounds.Height);
            if (size == _size) return;
            _size = size;
            _visual.Size = size + new Vector2(Margin * 2);
            Shape();
        }

        // The line runs along the middle of the border, so its outer edge is the bounds and its outer corners have the radius.
        private void Shape()
        {
            float half = _thickness / 2;
            _outline.Offset = new Vector2(Margin + half);
            _outline.Size = new Vector2(System.MathF.Max(0, _size.X - _thickness), System.MathF.Max(0, _size.Y - _thickness));
            _outline.CornerRadius = new Vector2(System.MathF.Max(0, _radius - half));
        }
    }
}
