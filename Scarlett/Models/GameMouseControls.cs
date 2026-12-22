using System.Collections.Generic;

namespace Scarlett.Models
{
    /// <summary>
    /// Mouse controls in one library game: the starting layout and what was changed from it. A game without an entry
    /// uses the "Same as desktop" layout, so games that had desktop controls on before layouts existed stay as they were.
    /// Replaced, never changed in place (the output thread reads what is made from it): change a <see cref="Copy"/>.
    /// </summary>
    public sealed class GameMouseControls
    {
        /// <summary>A Services.MouseControls.MouseLayouts id. Unknown (from a later version) = "Same as desktop".</summary>
        public string Layout { get; set; } = "desktop";
        /// <summary>Buttons changed from the layout. A button without an entry does what the layout says.</summary>
        public Dictionary<GamepadInputId, DesktopFunction> Map { get; set; } = new();
        /// <summary>The sticks' modes where changed; null = the layout's.</summary>
        public string? LeftStick { get; set; }
        public string? RightStick { get; set; }
        /// <summary>Pointer and scroll speed in percent where changed; null = the desktop controls' own.</summary>
        public int? PointerSpeed { get; set; }
        public int? ScrollSpeed { get; set; }
        /// <summary>Stick aim: how far from the centre the pointer goes, in percent of half the window's shorter side.</summary>
        public int AimReach { get; set; } = 65;
        /// <summary>Stick aim: how far the centre is moved from the window's middle, in percent of its width (right positive) and height (down positive).</summary>
        public int AimCenterX { get; set; }
        public int AimCenterY { get; set; }
        /// <summary>Stick aim: the pointer goes back to the centre when the stick is let go (otherwise it stays).</summary>
        public bool AimReturns { get; set; }

        public GameMouseControls Copy()
        {
            var copy = new GameMouseControls
            {
                Layout = Layout, LeftStick = LeftStick, RightStick = RightStick, PointerSpeed = PointerSpeed, ScrollSpeed = ScrollSpeed,
                AimReach = AimReach, AimCenterX = AimCenterX, AimCenterY = AimCenterY, AimReturns = AimReturns,
            };
            if (Map != null)
                foreach (var (id, function) in Map)
                    if (function != null) copy.Map[id] = function.Copy();
            return copy;
        }
    }
}
