using System;
using System.Collections.Generic;

namespace Scarlett.Surfaces
{
    /// <summary>One of the menu's sliders: the screen's brightness or the volume.</summary>
    internal enum LevelSlider { Brightness, Volume }

    /// <summary>
    /// The brightness and volume sliders down the left of Quick access and of the in-game menu: which show, which one is
    /// lit (the right stick changes that one) and whether the cursor is on them. Free of XAML, so it is tested;
    /// GameMenuSurface.Levels draws it and sends the values.
    /// </summary>
    internal sealed class LevelSliders
    {
        private IReadOnlyList<LevelSlider> _shown;

        /// <summary><paramref name="shown"/> until the menu's state says otherwise (<see cref="Show"/>), the first of them lit.</summary>
        public LevelSliders(IReadOnlyList<LevelSlider> shown)
        {
            _shown = shown;
            Lit = shown[0];
        }

        /// <summary>The sliders that show, left to right.</summary>
        public IReadOnlyList<LevelSlider> Shown => _shown;

        /// <summary>The slider the right stick changes, and the cursor's while it is on the sliders.</summary>
        public LevelSlider Lit { get; private set; }

        /// <summary>The cursor is on the sliders (the D-pad went there); the menu's own cursor waits where it was.</summary>
        public bool Focused { get; private set; }

        /// <summary>
        /// Brightness and Volume, or Volume alone: on a living-room PC, whose screen has no brightness to set, and while
        /// <paramref name="brightness"/> says the screen reports none.
        /// </summary>
        public static IReadOnlyList<LevelSlider> For(bool livingRoom, bool brightness) =>
            livingRoom || !brightness ? new[] { LevelSlider.Volume } : new[] { LevelSlider.Brightness, LevelSlider.Volume };

        /// <summary>Show these. Brightness is lit when it comes, Volume when it alone is left. False when nothing changed.</summary>
        public bool Show(IReadOnlyList<LevelSlider> sliders)
        {
            bool same = sliders.Count == _shown.Count;
            for (int i = 0; same && i < sliders.Count; i++) same = sliders[i] == _shown[i];
            if (same) return false;
            _shown = sliders;
            Lit = sliders[0];
            return true;
        }

        /// <summary>The cursor comes to the sliders from the menu's left-hand column: onto the nearest, the last of them.</summary>
        public void Enter()
        {
            Focused = true;
            Lit = _shown[^1];
        }

        /// <summary>The cursor is back in the menu.</summary>
        public void Leave() => Focused = false;

        /// <summary>The slider that many places to the right is lit (negative: to the left). False at the last one that way.</summary>
        public bool Move(int dir)
        {
            int to = IndexOf(Lit) + Math.Sign(dir);
            if (dir == 0 || to < 0 || to >= _shown.Count) return false;
            Lit = _shown[to];
            return true;
        }

        /// <summary>This one is lit (it was touched).</summary>
        public void Light(LevelSlider slider)
        {
            if (IndexOf(slider) >= 0) Lit = slider;
        }

        private int IndexOf(LevelSlider slider)
        {
            for (int i = 0; i < _shown.Count; i++)
                if (_shown[i] == slider) return i;
            return -1;
        }

        /// <summary>
        /// The level (0–100) a finger <paramref name="y"/> down a track <paramref name="height"/> tall points at. The fill
        /// is never shorter than the track is <paramref name="width"/> wide (<see cref="FillHeight"/>), so 0 and 100 sit
        /// half that in from the ends.
        /// </summary>
        public static int LevelAt(double y, double height, double width)
        {
            double room = height - width;
            if (!(room > 0)) return 0;
            return (int)Math.Round(Math.Clamp((height - width / 2 - y) / room, 0, 1) * 100);
        }

        /// <summary>How tall the fill is for a level: a dot as wide as the track at 0, the whole track at 100.</summary>
        public static double FillHeight(double level, double height, double width) =>
            Math.Min(height, width) + Math.Clamp(level, 0, 100) / 100 * Math.Max(0, height - width);
    }
}
