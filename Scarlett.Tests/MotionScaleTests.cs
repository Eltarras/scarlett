using System;
using Scarlett.Theming;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Motion's statics are shared: these tests change them, so they run on their own.</summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class MotionCollection
    {
        public const string Name = "Motion statics";
    }

    /// <summary>
    /// Windows' Animation effects off turns Scarlett's durations off, but not the speeds the cursor moves at: with them
    /// off too, Home's row snapped to each tile and felt like a low frame rate (SR-JUUL7).
    /// </summary>
    [Collection(MotionCollection.Name)]
    public sealed class MotionScaleTests : IDisposable
    {
        private readonly bool _windows = Motion.WindowsAnimations;
        private readonly double _theme = Motion.ThemeScale;

        public void Dispose()
        {
            Motion.WindowsAnimations = _windows;
            Motion.ThemeScale = _theme;
        }

        [Fact]
        public void WithWindowsAnimationsOffTheCursorStillGlides()
        {
            Motion.ThemeScale = 1;
            Motion.WindowsAnimations = false;

            Assert.Equal(Motion.TileRate, Motion.TileSpeed);
            Assert.Equal(Motion.RingRate, Motion.RingSpeed);
            Assert.Equal(Motion.ScrollRate, Motion.ScrollSpeed);
        }

        [Fact]
        public void WithWindowsAnimationsOffDurationsAreInstant()
        {
            Motion.ThemeScale = 1;
            Motion.WindowsAnimations = false;

            Assert.Equal(0, Motion.Scale);
            Assert.Equal(TimeSpan.FromMilliseconds(1), Motion.Normal);
            Assert.Equal(TimeSpan.FromMilliseconds(1), Motion.Scaled(1100));
        }

        [Fact]
        public void TheThemesMotionScaleStillSetsTheCursorsSpeed()
        {
            Motion.WindowsAnimations = false;

            Motion.ThemeScale = 2;
            Assert.Equal(Motion.RingRate / 2, Motion.RingSpeed);

            // motionScale 0 is the theme asking for no motion at all: the cursor jumps.
            Motion.ThemeScale = 0;
            Assert.Equal(1000, Motion.RingSpeed);
            Assert.Equal(1000, Motion.TileSpeed);
            Assert.Equal(1000, Motion.ScrollSpeed);
        }

        [Fact]
        public void WithWindowsAnimationsOnNothingChanges()
        {
            Motion.WindowsAnimations = true;
            Motion.ThemeScale = 1;

            Assert.Equal(1, Motion.Scale);
            Assert.Equal(Motion.TileRate, Motion.TileSpeed);
            Assert.Equal(TimeSpan.FromMilliseconds(Motion.NormalMs), Motion.Normal);
        }
    }
}
