using System;
using System.Collections.Generic;
using System.Linq;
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

        /// <summary>
        /// The USB parents of <paramref name="hidPaths"/> (USB\VID_0B05&amp;PID_1B4C&amp;MI_05\… for the gamepad's HID
        /// collection): HidHide's set-up hides them together with the HID paths, as the trial on the Ally X did. Only USB
        /// parents count; empty when none is found. Blocks briefly.
        /// </summary>
        internal static IReadOnlyCollection<string> ParentPaths(IReadOnlyCollection<string> hidPaths)
        {
            var found = new List<string>();
            try
            {
                foreach (var id in hidPaths)
                {
                    if (CM_Locate_DevNode(out uint node, id, 0) != 0 || CM_Get_Parent(out uint parent, node, 0) != 0) continue;
                    var buffer = new char[400];
                    if (CM_Get_Device_ID(parent, buffer, (uint)buffer.Length, 0) != 0) continue;
                    string parentId = new string(buffer).TrimEnd('\0');
                    if (parentId.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) && !found.Contains(parentId, StringComparer.OrdinalIgnoreCase))
                        found.Add(parentId);
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                DebugLogger.Log($"[SystemButton] the controller's parent can't be read: {ex.Message}");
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

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW")]
        private static extern uint CM_Locate_DevNode(out uint node, string id, uint flags);

        [DllImport("cfgmgr32.dll")]
        private static extern uint CM_Get_Parent(out uint parent, uint node, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_IDW")]
        private static extern uint CM_Get_Device_ID(uint node, [Out] char[] buffer, uint length, uint flags);
    }
}
