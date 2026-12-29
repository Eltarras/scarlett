using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Devices;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Mapping = Scarlett.Services.Devices.AllyChipWrites.PairMapping;

namespace Scarlett.Tests
{
    /// <summary>
    /// M1 and M2 on the ROG Xbox Ally X20: when Scarlett may write them (AllyRemapping) and exactly what it then sends
    /// (X20BackButtonWriter). Nobody at Scarlett has an X20, so these say what is sent, not what the controller does with it.
    /// </summary>
    public sealed class X20BackButtonTests
    {
        private const string X20 = "RC74X";
        private static readonly string[] OtherAllys = { "RC71L", "RC72L", "RC73Y", "RC73X" };
        private static readonly GamepadInputId[] Paddles = { GamepadInputId.BackLeft, GamepadInputId.BackRight };

        // ------------------------------------------------------------------ when

        [Fact]
        public void OnlyAnX20OnTheExperimentalChannelHasTheSwitch()
        {
            Assert.Equal(X20, AllyModel.XboxAllyX20Board);
            Assert.True(AllyRemapping.X20Offered(X20, UpdateChannel.Experimental));
            Assert.False(AllyRemapping.X20Offered(X20, UpdateChannel.Stable));
            foreach (var board in OtherAllys.Append("83E1").Append("").Append(null))
                Assert.False(AllyRemapping.X20Offered(board, UpdateChannel.Experimental));
        }

        [Theory]
        [InlineData(UpdateChannel.Experimental, false)]
        [InlineData(UpdateChannel.Stable, false)]
        [InlineData(UpdateChannel.Stable, true)] // turned on, then back to Stable
        public void OffOrOnStableAnX20HasNoButtonOfScarletts(UpdateChannel channel, bool chosen)
        {
            Assert.False(AllyRemapping.X20On(X20, channel, chosen));
            foreach (var id in Enum.GetValues<GamepadInputId>()) Assert.False(AllyRemapping.Remaps(X20, channel, chosen, id));
        }

        [Fact]
        public void TurnedOnAnX20HasItsTwoBackButtonsAndNoOther()
        {
            Assert.Equal(Paddles.ToHashSet(),
                Enum.GetValues<GamepadInputId>().Where(id => AllyRemapping.Remaps(X20, UpdateChannel.Experimental, true, id)).ToHashSet());
            // What goes by the whole controller (triggers, sticks, vibration, the front buttons) never counts the X20 in.
            Assert.False(AllyRemapping.WholeController(X20));
        }

        [Fact]
        public void TheOtherAllysDontGoByTheOption()
        {
            foreach (var board in OtherAllys)
                foreach (var channel in Enum.GetValues<UpdateChannel>())
                    foreach (bool chosen in new[] { false, true })
                    {
                        Assert.True(AllyRemapping.WholeController(board));
                        Assert.False(AllyRemapping.X20On(board, channel, chosen));
                        Assert.All(Enum.GetValues<GamepadInputId>(), id => Assert.True(AllyRemapping.Remaps(board, channel, chosen, id)));
                    }
            Assert.False(AllyRemapping.Remaps("83E1", UpdateChannel.Experimental, true, GamepadInputId.BackLeft));
            Assert.False(AllyRemapping.Remaps(null, UpdateChannel.Experimental, true, GamepadInputId.BackLeft));
        }

        // ------------------------------------------------------------------ what

        private const int A = 0x41, F13 = 0x7C, F14 = 0x7D;

        /// <summary>Stands in for the controller and for all the writer has around it.</summary>
        private sealed class Rig
        {
            public bool Found = true, IsReady = true;
            public Queue<int?> Answers = new();
            public readonly List<byte[]> Sent = new();
            public readonly List<string> Log = new();
            public readonly List<bool> OnController = new();
            public int Opened, Closed, Slept, Changes;
            public readonly X20BackButtonWriter Writer;

            public Rig() => Writer = new(() => { Opened++; return Found ? new Chip(this) : null; }, () => "0B05:1ABE MI_02 FF31/76 64", Log.Add,
                _ => Slept++, OnController.Add, () => Changes++);

            private sealed class Chip(Rig rig) : IX20Chip
            {
                public string Ids => "0B05:1B4C MI_02";
                public bool Ready() => rig.IsReady;
                public int? Send(byte[] report)
                {
                    rig.Sent.Add(report);
                    return rig.Answers.Count > 0 ? rig.Answers.Dequeue() : null;
                }
                public void Dispose() => rig.Closed++;
            }
        }

        private static readonly Mapping PadAndKey = AllyChipReports.BackButtons((GamepadInputId.Nothing, A), (GamepadInputId.A, 0));
        private static readonly Mapping StandIns = AllyChipReports.BackButtons((GamepadInputId.Nothing, F13), (GamepadInputId.Nothing, F14));

        /// <summary>A report of 64 bytes that is zero but for these.</summary>
        private static byte[] Bytes(params (int At, byte Value)[] set)
        {
            var report = new byte[64];
            foreach (var (at, value) in new (int, byte)[] { (0, 0x5A), (1, 0xD1), (2, 0x02), (3, 0x08), (4, 0x2C) }.Concat(set)) report[at] = value;
            return report;
        }

        [Fact]
        public void OneReportIsSentAndNoMode()
        {
            // M2 (left) types A, M1 (right) is the controller's A: the back pair, whole, and nothing before or after it.
            var rig = new Rig();
            rig.Writer.Write(PadAndKey, "M2 key 0x41, M1 A", force: false);
            Assert.Equal(Bytes((5, 2), (7, 0x1C), (27, 1), (28, 0x01)), Assert.Single(rig.Sent));
            Assert.Equal(X20BackButtonState.Taken, rig.Writer.State);
            Assert.Equal(new[] { true }, rig.OnController);
            Assert.Equal((1, 1), (rig.Opened, rig.Closed));
        }

        [Fact]
        public void ACombinationIsAStandInKeyInTheSameReport()
        {
            var rig = new Rig();
            rig.Writer.Write(StandIns, "M2 F13, M1 F14", force: false);
            Assert.Equal(Bytes((5, 2), (7, 0x08), (27, 2), (29, 0x10)), Assert.Single(rig.Sent));
        }

        [Fact]
        public void WhateverHappensOnlyTheBackPairIsWritten()
        {
            var rig = new Rig { Answers = new(new int?[] { null, 31, null, 1167, null }) };
            foreach (var want in new[] { PadAndKey, StandIns, PadAndKey, StandIns })
            {
                rig.Writer.Write(want, "", force: true);
                rig.Writer.GiveBack(2, () => true);
                rig.Writer.TryAgain();
            }
            Assert.NotEmpty(rig.Sent);
            Assert.All(rig.Sent, r =>
            {
                Assert.Equal(64, r.Length);
                Assert.Equal(new byte[] { 0x5A, 0xD1, 0x02, 0x08 }, r.Take(4)); // command 0x02 (mapping), pair 0x08
            });
        }

        [Fact]
        public void AMappingThatIsThereIsNotSentAgainUnlessItMayBeLost()
        {
            var rig = new Rig();
            rig.Writer.Write(PadAndKey, "same", force: false);
            rig.Writer.Write(PadAndKey, "same", force: false);
            Assert.Single(rig.Sent);
            Assert.Equal(1, rig.Opened);
            rig.Writer.Write(PadAndKey, "same", force: true); // every two minutes, after a wake
            Assert.Equal(2, rig.Sent.Count);
            Assert.Single(rig.Log); // said once
            rig.Writer.Write(StandIns, "other", force: false);
            Assert.Equal(3, rig.Sent.Count);
        }

        [Theory]
        [InlineData(false, true, X20BackButtonState.NotFound)]
        [InlineData(true, false, X20BackButtonState.NotReady)]
        public void NothingIsSentToAControllerThatIsntThereOrReady(bool found, bool ready, object state)
        {
            var rig = new Rig { Found = found, IsReady = ready };
            for (int i = 0; i < 5; i++) rig.Writer.Write(PadAndKey, "", force: i > 0);
            Assert.Empty(rig.Sent);
            Assert.Empty(rig.OnController);
            Assert.Equal(state, rig.Writer.State);
            Assert.Equal(1, rig.Changes);
            Assert.Single(rig.Log);
            Assert.Contains(found ? "0B05:1B4C MI_02" : "0B05:1ABE MI_02 FF31/76 64", rig.Log[0]);
            // It is looked for again, and written once it is there.
            (rig.Found, rig.IsReady) = (true, true);
            rig.Writer.Write(PadAndKey, "", force: false);
            Assert.Single(rig.Sent);
            Assert.Equal(X20BackButtonState.Taken, rig.Writer.State);
        }

        [Fact]
        public void AfterThreeRefusalsItIsLeftAloneUntilAskedAgain()
        {
            var rig = new Rig { Answers = new(new int?[] { 31, 31, 31 }) };
            for (int i = 0; i < 6; i++) rig.Writer.Write(PadAndKey, "M2 key 0x41, M1 A", force: true);
            Assert.Equal(X20BackButtonWriter.MostRefusals, rig.Sent.Count);
            Assert.True(rig.Writer.GivenUp);
            Assert.Equal(X20BackButtonState.Refused, rig.Writer.State);
            Assert.Empty(rig.OnController);
            Assert.All(rig.Log, line => Assert.Contains("error 31", line));
            rig.Writer.TryAgain(); // turned off and on
            rig.Writer.Write(PadAndKey, "", force: false);
            Assert.Equal(X20BackButtonState.Taken, rig.Writer.State);
        }

        [Fact]
        public void ARefusalNowAndThenDoesntAddUp()
        {
            var rig = new Rig { Answers = new(new int?[] { 31, 31, null, 31, 31, null }) };
            for (int i = 0; i < 6; i++) rig.Writer.Write(PadAndKey, "", force: true);
            Assert.Equal(6, rig.Sent.Count);
            Assert.Equal(X20BackButtonState.Taken, rig.Writer.State);
        }

        [Fact]
        public void TurnedOffTheBackButtonsAreTheirOwnAgain()
        {
            var rig = new Rig();
            rig.Writer.Write(PadAndKey, "", force: false);
            rig.Sent.Clear();
            Assert.True(rig.Writer.GiveBack(4, () => true));
            // Their own codes, alone and as the button held for Armoury Crate's shortcuts. No front button's report with it.
            Assert.Equal(Bytes((5, 2), (7, 0x8E), (16, 2), (18, 0x8E), (27, 2), (29, 0x8F), (38, 2), (40, 0x8F)), Assert.Single(rig.Sent));
            Assert.Equal(new[] { true, false }, rig.OnController);
            Assert.Equal(X20BackButtonState.NotTried, rig.Writer.State);
            // Turned on again, they are written although the mapping is the one from before.
            rig.Writer.Write(PadAndKey, "", force: false);
            Assert.Equal(2, rig.Sent.Count);
        }

        [Fact]
        public void GivingBackWaitsForTheControllerAndSaysWhenItCouldnt()
        {
            var rig = new Rig { IsReady = false };
            Assert.False(rig.Writer.GiveBack(4, () => true));
            Assert.Equal((4, 3), (rig.Opened, rig.Slept));
            Assert.Empty(rig.Sent);
            // Turned on again meanwhile: no more tries.
            Assert.False(rig.Writer.GiveBack(4, () => false));
            Assert.Equal((5, 3), (rig.Opened, rig.Slept));
            // Refused: not given back, so it stays owed.
            rig.IsReady = true;
            rig.Answers = new(new int?[] { 1167 });
            Assert.False(rig.Writer.GiveBack(4, () => true));
            Assert.Empty(rig.OnController);
            Assert.Contains("error 1167", rig.Log[^1]);
        }

        [Fact]
        public void TheLogSaysWhichControllerAndWhatItWasSent()
        {
            var rig = new Rig();
            rig.Writer.Write(PadAndKey, "M2 key 0x41, M1 A", force: false);
            rig.Writer.GiveBack(1, () => true);
            Assert.Equal(2, rig.Log.Count);
            Assert.All(rig.Log, line => Assert.StartsWith("[Ally] X20 back buttons: 0B05:1B4C MI_02 took ", line));
            Assert.Contains("M2 key 0x41, M1 A", rig.Log[0]);
        }
    }
}
