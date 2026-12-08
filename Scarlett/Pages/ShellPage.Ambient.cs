using Microsoft.UI.Xaml;
using Scarlett.Surfaces;
using Scarlett.Theming;

namespace Scarlett.Pages
{
    // The blurred wash of the focused game's art behind the screens of shelves (Game Pass and the Store).
    public sealed partial class ShellPage
    {
        private void InitAmbient() => AmbientBackdrop.OpacityTransition = new ScalarTransition { Duration = Motion.Slow };

        private void UpdateAmbient()
        {
            var shelves = SurfaceOf(_tab) as IShelfSurface;
            double opacity = shelves != null ? 1 : 0;
            if (AmbientBackdrop.Opacity != opacity) AmbientBackdrop.Opacity = opacity;
            if (shelves != null) AmbientBackdrop.Show(shelves.AmbientArt);
        }
    }
}
