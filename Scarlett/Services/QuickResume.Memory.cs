using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    // The memory of suspended games, after the suspend. It is moved out of RAM as a game is suspended (Freeze), but it can
    // come back while the game is still frozen: on a Legion Go 2 three games suspended at 0-7 MB held 7.5 GB again the next
    // day, after a night in standby and hibernate (2026-12-27). So the sizes are looked at now and then, and what has come
    // back is moved out again. It also comes back as another game starts, without the frozen one running at all: Minecraft
    // went from 384 to 1099 MB as Haste started, while its graphics memory shrank (same day). Most likely Windows moves
    // what a frozen game has in graphics memory into the game's own, to make room for the new one.
    public static partial class QuickResume
    {
        private static readonly TimeSpan MemoryLookEvery = TimeSpan.FromSeconds(30);
        private static readonly long _startedAt = Stopwatch.GetTimestamp();
        private static long _memoryLookAt = _startedAt; // UI thread
        private static long _gamesChangedAt = _startedAt;
        private static int _memoryLooking;

        // Per process, only touched by the one look that runs at a time.
        private static readonly Dictionary<int, (long Left, long At, int Times)> _movedOut = new();
        // Per game, the size the log last named.
        private static readonly Dictionary<string, long> _loggedSize = new();

        /// <summary>A game starts, was suspended or was resumed: what the others hold may come back. Any thread.</summary>
        private static void GamesChanged() => Volatile.Write(ref _gamesChangedAt, Stopwatch.GetTimestamp());

        /// <summary>From the watch's tick: a look when one is due. UI thread.</summary>
        private static void LookAtMemoryWhenDue()
        {
            if (Stopwatch.GetElapsedTime(_memoryLookAt) >= MemoryLookEvery) LookAtMemory();
        }

        /// <summary>
        /// See how much RAM the suspended games hold, and move out what has come back (<see cref="QuickResumeRules.MoveOutAgain"/>).
        /// With a <paramref name="reason"/> (wake, screen on or off) the sizes are logged whatever they are. The work runs on
        /// a pool thread, one look at a time. UI thread.
        /// </summary>
        private static void LookAtMemory(string? reason = null)
        {
            _memoryLookAt = Stopwatch.GetTimestamp();
            var games = Snapshot();
            if (games.Count == 0 || Interlocked.Exchange(ref _memoryLooking, 1) == 1) return;
            bool displayOff = _displayOff;
            var sinceWake = Stopwatch.GetElapsedTime(_wakeAt ?? _startedAt);
            var sinceChange = Stopwatch.GetElapsedTime(Math.Max(_wakeAt ?? _startedAt, Volatile.Read(ref _gamesChangedAt)));
            Task.Run(() =>
            {
                try { LookAtMemory(games, reason, displayOff, sinceWake, sinceChange); }
                catch (Exception ex) { DebugLogger.Log($"[QuickResume] looking at the suspended games' memory failed: {ex.Message}"); }
                finally { Volatile.Write(ref _memoryLooking, 0); }
            });
        }

        private static void LookAtMemory(List<SuspendedGame> games, string? reason, bool displayOff, TimeSpan sinceWake, TimeSpan sinceChange)
        {
            var sizes = new List<string>();
            var pids = games.SelectMany(g => g.Pids).ToHashSet();
            foreach (int gone in _movedOut.Keys.Where(pid => !pids.Contains(pid)).ToList()) _movedOut.Remove(gone);
            foreach (string gone in _loggedSize.Keys.Where(key => games.All(g => g.Key != key)).ToList()) _loggedSize.Remove(gone);

            foreach (var game in games)
            {
                long held = 0;
                var due = new List<int>();
                foreach (int pid in StillThere(game))
                {
                    long size = MemoryOf(pid);
                    held += size;
                    bool before = _movedOut.TryGetValue(pid, out var last);
                    if (QuickResumeRules.MoveOutAgain(size, before ? last.Left : 0, game.FrozenForSleep, displayOff, sinceWake, sinceChange,
                            before ? (Stopwatch.GetElapsedTime(last.At), last.Times) : null))
                        due.Add(pid);
                }
                if (due.Count > 0 && MoveOut(game, due, held, sinceChange) is long left) held = left;
                else if (Math.Abs(held - _loggedSize.GetValueOrDefault(game.Key)) >= QuickResumeRules.CameBackBytes && reason == null)
                    DebugLogger.Log($"[QuickResume] {game.Name} holds {held / 1048576} MB of RAM while suspended{(game.FrozenForSleep ? " (kept there for the sleep)" : "")}");
                _loggedSize[game.Key] = held;
                sizes.Add($"{game.Name} {held / 1048576} MB{(game.FrozenForSleep ? " (kept for the sleep)" : "")}");
            }
            if (reason != null) DebugLogger.Log($"[QuickResume] RAM held by suspended games ({reason}): {string.Join(", ", sizes)}");
        }

        /// <summary>Move these processes of a suspended game out of RAM. Returns what the game holds then, or null when it was resumed or closed meanwhile.</summary>
        private static long? MoveOut(SuspendedGame game, List<int> pids, long held, TimeSpan sinceChange)
        {
            var sw = Stopwatch.StartNew();
            foreach (int pid in pids)
            {
                // Its memory is what a game being resumed needs back: never taken from one that is.
                if (!IsSuspended(game.Key)) return null;
                var h = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_INFORMATION, false, (uint)pid);
                if (h == IntPtr.Zero) continue;
                try
                {
                    EmptyWorkingSet(h);
                    // Counted from the last change on: after one, the waits start over.
                    int times = _movedOut.TryGetValue(pid, out var last) && Stopwatch.GetElapsedTime(last.At) < sinceChange ? last.Times + 1 : 1;
                    _movedOut[pid] = (WorkingSet(h), Stopwatch.GetTimestamp(), times);
                }
                finally { CloseHandle(h); }
            }
            long left = StillThere(game).Sum(MemoryOf);
            DebugLogger.Log($"[QuickResume] {game.Name}'s memory had come back while it was suspended: moved out again, {held / 1048576} MB → {left / 1048576} MB, in {sw.ElapsedMilliseconds} ms");
            return left;
        }

        /// <summary>The RAM a process holds now (bytes), 0 when it is gone or can't be read.</summary>
        private static long MemoryOf(int pid)
        {
            var h = OpenProcess(0x1000 /*PROCESS_QUERY_LIMITED_INFORMATION*/, false, (uint)pid);
            if (h == IntPtr.Zero) return 0;
            try { return WorkingSet(h); }
            finally { CloseHandle(h); }
        }
    }
}
