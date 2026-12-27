using Scarlett.Theming;
using System;
using System.IO;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Scarlett's motion is on unless the player turns Reduce motion on (Settings → Appearance). Windows' Animation
    /// effects isn't followed: 0.2.8 did, and Home's row and the highlight stopped gliding on every device that has it off.
    /// </summary>
    public sealed class MotionTests
    {
        private static string Source(params string[] parts) =>
            File.ReadAllText(Path.Combine([LayoutCatalogTests.RepoRoot(), .. parts]));

        /// <summary>Runs with Reduce motion as given, and puts it back: Motion is shared by everything in the process.</summary>
        private static void With(bool reduced, Action check)
        {
            bool before = Motion.Reduced;
            Motion.Reduced = reduced;
            try { check(); }
            finally { Motion.Reduced = before; }
        }

        [Fact]
        public void MotionPlaysUnlessReduced() => With(false, () =>
        {
            Assert.Equal(Motion.ThemeScale, Motion.Scale);
            Assert.Equal(Motion.TileRate / Motion.ThemeScale, Motion.TileSpeed);
            Assert.Equal(Motion.RingRate / Motion.ThemeScale, Motion.RingSpeed);
            Assert.Equal(Motion.ScrollRate / Motion.ThemeScale, Motion.ScrollSpeed);
            Assert.Equal(TimeSpan.FromMilliseconds(Motion.NormalMs * Motion.ThemeScale), Motion.Normal);
        });

        [Fact]
        public void ReduceMotionTurnsEveryMotionOff() => With(true, () =>
        {
            Assert.Equal(0, Motion.Scale);
            // What Home's row and the grids take as "no animation" (HomeRowMotion.Instant).
            Assert.Equal(1000, Motion.TileSpeed);
            Assert.Equal(1000, Motion.RingSpeed);
            Assert.Equal(1000, Motion.ScrollSpeed);
            Assert.Equal(1000, Motion.MarqueeSpeed);
            // Never zero: composition animations refuse a zero duration.
            Assert.Equal(TimeSpan.FromMilliseconds(1), Motion.Normal);
            Assert.Equal(TimeSpan.FromMilliseconds(1), Motion.Scaled(1600));
        });

        [Theory]
        [InlineData(0, 1, 1000)]      // 0 means no animation, not a tile or ring that never arrives.
        [InlineData(-5, 1, 1000)]
        [InlineData(0, 0, 1000)]
        [InlineData(13, 1, 13)]
        [InlineData(13, 2, 6.5)]
        [InlineData(1e-12, 1, Motion.SlowestSpeed)]
        [InlineData(13, 1e9, Motion.SlowestSpeed)]
        public void AThemesSpeedAlwaysGivesARealDuration(double rate, double scale, double speed) => With(false, () =>
        {
            var (tile, ring, scroll, themeScale) = (Motion.TileRate, Motion.RingRate, Motion.ScrollRate, Motion.ThemeScale);
            try
            {
                Motion.TileRate = Motion.RingRate = Motion.ScrollRate = rate;
                Motion.ThemeScale = scale;
                foreach (double read in new[] { Motion.TileSpeed, Motion.RingSpeed, Motion.ScrollSpeed })
                {
                    Assert.Equal(speed, read, 9);
                    // How Home's row turns a speed into a duration (HomeRowMotion): nine time constants. The compositor
                    // takes a millisecond to 24 days.
                    Assert.InRange(TimeSpan.FromSeconds(9 / read), TimeSpan.FromMilliseconds(1), TimeSpan.FromDays(24));
                }
            }
            finally
            {
                (Motion.TileRate, Motion.RingRate, Motion.ScrollRate, Motion.ThemeScale) = (tile, ring, scroll, themeScale);
            }
        });

        [Fact]
        public void ChangedIsRaisedWhenReduceMotionChanges() => With(false, () =>
        {
            int raised = 0;
            void Count() => raised++;
            Motion.Changed += Count;
            try
            {
                Motion.Reduced = false;
                Assert.Equal(0, raised);
                Motion.Reduced = true;
                Assert.Equal(1, raised);
                Motion.Reduced = true;
                Assert.Equal(1, raised);
                Motion.Reduced = false;
                Assert.Equal(2, raised);
            }
            finally { Motion.Changed -= Count; }
        });

        [Fact]
        public void ReduceMotionIsOffByDefault() => Assert.False(new Models.ScarlettSettingsData().ReduceMotion);

        [Fact]
        public void MotionComesFromTheSettingNotFromWindows()
        {
            string appearance = Source("Scarlett", "Theming", "Appearance.cs");
            Assert.Contains("Motion.Reduced = SettingsStore.Data.ReduceMotion;", appearance);
            Assert.DoesNotContain("AnimationsEnabled", appearance);
        }
    }
}
