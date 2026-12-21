using Scarlett.Surfaces;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class LevelSlidersTests
    {
        private static LevelSliders Both() => new(LevelSliders.For(livingRoom: false, brightness: true));

        [Fact]
        public void VolumeIsAloneWhereTheScreenHasNoBrightnessToSet()
        {
            Assert.Equal(new[] { LevelSlider.Brightness, LevelSlider.Volume }, LevelSliders.For(livingRoom: false, brightness: true));
            Assert.Equal(new[] { LevelSlider.Volume }, LevelSliders.For(livingRoom: false, brightness: false));
            Assert.Equal(new[] { LevelSlider.Volume }, LevelSliders.For(livingRoom: true, brightness: true));
        }

        [Fact]
        public void TheStickSwitchesBetweenTheTwo()
        {
            var levels = Both();
            Assert.Equal(LevelSlider.Brightness, levels.Lit);
            Assert.True(levels.Switch());
            Assert.Equal(LevelSlider.Volume, levels.Lit);
            Assert.True(levels.Switch());
            Assert.Equal(LevelSlider.Brightness, levels.Lit);
            Assert.False(levels.Focused); // the cursor stays in the menu
        }

        [Fact]
        public void TheCursorComesInOnTheLitSlider()
        {
            var levels = Both();
            levels.Light(LevelSlider.Volume);
            levels.Enter();
            Assert.True(levels.Focused);
            Assert.Equal(LevelSlider.Volume, levels.Lit);
            levels.Leave();
            Assert.False(levels.Focused);
        }

        [Fact]
        public void TheLitSliderIsKeptUntilTheSlidersChange()
        {
            var levels = Both();
            levels.Light(LevelSlider.Volume);
            Assert.False(levels.Show(LevelSliders.For(livingRoom: false, brightness: true))); // the menu opened again
            Assert.Equal(LevelSlider.Volume, levels.Lit);

            // An external screen without a brightness: Volume alone, and nothing else can be lit.
            levels.Light(LevelSlider.Brightness);
            Assert.True(levels.Show(LevelSliders.For(livingRoom: false, brightness: false)));
            Assert.Equal(LevelSlider.Volume, levels.Lit);
            levels.Light(LevelSlider.Brightness);
            Assert.Equal(LevelSlider.Volume, levels.Lit);
            Assert.False(levels.Switch());
        }

        [Theory]
        [InlineData(0, 100)]    // above the top of the fill's travel
        [InlineData(10, 100)]
        [InlineData(110, 50)]
        [InlineData(210, 0)]
        [InlineData(400, 0)]    // dragged off the bottom
        [InlineData(-30, 100)]  // and off the top
        public void AFingerOnTheTrackPointsAtALevel(double y, int level) =>
            Assert.Equal(level, LevelSliders.LevelAt(y, height: 220, width: 20));

        [Fact]
        public void ATrackWithNoRoomIsZero() => Assert.Equal(0, LevelSliders.LevelAt(5, height: 0, width: 20));

        [Fact]
        public void TheFillRunsFromADotToTheWholeTrack()
        {
            Assert.Equal(20, LevelSliders.FillHeight(0, 220, 20));
            Assert.Equal(120, LevelSliders.FillHeight(50, 220, 20));
            Assert.Equal(220, LevelSliders.FillHeight(100, 220, 20));
            Assert.Equal(0, LevelSliders.FillHeight(50, 0, 20)); // not laid out yet
        }
    }
}
