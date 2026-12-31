using Scarlett.Models;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The names a game's art and details are looked up by, before and after the player renames it.</summary>
    public class GameLookupNamesTests
    {
        private static Game Of(GameSource source, string name, string? storeName = null, string? original = null, bool renamed = false) =>
            new() { Key = "a", Source = source, Name = name, StoreName = storeName, OriginalName = original, Renamed = renamed };

        [Theory]
        [InlineData(GameSource.Manual)]
        [InlineData(GameSource.RecompLauncher)]
        [InlineData(GameSource.Epic)]
        [InlineData(GameSource.Steam)]
        public void AGameThatWasntRenamedGoesByTheNameItWasFoundUnder(GameSource source)
        {
            var game = Of(source, "StarFarmRecomp");
            Assert.Equal("StarFarmRecomp", game.LookupName);
            Assert.Equal(new[] { "StarFarmRecomp" }, game.LookupNames);
        }

        [Theory]
        [InlineData(GameSource.RecompLauncher)]
        [InlineData(GameSource.Ubisoft)]
        [InlineData(GameSource.Epic)]
        [InlineData(GameSource.Steam)]
        public void ThePlayersNameComesFirstAndTheFoundOneAfterIt(GameSource source)
        {
            var game = Of(source, "Star Farm", storeName: "StarFarmRecomp", renamed: true);
            Assert.Equal("Star Farm", game.LookupName);
            Assert.Equal(new[] { "Star Farm", "StarFarmRecomp" }, game.LookupNames);
            Assert.Equal("StarFarmRecomp", game.FoundName);   // what "Use original game" goes by
            Assert.Equal("StarFarmRecomp", game.MatchName);   // renaming never takes a game off its store's tile
        }

        [Fact]
        public void ThePlayersNameGoesBeforeTheOriginalGamesToo()
        {
            var version = Of(GameSource.RecompLauncher, "Star Farm Reborn", original: "Star Farm 64");
            Assert.Equal(new[] { "Star Farm 64" }, version.LookupNames);

            var renamed = Of(GameSource.RecompLauncher, "Star Farm", storeName: "Star Farm Reborn", original: "Star Farm 64", renamed: true);
            Assert.Equal(new[] { "Star Farm", "Star Farm 64" }, renamed.LookupNames);
        }

        [Theory]
        [InlineData(GameSource.Manual)]
        [InlineData(GameSource.Emulated)]
        public void AGameAddedByHandHasOnlyItsNewName(GameSource source) =>
            Assert.Equal(new[] { "Star Farm" }, Of(source, "Star Farm", storeName: "StarFarmRecomp", renamed: true).LookupNames);

        [Fact]
        public void AStoresNameInAnotherLanguageIsNotThePlayers() =>
            Assert.Equal(new[] { "Star Farm" }, Of(GameSource.Steam, "Sternenhof", storeName: "Star Farm").LookupNames);
    }
}
