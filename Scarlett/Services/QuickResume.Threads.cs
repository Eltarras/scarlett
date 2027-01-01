using Scarlett.Models;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Scarlett.Services
{
    // Threads that run on in a frozen game. A program can start threads that a process freeze (NtSuspendProcess) passes
    // over: Forza Horizon 6 kept seven, which used a quarter of a core and held 100-190 MB for as long as it was suspended
    // (Legion Go 2, 2026-12-27). They are stopped one by one, and noted with the game: letting the process go passes over
    // them too, so each has to be let go by itself, also by a Scarlett that started since. Forza itself is left out since:
    // it closed after a longer suspend with them stopped (QuickResumeRules.StopsRunning).
    public static partial class QuickResume
    {
        /// <summary>
        /// Stop what still runs in a process that was just frozen, and note it in the entry. Experimental channel only. Games
        /// with anti-cheat never get here (<see cref="Blocker"/>). Any thread.
        /// </summary>
        /// <param name="process">The process, opened with PROCESS_QUERY_INFORMATION.</param>
        private static void StopRunningThreads(SuspendedGame entry, int pid, IntPtr process)
        {
            if (!ExperimentalFeatures.IsOn(ExperimentalFeature.FullSuspend)) return;
            try
            {
                var (stopped, failed) = QuickResumeRules.StopRunning(PowerService.DescribeProcess(pid).Path, () => ThreadIds(process),
                    id => WithThread(pid, id, SuspendThread), id => WithThread(pid, id, ResumeThread));
                // A new list each time: the settings may be saved from another thread meanwhile.
                if (stopped.Count > 0) entry.Threads = entry.Threads.Concat(stopped).ToList();
                if (stopped.Count > 0 || failed > 0)
                    DebugLogger.Log($"[QuickResume] {entry.Name} pid {pid}: stopped {stopped.Count} threads that ran on after the freeze{(failed > 0 ? $"; {failed} couldn't be looked at" : "")}");
            }
            catch (Exception ex) { DebugLogger.Log($"[QuickResume] stopping {entry.Name}'s other threads failed: {ex.Message}"); }
        }

        /// <summary>
        /// Let go of the threads of this process that Scarlett stopped one by one, once the process itself runs again. On
        /// either channel and for every game: they may have been stopped before the player changed it, or by an older Scarlett.
        /// </summary>
        private static void LetThreadsGo(SuspendedGame entry, int pid)
        {
            if (entry.Threads.Count == 0) return;
            var mine = entry.Threads.Where(id => WithThread(pid, id, _ => 0) == 0).ToList();
            var stuck = mine.Where(id => !QuickResumeRules.ReleaseThread(() => WithThread(pid, id, ResumeThread))).ToList();
            entry.Threads = entry.Threads.Except(mine).Concat(stuck).ToList();
            if (stuck.Count > 0) DebugLogger.Log($"[QuickResume] couldn't let go of {stuck.Count} of {entry.Name}'s threads in process {pid} (error {Marshal.GetLastWin32Error()})");
        }

        /// <summary>Do something to a thread of this process. Below 0 when it is gone, belongs to another process now, or Windows refuses.</summary>
        private static int WithThread(int pid, int id, Func<IntPtr, int> act)
        {
            var h = OpenThread(THREAD_SUSPEND_RESUME | THREAD_QUERY_LIMITED_INFORMATION, false, (uint)id);
            if (h == IntPtr.Zero) return -1;
            try { return GetProcessIdOfThread(h) == (uint)pid ? act(h) : -1; }
            finally { CloseHandle(h); }
        }

        /// <summary>The process's threads, asked of the process itself: listing them the usual way looks at every process there is.</summary>
        private static List<int> ThreadIds(IntPtr process)
        {
            var ids = new List<int>();
            var h = IntPtr.Zero;
            try
            {
                while (NtGetNextThread(process, h, THREAD_QUERY_LIMITED_INFORMATION, 0, 0, out var next) >= 0)
                {
                    if (h != IntPtr.Zero) CloseHandle(h);
                    h = next;
                    if (GetThreadId(h) is uint id and not 0) ids.Add((int)id);
                }
            }
            finally { if (h != IntPtr.Zero) CloseHandle(h); }
            return ids;
        }

        private const uint THREAD_SUSPEND_RESUME = 0x0002, THREAD_QUERY_LIMITED_INFORMATION = 0x0800;
        [DllImport("ntdll.dll")] private static extern int NtGetNextThread(IntPtr process, IntPtr after, uint access, uint attributes, uint flags, out IntPtr thread);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenThread(uint access, bool inherit, uint id);
        [DllImport("kernel32.dll")] private static extern uint GetThreadId(IntPtr thread);
        [DllImport("kernel32.dll")] private static extern uint GetProcessIdOfThread(IntPtr thread);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern int SuspendThread(IntPtr thread);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern int ResumeThread(IntPtr thread);
    }
}
