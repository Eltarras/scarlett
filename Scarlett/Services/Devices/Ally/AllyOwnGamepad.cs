using System;
using System.Collections.Generic;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// Whether an Ally's own gamepad is in Windows, and whether a missing one means something went wrong.
    /// On the Ally X and the Xbox Allys (0B05:1B4C) the gamepad is an interface of the controller chip's own USB device,
    /// with IG_ in its HID path. On the original Ally (RC71L) the chip (0B05:1ABE) has no such interface: its gamepad is a
    /// USB device of its own, a wired Xbox 360 controller (045E:028E) that Windows counts as part of this PC (an RC71L's
    /// problem report, 2026-12-19, and Linux's device lists of that model). <see cref="Xbox360Pads.BuiltInPresent"/>
    /// finds that one.
    /// There, a missing gamepad is only judged when it was to come back: it was in Windows when Scarlett switched the
    /// controller off, or was seen in this run before the device woke. What else makes it go on that model (its mouse
    /// mode, another program) isn't known, so then the controller is left alone.
    /// Thread-safe; the paths are the caller's, so the tests check it.
    /// </summary>
    internal sealed class AllyOwnGamepad
    {
        private readonly Func<bool?> _separateGamepad;
        private readonly object _gate = new();
        private bool _seen, _awaited;

        /// <param name="separateGamepad">The original Ally's gamepad is in Windows; null when that can't be read.</param>
        public AllyOwnGamepad(Func<bool?> separateGamepad) => _separateGamepad = separateGamepad;

        /// <param name="chipPaths">The HID paths of the Ally's controller chip that Windows has now.</param>
        public bool Present(IEnumerable<string> chipPaths) => Look(chipPaths).Gamepad == true;

        /// <summary>The chip is there and its gamepad isn't, although it should be.</summary>
        public bool Missing(IEnumerable<string> chipPaths)
        {
            var (chip, separate, gamepad) = Look(chipPaths);
            if (!chip || gamepad != false) return false;
            lock (_gate) return !separate || _awaited;
        }

        /// <summary>The controller is about to be switched off through its chip: the gamepad it has now is to come back.</summary>
        public void SwitchingOff(IEnumerable<string> chipPaths)
        {
            if (!Present(chipPaths)) return;
            lock (_gate) _awaited = true;
        }

        /// <summary>The device woke: a gamepad seen before is to come back. Returns at once.</summary>
        public void Woke()
        {
            lock (_gate) _awaited |= _seen;
        }

        private (bool Chip, bool Separate, bool? Gamepad) Look(IEnumerable<string> chipPaths)
        {
            bool chip = false, separate = false, gamepad = false;
            foreach (var path in chipPaths)
            {
                bool newer = path.Contains("vid_0b05&pid_1b4c", StringComparison.OrdinalIgnoreCase);
                if (!newer && !path.Contains("vid_0b05&pid_1abe", StringComparison.OrdinalIgnoreCase)) continue;
                chip = true;
                if (!newer) separate = true;
                if (path.Contains("&ig_", StringComparison.OrdinalIgnoreCase)) gamepad = true;
            }
            bool? found = gamepad || !separate ? gamepad : _separateGamepad();
            if (found == true) lock (_gate) { _seen = true; _awaited = false; }
            return (chip, separate, found);
        }
    }
}
