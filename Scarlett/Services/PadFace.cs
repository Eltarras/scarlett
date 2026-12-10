using System;

namespace Scarlett.Services
{
    /// <summary>
    /// Whose button faces Scarlett's prompts draw. The faces follow the pad last touched — a button
    /// or trigger down, never a drifting stick — and, until one is touched, the PlayStation face
    /// while a PlayStation pad is connected (DualSenseInput raises <see cref="Changed"/> as the face
    /// flips; screens rebuild their prompts as they are shown, and the shell's own keycaps refresh
    /// on the event). False for the Xbox faces every other pad gets.
    /// </summary>
    public static class PadFace
    {
        private static volatile bool _playStation;
        // The kind of pad last touched, null until one is: the faces follow it from then on.
        private static bool? _lastUsed;

        /// <summary>True while the prompts draw the PlayStation pad's faces.</summary>
        public static bool PlayStation => _playStation;

        /// <summary>Raised when <see cref="PlayStation"/> flips, from whichever thread noticed the change.</summary>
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

        /// <summary>
        /// A pad showed a button or trigger down: the faces become that pad's, whichever kind it is.
        /// Sticks are left out on purpose — a pad at rest can drift, and drift must not take the
        /// faces from the pad being used.
        /// </summary>
        internal static void Used(bool playStation)
        {
            _lastUsed = playStation;
            Apply(playStation);
        }

        /// <summary>
        /// A pad arrived or left. Until one is touched the faces are the connected pad's, as they
        /// always were; once a PlayStation pad has been touched its faces last while one stays
        /// connected; once an Xbox pad has been touched its faces last until a PlayStation pad is
        /// touched too — which of the two unplugged beside it the listener cannot say, so the first
        /// touch of the other one settles it.
        /// </summary>
        internal static void Set(bool playStationConnected)
        {
            Apply(_lastUsed switch
            {
                true => playStationConnected, // touched last: its faces while one stays connected, the other's once it leaves
                false => false,               // touched last: its faces stay until a PlayStation pad is touched
                null => playStationConnected, // nothing touched yet: the connected pad's, as before
            });
        }

        private static void Apply(bool playStation)
        {
            if (_playStation == playStation) return;
            _playStation = playStation;
            Changed?.Invoke();
        }

        /// <summary>Forgets which pad was last touched and which faces are drawn: the test suite's starting state.</summary>
        internal static void Reset()
        {
            _lastUsed = null;
            _playStation = false;
        }
    }
}