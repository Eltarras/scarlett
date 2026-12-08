using Microsoft.UI.Xaml;
using Scarlett.Theming;
using System;

namespace Scarlett.Pages
{
    // The blurred wash of the focused game's art behind the Game Pass and Store tabs.
    public sealed partial class ShellPage
    {
        private void InitAmbient()
        {
            AmbientBackdrop.OpacityTransition = new ScalarTransition { Duration = Motion.Slow };
            GpShelves.CurrentArtChanged += UpdateAmbient;
            StoreShelves.CurrentArtChanged += UpdateAmbient;
        }

        private void UpdateAmbient()
        {
            bool on = _tab is Tab.GamePass or Tab.Store;
            double opacity = on ? 1 : 0;
            if (AmbientBackdrop.Opacity != opacity) AmbientBackdrop.Opacity = opacity;
            if (on) AmbientBackdrop.Show(_tab == Tab.GamePass ? GpShelves.CurrentArtPath : StoreShelves.CurrentArtPath);
        }
    }
}
