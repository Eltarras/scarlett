using Scarlett.Services.Library;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The artwork picker's tiles, which stay as they are from one pick to the next, and which of several picks counts.</summary>
    public sealed class ArtTilesTests
    {
        private const string A = "https://a.example/1.png", B = "https://a.example/2.png";

        private static ArtChoice Choice(string url) => new("Steam", url + "?thumb", url);

        private static List<ArtTile> Shown(string? pick, params string[] found)
        {
            var tiles = ArtTiles.First(pick);
            tiles.AddRange(ArtTiles.More(tiles, found.Select(Choice)));
            return tiles;
        }

        private static IEnumerable<string?> Picks(IEnumerable<ArtTile> tiles) => tiles.Select(tile => tile.Pick);

        [Fact]
        public void TheOriginalIsAlwaysThereAndComesFirst()
        {
            Assert.Equal(new string?[] { null }, Picks(ArtTiles.First(null)));
            Assert.Equal(new[] { null, A }, Picks(ArtTiles.First(A)));
        }

        [Fact]
        public void APictureIsShownOnceHoweverOftenItIsFound()
        {
            Assert.Equal(new[] { null, B, A }, Picks(Shown(B, A, B, A)));
            Assert.Empty(ArtTiles.More(Shown(null, A), new[] { Choice(A) })); // the next page has it too
        }

        [Theory]
        [InlineData(null)]
        [InlineData(A)]
        [InlineData(B)]
        public void PickingATileMovesNoTile(string? pick)
        {
            var shown = Shown(A, B);
            Assert.Equal(shown, ArtTiles.AfterPick(shown, pick));
        }

        [Fact]
        public void APictureOfThePlayersOwnComesAfterTheOriginalAndTakesTheLastOnesPlace()
        {
            string first = OwnArt.Pick(OwnArt.NewName()), second = OwnArt.Pick(OwnArt.NewName());
            var shown = ArtTiles.AfterPick(Shown(null, A, B), first);
            Assert.Equal(new[] { null, first, A, B }, Picks(shown));
            Assert.Equal(new[] { null, second, A, B }, Picks(ArtTiles.AfterPick(shown, second)));
        }

        [Theory]
        [InlineData(null)]
        [InlineData(B)]
        public void APictureOfThePlayersOwnGoesOnceAnotherIsInUse(string? pick)
        {
            var shown = Shown(OwnArt.Pick(OwnArt.NewName()), A, B);
            Assert.Equal(new[] { null, A, B }, Picks(ArtTiles.AfterPick(shown, pick)));
        }

        [Fact]
        public void ASlowPickDoesntReplaceTheOneMadeAfterIt()
        {
            var picks = new LatestAsked();
            string inUse = "";
            int slow = picks.Ask("cover"), quick = picks.Ask("cover");
            Assert.True(picks.Finish("cover", quick, () => inUse = "quick"));
            Assert.False(picks.Finish("cover", slow, () => inUse = "slow"));
            Assert.Equal("quick", inUse);
        }

        [Fact]
        public void PicksForTwoKindsOfArtDontGetInEachOthersWay()
        {
            var picks = new LatestAsked();
            int applied = 0, cover = picks.Ask("cover"), banner = picks.Ask("banner");
            Assert.True(picks.Finish("banner", banner, () => applied++));
            Assert.True(picks.Finish("cover", cover, () => applied++));
            Assert.Equal(2, applied);
        }
    }
}
