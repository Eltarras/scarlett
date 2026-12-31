using Scarlett.Services.MouseControls;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The badges over a game that show which button clicks where.</summary>
    public sealed class SpotMarkersTests
    {
        private const float Width = 1920, Height = 1080, Tall = 39, Away = 30, Space = 7;

        private static List<SpotBadge> Place(params (float X, float Y, float Width)[] marks) => SpotMarkers.Place(marks, Width, Height, Tall, Away, Space);

        private static void AssertClear((float X, float Y, float Width)[] marks)
        {
            var badges = Place(marks);
            Assert.Equal(marks.Length, badges.Count);
            for (int i = 0; i < badges.Count; i++)
            {
                var b = badges[i];
                Assert.True(b.Left >= 0 && b.Top >= 0 && b.Right <= Width && b.Bottom <= Height, $"{i} leaves the window: {b}");
                Assert.All(marks, m => Assert.False(b.Covers(m.X, m.Y, 0), $"{i} covers a spot"));
                for (int j = i + 1; j < badges.Count; j++) Assert.False(b.Near(badges[j], 0), $"{i} and {j} overlap");
            }
        }

        [Fact]
        public void ABadgeSitsAboveLeftOfItsSpot()
        {
            var b = Place((900, 500, 40)).Single();
            Assert.True(b.Right < 900 && b.Bottom < 500);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(1919, 0)]
        [InlineData(0, 1079)]
        [InlineData(1919, 1079)]
        [InlineData(960, 2)]
        [InlineData(3, 540)]
        public void AtTheEdgeItMovesToTheOtherSide(float x, float y) => AssertClear(new[] { (x, y, 60f) });

        [Fact]
        public void ARowOfButtonsAtTheBottomKeepsEveryBadgeReadable() =>
            AssertClear(Enumerable.Range(0, 8).Select(i => (700f + i * 70, 1050f, i % 2 == 0 ? 40f : 62f)).ToArray());

        [Fact]
        public void TwoButtonsOnTheSameSpotBothShow() => AssertClear(new[] { (800f, 400f, 40f), (800f, 400f, 40f) });

        [Fact]
        public void WithoutRoomItStaysInTheWindow()
        {
            var b = SpotMarkers.Place(new[] { (20f, 20f, 40f) }, 60, 50, Tall, Away, Space).Single();
            Assert.True(b.Left >= 0 && b.Top >= 0 && b.Right <= 60 && b.Bottom <= 50);
        }
    }
}
