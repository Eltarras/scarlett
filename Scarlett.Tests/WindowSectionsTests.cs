using Scarlett.Surfaces;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public class WindowSectionsTests
    {
        private static string Lines(bool suspended, params string[] collections) =>
            string.Join(",", WindowSections.Lines(collections, suspended).Select(l => l.Heading is { } heading ? $"[{heading}]" : l.Id));

        [Fact]
        public void GamesComeFirstThenAppsHiddenGamesAndDownloads() =>
            Assert.Equal("[Games],installed,allGames,emulated,[WindowMore],apps,hidden,downloads",
                Lines(false, "installed", "allGames", "emulated", "apps", "hidden"));

        [Fact]
        public void SuspendedFollowsAllGamesWhileThereAreAny()
        {
            Assert.Equal("[Games],installed,allGames,suspended,emulated,[WindowMore],apps,downloads", Lines(true, "installed", "allGames", "emulated", "apps"));
            Assert.Equal("[Games],installed,suspended,[WindowMore],apps,downloads", Lines(true, "installed", "apps"));
        }

        [Fact]
        public void APluginsCollectionIsOneOfGamesWhereverItStands() =>
            Assert.Equal("[Games],installed,maker.plugin/backlog,[WindowMore],apps,downloads", Lines(false, "installed", "apps", "maker.plugin/backlog"));
    }
}
