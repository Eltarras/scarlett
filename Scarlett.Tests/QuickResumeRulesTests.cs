using Scarlett.Models;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Scarlett.Services.QuickResumeRules;

namespace Scarlett.Tests
{
    /// <summary>
    /// What Quick Resume decides about frozen games. A mistake here loses a game's progress, or leaves it running unseen or
    /// frozen for good.
    /// </summary>
    public class QuickResumeRulesTests
    {
        [Fact]
        public void FreezeReservationLastsUntilListedOrRolledBack()
        {
            var changing = new HashSet<string>();
            var games = new List<SuspendedGame>();
            Assert.True(TryReserve("one", games, changing));
            Assert.False(TryReserve("one", games, changing));
            Assert.True(TryReserve("two", games, changing));
            changing.Remove("one");
            Assert.True(TryReserve("one", games, changing));
            games.Add(new SuspendedGame { Key = "one" });
            changing.Remove("one");
            Assert.False(TryReserve("one", games, changing));
        }

        [Theory]
        [InlineData(1, 1, true, 1)]
        [InlineData(0, 0, true, 1)]
        [InlineData(-1, 1, true, 2)]
        [InlineData(-1, -1, false, 2)]
        public void ThreadReleaseStopsAtFirstSuccess(int first, int next, bool success, int expected)
        {
            int calls = 0;
            Assert.Equal(success, ReleaseThread(() => ++calls == 1 ? first : next));
            Assert.Equal(expected, calls);
        }

        private const long GB = 1L << 30;
        private const long Second = 10_000_000; // in ticks

        [Theory]
        [InlineData(16, 4096, 1024, 120, false)]
        [InlineData(16, 2048, 1024, 120, true)]
        [InlineData(8, 2048, 1024, 120, false)]
        [InlineData(8, 2047, 1024, 120, true)]
        [InlineData(16, 1024, 1024, 15, false)]
        [InlineData(16, 1023, 1024, 15, true)]
        [InlineData(16, 1023, 1024, 14, false)]
        [InlineData(16, 2047, 1024, 120, true)]
        [InlineData(32, 4096, 1024, 600, false)]
        [InlineData(64, 4096, 1024, 600, false)]
        [InlineData(8, 0, 256, 120, true)]
        [InlineData(32, 256, 255, 120, false)]
        [InlineData(32, 1024, 8192, 119, false)]
        [InlineData(0, 0, 1024, 120, false)]
        [InlineData(16, -1, 1024, 120, false)]
        [InlineData(16, 1, 32768, 120, false)]
        public void TrimOnlyUnderPressureAndNeverForSleep(long ram, long freeMb, long setMb, int seconds, bool trim)
        {
            var elapsed = TimeSpan.FromSeconds(seconds);
            Assert.Equal(trim, ShouldTrim(false, ram * GB, freeMb << 20, setMb << 20, elapsed));
            Assert.False(ShouldTrim(true, ram * GB, freeMb << 20, setMb << 20, elapsed));
        }

        // Read real Windows counters without suspending a game or forcing memory pressure on the test PC.
        [Fact]
        public void WindowsMemorySamplesAllowAtMostOneTrimInABurst()
        {
            if (!OperatingSystem.IsWindows()) return;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            TimeSpan? last = null;
            int attempts = 0;
            for (int i = 0; i < 1000; i++)
            {
                var sample = new MemoryStatus { Length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MemoryStatus>() };
                Assert.True(GlobalMemoryStatusEx(ref sample));
                Assert.InRange(sample.Available, 0L, sample.Total);
                var elapsed = last == null ? TimeSpan.MaxValue : clock.Elapsed - last.Value;
                if (!ShouldTrim(false, sample.Total, sample.Available, GB, elapsed)) continue;
                attempts++;
                last = clock.Elapsed;
            }
            Assert.InRange(attempts, 0, 1);
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length, Load;
            public long Total, Available, CommitLimit, CommitFree, Virtual, VirtualFree, Extended;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        private static SuspendedGame Game(string key, params int[] pids) =>
            new() { Key = key, Name = key, Pids = pids.ToList(), Starts = pids.Select(p => p * Second).ToList() };

        // ── Memory that comes back ──────────────────────────────────

        private const long MB = 1L << 20;

        private static bool Again(long holds, long left = 0, bool forSleep = false, bool displayOff = false, int wakeSeconds = 60, int? lastSeconds = null, int? changeSeconds = null, int times = 1) =>
            MoveOutAgain(holds, left, forSleep, displayOff, TimeSpan.FromSeconds(wakeSeconds), TimeSpan.FromSeconds(changeSeconds ?? wakeSeconds),
                lastSeconds is int s ? (TimeSpan.FromSeconds(s), times) : null);

        [Fact]
        public void MemoryThatCameBackToASuspendedGameIsMovedOutAgain()
        {
            Assert.True(Again(3828 * MB));
            Assert.True(Again(256 * MB));
            Assert.False(Again(255 * MB)); // not worth it
            Assert.False(Again(7 * MB));
        }

        [Fact]
        public void AGameFrozenForASleepKeepsItsMemory() => Assert.False(Again(3828 * MB, forSleep: true));

        [Fact]
        public void NothingIsMovedOutWithTheScreenOffOrRightAfterAWake()
        {
            Assert.False(Again(3828 * MB, displayOff: true));
            Assert.False(Again(3828 * MB, wakeSeconds: 19));
            Assert.True(Again(3828 * MB, wakeSeconds: 20));
        }

        [Fact]
        public void WhatCantBeMovedOutIsNotTriedForever()
        {
            Assert.False(Again(400 * MB, left: 300 * MB, lastSeconds: 3600, wakeSeconds: 7200));
            Assert.True(Again(600 * MB, left: 300 * MB, lastSeconds: 3600, wakeSeconds: 7200));
        }

        [Theory]
        [InlineData(1, 60)]
        [InlineData(2, 120)]
        [InlineData(3, 240)]
        [InlineData(4, 480)]
        [InlineData(5, 600)] // ten minutes at most
        [InlineData(2000, 600)]
        public void MemoryThatKeepsComingBackIsMovedOutLessAndLessOften(int times, int wait)
        {
            Assert.False(Again(3828 * MB, wakeSeconds: 7200, lastSeconds: wait - 1, times: times));
            Assert.True(Again(3828 * MB, wakeSeconds: 7200, lastSeconds: wait, times: times));
        }

        [Fact]
        public void AfterASleepOrAnotherGameStartsItIsMovedOutAtOnce()
        {
            Assert.True(Again(3828 * MB, wakeSeconds: 25, lastSeconds: 60, times: 9));
            Assert.True(Again(1099 * MB, wakeSeconds: 7200, changeSeconds: 10, lastSeconds: 20, times: 9));
            Assert.False(Again(1099 * MB, wakeSeconds: 7200, changeSeconds: 30, lastSeconds: 20, times: 9)); // done since
        }

        // ── A game that brings its memory back all the time ──────────

        [Theory]
        [InlineData(20, 2.0, 2.0)]  // just right
        [InlineData(40, 4.0, 2.0)]  // twice too much: twice as often
        [InlineData(10, 2.0, 4.0)]
        [InlineData(0, 2.0, 4.0)]   // at most twice as long at a time
        [InlineData(180, 2.0, 0.5)] // never more often than every half second
        [InlineData(1, 8.0, 10.0)]  // nor less often than every ten
        public void MemoryIsClearedAsOftenAsItTakesToHoldLittle(int heldMb, double waited, double next) =>
            Assert.Equal(next, KeepClearWait(heldMb * MB, TimeSpan.FromSeconds(waited)).TotalSeconds, 3);

        [Theory]
        [InlineData(false, 20, true)]
        [InlineData(false, 19, false)] // just woken
        [InlineData(true, 3600, false)]
        public void MemoryIsNotKeptClearWithTheScreenOffOrRightAfterAWake(bool displayOff, int wakeSeconds, bool may) =>
            Assert.Equal(may, MayKeepClear(displayOff, TimeSpan.FromSeconds(wakeSeconds)));

        [Theory]
        [InlineData(@"C:\XboxGames\Forza Horizon 6\Content\forzahorizon6.exe", true)]
        [InlineData(@"C:\XboxGames\Forza Horizon 5\Content\ForzaHorizon5.exe", false)]
        [InlineData(null, false)] // can't be read: left as it is
        public void OnlyAGameWhoseThreadsRunOnIsKeptClear(string? program, bool runsOn) => Assert.Equal(runsOn, RunsOn(program));

        // ── Is it still the frozen game ─────────────────────────────

        [Fact]
        public void AccessDeniedKeepsTheCardUntilWeKnowTheProcessHasGone()
        {
            Assert.True(PossiblyHeld(null, 123));
            Assert.False(PossiblyHeld(0, 123));
            Assert.False(PossiblyHeld(124, 123));
            Assert.False(PossiblyHeld(null, 0));
        }

        [Fact]
        public void NeverActOnAnUnverifiedOrRecycledPid()
        {
            Assert.False(SameProcess(100 * Second, 0));
            Assert.False(SameProcess(100 * Second + 1, 100 * Second));
        }

        [Theory]
        [InlineData(100 * Second, 100 * Second, true)]
        [InlineData(100 * Second + Second - 1, 100 * Second, false)]
        [InlineData(100 * Second - Second + 1, 100 * Second, false)]
        [InlineData(101 * Second, 100 * Second, false)]               // another process that was given the same ID
        [InlineData(99 * Second, 100 * Second, false)]
        [InlineData(0L, 100 * Second, false)]                         // gone
        [InlineData(0L, 0L, false)]
        [InlineData(100 * Second, 0L, false)]                          // saved by an older build, without a start time
        public void AProcessIsTheGamesOnlyWhenItStartedWhenTheGamesDid(long now, long recorded, bool same) =>
            Assert.Equal(same, SameProcess(now, recorded));

        [Fact]
        public void EachProcessIsComparedWithItsOwnStart()
        {
            var game = Game("a", 5, 6, 7);
            game.Starts.RemoveAt(2); // an older build could save fewer
            var asked = new List<(int, long)>();
            var there = StillThere(game, (pid, start) => { asked.Add((pid, start)); return pid != 6; }).ToList();
            Assert.Equal(new[] { 5, 7 }, there);
            Assert.Equal(new[] { (5, 5 * Second), (6, 6 * Second), (7, 0L) }, asked);
        }

        [Fact]
        public void OtherGamesProcessesAreHeldButNotTheGamesOwnOrEndedOnes()
        {
            // Two games on one emulator run as the same program: freezing or closing one must not touch the other's.
            var games = new[] { Game("a", 1, 2), Game("b", 3, 4), Game("c", 5) };
            Assert.Equal(new[] { 1, 2, 5 }, Held(games, "b", (_, _) => true).Order());
            Assert.Equal(new[] { 1, 3, 4, 5 }, Held(games, null, (pid, _) => pid != 2).Order());
        }

        [Fact]
        public void OnlyGamesThatAreGoneLeaveTheList()
        {
            var twice = Game("a", 9);
            var games = new List<SuspendedGame> { Game("a", 1), Game("b", 2), twice, Game("c", 3) };
            var gone = TakeGone(games, g => g.Key != "b");
            Assert.Equal(new[] { "a", "c" }, games.Select(g => g.Key));
            Assert.Equal(1, games[0].Pids[0]); // the first entry of a game listed twice stays
            // The second one hasn't ended: telling plugins that its game has would be wrong.
            Assert.Equal("b", Assert.Single(gone).Key);
        }

        // ── Why a freeze didn't hold ────────────────────────────────

        [Theory]
        [InlineData(5, true, false, true)]
        [InlineData(5, false, false, false)]
        [InlineData(5, null, false, false)]  // can't be read: Windows' refusal is all that is known
        [InlineData(5, true, true, false)]   // Scarlett runs as administrator too: it isn't that
        [InlineData(5, true, null, true)]
        [InlineData(0, true, false, true)]   // no window: any that was refused could be the game
        [InlineData(6, true, false, false)]  // the one with the window wasn't refused
        public void AGameThatRunsAsAdministratorIsNamedAsTheReason(int windowPid, bool? game, bool? scarlett, bool named) =>
            Assert.Equal(named, RefusedAsAdministrator(windowPid, new[] { 5 }, pid => pid == 5 ? game : null, scarlett));

        [Fact]
        public void AnElevatedHelperIsNotTheReasonWhenTheGameItselfIsNot() =>
            Assert.False(RefusedAsAdministrator(5, new[] { 4, 5 }, pid => pid == 4, false));

        // ── Freezing and letting go ─────────────────────────────────

        [Theory]
        [InlineData(7u, new[] { 5, 7 }, true)]
        [InlineData(7u, new[] { 5, 6 }, false)]  // the one with the window still runs: the game plays on unseen
        [InlineData(0u, new[] { 5 }, true)]      // no window yet
        [InlineData(0u, new int[0], false)]
        [InlineData(7u, new int[0], false)]
        public void AGameIsFrozenOnlyWithTheProcessThatHasItsWindow(uint window, int[] frozen, bool holds) =>
            Assert.Equal(holds, FreezeHolds(window, frozen, Array.Empty<int>(), _ => true));

        [Theory]
        // What was frozen, what Windows refused, and which of that still runs.
        [InlineData(0u, new[] { 5 }, new[] { 6 }, new[] { 6 }, false)]        // no window yet: 6 could be the game, playing on unseen
        [InlineData(0u, new[] { 5 }, new[] { 6, 7 }, new[] { 7 }, false)]
        [InlineData(0u, new[] { 5 }, new[] { 6 }, new int[0], true)]          // a launcher that has ended is no game left running
        [InlineData(5u, new[] { 5 }, new[] { 6 }, new[] { 6 }, true)]         // the game is frozen, only a helper runs on
        public void WithoutAWindowNothingOfTheGameMayRunOn(uint window, int[] frozen, int[] missed, int[] running, bool holds) =>
            Assert.Equal(holds, FreezeHolds(window, frozen, missed, running.Contains));

        [Theory]
        // Processes 1, 2, 3; which has the window (0: not known); what comes of each; whether the game was let go; the order tried;
        // which are frozen again.
        [InlineData(2, "RRR", true, "2 1 3", "")]
        [InlineData(2, "RSR", false, "2", "")]       // the window's process is stuck: the others stay frozen beside it
        [InlineData(2, "SRS", true, "2 1 3", "")]    // only helpers are stuck
        [InlineData(2, "RGR", true, "2 1 3", "")]    // it ended meanwhile
        [InlineData(0, "RRR", true, "1 2 3", "")]
        [InlineData(0, "RSR", false, "1 2", "1")]    // 2 could be the game: off the list, it would stay frozen for good
        [InlineData(0, "RRS", false, "1 2 3", "1 2")]
        [InlineData(0, "SSS", false, "1", "")]
        [InlineData(0, "GSG", false, "1 2", "")]     // one that has ended wasn't let go
        [InlineData(0, "GRG", true, "1 2 3", "")]    // a launcher and a helper that have ended are no failure
        [InlineData(0, "GGG", true, "1 2 3", "")]
        public void AGameIsLetGoAsAWholeOrStaysFrozen(int window, string outcomes, bool letGo, string order, string again) =>
            Assert.Equal((letGo, order, again), LetGoOf(window, outcomes, inPart: false));

        [Theory]
        [InlineData(2, "RSR", "2 1 3")]
        [InlineData(0, "RSR", "1 2 3")]
        public void AFreezeThatIsUndoneLetsGoOfAllThatCanBe(int window, string outcomes, string order) =>
            // There is no entry for it: what isn't let go now stays frozen for good.
            Assert.Equal((false, order, ""), LetGoOf(window, outcomes, inPart: true));

        private static (bool LetGo, string Order, string Again) LetGoOf(int window, string outcomes, bool inPart)
        {
            var game = Game("a", 1, 2, 3);
            game.WindowPid = window;
            var tried = new List<int>();
            var again = new List<int>();
            bool letGo = LetGo(game, i =>
            {
                tried.Add(game.Pids[i]);
                return outcomes[i] switch { 'R' => Thaw.Running, 'G' => Thaw.Gone, _ => Thaw.Stuck };
            }, i => again.Add(game.Pids[i]), inPart);
            return (letGo, string.Join(" ", tried), string.Join(" ", again));
        }

        // ── Room for the next game ──────────────────────────────────

        [Theory]
        // RAM, page file now, held by everything; the drive's size and free space (0: the page file can't grow); what is left, in GB.
        [InlineData(24, 8, 20, 0, 0, 12)]
        [InlineData(24, 8, 20, 1000, 500, 76)]   // three times the RAM: 24 + 72 - 20
        [InlineData(24, 8, 20, 400, 300, 54)]    // an eighth of the drive: 24 + 50 - 20
        [InlineData(24, 8, 20, 1000, 12, 22)]    // the drive is nearly full, and 2 GB of it stay free: 24 + 8 + 10 - 20
        [InlineData(24, 8, 20, 1000, 1, 12)]     // full: the page file stays as it is
        [InlineData(24, 40, 20, 160, 100, 44)]   // already larger than an eighth of the drive
        [InlineData(24, 0, 30, 0, 0, -6)]
        public void ThePageFileCountsAtTheSizeItCanGrowTo(int ram, int pageFile, int used, int drive, int driveFree, int left)
        {
            long limit = (ram + pageFile) * GB;
            Assert.Equal(left * GB, FreeCommit(limit, limit - used * GB, ram * GB, drive == 0 ? null : (drive * GB, driveFree * GB)));
        }

        [Theory]
        [InlineData(true, 9 * GB, false)]
        [InlineData(true, 10 * GB, true)]
        [InlineData(true, long.MaxValue, false)]
        [InlineData(false, 0, true)]
        public void LowOrUnknownCommitBlocksTheLaunchInsteadOfClosingGames(bool held, long free, bool allowed) =>
            Assert.Equal(allowed, MayLaunch(held, free));

        [Fact]
        public void ExclusionsArePerGameAndPreserveOlderOptOuts()
        {
            string[] old = { "steam:1" };
            string[] excluded = { "steam:2" };
            Assert.True(Excluded("steam:1", old, excluded));
            Assert.True(Excluded("steam:2", old, excluded));
            Assert.False(Excluded("epic:2", old, excluded));
        }

        // ── The controller and other devices ────────────────────────

        [Theory]
        [InlineData(true, null, true)]
        [InlineData(true, 60_000, true)]
        [InlineData(false, 2999, true)]
        [InlineData(false, 3000, false)]
        [InlineData(false, null, false)]         // it hasn't slept yet
        public void ADeviceChangeAroundASleepIsTheBuiltInController(bool displayOff, int? sinceWakeMs, bool waking) =>
            Assert.Equal(waking, Waking(displayOff, sinceWakeMs is int ms ? TimeSpan.FromMilliseconds(ms) : null));

        [Fact]
        public void AnotherDevicesChangeDoesNotTakeBackThatTheControllerWasMissed()
        {
            var missed = new Dictionary<string, bool>();
            MarkMissed(missed, new[] { "a", "b" }, reconnect: false);
            Assert.Equal(new Dictionary<string, bool> { ["a"] = false, ["b"] = false }, missed);
            MarkMissed(missed, new[] { "a" }, reconnect: true);
            MarkMissed(missed, new[] { "a", "b" }, reconnect: false);
            Assert.Equal(new Dictionary<string, bool> { ["a"] = true, ["b"] = false }, missed);
        }

        [Theory]
        // switched off for sleep, missed a change, it was the controller, a Steam game (or a device that reconnects for all), still there
        [InlineData(true, true, true, true, true, ControllerStep.SwitchOn)]      // never a reconnect on top
        [InlineData(true, false, false, false, true, ControllerStep.SwitchOn)]
        [InlineData(false, true, true, true, true, ControllerStep.Reconnect)]
        [InlineData(false, true, true, false, true, ControllerStep.TellWindows)] // Xbox, Epic: Windows tells them
        [InlineData(false, true, false, true, true, ControllerStep.TellWindows)] // a headset, not the controller
        [InlineData(false, false, false, true, true, ControllerStep.Nothing)]
        [InlineData(true, true, true, true, false, ControllerStep.TellWindows)]  // the game ended as it woke
        [InlineData(true, false, false, true, false, ControllerStep.Nothing)]
        public void AResumedGameGetsWhatItsControllerNeeds(bool switchedOff, bool missed, bool reconnect, bool takesReconnect, bool there, object step) =>
            Assert.Equal((ControllerStep)step, AfterResume(switchedOff, missed, reconnect, takesReconnect, () => there));

        [Fact]
        public void WhetherTheGameIsStillThereIsOnlyAskedWhereItDecides()
        {
            // Asking looks at each of its processes, and logs those that have ended.
            Assert.Equal(ControllerStep.TellWindows, AfterResume(false, true, true, takesReconnect: false, () => throw new InvalidOperationException("asked")));
            Assert.Equal(ControllerStep.Nothing, AfterResume(false, false, false, takesReconnect: true, () => throw new InvalidOperationException("asked")));
        }

        [Theory]
        [InlineData(1500, 1000L, 1500)]
        [InlineData(3000, 1000L, 0)]
        [InlineData(5000, 1000L, -2000)]
        [InlineData(500, null, 1500)]            // it never answered: from when it was let go
        public void AGameRunsForTwoSecondsBeforeItsControllerIsReconnected(int sinceThawMs, long? answeredMs, int leftMs) =>
            Assert.Equal(TimeSpan.FromMilliseconds(leftMs), SettleLeft(TimeSpan.FromMilliseconds(sinceThawMs), answeredMs));

        [Theory]
        [InlineData("OtherApp", 1, true)]
        [InlineData("OtherApp", 2, false)]
        [InlineData("Took", 1, false)]
        [InlineData("Settled", 1, false)]        // each reconnect shows, and can crash a Unity game
        [InlineData("Unsettled", 1, false)]
        public void TheControllerIsReconnectedOnceMoreOnlyWhenSteamGaveItToAnotherApp(string outcome, int attempt, bool again) =>
            Assert.Equal(again, ReconnectAgain(Enum.Parse<SteamActivation.Outcome>(outcome), attempt));

        // ── Steam's log after a reconnect ───────────────────────────

        private const string Opened = "[2026-12-13 18:40:25] Controller PollState Changed from 0 to 1\n";
        private const string Closed = "[2026-12-13 18:39:50] Controller PollState Changed from 1 to 0\n";

        private static string ActivationFor(string app) => $"[2026-12-13 18:15:28] Queueing activation for controller: 0 app: {app}\n";

        /// <summary>Follows the log for app 77 (4 s of quiet, 8 s at most): what Steam wrote by which half second.</summary>
        private static string Follow(params (double At, string Wrote)[] log)
        {
            var activation = new SteamActivation("77", TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8));
            for (double at = 0; at < 20; at += 0.5)
                if (activation.Read(string.Concat(log.Where(l => l.At == at).Select(l => l.Wrote)), TimeSpan.FromSeconds(at)) is { } result)
                    return FormattableString.Invariant($"{result.Outcome} {result.App} {at}");
            return "never";
        }

        [Fact]
        public void SteamTakingTheControllerForTheGameEndsTheWait()
        {
            Assert.Equal("Took 77 1.5", Follow((1, Opened), (1.5, ActivationFor("77"))));
            Assert.Equal("Took 77 2", Follow((1, Opened + ActivationFor("5")), (2, ActivationFor("77")))); // first for another app
        }

        [Fact]
        public void TheControllerHasSettledOnceItStaysOpenForFourSeconds()
        {
            Assert.Equal("Settled  5", Follow((1, Opened)));
            // It opens, fails and reopens for a few seconds: each starts the four seconds again.
            Assert.Equal("Settled  7", Follow((1, Opened), (2, Closed), (3, Opened)));
            Assert.Equal("OtherApp 5 5", Follow((1, Opened + ActivationFor("5"))));
        }

        [Fact]
        public void TheWaitEndsAfterEightSeconds()
        {
            Assert.Equal("Unsettled  8", Follow());
            Assert.Equal("Unsettled  8", Follow((1, Opened), (2, Closed)));
            Assert.Equal("OtherApp 5 8", Follow((1, ActivationFor("5"))));
        }

        // ── Threads that run on ─────────────────────────────────────

        /// <summary>Threads by ID, with how many times each is stopped; -1 for one Windows won't let Scarlett touch.</summary>
        private static (List<int> Stopped, int Failed) StopRunning(SortedDictionary<int, int> threads, Action<int>? onStop = null, string? program = @"C:\Games\Some Game\game.exe") =>
            QuickResumeRules.StopRunning(program, () => threads.Keys.ToList(),
                id =>
                {
                    if (threads[id] < 0) return -1;
                    int before = threads[id]++;
                    onStop?.Invoke(id);
                    return before;
                },
                id => threads[id]--);

        [Fact]
        public void OnlyTheThreadsThatRunOnAreStopped()
        {
            var threads = new SortedDictionary<int, int> { [1] = 1, [2] = 0, [3] = 2, [4] = 0 };
            var (stopped, failed) = StopRunning(threads);
            Assert.Equal(new[] { 2, 4 }, stopped);
            Assert.Equal(0, failed);
            // The freeze's own, and one the game had stopped itself, are as they were: letting go once must be enough.
            Assert.Equal(new[] { 1, 1, 2, 1 }, threads.Values);
        }

        [Fact]
        public void AThreadStartedMeanwhileIsStoppedToo()
        {
            var threads = new SortedDictionary<int, int> { [1] = 1, [2] = 0 };
            var (stopped, _) = StopRunning(threads, id => { if (id == 2) threads[9] = 0; });
            Assert.Equal(new[] { 2, 9 }, stopped);
            Assert.Equal(new[] { 1, 1, 1 }, threads.Values);
        }

        [Fact]
        public void AGameThatKeepsStartingThreadsIsNotFollowedForever()
        {
            var threads = new SortedDictionary<int, int> { [1] = 0 };
            var (stopped, _) = StopRunning(threads, id => threads[id + 1] = 0);
            Assert.Equal(new[] { 1, 2, 3 }, stopped);
        }

        [Fact]
        public void AThreadThatCannotBeTouchedIsCountedAndNotNoted()
        {
            var threads = new SortedDictionary<int, int> { [1] = -1, [2] = 0 };
            var (stopped, failed) = StopRunning(threads);
            Assert.Equal(new[] { 2 }, stopped);
            Assert.Equal(1, failed);
        }

        [Theory]
        [InlineData(@"C:\XboxGames\Forza Horizon 6\Content\forzahorizon6.exe")] // as Windows names it on a Legion Go 2
        [InlineData(@"D:\SteamLibrary\steamapps\common\ForzaHorizon6\ForzaHorizon6.exe")]
        [InlineData("ForzaHorizon6.exe")]
        [InlineData(null)] // can't be read: it could be Forza
        public void ForzasThreadsRunOn(string? program)
        {
            var threads = new SortedDictionary<int, int> { [1] = 1, [2] = 0, [3] = 0 };
            var (stopped, failed) = StopRunning(threads, program: program);
            Assert.Empty(stopped); // so nothing is noted with the game either
            Assert.Equal(0, failed);
            Assert.Equal(new[] { 1, 0, 0 }, threads.Values);
        }

        [Theory]
        [InlineData(@"C:\XboxGames\Forza Horizon 5\Content\ForzaHorizon5.exe")]
        [InlineData(@"C:\XboxGames\Forza Horizon 6\Content\gamelaunchhelper.exe")]
        [InlineData(@"C:\Games\ForzaHorizon6.exe\other.exe")] // the program counts, not its folder
        [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\Sekiro\sekiro.exe")]
        public void EveryOtherProgramIsStoppedCompletely(string program)
        {
            var threads = new SortedDictionary<int, int> { [1] = 1, [2] = 0, [3] = 0 };
            var (stopped, _) = StopRunning(threads, program: program);
            Assert.Equal(new[] { 2, 3 }, stopped);
            Assert.Equal(new[] { 1, 1, 1 }, threads.Values);
        }
    }
}
