using Microsoft.Win32;
using System;
using System.Runtime.InteropServices;

namespace Scarlett.Services
{
    /// <summary>Windows' main screen: its EDID, as Windows keeps it, and how many screens are in use.</summary>
    internal static class MainScreen
    {
        /// <param name="Id">Windows' name for the screen on its connection; another one when another screen is main.</param>
        /// <param name="Active">How many screens Windows uses now.</param>
        internal sealed record Info(string Id, byte[]? Edid, int Active);

        private const int AttachedToDesktop = 1, Primary = 4, MonitorActive = 1, InterfaceName = 1;

        private static readonly object Gate = new();
        private static Info? _last;

        /// <summary>
        /// The main screen, or null when there isn't exactly one: with a duplicated desktop one refresh rate goes to
        /// several screens. The EDID is read again only when another screen is main.
        /// </summary>
        internal static Info? Read()
        {
            string? main = null;
            int active = 0, onMain = 0;
            for (uint i = 0; ; i++)
            {
                var adapter = New();
                if (!EnumDisplayDevices(null, i, ref adapter, 0)) break;
                if ((adapter.StateFlags & AttachedToDesktop) == 0) continue;
                for (uint j = 0; ; j++)
                {
                    var monitor = New();
                    if (!EnumDisplayDevices(adapter.DeviceName, j, ref monitor, InterfaceName)) break;
                    if ((monitor.StateFlags & MonitorActive) == 0) continue;
                    active++;
                    if ((adapter.StateFlags & Primary) == 0) continue;
                    onMain++;
                    main = monitor.DeviceID;
                }
            }
            if (onMain != 1 || string.IsNullOrEmpty(main)) return null;
            lock (Gate)
            {
                if (_last?.Id == main && _last.Edid != null) return _last = _last with { Active = active };
                return _last = new Info(main, Edid(main), active);
            }
        }

        /// <summary>From "\\?\DISPLAY#SDC4301#4&amp;1234&amp;0&amp;UID0#{…}", the screen's own key.</summary>
        private static byte[]? Edid(string id)
        {
            try
            {
                var parts = id.Split('#');
                if (parts.Length < 3) return null;
                using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{parts[1]}\{parts[2]}\Device Parameters");
                return key?.GetValue("EDID") as byte[];
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Display] the main screen's EDID wasn't read: {ex.Message}");
                return null;
            }
        }

        private static DisplayDevice New() => new() { Size = Marshal.SizeOf<DisplayDevice>() };

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DisplayDevice
        {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice info, uint flags);
    }
}
