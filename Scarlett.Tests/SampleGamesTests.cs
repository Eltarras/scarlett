using System;
using System.IO;
using System.Linq;
using Scarlett.Models;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The made-up games in Scarlett's previews and the pictures that ship for them.</summary>
    public sealed class SampleGamesTests
    {
        [Fact]
        public void ThePicturesThatShipAreTheOnesThePreviewsUse()
        {
            string folder = Path.Combine(LayoutCatalogTests.RepoRoot(), "Scarlett", "Assets", "Onboarding");
            var used = SampleGames.All.Select(SampleGames.Tile).Concat(new[] { SampleGames.Wide, SampleGames.Cover, SampleGames.Logo });
            var there = Directory.GetFiles(folder).Select(file => Path.GetFileName(file));
            Assert.Equal(used.OrderBy(x => x, StringComparer.Ordinal), there.OrderBy(x => x, StringComparer.Ordinal));
        }

        [Theory]
        [InlineData("Lanternmoor", "LanternmoorTile.jpg")]
        [InlineData("Tarmac Nine", "TarmacNineTile.jpg")]
        public void ATilePictureIsNamedAfterItsGame(string game, string file) => Assert.Equal(file, SampleGames.Tile(game));
    }
}
