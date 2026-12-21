using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class StickPressesTests
    {
        private static StickPresses Rested()
        {
            var stick = new StickPresses();
            Assert.Null(stick.Update(0, 0, 0));
            return stick;
        }

        [Theory]
        [InlineData(0, 1, PadButton.Up)]
        [InlineData(0, -1, PadButton.Down)]
        [InlineData(1, 0, PadButton.Right)]
        [InlineData(-1, 0.4, PadButton.Left)]
        public void AFirmPushIsOnePress(double x, double y, PadButton press)
        {
            var stick = Rested();
            Assert.Equal(press, stick.Update(x, y, 10));
            Assert.Null(stick.Update(x, y, 26));
        }

        [Fact]
        public void DriftAndALightTouchDoNothing()
        {
            var stick = Rested();
            for (int t = 0; t < 3000; t += 16) Assert.Null(stick.Update(0.12, -0.2, t));
            for (int t = 3000; t < 6000; t += 16) Assert.Null(stick.Update(0, 0.6, t));
        }

        [Fact]
        public void HeldUpOrDownItRepeatsLeftAndRightDoNot()
        {
            var stick = Rested();
            Assert.Equal(PadButton.Up, stick.Update(0, 1, 0));
            Assert.Null(stick.Update(0, 1, StickPresses.RepeatDelayMs - 1));
            Assert.Equal(PadButton.Up, stick.Update(0, 1, StickPresses.RepeatDelayMs));
            Assert.Null(stick.Update(0, 1, StickPresses.RepeatDelayMs + 1));
            Assert.Equal(PadButton.Up, stick.Update(0, 1, StickPresses.RepeatDelayMs + StickPresses.RepeatRateMs));

            stick = Rested();
            Assert.Equal(PadButton.Right, stick.Update(1, 0, 0));
            for (int t = 16; t < 3000; t += 16) Assert.Null(stick.Update(1, 0, t));
        }

        [Fact]
        public void LeaningAsideWhileHeldDoesNotPickTheOtherSlider()
        {
            var stick = Rested();
            Assert.Equal(PadButton.Up, stick.Update(0.2, 0.9, 0));
            Assert.Null(stick.Update(0.9, 0.5, 16));
            Assert.Null(stick.Update(0.9, 0.1, 5000)); // no longer up, not let go either
            Assert.Null(stick.Update(0, 0, 5016));
            Assert.Equal(PadButton.Right, stick.Update(0.9, 0.1, 5032));
        }

        [Fact]
        public void TheOppositeWayCountsWithoutARest()
        {
            var stick = Rested();
            Assert.Equal(PadButton.Up, stick.Update(0, 1, 0));
            Assert.Equal(PadButton.Down, stick.Update(0, -1, 16));
        }

        [Fact]
        public void HeldFromBeforeItCountsOnlyOnceLetGo()
        {
            var stick = new StickPresses();
            Assert.Null(stick.Update(0, 1, 0));
            Assert.Null(stick.Update(0, 1, 2000));
            Assert.Null(stick.Update(0, 0, 2016));
            Assert.Equal(PadButton.Up, stick.Update(0, 1, 2032));
            stick.Reset();
            Assert.Null(stick.Update(0, 1, 4000));
        }
    }
}
