using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// The Ally's own gamepad as Windows' device manager lists it: the XInput-compatible HID collection of the ASUS
    /// controller (HID\VID_0B05&amp;PID_1B4C&amp;MI_05&amp;IG_00\… on the Xbox Allys; PID_1ABE on the original Ally), the
    /// same match GamepadRestart's setup script makes. Only the parts that name the device are matched, never the serial.
    /// </summary>
    internal static class AllyGamepad
    {
        private const string Enumerator = "HID";
        private const uint FilterEnumerator = 0x1, FilterPresent = 0x100; // CM_GETIDLIST_FILTER_ENUMERATOR, _PRESENT
        private static readonly string[] Prefixes = { @"HID\VID_0B05&PID_1B4C&MI_", @"HID\VID_0B05&PID_1ABE&MI_" };

        /// <summary>The gamepad's HID instance paths present now (usually one); empty when none is found. Blocks briefly.</summary>
        internal static IReadOnlyCollection<string> InstancePaths()
        {
            var found = new List<string>();
            try
            {
                const uint flags = FilterEnumerator | FilterPresent;
                if (CM_Get_Device_ID_List_Size(out uint size, Enumerator, flags) != 0 || size == 0) return found;
                var buffer = new char[size];
                if (CM_Get_Device_ID_List(Enumerator, buffer, size, flags) != 0) return found;
                foreach (var id in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries))
                    if (IsGamepad(id)) found.Add(id);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                DebugLogger.Log($"[SystemButton] the device list can't be read: {ex.Message}");
            }
            return found;
        }

        private static bool IsGamepad(string id)
        {
            if (!id.Contains("&IG_", StringComparison.OrdinalIgnoreCase)) return false;
            foreach (var prefix in Prefixes)
                if (id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_List_Size(out uint length, string filter, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_List(string filter, [Out] char[] buffer, uint length, uint flags);
    }
}
