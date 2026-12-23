namespace Scarlett.Services
{
    /// <summary>
    /// What a log needs to say why the controller doesn't move on Windows' touch keyboard while something is typed in
    /// Scarlett: who had the screen, whether Scarlett held Windows' controller keys back, what desktop controls decided,
    /// and whether presses reached Scarlett at all. Windows takes the controller for its keyboard, so none reaching
    /// Scarlett is how it should be, and without this a log looks the same whether the keyboard moves or not. Free of
    /// Windows calls, so the tests can check it.
    /// </summary>
    internal sealed class TypingWatch
    {
        /// <summary>One look. <paramref name="Read"/> and <paramref name="Reported"/>: a button, trigger or stick is pressed as
        /// Windows.Gaming.Input reads it, and by the controller's own reports.</summary>
        internal readonly record struct Look(bool KeyboardUp, string Front, string Mute, string Desktop, bool Read, bool Reported);

        /// <summary>Changes logged for one typing at most.</summary>
        internal const int MaxLines = 8;

        private (bool Up, string Front, string Mute, string Desktop)? _before;
        private bool _read, _reported;
        private long _upSince;
        private int _lines;

        /// <summary>Presses that began while the keyboard was up.</summary>
        internal int Reads { get; private set; }
        internal int Reports { get; private set; }
        internal long UpMs { get; private set; }

        /// <summary>Takes a look; the line to log when something other than the presses changed, else null.</summary>
        internal string? Step(Look look, long now)
        {
            bool wasUp = _before is { Up: true };
            if (wasUp)
            {
                UpMs += now - _upSince;
                if (look.Read && !_read) Reads++;
                if (look.Reported && !_reported) Reports++;
            }
            _upSince = now;
            (_read, _reported) = (look.Read, look.Reported);
            var state = (look.KeyboardUp, look.Front, look.Mute, look.Desktop);
            if (_before == state) return null;
            _before = state;
            if (_lines++ >= MaxLines) return null;
            return $"keyboard {(look.KeyboardUp ? "up" : "not up")}, in front: {look.Front}, Windows' controller keys {look.Mute}, desktop controls {look.Desktop}";
        }

        /// <summary>For the end of the typing.</summary>
        internal string Summary(int pads) =>
            $"keyboard up {UpMs / 1000.0:F1} s; presses meanwhile: {Reads} read by Windows.Gaming.Input, {Reports} in the controller's own reports; {pads} gamepad(s) listed";
    }
}
