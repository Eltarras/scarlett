using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>
    /// What <see cref="QuickResume"/> decides, apart from the Windows calls that find it out and carry it out, so the tests
    /// can check it: which processes are still the frozen game's, whether a freeze or a thaw counts, how much memory the
    /// next game needs and which game goes for it, and what the controller needs after a resume.
    /// </summary>
    internal static class QuickResumeRules
    {
        // ── Is it still the frozen game ─────────────────────────────

        /// <summary>
        /// The process with this ID is the one recorded, not a later one given the same ID.
        /// </summary>
        /// <param name="now">When the process with the ID started (UTC ticks), or 0 when it is gone or can't be read.</param>
        /// <param name="recorded">The start recorded for the game's process.</param>
        internal static bool SameProcess(long now, long recorded)
        {
            return recorded > 0 && now == recorded;
        }

        // A temporary query failure may keep the card visible, but never authorizes acting on the PID.
        internal static bool PossiblyHeld(long? now, long recorded) =>
            recorded > 0 && (now == null || SameProcess(now.Value, recorded));

        // Retry only a failed call. A second successful call could release another owner's suspension.
        internal static bool ReleaseThread(Func<int> resume) => resume() >= 0 || resume() >= 0;

        // Caller holds the session lock until both checks have completed.
        internal static bool TryReserve(string key, IEnumerable<SuspendedGame> games, HashSet<string> changing) =>
            !games.Any(g => g.Key == key) && changing.Add(key);

        internal static bool Excluded(string key, IReadOnlyCollection<string> legacy, IReadOnlyCollection<string> excluded) =>
            legacy.Contains(key) || excluded.Contains(key);

        /// <summary>The game's processes that are still there, by ID. <paramref name="same"/>: this ID still has the process that started then.</summary>
        internal static IEnumerable<int> StillThere(SuspendedGame game, Func<int, long, bool> same) =>
            game.Pids.Where((pid, i) => same(pid, game.Starts.ElementAtOrDefault(i)));

        /// <summary>The processes all <paramref name="games"/> but <paramref name="exceptKey"/>'s hold frozen.</summary>
        internal static HashSet<int> Held(IEnumerable<SuspendedGame> games, string? exceptKey, Func<int, long, bool> same) =>
            games.Where(g => g.Key != exceptKey).SelectMany(g => StillThere(g, same)).ToHashSet();

        /// <summary>
        /// Takes the games that are gone off the list, and gives them. A game listed twice (older builds could add one
        /// twice) keeps its first entry; the second isn't among those gone.
        /// </summary>
        internal static List<SuspendedGame> TakeGone(List<SuspendedGame> games, Func<SuspendedGame, bool> alive)
        {
            var seen = new HashSet<string>();
            games.RemoveAll(g => !seen.Add(g.Key));
            var gone = new List<SuspendedGame>();
            games.RemoveAll(g =>
            {
                if (alive(g)) return false;
                gone.Add(g);
                return true;
            });
            return gone;
        }

        // ── Freezing and letting go ─────────────────────────────────

        /// <summary>
        /// The game counts as frozen: something of it is, and the process with its window is among that. Without that one the
        /// game would keep running unseen behind a Quick Resume entry. A game without a window (still starting, as the device
        /// goes to sleep) must be frozen whole: any process that was missed could be the game itself.
        /// </summary>
        /// <param name="windowPid">The process with the game's window, or 0 when it has none.</param>
        /// <param name="missed">Those Windows didn't let Scarlett freeze.</param>
        /// <param name="running">Whether one of them still runs: a launcher that has ended meanwhile leaves nothing running.</param>
        internal static bool FreezeHolds(uint windowPid, IReadOnlyCollection<int> frozen, IEnumerable<int> missed, Func<int, bool> running) =>
            frozen.Count > 0 && (windowPid != 0 ? frozen.Contains((int)windowPid) : !missed.Any(running));

        /// <summary>
        /// Whether a freeze that didn't hold (<see cref="FreezeHolds"/>) failed because the game runs as administrator, which
        /// the player can turn off. Windows lets a program freeze only what runs at its own level or below. Only a process
        /// read as elevated counts: when it can't be read, or Scarlett is elevated too, the reason is another one.
        /// </summary>
        /// <param name="windowPid">The process with the game's window, or 0 when it has none.</param>
        /// <param name="missed">Those Windows didn't let Scarlett freeze.</param>
        /// <param name="elevated">Whether one runs as administrator, null when that can't be read.</param>
        /// <param name="scarlett">The same for Scarlett.</param>
        internal static bool RefusedAsAdministrator(int windowPid, IReadOnlyCollection<int> missed, Func<int, bool?> elevated, bool? scarlett) =>
            scarlett != true && missed.Any(pid => (windowPid == 0 || pid == windowPid) && elevated(pid) == true);

        /// <summary>What came of letting one frozen process go.</summary>
        internal enum Thaw
        {
            /// <summary>It runs again.</summary>
            Running,
            /// <summary>It has ended, which is no failure.</summary>
            Gone,
            /// <summary>It is still there and still frozen.</summary>
            Stuck,
        }

        /// <summary>
        /// Lets the game's processes go with <paramref name="thaw"/> (by index in <see cref="SuspendedGame.Pids"/>). False
        /// when the one with its window (any of them, if that isn't known) is still there but couldn't be: the game then stays
        /// frozen as it was, and those that ran again already are frozen again with <paramref name="freeze"/>.
        /// </summary>
        /// <param name="inPart">Let go of all that can be, whatever is stuck: for a freeze that is undone and leaves no entry.</param>
        internal static bool LetGo(SuspendedGame game, Func<int, Thaw> thaw, Action<int> freeze, bool inPart = false)
        {
            // The window's process first: with it stuck, the others are better left frozen beside it.
            int window = game.WindowPid == 0 ? -1 : game.Pids.IndexOf(game.WindowPid);
            var running = new List<int>();
            bool stuck = false;
            foreach (int i in Enumerable.Range(0, game.Pids.Count).OrderBy(i => i != window))
            {
                var came = thaw(i);
                if (came == Thaw.Running) running.Add(i);
                if (came != Thaw.Stuck || (window >= 0 && i != window)) continue; // a helper that is stuck beside a game that runs
                stuck = true;
                if (inPart) continue;
                running.ForEach(freeze);
                return false;
            }
            return !stuck;
        }

        /// <summary>
        /// Games whose threads that run on in a freeze are left running, by their program's file name (which covers every
        /// store's copy). Forza Horizon 6: with its seven stopped too, it closed a few seconds after the resume each time it
        /// had been suspended for more than a few minutes, also without any sleep (Legion Go 2, 2026-12-27 and 28). With
        /// them running it had come back from such suspends.
        /// </summary>
        private static readonly string[] ThreadsRunOn = { "ForzaHorizon6.exe" };

        /// <summary>Whether what runs on in this frozen program is stopped too. Not in one that can't be read: that costs some memory, the other way could cost the game.</summary>
        /// <param name="program">The program the process runs, with or without its path; null when it can't be read.</param>
        internal static bool StopsRunning(string? program) =>
            program != null && !RunsOn(program);

        /// <summary>Whether this is a game whose threads run on while it is suspended, which bring its memory back all the time (<see cref="KeepClearWait"/>).</summary>
        /// <param name="program">The program the process runs, with or without its path; null when it can't be read.</param>
        internal static bool RunsOn(string? program) =>
            program != null && ThreadsRunOn.Contains(program[(program.LastIndexOfAny(new[] { '\\', '/' }) + 1)..], StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Stops the threads that run on in a frozen process, unless it is one of the games that need them
        /// (<see cref="StopsRunning"/>). Only those nothing has stopped yet: the others, held by the freeze or by the game
        /// itself, are left as they were. Looks again after stopping some, since one of them may have started another; three
        /// times at most.
        /// </summary>
        /// <param name="program">The program the process runs, with or without its path; null when it can't be read.</param>
        /// <param name="threads">The threads there are now, by ID.</param>
        /// <param name="stop">Stops one once more, and gives how many times it was stopped before; below 0 when it couldn't.</param>
        /// <param name="letGo">Takes one of those stops back.</param>
        /// <returns>Those that ran and were stopped, and how many couldn't be looked at the last time.</returns>
        internal static (List<int> Stopped, int Failed) StopRunning(string? program, Func<IReadOnlyCollection<int>> threads, Func<int, int> stop, Func<int, int> letGo)
        {
            var stopped = new List<int>();
            int failed = 0;
            if (!StopsRunning(program)) return (stopped, failed);
            for (int look = 0; look < 3; look++)
            {
                int before = stopped.Count;
                failed = 0;
                foreach (int id in threads().Except(stopped).ToList())
                {
                    int times = stop(id);
                    if (times == 0) stopped.Add(id);
                    else if (times > 0) letGo(id);
                    else failed++;
                }
                if (stopped.Count == before) break;
            }
            return (stopped, failed);
        }

        // ── Memory that comes back ──────────────────────────────────

        /// <summary>How much of a frozen process has to be back in RAM before it is worth moving out again.</summary>
        internal const long CameBackBytes = 256L << 20;

        /// <summary>After a wake (or Scarlett's start) the memory is left alone this long: the player may be about to resume the game, and everything else is starting too.</summary>
        internal static readonly TimeSpan MoveOutSettle = TimeSpan.FromSeconds(20);

        /// <summary>
        /// The longest wait between two times for the same process. It starts at a minute and doubles each time: a game that
        /// starts takes graphics memory bit by bit, but where something keeps bringing the memory back, Scarlett doesn't fight it.
        /// </summary>
        internal static readonly TimeSpan MoveOutEvery = TimeSpan.FromMinutes(10);

        /// <summary>A frozen process holds RAM again that was moved out when its game was suspended, and it is time to move it out once more.</summary>
        /// <param name="holds">The RAM it holds now (bytes).</param>
        /// <param name="left">What was left the last time, which can't be moved out; 0 when there was none.</param>
        /// <param name="forSleep">Frozen for a sleep: its memory stays in RAM on purpose (<see cref="SuspendedGame.FrozenForSleep"/>).</param>
        /// <param name="sinceWake">Since the last wake, or since Scarlett started when there was none.</param>
        /// <param name="sinceChange">Since the last wake, or since a game started, was suspended or was resumed, whichever was later.</param>
        /// <param name="last">How long ago it was last moved out again, and how many times since the change before that; null for never.</param>
        internal static bool MoveOutAgain(long holds, long left, bool forSleep, bool displayOff, TimeSpan sinceWake, TimeSpan sinceChange, (TimeSpan Ago, int Times)? last)
        {
            if (forSleep || displayOff || sinceWake < MoveOutSettle || holds - left < CameBackBytes) return false;
            if (last is not { } moved || moved.Ago > sinceChange) return true;
            return moved.Ago >= TimeSpan.FromMinutes(Math.Min(MoveOutEvery.TotalMinutes, Math.Pow(2, moved.Times - 1)));
        }

        // ── A game that brings its memory back all the time ──────────

        /// <summary>What a game whose threads run on should hold at most when it is moved out of RAM again.</summary>
        internal const long KeepClearBytes = 20L << 20;

        /// <summary>
        /// The shortest and longest wait between two times. Measured with a stand-in in a VM that held 140 MB on average when
        /// cleared every 30 seconds: 31 MB every second and 17 MB every half second, which took a percent of one core for the
        /// clearing and about 5 more in the game, and wrote next to nothing to the drive.
        /// </summary>
        internal static readonly TimeSpan KeepClearShortest = TimeSpan.FromSeconds(0.5), KeepClearLongest = TimeSpan.FromSeconds(10);

        /// <summary>How long to wait until the next time: sooner when it held more than <see cref="KeepClearBytes"/>, later when less, at most twice as long as before.</summary>
        /// <param name="held">What it held just now, after <paramref name="waited"/>.</param>
        internal static TimeSpan KeepClearWait(long held, TimeSpan waited)
        {
            double next = waited.TotalSeconds * Math.Min(2, (double)KeepClearBytes / Math.Max(1, held));
            return TimeSpan.FromSeconds(Math.Clamp(next, KeepClearShortest.TotalSeconds, KeepClearLongest.TotalSeconds));
        }

        /// <summary>Not with the screen off (the device sleeps, or is about to), nor right after a wake.</summary>
        internal static bool MayKeepClear(bool displayOff, TimeSpan sinceWake) => !displayOff && sinceWake >= MoveOutSettle;

        // Trimming can release physical pages, never commit. Keep a larger fraction
        // available on small devices. Only severe pressure shortens the shared cooldown.
        internal static bool ShouldTrim(bool forSleep, long total, long available, long workingSet, TimeSpan sinceTrim)
        {
            if (forSleep || total <= 0 || available < 0 || available > total ||
                workingSet < CameBackBytes || workingSet > total) return false;
            long reserve = Math.Min(total / 4, 4L << 30);
            long critical = Math.Min(total / 8, 1L << 30);
            var cooldown = available < critical ? TimeSpan.FromSeconds(15) : TimeSpan.FromMinutes(2);
            return available < reserve && sinceTrim >= cooldown;
        }

        // ── Room for the next game ──────────────────────────────────

        /// <summary>Commit kept free for the next game (big games commit 8–10 GB).</summary>
        internal const long ReserveBytes = 10L << 30;

        /// <summary>
        /// Memory Windows can still promise (bytes): RAM + the page file at the size it can grow to, minus what
        /// everything holds. A Windows-managed page file grows on its own up to 3× RAM (and 1/8 of the drive),
        /// as long as there's free space on the drive, so its current size isn't the limit.
        /// </summary>
        /// <param name="limitNow">RAM + the page file at its size now.</param>
        /// <param name="free">What of that nothing holds.</param>
        /// <param name="growsOn">The drive of a page file Windows manages; null for one with a fixed size, or when the drive can't be read.</param>
        internal static long FreeCommit(long limitNow, long free, long ram, (long Size, long Free)? growsOn)
        {
            long used = limitNow - free;
            long limit = limitNow;
            if (growsOn is { } drive)
            {
                long pfNow = Math.Max(0, limitNow - ram);
                long pfMax = Math.Min(3 * ram, drive.Size / 8);
                pfMax = Math.Min(pfMax, pfNow + Math.Max(0, drive.Free - (2L << 30))); // keep 2 GB of disk free
                limit = ram + Math.Max(pfNow, pfMax);
            }
            return limit - used;
        }

        // A close request can discard unsaved progress. Only the player can decide which game to exit.
        internal static bool MayLaunch(bool hasSuspended, long freeCommit) =>
            !hasSuspended || (freeCommit != long.MaxValue && freeCommit >= ReserveBytes);

        // ── The controller and other devices ────────────────────────

        private static readonly TimeSpan WakeDeviceWindow = TimeSpan.FromSeconds(3);

        /// <summary>
        /// A device change now belongs to the device going to sleep or waking: the built-in controller went away with it.
        /// Modern Standby can deliver device notifications on either side of display wake.
        /// </summary>
        /// <param name="sinceWake">Since the last wake, or null when there was none.</param>
        internal static bool Waking(bool displayOff, TimeSpan? sinceWake) => displayOff || sinceWake < WakeDeviceWindow;

        /// <summary>
        /// Notes for each frozen game that it missed a device change. True means the built-in controller needs to be
        /// reconnected for it, which a later change of another device doesn't take back.
        /// </summary>
        internal static void MarkMissed(Dictionary<string, bool> missed, IEnumerable<string> keys, bool reconnect)
        {
            foreach (var key in keys)
            {
                if (reconnect) missed[key] = true;
                else missed.TryAdd(key, false);
            }
        }

        /// <summary>What a resumed game needs to find its controller again.</summary>
        internal enum ControllerStep
        {
            Nothing,
            /// <summary>Switched off before the game was frozen for sleep: switch it on, now that the game runs.</summary>
            SwitchOn,
            /// <summary>Steam Input missed it going and coming back: see whether it needs a reconnect (<see cref="ControllerReturnRules"/>).</summary>
            Reconnect,
            /// <summary>Tell the game's windows that devices changed.</summary>
            TellWindows,
        }

        /// <param name="switchedOff">The controller was switched off before the game was frozen for sleep.</param>
        /// <param name="missed">The game missed a device change while it was frozen.</param>
        /// <param name="reconnect">That was the built-in controller (<see cref="MarkMissed"/>).</param>
        /// <param name="takesReconnect">
        /// The game runs through Steam (Steam Input needs the reconnect), or the device reconnects for every game
        /// (<see cref="Devices.IControllerPower.ReconnectsEveryGame"/>). Elsewhere other games (Xbox, Epic…) find the
        /// controller through Windows on their own; their windows are only told again that devices changed.
        /// </param>
        /// <param name="stillThere">The game has a window, or a process of it still runs. Asked only where it decides.</param>
        internal static ControllerStep AfterResume(bool switchedOff, bool missed, bool reconnect, bool takesReconnect, Func<bool> stillThere)
        {
            if (switchedOff && stillThere()) return ControllerStep.SwitchOn;
            if (reconnect && takesReconnect && stillThere()) return ControllerStep.Reconnect;
            return missed ? ControllerStep.TellWindows : ControllerStep.Nothing;
        }

        /// <summary>
        /// How long a resumed game runs, from answering again, before the built-in controller is reconnected for it: time to
        /// handle the device changes it missed while frozen.
        /// </summary>
        private static readonly TimeSpan ReconnectSettle = TimeSpan.FromSeconds(2);

        /// <summary>How much longer the game needs to settle; zero or less when it has.</summary>
        /// <param name="sinceThaw">Since it was let go.</param>
        /// <param name="answeredAfterMs">How long after that it answered, or null when it didn't.</param>
        internal static TimeSpan SettleLeft(TimeSpan sinceThaw, long? answeredAfterMs) =>
            ReconnectSettle - (sinceThaw - TimeSpan.FromMilliseconds(answeredAfterMs ?? 0));

        /// <summary>
        /// How often the controller is reconnected for a resumed Steam game at most: once, and once more only when Steam
        /// clearly gave it to another app. Every reconnect shows as the controller connecting again.
        /// </summary>
        private const int ReconnectAttempts = 2;

        /// <param name="attempt">The reconnects so far, this one included.</param>
        internal static bool ReconnectAgain(SteamActivation.Outcome outcome, int attempt) =>
            outcome == SteamActivation.Outcome.OtherApp && attempt < ReconnectAttempts;
    }
}
