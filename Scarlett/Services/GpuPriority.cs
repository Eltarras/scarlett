using System;
using System.Runtime.InteropServices;

namespace Scarlett.Services
{
    /// <summary>
    /// Scarlett's place in the graphics chip's queue. A game left running uses all of the chip, and Scarlett's drawing
    /// (the Quick access card sliding in beside it, the in-game menu, Home in front of a game still running behind)
    /// waits its turn at the same priority as the game's, which shows as dropped frames. Raised once at startup: it only
    /// matters while something else wants the chip, and costs a game nothing while Scarlett draws nothing.
    /// </summary>
    internal static class GpuPriority
    {
        // D3DKMT_SCHEDULINGPRIORITYCLASS: idle 0, below normal 1, normal 2, above normal 3, high 4, realtime 5.
        private const int AboveNormal = 3, High = 4;

        /// <summary>
        /// Asks Windows to schedule this process's graphics work ahead of normal processes: High, else Above normal where
        /// Windows refuses that. Logged with what Windows reports afterwards; a refusal leaves everything as it was.
        /// </summary>
        internal static void Raise()
        {
            try
            {
                var process = GetCurrentProcess();
                int status = D3DKMTSetProcessSchedulingPriorityClass(process, High);
                if (status != 0) status = D3DKMTSetProcessSchedulingPriorityClass(process, AboveNormal);
                int now = D3DKMTGetProcessSchedulingPriorityClass(process, out int read) == 0 ? read : -1;
                DebugLogger.Log($"[Gpu] scheduling priority class {now} (asked for {High}, status 0x{status:X8})");
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Gpu] scheduling priority unchanged: {ex.Message}");
            }
        }

        [DllImport("gdi32.dll")] private static extern int D3DKMTSetProcessSchedulingPriorityClass(IntPtr process, int priority);
        [DllImport("gdi32.dll")] private static extern int D3DKMTGetProcessSchedulingPriorityClass(IntPtr process, out int priority);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    }
}
