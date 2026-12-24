using Scarlett.Layout;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class HomeRowRingMoveTests
    {
        private static HomeRowRingMove For(bool snap = false, bool shown = true, bool dragging = false, bool tilesMove = false,
            bool sameTile = false, bool samePlace = false) => HomeRowRingMoves.For(snap, shown, dragging, tilesMove, sameTile, samePlace);

        [Fact]
        public void AnotherTileIsReachedInOneGlide() => Assert.Equal(HomeRowRingMove.Glide, For(tilesMove: true));

        [Fact]
        public void ItStandsStillWhereTheRowScrollsTheTileIntoTheSamePlace()
        {
            Assert.Equal(HomeRowRingMove.Stay, For(tilesMove: true, samePlace: true));
            Assert.Equal(HomeRowRingMove.Stay, For(sameTile: true, samePlace: true));
        }

        [Fact]
        public void TheSameTileScrolledElsewhereKeepsItsRing() => Assert.Equal(HomeRowRingMove.Scroll, For(sameTile: true));

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        [InlineData(true, false)]
        public void ReduceMotionOrAHiddenRingPutsItThereAtOnce(bool snap, bool shown)
        {
            foreach (bool dragging in new[] { false, true })
                foreach (bool samePlace in new[] { false, true })
                    Assert.Equal(HomeRowRingMove.Jump, For(snap, shown, dragging, tilesMove: true, samePlace: samePlace));
        }

        [Fact]
        public void AFingerCarriesItWithTheRow()
        {
            Assert.Equal(HomeRowRingMove.Carry, For(dragging: true, sameTile: true));
            // A tap that picks another tile while the row moves: on its way to that one.
            Assert.Equal(HomeRowRingMove.Glide, For(dragging: true, tilesMove: true));
        }
    }
}
