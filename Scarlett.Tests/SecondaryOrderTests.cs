using Scarlett.Models;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// A paddle set to Secondary function and another button, in every order, on a make-believe ROG Ally: the chip types
    /// stand-in keys for the buttons some milliseconds after the paddle went down, and Scarlett looks every 16 ms.
    /// (Reported by the meowser on Discord: only button first, or both at once, worked.)
    /// </summary>
    public class SecondaryOrderTests
    {
        private const uint A = 0x1000, RB = 0x0200;
        private const int Look = 16, ChipWrite = 20;

        private static readonly List<SecondaryLayer.Chord> Chords = new()
        {
            new(GamepadInputId.A, A, Array.Empty<ushort>(), "keyboard"),
            new(GamepadInputId.RB, RB, new ushort[] { 0x41 }, null),
        };
        private static readonly IReadOnlyDictionary<GamepadInputId, ushort> Plan =
            SecondarySilence.Plan(Chords, new[] { GamepadInputId.A, GamepadInputId.RB });
        private static readonly Dictionary<uint, IReadOnlyList<ushort>> NoBindings = new();
        private static readonly Dictionary<GamepadInputId, IReadOnlyList<ushort>> NoBackKeys = new();
        private static readonly HashSet<GamepadInputId> NoBacks = new();

        /// <summary>What ran: how often A's action did, and how often RB's key went down.</summary>
        private readonly record struct Ran(int Actions, int KeyPresses, bool KeyLeftDown);

        private static Ran Play((int From, int To) paddle, (int From, int To) button, uint which = A, int gap = 0, bool keyFollowsHeld = true)
        {
            var keys = new SecondaryKeys();
            var handover = new SecondaryHandover();
            ushort standIn = Plan[which == A ? GamepadInputId.A : GamepadInputId.RB];
            uint fired = 0;
            int actions = 0, keyPresses = 0, token = 0;
            bool kept = false, chipKept = false, held = false, typing = false;
            int chipAt = int.MaxValue;
            bool chipWants = false, seenByChipAsPad = false;
            for (int t = 0; t < 1000; t++)
            {
                bool paddleDown = t >= paddle.From && t < paddle.To, buttonDown = t >= button.From && t < button.To;
                if (t == chipAt)
                {
                    chipKept = chipWants;
                    chipAt = int.MaxValue;
                    if (!chipKept) keys.Stop(token);
                }
                if (!buttonDown) seenByChipAsPad = false;
                else if (!chipKept) seenByChipAsPad = true;
                // A button held across the change types its key after a gap, or never.
                bool types = buttonDown && chipKept && (!seenByChipAsPad || (keyFollowsHeld && t >= paddle.From + Look + ChipWrite + gap));
                if (types != typing) { typing = types; keys.Key(standIn, up: !types); }
                if (t % Look != 0) continue;

                if (paddleDown && !kept) { kept = true; token = keys.Use(Plan.Values); chipWants = true; chipAt = t + ChipWrite; }
                else if (!paddleDown && kept) { kept = false; chipWants = false; chipAt = t + ChipWrite; }
                uint pad = buttonDown && !chipKept ? which : 0;
                uint standIns = kept ? SecondarySilence.PressedMask(Chords, Plan, keys.IsDown) : 0;
                uint pressed = handover.Merge(pad, standIns, kept ? A | RB : 0, t / 1000.0);
                actions += SecondaryLayer.ActionsToRun(Chords, paddleDown, pressed, ref fired).Count;
                bool wanted = SecondaryLayer.Wanted(NoBindings, NoBackKeys, Chords, paddleDown, NoBacks, pressed).Contains(0x41);
                if (wanted && !held) keyPresses++;
                held = wanted;
            }
            return new Ran(actions, keyPresses, held);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(8)]
        [InlineData(20)]
        [InlineData(40)]
        [InlineData(100)]
        [InlineData(400)]
        public void PaddleFirstAlwaysRunsItOnce(int later)
        {
            Assert.Equal(new Ran(1, 0, false), Play((100, 800), (100 + later, 200 + later)));
            Assert.Equal(new Ran(0, 1, false), Play((100, 800), (100 + later, 200 + later), RB));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(5)]
        [InlineData(60)]
        public void ButtonFirstRunsItOnce(int earlier)
        {
            Assert.Equal(new Ran(1, 0, false), Play((200, 800), (200 - earlier, 500)));
            Assert.Equal(new Ran(0, 1, false), Play((200, 800), (200 - earlier, 500), RB));
        }

        [Theory]
        [InlineData(-5, 0)]
        [InlineData(0, 0)]
        [InlineData(5, 0)]
        [InlineData(-5, 15)]
        [InlineData(0, 15)]
        [InlineData(5, 15)]
        public void BothAtOnceRunItOnceThoughTheChipChangesUnderTheButton(int offset, int gap)
        {
            Assert.Equal(new Ran(1, 0, false), Play((200, 800), (200 + offset, 500), gap: gap));
            Assert.Equal(new Ran(0, 1, false), Play((200, 800), (200 + offset, 500), RB, gap));
            // Nor twice should the chip type nothing for a button that was already down.
            Assert.Equal(1, Play((200, 800), (200 + offset, 500), gap: gap, keyFollowsHeld: false).Actions);
        }

        [Fact]
        public void PaddleLetGoFirstEndsItAndDoesNotRunItAgain()
        {
            Assert.Equal(new Ran(1, 0, false), Play((100, 400), (200, 600)));
            Assert.Equal(new Ran(0, 1, false), Play((100, 400), (200, 600), RB));
        }

        [Fact]
        public void WithoutThePaddleNothingRuns()
        {
            Assert.Equal(new Ran(0, 0, false), Play((900, 900), (200, 600)));
            Assert.Equal(new Ran(0, 0, false), Play((100, 300), (400, 600)));
        }

        [Fact]
        public void AKeyCountsOnlyWhileItStandsInForAButton()
        {
            var keys = new SecondaryKeys();
            Assert.False(keys.Key(0x70, up: false));
            int first = keys.Use(new ushort[] { 0x70 });
            Assert.False(keys.Key(0x71, up: false));
            Assert.False(keys.Key(0x70, up: true));
            Assert.True(keys.Key(0x70, up: false));
            Assert.True(keys.IsDown(0x70));
            // Its key-up still counts after the hold, and a key typed from then on is somebody else's.
            keys.Stop(first);
            Assert.True(keys.Key(0x70, up: true));
            Assert.False(keys.IsDown(0x70));
            Assert.False(keys.Key(0x70, up: false));
        }

        [Fact]
        public void AnEndedHoldDoesNotEndTheNextOneAndANewHoldForgetsOldKeys()
        {
            var keys = new SecondaryKeys();
            int first = keys.Use(new ushort[] { 0x70 });
            keys.Key(0x70, up: false);
            keys.Use(new ushort[] { 0x70 });
            Assert.False(keys.IsDown(0x70));
            keys.Stop(first);
            Assert.True(keys.Key(0x70, up: false));
        }

        [Fact]
        public void AKeyTheHookTookIsLetGoThoughItsKeyUpComesAsRawInput()
        {
            // The action brought Scarlett to the front while the button was still down.
            var keys = new SecondaryKeys();
            keys.Use(new ushort[] { 0x70 });
            Assert.True(keys.Key(0x70, up: false));
            Assert.True(keys.Key(0x70, up: true));
            Assert.False(keys.IsDown(0x70));
        }

        [Fact]
        public void HandoverWaitsOnlyForButtonsThatAreKeptBack()
        {
            var handover = new SecondaryHandover();
            Assert.Equal(A | RB, handover.Merge(A | RB, 0, 0, 1));
            Assert.Equal(A, handover.Merge(0, 0, A, 1.01));
            Assert.Equal(A, handover.Merge(0, 0, A, 1.05));
            Assert.Equal(0u, handover.Merge(0, 0, A, 1.08));
            // Nothing is kept back: a button let go is let go at once.
            handover.Merge(A, 0, 0, 2);
            Assert.Equal(0u, handover.Merge(0, 0, 0, 2.01));
        }
    }
}
