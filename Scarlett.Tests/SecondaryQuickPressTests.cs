using Scarlett.Models;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// A button pressed and let go between two of Scarlett's looks while a Secondary-function paddle is held, as happens
    /// while a game keeps the processor busy, and the line in the log for each hold.
    /// </summary>
    public class SecondaryQuickPressTests
    {
        private const ushort Key = 0x7E, Other = 0x70;

        private static SecondaryKeys Held()
        {
            var keys = new SecondaryKeys();
            keys.Use(new[] { Key, Other });
            return keys;
        }

        [Fact]
        public void APressBetweenTwoLooksCountsOnce()
        {
            var keys = Held();
            Assert.False(keys.Look(Key, out _));
            keys.Key(Key, up: false);
            keys.Key(Key, up: true);
            Assert.True(keys.Look(Key, out bool tap));
            Assert.True(tap);
            Assert.False(keys.Look(Key, out tap));
            Assert.False(tap);
            Assert.False(keys.Look(Other, out _));
        }

        [Fact]
        public void AHeldButtonIsOnePressUntilItIsLetGo()
        {
            var keys = Held();
            keys.Key(Key, up: false);
            for (int i = 0; i < 5; i++)
            {
                Assert.True(keys.Look(Key, out bool tap));
                Assert.False(tap);
                keys.Key(Key, up: false); // the keyboard repeats it
            }
            keys.Key(Key, up: true);
            Assert.False(keys.Look(Key, out _));
        }

        [Fact]
        public void APressNobodyLookedAtIsGoneWithItsHold()
        {
            var keys = Held();
            keys.Key(Key, up: false);
            keys.Key(Key, up: true);
            keys.Use(new[] { Key });
            Assert.False(keys.Look(Key, out _));
            keys.Key(Key, up: false);
            keys.Forget();
            Assert.False(keys.Look(Key, out _));
        }

        [Fact]
        public void AnotherKeyIsNoPress()
        {
            var keys = Held();
            Assert.False(keys.Key(0x41, up: false));
            Assert.False(keys.Look(0x41, out _));
        }

        /// <summary>Paddle first, then a tap of 70 ms, whatever the time between two looks.</summary>
        [Theory]
        [InlineData(16)]
        [InlineData(60)]
        [InlineData(100)]
        [InlineData(250)]
        public void ATapAfterThePaddleRunsOnceHoweverRarelyScarlettLooks(int look)
        {
            var chords = new List<SecondaryLayer.Chord> { new(GamepadInputId.A, 0x1000, Array.Empty<ushort>(), "keyboard") };
            var plan = SecondarySilence.Plan(chords, new[] { GamepadInputId.A });
            for (int at = 300; at < 300 + look; at += 7)
            {
                var keys = new SecondaryKeys();
                keys.Use(plan.Values);
                var handover = new SecondaryHandover();
                uint fired = 0;
                int ran = 0;
                for (int t = 0; t < 1200; t++)
                {
                    if (t == at) keys.Key(plan[GamepadInputId.A], up: false);
                    if (t == at + 70) keys.Key(plan[GamepadInputId.A], up: true);
                    if (t % look != 0) continue;
                    uint standIns = SecondarySilence.PressedMask(chords, plan, key => keys.Look(key, out _));
                    ran += SecondaryLayer.ActionsToRun(chords, true, handover.Merge(0, standIns, 0x1000, t / 1000.0), ref fired).Count;
                }
                Assert.Equal(1, ran);
            }
        }

        [Fact]
        public void AHoldWithoutAButtonLogsNothing()
        {
            var log = new SecondaryHoldLog();
            Assert.Null(log.End("a game", default, 1));
            Assert.True(log.Look(true, 1));
            Assert.False(log.Look(true, 1.016));
            log.Saw(0, 0, 0);
            Assert.Null(log.End("a game", default, 1.1));
        }

        [Fact]
        public void AHoldSaysWhereThePressesWereSeenAndWhatRan()
        {
            var log = new SecondaryHoldLog();
            log.Look(true, 10);
            log.Saw(0x1000, 0, 1); // on the controller before the chip changed over
            log.Look(true, 10.016);
            log.Saw(0x1000, 0, 0); // the same press
            log.Look(true, 10.216);
            log.Saw(0, 1, 1);
            string line = log.End("Some Game", (1, 0, 2), 10.25)!;
            Assert.Equal("[Keys] paddle held 250 ms, Some Game in front: presses taken by the hook 1, heard by the listener 0, "
                + "seen on the controller 1; functions run 2; longest time between two looks 200 ms; shorter than a look 1; "
                + "THE HOOK MISSED 2 (the game got those keys too)", line);
            Assert.Null(log.End("Some Game", (1, 0, 0), 11));
        }

        [Fact]
        public void AButtonThatCameAndRanNothingIsLogged()
        {
            var log = new SecondaryHoldLog();
            log.Look(true, 5);
            log.Saw(0, 0, 0);
            Assert.Contains("functions run 0", log.End("a game", (1, 0, 0), 5.5));
        }
    }
}
