using Windows.System;

namespace Scarlett.Services
{
    internal static class PadKeyboard
    {
        internal static PadButton? ButtonFor(VirtualKey key) => key switch
        {
            VirtualKey.Left => PadButton.Left,
            VirtualKey.Right => PadButton.Right,
            VirtualKey.Up => PadButton.Up,
            VirtualKey.Down => PadButton.Down,
            VirtualKey.Enter or VirtualKey.Space => PadButton.A,
            VirtualKey.Escape or VirtualKey.Back => PadButton.B,
            VirtualKey.X => PadButton.X,
            VirtualKey.Y => PadButton.Y,
            VirtualKey.Q => PadButton.LB,
            VirtualKey.E => PadButton.RB,
            VirtualKey.PageUp => PadButton.LT,
            VirtualKey.PageDown => PadButton.RT,
            VirtualKey.M or VirtualKey.Application => PadButton.Menu,
            VirtualKey.V => PadButton.View,
            _ => null,
        };

        /// <summary>
        /// A key that also types a character and whose button can open a text box (Y for search, Space as A on "Type with
        /// the keyboard"). Its press has to wait until its character has gone by, or the box starts with it ("y").
        /// </summary>
        internal static bool TypesIntoWhatItOpens(VirtualKey key) => key is VirtualKey.Y or VirtualKey.Space;
    }
}
