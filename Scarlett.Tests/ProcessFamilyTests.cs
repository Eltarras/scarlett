using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class ProcessFamilyTests
    {
        private static readonly DateTime Launch = new(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);

        private static ProcessEntry P(uint pid, uint parent, string name, double secondsAfterLaunch) =>
            new(pid, parent, name, Launch.AddSeconds(secondsAfterLaunch));

        private static bool Any(ProcessEntry _) => true;

        [Fact]
        public void GameStartedByALauncherThatExitsIsFollowed()
        {
            var family = new ProcessFamily();
            family.Add(100, null); // what Scarlett started; its start time isn't known

            // The launcher starts the game...
            Assert.True(family.Grow(new[] { P(100, 1, "Launcher", 0), P(200, 100, "thing", 3) }, Launch, Any));
            Assert.True(family.Contains(200));
            // ...and exits. The game stays, and so does what the game starts later.
            Assert.True(family.Grow(new[] { P(200, 100, "thing", 3), P(300, 200, "thing-render", 9) }, Launch, Any));
            Assert.True(family.Contains(300));
        }

        [Fact]
        public void GrandchildrenAreFoundInOnePassWhateverTheOrder()
        {
            var family = new ProcessFamily();
            family.Add(100, Launch);
            family.Grow(new[] { P(300, 200, "thing", 4), P(200, 100, "cmd", 2), P(100, 1, "start", 0) }, Launch, Any);
            Assert.True(family.Contains(200));
            Assert.True(family.Contains(300));
        }

        [Fact]
        public void UnrelatedAndOlderProcessesAreLeftOut()
        {
            var family = new ProcessFamily();
            family.Add(100, Launch);
            var grew = family.Grow(new[]
            {
                P(100, 1, "thing", 0),
                P(50, 1, "other", -60),          // something else, still running: not this launch's to take
                P(400, 50, "notepad", 5),        // started by something else
                P(500, 100, "old", -600),      // an id the game's process number once belonged to: older than the launch
            }, Launch, Any);
            Assert.False(grew);
            Assert.False(family.Contains(400));
            Assert.False(family.Contains(500));
        }

        [Fact]
        public void AHandOverThatExitedBetweenTwoPollsIsTakenIn()
        {
            // The store client started a launcher which started the game's launcher and exited — but by the
            // poll only the launcher is left, and nothing recorded who started it (the spawn record needs
            // an elevation the app doesn't have). What it started is still the launch's: taken in, so the
            // chain goes on below it.
            var family = new ProcessFamily();
            var processes = new[] { P(300, 200, "GameLauncher", 3), P(400, 300, "Game", 6) };

            Assert.True(family.Grow(processes, Launch, Any));
            Assert.True(family.Contains(300));
            Assert.True(family.Contains(400));
        }

        [Fact]
        public void TheHandOverIsOnlyTakenInWhileNoPollEverSawItsParent()
        {
            // The parent was in no snapshot at all: it started and exited between two polls — the hand-over.
            var family = new ProcessFamily();
            var everSeen = new HashSet<uint>();
            var processes = new[] { P(300, 200, "GameLauncher", 3), P(400, 300, "Game", 6) };

            Assert.True(family.Grow(processes, Launch, Any, null, null, everSeen, Launch.AddSeconds(30)));
            Assert.True(family.Contains(300));
            Assert.True(family.Contains(400));
        }

        [Fact]
        public void AParentAPollCaughtIsNotAGoneHandOver()
        {
            // The helper was up at a poll — its id is among what the polls saw — and exited after one: not a
            // hand-over between two polls, so the dead-parent rule leaves what it started out.
            var family = new ProcessFamily();
            var everSeen = new HashSet<uint> { 200 };

            Assert.False(family.Grow(new[] { P(300, 200, "thing", 3) }, Launch, Any, null, null, everSeen, Launch.AddMinutes(5)));
            Assert.False(family.Contains(300));
        }

        [Fact]
        public void AHandOverLongAfterTheLaunchIsNotTakenIn()
        {
            // Minutes in, a program exiting is just a program exiting: the dead-parent rule only looks a short
            // way past the launch, or the family's last growth.
            var family = new ProcessFamily();

            Assert.False(family.Grow(new[] { P(300, 200, "thing", 300) }, Launch, Any, null, null, new HashSet<uint>(), Launch.AddSeconds(30)));
            Assert.False(family.Contains(300));
        }

        [Fact]
        public void WhatTheTakenInLauncherStartsLaterIsFollowed()
        {
            var family = new ProcessFamily();
            family.Grow(new[] { P(300, 200, "GameLauncher", 3) }, Launch, Any);
            Assert.True(family.Contains(300));
            // The launcher starts the game a poll later: its parent is the taken-in launcher, a member now.
            Assert.True(family.Grow(new[] { P(300, 200, "GameLauncher", 3), P(400, 300, "Game", 9) }, Launch, Any));
            Assert.True(family.Contains(400));
        }

        [Fact]
        public void ProcessesWithoutAStartTimeAreNotFollowed()
        {
            var family = new ProcessFamily();
            family.Add(100, Launch);
            Assert.False(family.Grow(new[] { new ProcessEntry(200, 100, "protected", null) }, Launch, Any));
        }

        [Fact]
        public void ProgramsThatAreNeverTheGameStopTheChain()
        {
            var family = new ProcessFamily();
            family.Add(100, Launch);
            family.Grow(new[] { P(200, 100, "msedge", 2), P(300, 200, "msedge", 3), P(400, 100, "thing", 4) }, Launch,
                process => process.Name != "msedge");
            Assert.False(family.Contains(200));
            Assert.False(family.Contains(300));
            Assert.True(family.Contains(400));
        }

        [Fact]
        public void ReusedProcessIdDoesNotPullInAStranger()
        {
            var family = new ProcessFamily();
            family.Add(100, Launch);
            family.Grow(new[] { P(100, 1, "Launcher", 0), P(200, 100, "thing", 2) }, Launch, Any);

            // The launcher exited; much later Windows gives its id to an unrelated program, which starts something.
            family.Grow(new[] { P(200, 100, "thing", 2), P(100, 1, "updater", 500), P(600, 100, "helper", 501) }, Launch, Any);
            Assert.False(family.Contains(100));
            Assert.False(family.Contains(600));
            Assert.True(family.Contains(200));
        }

        [Fact]
        public void ChildOlderThanItsParentIsNotItsChild()
        {
            var family = new ProcessFamily();
            family.Add(100, Launch.AddSeconds(30));
            // Started after the launch but before the member it names as parent: that id belonged to another process then.
            Assert.False(family.Grow(new[] { P(100, 1, "thing", 30), P(200, 100, "stale", 10) }, Launch, Any));
        }

        [Fact]
        public void NewChildrenOfAStoreClientCountWhenAsked()
        {
            var family = new ProcessFamily();
            var steam = new Dictionary<uint, DateTime?> { [50] = Launch.AddHours(-2) };
            var processes = new[] { P(50, 1, "steam", -7200), P(700, 50, "thing", 6), P(710, 50, "before", -60), P(800, 700, "thing-child", 8) };

            Assert.False(new ProcessFamily().Grow(processes, Launch, Any));
            Assert.True(family.Grow(processes, Launch, Any, steam));
            Assert.False(family.Contains(50));   // the client itself is not the game
            Assert.True(family.Contains(700));
            Assert.False(family.Contains(710));  // already running before the launch
            Assert.True(family.Contains(800));
        }

        // ── Following the recorded spawn chain (ProcessLineage): a parent that exited between two polls ──

        private static Func<uint, uint?> Recorded(params (uint Pid, uint Parent)[] edges)
        {
            var map = edges.ToDictionary(e => e.Pid, e => e.Parent);
            return pid => map.TryGetValue(pid, out var parent) ? parent : null;
        }

        [Fact]
        public void AParentThatExitedBetweenTwoPollsIsFollowedThroughTheRecord()
        {
            var family = new ProcessFamily();
            family.Add(100, null); // what Scarlett started
            // The launcher (100) started a helper (150) which started the game (200) — but by the poll only 200 is left.
            var recorded = Recorded((150, 100), (200, 150));
            var processes = new[] { P(100, 1, "Launcher", 0), P(200, 150, "thing", 3) };

            Assert.True(family.Grow(processes, Launch, Any, null, recorded));
            Assert.True(family.Contains(200));
            Assert.False(family.Contains(150)); // the helper itself is only a link in the chain
        }

        [Fact]
        public void ARecordedChainReachingAKnownStoreClientCounts()
        {
            var family = new ProcessFamily();
            var steam = new Dictionary<uint, DateTime?> { [50] = Launch.AddHours(-2) };
            // The game (700) was started by a helper (701) that exited; the helper was started by Steam (50).
            var recorded = Recorded((700, 701), (701, 50));
            var processes = new[] { P(700, 701, "thing", 6), P(800, 700, "thing-child", 8) };

            Assert.True(family.Grow(processes, Launch, Any, steam, recorded));
            Assert.True(family.Contains(700));
            Assert.False(family.Contains(50));  // the client itself is not the game
            Assert.True(family.Contains(800));
        }

        [Fact]
        public void ARecordedChainThatReachesNothingIsNotFollowed()
        {
            var family = new ProcessFamily();
            family.Add(100, null);
            // 200's recorded parent (150) chains to a program nothing knows: not a launch member, not a store client.
            var recorded = Recorded((200, 150), (150, 1));
            var processes = new[] { P(100, 1, "Launcher", 0), P(200, 150, "thing", 3) };

            Assert.False(family.Grow(processes, Launch, Any, null, recorded));
            Assert.False(family.Contains(200));
        }

        [Fact]
        public void ARecordedChainIsBounded()
        {
            var family = new ProcessFamily();
            family.Add(100, null);
            // A chain of twelve unknown parents: the walk is bounded (eight hops), so it reaches nothing.
            var edges = new List<(uint, uint)>();
            for (uint pid = 200; pid < 212; pid++) edges.Add((pid, pid + 1));
            edges.Add((212, 100)); // the family member is eleven hops away
            var recorded = Recorded(edges.ToArray());
            var processes = new[] { P(100, 1, "Launcher", 0), P(200, 201, "thing", 3) };

            Assert.False(family.Grow(processes, Launch, Any, null, recorded));
            Assert.False(family.Contains(200));
        }

        [Fact]
        public void ARecordedChainThroughTheFamilyIsFollowedWithoutTheSnapshot()
        {
            var family = new ProcessFamily();
            family.Add(100, null);
            // The launcher is in the family; 200's recorded parent (150) is its child. 150 itself is gone.
            var recorded = Recorded((200, 150), (150, 100));
            var processes = new[] { P(200, 150, "thing", 3) };

            Assert.True(family.Grow(processes, Launch, Any, null, recorded));
            Assert.True(family.Contains(200));
        }
    }
}
