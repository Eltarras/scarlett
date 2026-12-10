using System;

namespace Scarlett.Services
{
    /// <summary>
    /// Whose button faces Scarlett's prompts draw. True while a PlayStation pad is connected: the
    /// screens then show the pad's own faces — ✕ ○ □ △, the Create and Options symbols, L1 and R1
    /// where Xbox says A B X Y, View and Menu, LB and RB (DualSenseInput raises <see cref="Changed"/>
    /// as pads come and go; screens rebuild their prompts as they are shown, and the shell's own
    /// keycaps refresh on the event). False for the Xbox faces every other pad gets.
    /// </summary>
    public static class PadFace
    {
        private static volatile bool _playStation;

        /// <summary>True while a PlayStation pad is connected.</summary>
        public static bool PlayStation => _playStation;

        /// <summary>Raised when <see cref="PlayStation"/> flips, from whichever thread noticed the pad.</summary>
        public static event Action? Changed;

        /// <summary>The PlayStation spelling of a prompt's button where the label is text: L1 and R1
        /// stand where the Xbox prompts say LB and RB, L2 and R2 where they say LT and RT. Anything
        /// else passes through untouched — the face buttons are drawn, not spelled, and the marks
        /// both pads share (the D-pad's arrows, the sticks) read the same on either.</summary>
        public static string RemapText(string key) => key switch
        {
            "LB" => "L1",
            "RB" => "R1",
            "LT" => "L2",
            "RT" => "R2",
            "LB / RB" => "L1 / R1",
            "LT / RT" => "L2 / R2",
            _ => key,
        };

        internal static void Set(bool playStation)
        {
            if (_playStation == playStation) return;
            _playStation = playStation;
            Changed?.Invoke();
        }
    }
}
