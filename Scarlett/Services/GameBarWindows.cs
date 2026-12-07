using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Scarlett.Services
{
    /// <summary>
    /// For the log only: what Game Bar's windows look like right now, to learn whether they can tell that Game Bar is
    /// on screen (the foreground window can't, see <see cref="WidgetPress"/>). Lists the visible top-level windows
    /// of Game Bar's processes with their class, size and whether Windows has them cloaked (hidden while "visible").
    /// </summary>
    internal static class GameBarWindows
    {
        private static readonly string[] Processes = { "GameBar", "GameBarFTServer", "XboxGameBarWidgets", "ScarlettWidget" };

        internal static string Describe()
        {
            try
            {
                var owners = new Dictionary<uint, string>();
                foreach (var name in Processes)
                    foreach (var process in Process.GetProcessesByName(name))
                        using (process) owners[(uint)process.Id] = name;
                if (owners.Count == 0) return "Game Bar isn't running";

                var found = new List<string>();
                int hidden = 0;
                EnumWindows((hwnd, _) =>
                {
                    GetWindowThreadProcessId(hwnd, out uint pid);
                    if (!owners.TryGetValue(pid, out var owner)) return true;
                    if (!IsWindowVisible(hwnd)) { hidden++; return true; }
                    var cls = new StringBuilder(128);
                    GetClassName(hwnd, cls, cls.Capacity);
                    GetWindowRect(hwnd, out var r);
                    bool cloaked = DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out int c, sizeof(int)) == 0 && c != 0;
                    found.Add($"{owner} {cls} {r.Right - r.Left}x{r.Bottom - r.Top}{(cloaked ? " cloaked" : "")}");
                    return true;
                }, IntPtr.Zero);
                return $"Game Bar windows: {(found.Count == 0 ? "none visible" : string.Join("; ", found))}, {hidden} hidden";
            }
            catch (Exception ex) { return "Game Bar windows unreadable: " + ex.Message; }
        }

        private delegate bool EnumProc(IntPtr hwnd, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    }
}
