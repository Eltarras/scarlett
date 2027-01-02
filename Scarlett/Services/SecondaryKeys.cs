using System.Collections.Generic;
using System.Threading;

namespace Scarlett.Services
{
    /// <summary>
    /// The stand-in keys of the current hold (<see cref="SecondarySilence"/>) and which of them are down. A key is heard of
    /// from one of two places. With a game or another program in front, from the low-level hook (SecondaryKeyHook), which
    /// takes it away from everybody. With a window of Scarlett's in front, from the controller's keyboard as raw input
    /// (AllyButtons): Windows doesn't call a process's own low-level keyboard hook while its window is in front and it has
    /// the keyboard registered for raw input, and says nothing about it. A key the hook took makes no raw input, so each
    /// press arrives once (both measured in Windows 11, 1 January 2027). Written and read on different threads. Free of
    /// Windows calls so it can be tested.
    /// </summary>
    internal sealed class SecondaryKeys
    {
        private readonly object _gate = new();
        /// <summary>Per virtual key: 1 while it is a stand-in of the current hold.</summary>
        private readonly int[] _inUse = new int[256];
        /// <summary>Per virtual key: 1 while it went down as a stand-in and its key-up hasn't come.</summary>
        private readonly int[] _down = new int[256];
        /// <summary>Per virtual key: 1 from the moment it went down until <see cref="Look"/> was asked about it.</summary>
        private readonly int[] _unseen = new int[256];
        private int _token;

        /// <summary>
        /// A hold starts: these keys count from now on. Keys seen down before are forgotten (the chip may not have sent
        /// their key-up when the hold before ended). Returns a token for <see cref="Stop"/>.
        /// </summary>
        internal int Use(IEnumerable<ushort> keys)
        {
            lock (_gate)
            {
                for (int i = 0; i < 256; i++) { Volatile.Write(ref _inUse[i], 0); Volatile.Write(ref _down[i], 0); Volatile.Write(ref _unseen[i], 0); }
                foreach (var key in keys) Volatile.Write(ref _inUse[key & 0xFF], 1);
                return ++_token;
            }
        }

        /// <summary>
        /// The hold <paramref name="token"/> started has ended and the chip has its map back: no new key-down counts.
        /// Nothing happens when another hold has started since. Key-ups of keys that are down still count.
        /// </summary>
        internal void Stop(int token)
        {
            lock (_gate)
            {
                if (token != _token) return;
                for (int i = 0; i < 256; i++) Volatile.Write(ref _inUse[i], 0);
            }
        }

        /// <summary>
        /// A key went down or came up, from either place. True when it is a stand-in's (or the key-up of one that was
        /// down), so nobody else should get it.
        /// </summary>
        internal bool Key(int key, bool up)
        {
            key &= 0xFF;
            bool down = Volatile.Read(ref _down[key]) != 0;
            if (!down && (up || Volatile.Read(ref _inUse[key]) == 0)) return false;
            // Keys repeat while held: only the first down is a press.
            if (!up && !down) Volatile.Write(ref _unseen[key], 1);
            Volatile.Write(ref _down[key], up ? 0 : 1);
            return true;
        }

        /// <summary>Whether a stand-in key is held now.</summary>
        internal bool IsDown(ushort key) => Volatile.Read(ref _down[key & 0xFF]) != 0;

        /// <summary>
        /// Whether a stand-in key is held, or was pressed and let go since this was last asked. Scarlett looks about 60
        /// times a second, but far less often while a game keeps the processor busy, and a quick press that began and
        /// ended between two looks would be lost. tap: it was such a press. One reader.
        /// </summary>
        internal bool Look(ushort key, out bool tap)
        {
            bool unseen = Interlocked.Exchange(ref _unseen[key & 0xFF], 0) != 0, down = IsDown(key);
            tap = unseen && !down;
            return unseen || down;
        }

        /// <summary>No key counts as held any more.</summary>
        internal void Forget()
        {
            for (int i = 0; i < 256; i++) { Volatile.Write(ref _down[i], 0); Volatile.Write(ref _unseen[i], 0); }
        }
    }
}
