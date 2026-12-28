using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Scarlett.Services.WindowsPointerValue;

namespace Scarlett.Tests
{
    /// <summary>Trackpad speed and Pointer acceleration in Windows' own settings, and the player's values back afterwards (WindowsTouchpadRules).</summary>
    public sealed class WindowsTouchpadRulesTests
    {
        private static readonly TrackpadWants Nothing = TrackpadWants.Nothing;

        /// <summary>Windows and the note on disk, which outlive Scarlett, and what one run of Scarlett remembers.</summary>
        private sealed class Pc
        {
            internal readonly Dictionary<WindowsPointerValue, int> Windows = new() { [TouchpadSpeed] = 10, [FollowsPrecision] = 0, [Precision] = 1, [MouseSpeed] = 9 };
            internal string Note = "";
            private IReadOnlyDictionary<WindowsPointerValue, int> _left = new Dictionary<WindowsPointerValue, int>();

            internal IReadOnlyDictionary<WindowsPointerValue, KeptValue> Noted => WindowsTouchpadNote.Read(Note.Split('\n')).Values;
            internal string State => string.Join(" ", Windows.OrderBy(entry => entry.Key).Select(entry => entry.Value));

            /// <param name="endedAfter">Scarlett is ended after this many of the steps: each value written, and the note.</param>
            internal WindowsTouchpadPlan Want(TrackpadWants wants, int endedAfter = int.MaxValue)
            {
                var plan = WindowsTouchpadRules.Plan(wants, new Dictionary<WindowsPointerValue, int>(Windows), Noted, _left);
                var steps = plan.Back.Select(entry => (Action)(() => Windows[entry.Key] = entry.Value))
                    .Append(() => Save(plan.Keep))
                    .Concat(plan.Set.Select(entry => (Action)(() => Windows[entry.Key] = entry.Value))).ToList();
                foreach (var step in steps.Take(endedAfter)) step();
                _left = plan.Left;
                return plan;
            }

            private void Save(IReadOnlyDictionary<WindowsPointerValue, KeptValue> values) => Note = new WindowsTouchpadNote(null, 1, values).Text();

            internal void Watcher()
            {
                var (back, keep) = WindowsTouchpadRules.AfterEnd(Windows, Noted);
                foreach (var (value, number) in back) Windows[value] = number;
                Save(keep);
            }

            internal void StartAgain() => _left = new Dictionary<WindowsPointerValue, int>();
        }

        private const string Own = "10 0 1 9";

        // ── What the rows change ──

        [Theory]
        [InlineData(1, 2)]
        [InlineData(5, 10)]
        [InlineData(10, 20)]
        public void ASpeedIsTwoOfWindowsTwentyForTheTouchpadOnly(int speed, int windows)
        {
            var pc = new Pc();
            pc.Windows[TouchpadSpeed] = 7;
            pc.Want(new(speed, true));
            Assert.Equal($"{windows} 0 1 9", pc.State);
        }

        [Fact]
        public void AsInWindowsAndOnChangeNothingAndNoteNothing()
        {
            var plan = new Pc().Want(Nothing);
            Assert.Empty(plan.Set);
            Assert.Empty(plan.Back);
            Assert.Empty(plan.Keep);
        }

        [Fact]
        public void AccelerationOffTakesTheSwitchAndPointerPrecisionAndLeavesBothSpeeds()
        {
            var pc = new Pc();
            pc.Want(new(null, false));
            Assert.Equal("10 1 0 9", pc.State);
        }

        [Fact]
        public void WithoutAccelerationASpeedIsTheMouses()
        {
            var pc = new Pc();
            pc.Want(new(9, false));
            Assert.Equal("10 1 0 13", pc.State);
            pc.Want(new(9, true)); // on again: the mouse's back, the touchpad's instead
            Assert.Equal("18 0 1 9", pc.State);
        }

        [Fact]
        public void SomeoneWithoutAccelerationInWindowsAlreadyGetsTheMousesSpeedToo()
        {
            var pc = new Pc();
            (pc.Windows[FollowsPrecision], pc.Windows[Precision]) = (1, 0);
            var plan = pc.Want(new(2, true));
            Assert.Equal("10 1 0 5", pc.State);
            Assert.Equal(MouseSpeed, Assert.Single(plan.Keep).Key);
        }

        [Theory]
        [InlineData(1, 4)]
        [InlineData(2, 5)]
        [InlineData(3, 7)]
        [InlineData(4, 8)]
        [InlineData(5, 10)] // Windows' own usual one, for both
        [InlineData(6, 11)]
        [InlineData(7, 12)]
        [InlineData(8, 12)]
        [InlineData(9, 13)]
        [InlineData(10, 14)]
        public void TheMouseSpeedNearestToTheSameShare(int speed, int mouse) => Assert.Equal(mouse, WindowsTouchpadRules.MouseSpeed(speed));

        [Theory]
        [InlineData(null, 1, 1)]
        [InlineData(null, -1, null)]
        [InlineData(1, -1, null)]
        [InlineData(5, 1, 6)]
        [InlineData(10, 1, 10)]
        [InlineData(37, 1, 1)] // not one the row has: as in Windows
        public void TheRowGoesFromAsInWindowsToTen(int? speed, int by, int? next) => Assert.Equal(next, WindowsTouchpadRules.Step(speed, by));

        // ── Back again ──

        [Fact]
        public void EveryWayThroughTheRowsEndsAtThePlayersValues()
        {
            var pc = new Pc();
            foreach (var wants in new TrackpadWants[] { new(3, true), new(4, true), new(4, false), new(8, false), new(null, false), new(10, false), new(5, true), new(2, false) })
            {
                var plan = pc.Want(wants);
                Assert.False(plan.SpeedIsPlayers || plan.AccelerationIsPlayers);
                Assert.All(pc.Noted, entry => Assert.Equal(pc.Windows[entry.Key], entry.Value.Wrote));
            }
            pc.Want(Nothing);
            Assert.Equal(Own, pc.State);
            Assert.Empty(pc.Noted);
        }

        [Fact]
        public void TheSameAgainWritesNothing()
        {
            var pc = new Pc();
            pc.Want(new(8, false));
            var plan = pc.Want(new(8, false));
            Assert.Empty(plan.Set);
            Assert.Empty(plan.Back);
            Assert.Equal(3, plan.Keep.Count);
        }

        [Fact]
        public void EndedAtAnyMomentThePlayersValuesComeBack()
        {
            foreach (var before in new TrackpadWants[] { Nothing, new(3, true), new(8, false), new(null, false) })
                foreach (var wants in new TrackpadWants[] { Nothing, new(4, true), new(10, false), new(null, false) })
                    for (int after = 0; after <= 9; after++)
                    {
                        var pc = new Pc();
                        pc.Want(before);
                        pc.Want(wants, endedAfter: after);
                        string note = pc.Note;
                        var windows = new Dictionary<WindowsPointerValue, int>(pc.Windows);
                        pc.Watcher();
                        Assert.Equal(Own, pc.State);
                        Assert.Empty(pc.Noted);

                        // The watcher ended too: Scarlett's next start, with the rows off by then.
                        pc.Note = note;
                        foreach (var (value, number) in windows) pc.Windows[value] = number;
                        pc.StartAgain();
                        pc.Want(Nothing);
                        Assert.Equal(Own, pc.State);
                    }
        }

        [Fact]
        public void AfterACrashTheNextRunGoesOnAndStillGivesBackThePlayersOwn()
        {
            var pc = new Pc();
            pc.Want(new(8, false));
            pc.StartAgain();
            var plan = pc.Want(new(8, false));
            Assert.Empty(plan.Set);
            Assert.False(plan.SpeedIsPlayers || plan.AccelerationIsPlayers);
            pc.Want(Nothing);
            Assert.Equal(Own, pc.State);
        }

        [Fact]
        public void AfterACrashAndANewSignInItIsSetAfresh()
        {
            var pc = new Pc();
            pc.Want(new(8, true));
            pc.Windows[TouchpadSpeed] = 10; // signing in brought the player's own back
            pc.StartAgain();
            var plan = pc.Want(new(8, true));
            Assert.False(plan.SpeedIsPlayers);
            Assert.Equal("16 0 1 9", pc.State);
        }

        // ── Changed in Windows meanwhile ──

        [Fact]
        public void ASpeedThePlayerChangedInWindowsStaysAndTheRowFollows()
        {
            var pc = new Pc();
            pc.Want(new(8, true));
            pc.Windows[TouchpadSpeed] = 12;
            var plan = pc.Want(new(8, true));
            Assert.True(plan.SpeedIsPlayers);
            Assert.False(plan.AccelerationIsPlayers);
            Assert.Equal("12 0 1 9", pc.State);
            Assert.Empty(pc.Noted);
        }

        [Fact]
        public void AlsoWhenItIsFoundOnlyAsScarlettCloses()
        {
            var pc = new Pc();
            pc.Want(new(8, false));
            pc.Windows[MouseSpeed] = 20;
            Assert.True(pc.Want(Nothing).SpeedIsPlayers);
            Assert.Equal("10 0 1 20", pc.State); // the rest came back
        }

        [Fact]
        public void PointerPrecisionTurnedOnInWindowsEndsAccelerationOffAndKeepsTheSpeed()
        {
            var pc = new Pc();
            pc.Want(new(8, false));
            pc.Windows[Precision] = 1;
            var plan = pc.Want(new(8, false));
            Assert.True(plan.AccelerationIsPlayers);
            Assert.False(plan.SpeedIsPlayers);
            Assert.Equal("16 0 1 9", pc.State); // the mouse's own speed back, the touchpad's instead
        }

        [Fact]
        public void AlsoAValueThatWasAlreadyAsWanted()
        {
            var pc = new Pc();
            pc.Want(new(5, true)); // Windows had 10: nothing to write
            Assert.Empty(pc.Noted);
            pc.Windows[TouchpadSpeed] = 14;
            Assert.True(pc.Want(new(5, true)).SpeedIsPlayers);
            Assert.Equal("14 0 1 9", pc.State);
        }

        [Fact]
        public void MovingTheRowAfterwardsIsTheNewerWord()
        {
            var pc = new Pc();
            pc.Want(new(8, true));
            pc.Windows[TouchpadSpeed] = 12;
            Assert.False(pc.Want(new(9, true)).SpeedIsPlayers);
            Assert.Equal("18 0 1 9", pc.State);
            pc.Want(Nothing);
            Assert.Equal("12 0 1 9", pc.State);
        }

        [Fact]
        public void ChangedBeforeACrashTheNextStartPutsTheRowBack()
        {
            foreach (bool watcher in new[] { true, false })
            {
                var pc = new Pc();
                pc.Want(new(8, false));
                pc.Windows[MouseSpeed] = 3;
                if (watcher)
                {
                    pc.Watcher();
                    Assert.Equal("10 0 1 3", pc.State);
                }
                pc.StartAgain();
                var plan = pc.Want(new(8, false));
                Assert.True(plan.SpeedIsPlayers);
                Assert.False(plan.AccelerationIsPlayers);
                Assert.Equal("10 1 0 3", pc.State);
                pc.Want(Nothing);
                Assert.Equal("10 0 1 3", pc.State);
                Assert.Empty(pc.Noted);
            }
        }

        [Fact]
        public void AValueWindowsMayAddLaterIsLeftAlone()
        {
            var pc = new Pc();
            pc.Windows[TouchpadSpeed] = 25;
            var plan = pc.Want(new(5, true));
            Assert.Empty(plan.Set);
            Assert.Empty(plan.Keep);
        }

        // ── The note ──

        [Fact]
        public void TheNoteReadsBackAsItWasWritten()
        {
            var values = new Dictionary<WindowsPointerValue, KeptValue> { [MouseSpeed] = new(9, 13), [Precision] = new(1, 0), [TouchpadSpeed] = KeptValue.Players(12) };
            foreach (int? palm in new int?[] { null, 2 })
            {
                var read = WindowsTouchpadNote.Read(new WindowsTouchpadNote(palm, 4711, values).Text().Split('\n'));
                Assert.Equal(palm, read.Palm);
                Assert.Equal(4711, read.By);
                Assert.Equal(values.OrderBy(entry => entry.Key), read.Values.OrderBy(entry => entry.Key));
            }
        }

        [Fact]
        public void ANoteFromAnEarlierVersionIsPalmRejectionOnly()
        {
            var note = WindowsTouchpadNote.Read(new[] { "2", "4711" });
            Assert.Equal(2, note.Palm);
            Assert.Equal(4711, note.By);
            Assert.Empty(note.Values);
            Assert.Equal("2\n4711", note.Text()); // and an earlier version can read this one's
        }

        [Theory]
        [InlineData("")]
        [InlineData("9\nx\nTouchpadSpeed 10")]
        [InlineData("\n1\nTouchpadSpeed 0 10\nPrecision a 0\n1 10 14 2\n77 1 1\nSomethingNewer 1 2")]
        public void WhatIsNoPlayersValueIsNotUsed(string text) => Assert.True(WindowsTouchpadNote.Read(text.Split('\n')).Empty);
    }
}
