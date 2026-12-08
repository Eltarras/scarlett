using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;
using Windows.Foundation;

namespace Scarlett.Controls
{
    /// <summary>
    /// Moves a part of the Home row (a tile, the ring, a label, the row itself) through the compositor, so a frame of
    /// the row's motion asks XAML for nothing: any property XAML has to carry over costs a pass over the page that frame.
    /// A tile XAML lays out (a cartridge, the library tile) is still sized by XAML, only when its size changes, so its
    /// drawing stays fitted to the live bounds.
    /// </summary>
    internal sealed class HomeRowMotion
    {
        private readonly FrameworkElement _element;
        private readonly CompositionPropertySet _properties;
        private Vector3 _position = new(float.NaN);
        private float _width = float.NaN, _height = float.NaN;

        internal HomeRowMotion(FrameworkElement element)
        {
            _element = element;
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            _properties = ElementCompositionPreview.GetElementVisual(element).Properties;
            _properties.InsertVector3("Translation", Vector3.Zero);
        }

        internal void Move(double x, double y)
        {
            var position = new Vector3((float)x, (float)y, 0);
            if (_position == position) return;
            _properties.InsertVector3("Translation", _position = position);
        }

        internal void Place(Rect bounds)
        {
            Move(bounds.X, bounds.Y);
            if (_width != (float)bounds.Width) _element.Width = _width = (float)bounds.Width;
            if (_height != (float)bounds.Height) _element.Height = _height = (float)bounds.Height;
        }
    }
}
