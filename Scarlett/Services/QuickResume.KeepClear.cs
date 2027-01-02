using Scarlett.Models;
using Scarlett.Services.Power;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    // A suspended game whose own threads run on (QuickResumeRules.RunsOn: Forza Horizon 6) brings memory back all the time:
    // on a Legion Go 2 it held 174 MB again 37 seconds after it was moved out (2026-12-28). The look every 30 seconds
    // (QuickResume.Memory) leaves that alone, so such a game is moved out of RAM every half to ten seconds, as often as it takes
    // (QuickResumeRules.KeepClearWait). Only that: nothing of the game is read or changed, and its threads run on.
    public static partial class QuickResume
    {
        private static volatile bool _keepClear; // whether it may go on now
        private static int _keepingClear;        // 1 while a round runs

        /// <summary>From the watch's tick: start keeping the memory of such a game clear, or stop, as things are now. UI thread.</summary>
        private static void KeepClearWhenDue()
        {
            _keepClear = ExperimentalFeatures.IsOn(ExperimentalFeature.FullSuspend)
                && QuickResumeRules.MayKeepClear(_displayOff, Stopwatch.GetElapsedTime(_wakeAt ?? _startedAt));
            if (!_keepClear || _keepingClear == 1) return;
            if (Snapshot().FirstOrDefault(g => !g.FrozenForSleep && RunsOnPid(g) != 0) is not { } game) return;
            _keepingClear = 1;
            Task.Run(async () =>
            {
                try { await KeepClear(game, RunsOnPid(game)); }
                catch (Exception ex) { DebugLogger.Log($"[QuickResume] keeping {game.Name}'s memory clear failed: {ex.Message}"); }
                finally { Volatile.Write(ref _keepingClear, 0); }
            });
        }

        /// <summary>The screen goes off, or a game is let go: leave the memory alone from now on. The next tick decides anew. Any thread.</summary>
        private static void StopKeepingClear() => _keepClear = false;

        /// <summary>The process of a suspended game that has threads running on, or 0.</summary>
        private static int RunsOnPid(SuspendedGame game) =>
            StillThere(game).FirstOrDefault(pid => QuickResumeRules.RunsOn(PowerService.DescribeProcess(pid).Path));

        private static async Task KeepClear(SuspendedGame game, int pid)
        {
            if (pid == 0) return;
            long started = game.Starts.ElementAtOrDefault(game.Pids.IndexOf(pid));
            var since = Stopwatch.StartNew();
            var wait = QuickResumeRules.KeepClearShortest;
            long held = 0, most = 0;
            int times = 0;
            while (true)
            {
                await Task.Delay(wait);
                if (!_keepClear || !IsSuspended(game.Key) || !SameProcess(pid, started)) break;
                long now = MemoryOf(pid);
                wait = QuickResumeRules.KeepClearWait(now, wait);
                (held, most, times) = (held + now, Math.Max(most, now), times + 1);
                ClearNow(game, pid, started);
            }
            if (times > 0)
                DebugLogger.Log($"[QuickResume] {game.Name} kept clear while suspended: {times} times in {since.Elapsed.TotalSeconds:0} s, held {held / times / 1048576} MB before each on average, {most / 1048576} MB at most, last wait {wait.TotalSeconds:0.0} s");
        }

        private static void ClearNow(SuspendedGame game, int pid, long started)
        {
            var h = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_INFORMATION, false, (uint)pid);
            if (h == IntPtr.Zero) return;
            try
            {
                if (!Matches(h, started)) return;
                lock (_gate)
                {
                    if (_keepClear && !_changing.Contains(game.Key) && SettingsStore.Data.Suspended.Contains(game))
                        EmptyWorkingSet(h);
                }
            }
            finally { CloseHandle(h); }
        }
    }
}
