namespace Scarlett.Services
{
    /// <summary>
    /// Keeps one press one press while the controller changes what its button sends. As a Secondary-function paddle goes
    /// down the chip is told to have the buttons type stand-in keys (<see cref="SecondarySilence"/>), which takes it some
    /// milliseconds. A button pressed at the same moment is seen on the controller first, is gone for a moment, and is
    /// there again as its key: without this its secondary function would run twice. One per listener, used on its thread.
    /// Free of Windows calls so it can be tested.
    /// </summary>
    internal sealed class SecondaryHandover
    {
        private uint _pad, _waiting;
        private double _goneAt;

        /// <summary>
        /// The buttons held, as XInput bits. pad: what the controller reports. keys: the buttons whose stand-in key is
        /// down. kept: the buttons that are being kept back, 0 while none are. now: seconds on one clock.
        /// </summary>
        internal uint Merge(uint pad, uint keys, uint kept, double now)
        {
            uint gone = _pad & ~pad & kept;
            if (gone != 0) _goneAt = now;
            // Until its key is there or the button is back; a button really let go counts as held this much longer.
            _waiting = (_waiting | gone) & kept & ~keys & ~pad;
            if (now - _goneAt > SecondaryWheel.SamePress) _waiting = 0;
            _pad = pad;
            return pad | keys | _waiting;
        }
    }
}
