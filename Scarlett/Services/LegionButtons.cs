using Scarlett.Services.Power;
using System;

namespace Scarlett.Services
{
    /// <summary>
    /// Where the Legion Go's two extra front buttons are in its controller's reports. Legion L (left, by default opens
    /// Legion Space) and Legion R (right, by default opens Lenovo's quick settings) are not gamepad buttons: they only
    /// show up in the controller's vendor HID collection (usage page 0xFFA0, usage 1), the collection Legion Space reads.
    /// Layouts as read by Handheld Companion (Controllers/Lenovo) and Handheld Daemon (device/legion_go, const.py):
    ///   Legion Go, Go 2   report id 0x74, byte 18: 0x80 Legion L, 0x40 Legion R
    ///   Legion Go S       no report id, first byte: 0x01 Legion L, 0x02 Legion R (USB interface 6; interface 3 is for settings)
    /// <see cref="AllyButtons"/> does the listening and reports them as the Ally's Library and Command Center buttons.
    /// </summary>
    internal static class LegionButtons
    {
        internal const ushort UsagePage = 0xFFA0, Usage = 0x0001;

        [Flags]
        internal enum Buttons { None = 0, LegionL = 1, LegionR = 2 }

        /// <summary>USB product ids of the detachable controllers (vendor 17EF).</summary>
        private static readonly ushort[] DetachableProducts =
        {
            0x6182, 0x6183, 0x6184, 0x6185, // Xbox, DirectInput, dual DirectInput and FPS modes
            0x61EB, 0x61EC, 0x61ED, 0x61EE, // the same four on 2025 firmware and the Go 2
        };

        /// <summary>Whether a gamepad's USB ids are a Legion Go's own controls, not a controller plugged into it.</summary>
        internal static bool IsBuiltInGamepad(ushort vendorId, ushort productId) =>
            (vendorId == 0x17EF && Array.IndexOf(DetachableProducts, productId) >= 0) ||
            (vendorId == 0x1A86 && productId is 0xE310 or 0xE311);

        /// <summary>Which Legion controller a HID device path belongs to, or null for any other device.</summary>
        internal static LegionControllerKind? Match(string devicePath)
        {
            string path = devicePath.ToUpperInvariant();
            if (path.Contains("VID_17EF"))
                return Array.Exists(DetachableProducts, id => path.Contains($"PID_{id:X4}")) ? LegionControllerKind.Detachable : null;
            if (path.Contains("VID_1A86") && (path.Contains("PID_E310") || path.Contains("PID_E311")) && path.Contains("MI_06"))
                return LegionControllerKind.BuiltIn;
            return null;
        }

        /// <summary>
        /// The Legion buttons held in one report as Windows delivers it (report id first; 0 when the device has none),
        /// or null when it isn't a button report.
        /// </summary>
        internal static Buttons? Decode(LegionControllerKind kind, ReadOnlySpan<byte> report)
        {
            if (kind == LegionControllerKind.Detachable)
            {
                if (report.Length <= 18 || report[0] != 0x74) return null;
                return ((report[18] & 0x80) != 0 ? Buttons.LegionL : 0) | ((report[18] & 0x40) != 0 ? Buttons.LegionR : 0);
            }
            // 64 data bytes; Windows puts a zero report id in front.
            int first = report.Length > 64 ? 1 : 0;
            if (report.Length <= first) return null;
            return ((report[first] & 0x01) != 0 ? Buttons.LegionL : 0) | ((report[first] & 0x02) != 0 ? Buttons.LegionR : 0);
        }
    }
}
