using Scarlett.Models;
using Scarlett.Services.Library;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>#334: a scan that can't read a Steam app's type keeps it where it was (Games or Apps).</summary>
    public sealed class KnownClassTests
    {
        private static Game Steam(string id, bool app = false, bool unknown = false) =>
            new() { Key = "steam:" + id, Source = GameSource.Steam, SourceId = id, Name = id, IsApp = app, TypeUnknown = unknown };

        [Fact]
        public void AnAppWhoseTypeCantBeReadStaysAnApp()
        {
            var scanned = Steam("993090", app: false, unknown: true);
            KnownClass.Keep(new[] { scanned }, new[] { Steam("993090", app: true) });
            Assert.True(scanned.IsApp);
        }

        [Fact]
        public void ATypeSteamGivesWins()
        {
            // Steam now calls it a game: it moves, whatever it was before.
            var scanned = Steam("993090", app: false);
            KnownClass.Keep(new[] { scanned }, new[] { Steam("993090", app: true) });
            Assert.False(scanned.IsApp);
        }

        [Fact]
        public void ANewGameWithNoTypeIsAGame()
        {
            var scanned = Steam("10", unknown: true);
            KnownClass.Keep(new[] { scanned }, new[] { Steam("20", app: true) });
            Assert.False(scanned.IsApp);
        }
    }
}
