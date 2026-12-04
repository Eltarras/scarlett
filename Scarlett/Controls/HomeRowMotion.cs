using Microsoft.UI.Xaml;
using System.Numerics;
using Windows.Foundation;

namespace Scarlett.Controls
{
    /// <summary>Updates the tile's size only when it changes so XAML keeps its artwork cropped to the live bounds.</summary>
    internal sealed class HomeRowMotion(FrameworkElement element)
    {
        private Vector3 _position;
        private float _width, _height;

        internal void Place(Rect bounds)
        {
            var position = new Vector3((float)bounds.X, (float)bounds.Y, 0);
            if (_position != position) element.Translation = _position = position;
            if (_width != (float)bounds.Width) element.Width = _width = (float)bounds.Width;
            if (_height != (float)bounds.Height) element.Height = _height = (float)bounds.Height;
        }
    }
}
