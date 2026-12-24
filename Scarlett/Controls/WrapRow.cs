using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using Windows.Foundation;

namespace Scarlett.Controls
{
    /// <summary>Its children side by side, each as wide as it wants, going on in another line where one is full.</summary>
    public sealed partial class WrapRow : Panel
    {
        public double Spacing { get; set; } = 8;

        protected override Size MeasureOverride(Size room)
        {
            foreach (var child in Children) child.Measure(new Size(room.Width, double.PositiveInfinity));
            return Lay(room.Width, null);
        }

        protected override Size ArrangeOverride(Size size)
        {
            Lay(size.Width, (child, place) => child.Arrange(place));
            return size;
        }

        private Size Lay(double width, Action<UIElement, Rect>? place)
        {
            double x = 0, y = 0, line = 0, widest = 0;
            foreach (var child in Children)
            {
                var wants = child.DesiredSize;
                if (wants.Width == 0) { place?.Invoke(child, new Rect(0, 0, 0, 0)); continue; }
                if (x > 0 && x + wants.Width > width) { x = 0; y += line + Spacing; line = 0; }
                place?.Invoke(child, new Rect(x, y, Math.Min(wants.Width, width), wants.Height));
                widest = Math.Max(widest, x + wants.Width);
                line = Math.Max(line, wants.Height);
                x += wants.Width + Spacing;
            }
            return new Size(Math.Min(widest, width), y + line);
        }
    }
}
