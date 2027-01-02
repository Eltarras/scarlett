using Scarlett.Services;
using Scarlett.Services.Power;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>What the Power card and the notification say about a limit the firmware doesn't hold, refused or restricted.</summary>
    public sealed class LimitNoticeRulesTests
    {
        [Fact]
        public void ARestrictionSaysTheRangeOnTheCard()
        {
            var restricted = new LimitRefusal(11, 25, 25, 30, null, Held: 25, RangeMin: 20, RangeMax: 25);
            Assert.True(restricted.Restricted);
            var (key, values) = LimitNoticeRules.Card(restricted);
            Assert.Equal("LimitRestricted0123", key);
            Assert.Equal(new object?[] { 11, 25, 20, 25 }, values);
        }

        [Fact]
        public void ARestrictionToOneValueOrAnUnknownRangeSaysTheValueOnly()
        {
            foreach (var refusal in new[]
            {
                new LimitRefusal(11, 25, 25, 30, null, Held: 25, RangeMin: 25, RangeMax: 25),
                new LimitRefusal(11, 25, 25, 30, null, Held: 25),
                new LimitRefusal(11, 25, 25, 30, null, Held: 25, RangeMin: 20),
            })
            {
                var (key, values) = LimitNoticeRules.Card(refusal);
                Assert.Equal("LimitRestrictedFixed01", key);
                Assert.Equal(new object?[] { 11, 25 }, values);
            }
        }

        [Fact]
        public void ARefusalWithLenovosModeSaysTheModeAndTheReads()
        {
            var refused = new LimitRefusal(11, 35, 37, null, "Quiet");
            Assert.False(refused.Restricted);
            var (key, values) = LimitNoticeRules.Card(refused);
            Assert.Equal("LimitNotAppliedReads01234", key);
            Assert.Equal(new object?[] { 11, "Quiet", "35", "37", "?" }, values);
        }

        [Fact]
        public void ARefusalWithoutAModeSaysTheReads()
        {
            var (key, values) = LimitNoticeRules.Card(new LimitRefusal(11, null, 37, 45, null));
            Assert.Equal("LimitNotApplied0123", key);
            Assert.Equal(new object?[] { 11, "?", "37", "45" }, values);
        }

        [Fact]
        public void ARestrictionIsAnnouncedAsInformation()
        {
            var (key, values, kind) = LimitNoticeRules.Toast(new LimitRefusal(11, 25, 25, 30, null, Held: 25, RangeMin: 25, RangeMax: 25));
            Assert.Equal("LimitRestrictedToast01", key);
            Assert.Equal(new object?[] { 11, 25 }, values);
            Assert.Equal(NoticeKind.Info, kind);
        }

        [Fact]
        public void ARefusalIsAnnouncedAsAnErrorWithTheSustainedLimitRead()
        {
            var (key, values, kind) = LimitNoticeRules.Toast(new LimitRefusal(11, 35, 37, 45, "Balanced"));
            Assert.Equal("LimitNotAppliedReadsToast012", key);
            Assert.Equal(new object?[] { 11, "Balanced", "35" }, values);
            Assert.Equal(NoticeKind.Error, kind);

            var (noModeKey, noModeValues, noModeKind) = LimitNoticeRules.Toast(new LimitRefusal(11, null, null, null, null));
            Assert.Equal("LimitNotAppliedReadsToast01", noModeKey);
            Assert.Equal(new object?[] { 11, "?" }, noModeValues);
            Assert.Equal(NoticeKind.Error, noModeKind);
        }

        // ── With a low battery ──

        /// <summary>11 W asked, 25/25/30 read, the firmware's range narrowed to 25 W, 35 W usually.</summary>
        private static readonly LimitRefusal Narrowed = new(11, 25, 25, 30, null, Held: 25, RangeMin: 25, RangeMax: 25, UsualMax: 35);

        /// <summary>The same read-back with the range as it was: Lenovo's Quiet mode in force.</summary>
        private static readonly LimitRefusal Ignored = new(11, 25, 25, 30, "Quiet", UsualMax: 35);

        [Theory]
        [InlineData(true, 20, 20)]
        [InlineData(true, 5, 5)]
        [InlineData(true, 0, 0)]
        [InlineData(true, 21, null)]
        [InlineData(true, 100, null)]
        [InlineData(true, null, null)]
        [InlineData(false, 5, null)] // charging, full, or no battery
        public void ABatteryCountsAsLowOnlyWhileItDischarges(bool discharging, int? percent, int? low) =>
            Assert.Equal(low, LimitNoticeRules.LowCharge(discharging, percent));

        [Fact]
        public void WithALowBatteryTheCardNamesTheChargeAndTheWattsTheFirmwareHas()
        {
            var held = LimitNoticeRules.LowBatteryCard(Narrowed, 18)!.Value;
            Assert.Equal("LowBatteryHolds012", held.Key);
            Assert.Equal(new object?[] { 18, 25, 11 }, held.Values);

            var mode = LimitNoticeRules.LowBatteryCard(Ignored, 18)!.Value;
            Assert.Equal("LowBatteryMode0123", mode.Key);
            Assert.Equal(new object?[] { 18, 25, 11, "Quiet" }, mode.Values);

            // Lenovo's mode couldn't be set: the firmware stays at what it reads.
            Assert.Equal("LowBatteryHolds012", LimitNoticeRules.LowBatteryCard(Ignored with { Mode = null }, 18)!.Value.Key);
        }

        [Fact]
        public void TheTileSaysItInAFewWords()
        {
            var held = LimitNoticeRules.LowBatteryLine(Narrowed, 18)!.Value;
            Assert.Equal("LowBatteryHoldsLine0", held.Key);
            Assert.Equal(new object?[] { 25 }, held.Values);

            var mode = LimitNoticeRules.LowBatteryLine(Ignored, 18)!.Value;
            Assert.Equal("LowBatteryModeLine0", mode.Key);
            Assert.Equal(new object?[] { "Quiet" }, mode.Values);
        }

        [Fact]
        public void WithoutALowBatteryItIsNotNamed()
        {
            foreach (var refusal in new[] { Narrowed, Ignored })
            {
                Assert.Null(LimitNoticeRules.LowBatteryCard(refusal, null));
                Assert.Null(LimitNoticeRules.LowBatteryLine(refusal, null));
            }
        }

        /// <summary>After a hibernation a Go 2 reads its own most (35/37/45 W) whatever is written, at any charge: another fault.</summary>
        [Fact]
        public void TheFaultAfterAHibernationIsNotPutDownToTheBattery()
        {
            foreach (var refusal in new[]
            {
                new LimitRefusal(11, 35, 37, 45, "Quiet", UsualMax: 35),
                new LimitRefusal(11, 25, 25, 30, "Quiet", UsualMax: 25), // started at a low battery: what is usual isn't known
                new LimitRefusal(11, 25, 25, 30, "Quiet"),
                new LimitRefusal(11, null, null, null, "Quiet", UsualMax: 35),
            })
            {
                Assert.Null(LimitNoticeRules.LowBatteryCard(refusal, 10));
                Assert.Null(LimitNoticeRules.LowBatteryLine(refusal, 10));
            }
        }
    }
}
