using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>
    /// The modifiers held on the on-screen keyboard while a key or combination is chosen (KeyPicker). Ctrl, Shift, Alt
    /// and Win stay held until released; any other key completes the combination; the held keys can also be saved on
    /// their own (Left Shift, or Ctrl + Left Alt).
    /// </summary>
    internal sealed class HeldModifiers
    {
        /// <summary>The cap pressed for each held modifier (left or right), in the order they were held.</summary>
        private readonly List<int> _keys = new();

        /// <param name="current">A key or combination to start from (KeyCombo): its modifiers are held, and so is its key when that is a modifier.</param>
        public HeldModifiers(int? current = null)
        {
            if (current is not int value) return;
            foreach (ushort vk in KeyCombo.Keys(value))
                if (KeyCombo.FlagOf(vk) is int flag)
                {
                    _keys.RemoveAll(key => KeyCombo.FlagOf(key) == flag);
                    _keys.Add(vk);
                }
        }

        /// <summary>The held modifiers as KeyCombo flags.</summary>
        public int Flags => _keys.Aggregate(0, (flags, vk) => flags | (KeyCombo.FlagOf(vk) ?? 0));

        public bool Any => _keys.Count > 0;

        /// <summary>Whether a key is a modifier that is held (by either of its caps).</summary>
        public bool Holds(int vk) => KeyCombo.FlagOf(vk) is int flag && (Flags & flag) != 0;

        /// <summary>Hold a modifier key, or release it when its modifier is already held. False for any other key.</summary>
        public bool Toggle(int vk)
        {
            if (KeyCombo.FlagOf(vk) is not int flag) return false;
            if (_keys.RemoveAll(key => KeyCombo.FlagOf(key) == flag) == 0) _keys.Add(vk);
            return true;
        }

        /// <summary>The combination a key completes: the key with everything held.</summary>
        public int With(int vk) => KeyCombo.Pack(vk, Flags);

        /// <summary>
        /// The held keys as a binding of their own: the modifier held last is the key (so left and right stay apart),
        /// the others are held with it. Null when nothing is held.
        /// </summary>
        public int? Alone => _keys.Count == 0 ? null : KeyCombo.Pack(_keys[^1], Flags);
    }
}
