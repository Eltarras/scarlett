using System;
using System.Collections.Generic;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// Whether an Ally's controls are stuck as a mouse, and when Scarlett puts them back in gamepad mode for it.
    /// <para>
    /// The sign: the pointer is moved by the controller's own USB device. Windows says which device a movement came from,
    /// and the controller has a mouse of its own beside its gamepad, which the sticks drive in mouse mode. A finger, another
    /// mouse and movement a program sends come from elsewhere. It takes a run of movements with no gamepad press around it;
    /// anything less counts as not known, and then nothing is sent.
    /// </para>
    /// <para>
    /// Why only then: a mode change may make the controller drop its button mapping (the Linux driver says so), and where
    /// Scarlett writes none of its own, the player's from Armoury Crate would be gone. Not seen on a device by us, and
    /// neither is the sign.
    /// </para>
    /// Pure: the tests check it. One thread.
    /// </summary>
    internal sealed class MouseMode
    {
        /// <summary>A run: this many movements, over this long, none further apart than <see cref="Pause"/>.</summary>
        internal const int Movements = 12;
        internal static readonly TimeSpan Over = TimeSpan.FromMilliseconds(400), Pause = TimeSpan.FromSeconds(1);
        /// <summary>A gamepad press this recent: the controls are a gamepad.</summary>
        internal static readonly TimeSpan AfterPress = TimeSpan.FromSeconds(3);
        /// <summary>Between two tries, and how many there are until a press shows that the controls were a gamepad again.</summary>
        internal static readonly TimeSpan Again = TimeSpan.FromSeconds(5);
        internal const int MostTries = 3;

        private readonly Func<string?> _leftAlone;
        private readonly Action _setGamepadMode;
        private readonly Action<string> _log;
        private TimeSpan _first, _last, _press = TimeSpan.MinValue, _tried;
        private int _run, _tries, _presses;
        private string? _said;

        /// <param name="leftAlone">Why the controls are left as they are now, for the log; null when Scarlett may set the mode.</param>
        /// <param name="setGamepadMode">Sends the mode command, the only thing this ever sends.</param>
        internal MouseMode(Func<string?> leftAlone, Action setGamepadMode, Action<string> log) =>
            (_leftAlone, _setGamepadMode, _log) = (leftAlone, setGamepadMode, log);

        /// <summary>Movements that came from the controller, and from other devices, since the start.</summary>
        internal int FromController { get; private set; }
        internal int FromOthers { get; private set; }
        /// <summary>The devices movement came from ("0B05:1B4C MI_04"), for the log.</summary>
        internal IReadOnlyCollection<string> Devices => _devices;
        private readonly SortedSet<string> _devices = new(StringComparer.Ordinal);

        /// <summary>The Ally's own controller, by the path Windows gives its mouse: 1B4C, or 1ABE on the original ROG Ally.</summary>
        internal static bool IsController(string device) =>
            device.Contains("VID_0B05&PID_1B4C", StringComparison.OrdinalIgnoreCase)
            || device.Contains("VID_0B05&PID_1ABE", StringComparison.OrdinalIgnoreCase);

        /// <summary>A device for the log, without what is particular to this PC: its maker, model and interface.</summary>
        internal static string Describe(string device)
        {
            string Part(string name, int length)
            {
                int at = device.IndexOf(name, StringComparison.OrdinalIgnoreCase);
                return at < 0 || at + name.Length + length > device.Length ? "" : device.Substring(at + name.Length, length).ToUpperInvariant();
            }
            string vendor = Part("VID_", 4), product = Part("PID_", 4), part = Part("&MI_", 2);
            return vendor.Length == 0 || product.Length == 0 ? "a device without USB ids" : $"{vendor}:{product}{(part.Length == 0 ? "" : " MI_" + part)}";
        }

        /// <summary>
        /// A mouse moved while Scarlett is in front. <paramref name="device"/>: its path, empty for movement a program sent.
        /// <paramref name="presses"/>: how many gamepad presses Scarlett has read so far.
        /// </summary>
        internal void Moved(string device, TimeSpan now, int presses)
        {
            if (_devices.Count < 8) _devices.Add(device.Length == 0 ? "a program" : Describe(device));
            if (!IsController(device)) { FromOthers++; return; }
            FromController++;
            if (presses != _presses)
            {
                (_presses, _press, _run, _tries, _said) = (presses, now, 0, 0, null);
                return;
            }
            if (_press != TimeSpan.MinValue && now - _press < AfterPress) return;
            if (_run == 0 || now - _last > Pause) (_first, _run) = (now, 0);
            _last = now;
            _run++;
            if (_run < Movements || now - _first < Over) return;
            if (_tries > 0 && now - _tried < Again) return;
            string seen = $"[Controls] the controller moves the pointer as a mouse ({Describe(device)}, {_run} movements in {(now - _first).TotalSeconds:F1} s, no gamepad press)";
            if (_tries >= MostTries) { Say($"{seen}: still a mouse after {_tries} tries, left alone until a press arrives"); return; }
            if (_leftAlone() is { } why) { Say($"{seen}: left as it is, {why}"); return; }
            _tries++;
            _tried = now;
            _run = 0;
            _said = null;
            _log($"{seen}: setting gamepad mode, try {_tries}");
            _setGamepadMode();
        }

        /// <summary>Once per reason: movement comes many times a second.</summary>
        private void Say(string line)
        {
            string reason = line[line.IndexOf("): ", StringComparison.Ordinal)..];
            if (_said == reason) return;
            _said = reason;
            _log(line);
        }
    }
}
