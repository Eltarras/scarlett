using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Models;
using Scarlett.Services;
using System;
using Windows.Foundation;

namespace Scarlett.Controls
{
    /// <summary>
    /// The root of each Scarlett window. It lays its content out in a space smaller or larger than the window and
    /// draws it scaled to fill the window exactly (see <see cref="InterfaceScale"/>), so every screen inside works
    /// in the same units whatever the display.
    /// </summary>
    public sealed class InterfaceScaleHost : Panel
    {
        private readonly ScaleTransform _transform = new();

        public InterfaceScaleHost()
        {
            Loaded += (_, _) => SettingsStore.Changed += OnSettingsChanged;
            Unloaded += (_, _) => SettingsStore.Changed -= OnSettingsChanged;
        }

        // The device profile or the Interface size may have changed.
        private void OnSettingsChanged() => DispatcherQueue.TryEnqueue(InvalidateMeasure);

        private static double ScaleFor(Size window) =>
            InterfaceScale.For(window.Width, window.Height, DeviceProfile.IsLivingRoom, SettingsStore.Data.InterfaceSize);

        protected override Size MeasureOverride(Size availableSize)
        {
            double scale = ScaleFor(availableSize);
            var inner = new Size(availableSize.Width / scale, availableSize.Height / scale);
            foreach (var child in Children) child.Measure(inner);
            return double.IsInfinity(availableSize.Width) || double.IsInfinity(availableSize.Height) ? new Size(0, 0) : availableSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double scale = ScaleFor(finalSize);
            _transform.ScaleX = _transform.ScaleY = scale;
            var inner = new Rect(0, 0, finalSize.Width / scale, finalSize.Height / scale);
            foreach (var child in Children)
            {
                if (!ReferenceEquals(child.RenderTransform, _transform)) child.RenderTransform = _transform;
                child.Arrange(inner);
            }
            return finalSize;
        }
    }
}
