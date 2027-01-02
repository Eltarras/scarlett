using Scarlett.Services.Power;
using Xunit;

namespace Scarlett.Tests
{
    public class LowBatteryRulesTests
    {
        private static LowBatteryState Low(int charge = 20)
        {
            var state = new LowBatteryState();
            state.Look(onBattery: true, charge);
            return state;
        }

        [Fact]
        public void OffUntilThePlayerTurnsItOnAnd13WattsUntilTheyChoose()
        {
            Assert.False(LowBatteryRules.OnByDefault);
            Assert.Equal(13, LowBatteryRules.Watts(null, 5, 35));
        }

        [Theory]
        [InlineData(9, 5, 35, 9)]
        [InlineData(5, 7, 30, 7)] // saved on a model with a lower floor
        [InlineData(33, 7, 30, 30)]
        public void TheWattsStayInsideTheDevicesRange(int saved, int min, int max, int expected) =>
            Assert.Equal(expected, LowBatteryRules.Watts(saved, min, max));

        [Theory]
        [InlineData(25, 13, 13)]
        [InlineData(14, 13, 13)]
        [InlineData(13, 13, null)]
        [InlineData(7, 13, null)] // the player's lower limit is respected
        [InlineData(0, 13, null)] // no limit set
        [InlineData(25, null, null)] // off, kept or not low
        public void ItOnlyEverLowers(int own, int? limit, int? expected) => Assert.Equal(expected, LowBatteryRules.Lowered(own, limit));

        [Fact]
        public void LowFrom20PercentUntil25()
        {
            var state = new LowBatteryState();
            Assert.False(state.Look(true, 21));
            Assert.False(state.Low);
            Assert.True(state.Look(true, 20));
            Assert.True(state.Low);
            Assert.False(state.Look(true, 21)); // the reading goes back and forth
            Assert.False(state.Look(true, 24));
            Assert.True(state.Low);
            Assert.True(state.Look(true, 25));
            Assert.False(state.Low);
        }

        [Fact]
        public void TheChargerEndsItAtOnceAndPullingItOutBringsItBack()
        {
            var state = Low(12);
            Assert.True(state.Look(onBattery: false, 12));
            Assert.Null(state.Limit(true, 13));
            Assert.True(state.Look(onBattery: true, 14));
            Assert.Equal(13, state.Limit(true, 13));
        }

        [Fact]
        public void AnUnreadableChargeChangesNothing()
        {
            var state = new LowBatteryState();
            Assert.False(state.Look(true, null));
            Assert.False(state.Low);
            state.Look(true, 15);
            Assert.False(state.Look(true, null));
            Assert.True(state.Low);
            Assert.True(state.Look(false, null)); // but the charger is seen
        }

        [Fact]
        public void TurnedOffThereIsNoLimit()
        {
            var state = Low();
            Assert.Equal(13, state.Limit(on: true, 13));
            Assert.Null(state.Limit(on: false, 13));
        }

        [Fact]
        public void KeptPowerLastsUntilTheBatteryIsCharged()
        {
            var state = Low(18);
            state.Said = true;
            state.Keep();
            Assert.Null(state.Limit(true, 13));
            state.Look(true, 9);
            Assert.Null(state.Limit(true, 13));
            state.Look(false, 15); // a short stop at the charger
            state.Look(true, 17);
            Assert.Null(state.Limit(true, 13));
            Assert.True(state.Said);
            state.Look(false, 25);
            state.Look(true, 20);
            Assert.Equal(13, state.Limit(true, 13));
            Assert.False(state.Said); // the next time it is said again
        }

        [Theory]
        [InlineData(15, 20, 13, true)]
        [InlineData(20, 15, 13, false)] // lowered
        [InlineData(7, 10, 13, false)] // still below the low battery limit
        [InlineData(25, 25, 13, false)]
        [InlineData(15, 20, null, false)] // it wasn't in force
        public void RaisingTheLimitByHandKeepsThePower(int before, int now, int? limit, bool expected) =>
            Assert.Equal(expected, LowBatteryRules.Keeps(before, now, limit));

        [Fact]
        public void AHoldAnswersOnlyAfterTheButtonWasUp()
        {
            var hold = new NoticeHold();
            Assert.False(hold.Look(true, 0)); // down as the notification came up
            Assert.False(hold.Look(true, 5));
            Assert.False(hold.Look(false, 5.1));
            Assert.False(hold.Look(true, 5.2));
            Assert.False(hold.Look(true, 5.8));
            Assert.True(hold.Look(true, 6.1));
        }

        [Fact]
        public void ATapIsNoHold()
        {
            var hold = new NoticeHold();
            hold.Look(false, 0);
            Assert.False(hold.Look(true, 0.1));
            Assert.False(hold.Look(false, 0.3));
            Assert.False(hold.Look(true, 0.4));
            Assert.False(hold.Look(true, 1.0));
        }

        private static void Says(string key, object?[] values, (string Key, object?[] Values) said)
        {
            Assert.Equal(key, said.Key);
            Assert.Equal(values, said.Values);
        }

        [Fact]
        public void TheNotificationSaysWhatTheDeviceDoes()
        {
            Says("LowBatteryNoticeLimited01", new object?[] { 18, 13 }, LowBatteryTexts.Notice(18, 13, null));
            Says("LowBatteryNoticeMode012", new object?[] { 18, 13, "Quiet" }, LowBatteryTexts.Notice(18, 13, new LimitRefusal(13, 25, 25, 30, "Quiet")));
            Says("LowBatteryNoticeRefused01", new object?[] { 18, 13 }, LowBatteryTexts.Notice(18, 13, new LimitRefusal(13, 25, 25, 30, null)));
            // Held at the edge of a range the firmware narrowed: those watts are the ones in force.
            Says("LowBatteryNoticeLimited01", new object?[] { 18, 25 }, LowBatteryTexts.Notice(18, 13, new LimitRefusal(13, 25, 25, 30, null, Held: 25)));
        }

        [Fact]
        public void TheCardNamesThePlayersLimitAndDynamicHasNone()
        {
            Says("LowBatteryLimitInUse01", new object?[] { 13, 25 }, LowBatteryTexts.Card(new LoweredLimit(13, 25)));
            Says("LowBatteryLimitDynamic0", new object?[] { 13 }, LowBatteryTexts.Card(new LoweredLimit(13, null)));
        }
    }
}
