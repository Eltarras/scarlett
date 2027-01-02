using Scarlett.Layout;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class HomeRowBesideTests
    {
        private static (double X, double Y) Place(double resting = 150, double width = 130, double height = 26, double left = 64, double right = 700,
            double taken = 0, bool hangs = false) =>
            HomeRowBeside.Place(450, 210, resting, width, height, gap: 14, inset: 8, left, right, taken, hangs);

        [Theory]
        [InlineData(126)] // wide tiles
        [InlineData(150)] // square tiles
        [InlineData(180)] // portrait tiles
        public void ItIsOverTheNextTileInEveryStyle(double resting) => Assert.Equal((464, 0), Place(resting));

        [Fact]
        public void WhereTheScreenEndsItIsOverTheTileBefore() => Assert.Equal((-144, 0), Place(left: 700, right: 64));

        [Fact]
        public void ALongTextNeedsItsWholeWidth()
        {
            Assert.Equal((464, 0), Place(width: 300, right: 314));
            Assert.Equal((-314, 0), Place(width: 300, left: 700, right: 313));
        }

        [Fact]
        public void LargeTextFitsOverSquareTiles() => Assert.Equal((464, 0), Place(height: 50));

        [Fact]
        public void WithoutRoomItIsInTheTilesLowerCorner()
        {
            Assert.Equal((8, 152), Place(resting: 180, height: 50));
            Assert.Equal((8, 176), Place(left: 64, right: 64));
            Assert.Equal((8, 176), Place(resting: 210)); // a picked tile that doesn't grow
        }

        [Fact]
        public void WhereTheTilesHangItIsUnderTheNextTile() => Assert.Equal((464, 184), Place(hangs: true));

        [Fact]
        public void TheRowsOwnTitleKeepsItsPlace() => Assert.Equal((8, 176), Place(taken: 40, hangs: true));
    }
}
