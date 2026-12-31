using System;
using Windows.Gaming.Input;

namespace Scarlett.Services
{
    /// <summary>
    /// A Switch Pro Controller's own reports. Windows describes only the simple one (3F) as buttons and sticks. Once a
    /// program has switched the controller to its full reports (30), Windows still lists it as a gamepad but its presses
    /// don't reach Scarlett, so they are read here (<see cref="BackgroundGamepad"/>). Free of Windows calls, so the
    /// tests can check it.
    /// </summary>
    internal static class SwitchPro
    {
        /// <summary>Whether a device path is a Switch Pro Controller's: over Bluetooth, or over USB.</summary>
        internal static bool IsPath(string path) =>
            path.Contains("VID&0002057E_PID&2009", StringComparison.OrdinalIgnoreCase)
            || path.Contains("VID_057E&PID_2009", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// What a report shows. The buttons go by their letters, as Scarlett's prompts name them: A is A, though it sits
        /// where an Xbox pad has B. ZL and ZR are only on or off. Nothing for the simple report, which Windows reads.
        /// </summary>
        internal static PadReading Read(ReadOnlySpan<byte> report)
        {
            // 21 (a reply) and 31 start with the same buttons and sticks as 30.
            if (report.Length < 12 || report[0] is not (0x21 or 0x30 or 0x31)) return default;
            byte right = report[3], shared = report[4], left = report[5];
            GamepadButtons buttons = 0;
            void Add(byte bits, int bit, GamepadButtons button) { if ((bits & bit) != 0) buttons |= button; }
            Add(right, 0x01, GamepadButtons.Y);
            Add(right, 0x02, GamepadButtons.X);
            Add(right, 0x04, GamepadButtons.B);
            Add(right, 0x08, GamepadButtons.A);
            Add(right, 0x40, GamepadButtons.RightShoulder);
            Add(shared, 0x01, GamepadButtons.View); // -
            Add(shared, 0x02, GamepadButtons.Menu); // +
            Add(shared, 0x04, GamepadButtons.RightThumbstick);
            Add(shared, 0x08, GamepadButtons.LeftThumbstick);
            Add(left, 0x01, GamepadButtons.DPadDown);
            Add(left, 0x02, GamepadButtons.DPadUp);
            Add(left, 0x04, GamepadButtons.DPadRight);
            Add(left, 0x08, GamepadButtons.DPadLeft);
            Add(left, 0x40, GamepadButtons.LeftShoulder);
            var (x, y) = Stick(report.Slice(6, 3));
            var (rx, ry) = Stick(report.Slice(9, 3));
            return new PadReading(buttons, x, y, (left & 0x80) != 0 ? 1 : 0, (right & 0x80) != 0 ? 1 : 0, rx, ry);
        }

        // Two 12-bit values in three bytes, about 2048 at rest, up and right growing. A stick stops well short of the
        // ends of that range on many of these controllers, so a push counts as full before them. The controller's own
        // calibration isn't read, so a stick may rest well off 2048: up to DeadZone from it reads as centred, or the
        // controller would count as in use all the time and the device never sleep when idle.
        private const double Center = 2048, DeadZone = 300, Reach = 1500;

        private static (double X, double Y) Stick(ReadOnlySpan<byte> b) =>
            (Axis(b[0] | (b[1] & 0x0F) << 8), Axis(b[1] >> 4 | b[2] << 4));

        // From the dead zone's edge the reading grows from 0, so it doesn't jump there.
        private static double Axis(int value)
        {
            double off = value - Center;
            return Math.Sign(off) * Math.Clamp((Math.Abs(off) - DeadZone) / (Reach - DeadZone), 0, 1);
        }
    }
}
