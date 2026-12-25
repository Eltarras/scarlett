using Scarlett.Surfaces;
using System;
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

        [Theory]
        [InlineData(true, true, "[WindowDiscover],store,game-pass,")]
        [InlineData(true, false, "[WindowDiscover],store,")]
        [InlineData(false, true, "[WindowDiscover],game-pass,")]
        [InlineData(false, false, "")]
        public void TheStoreAndGamePassHaveTheirOwnHeadingUnlessBothAreOff(bool store, bool gamePass, string between) =>
            Assert.Equal($"[Games],installed,{between}[WindowMore],apps,downloads",
                string.Join(",", WindowSections.Lines(["installed", "apps"], false, store, gamePass).Select(l => l.Heading is { } heading ? $"[{heading}]" : l.Id)));

        [Fact]
        public void FriendsAreTheFirstUnderMoreUnlessTheyAreOff() =>
            Assert.Equal("[Games],installed,[WindowMore],friends,apps,downloads",
                string.Join(",", WindowSections.Lines(["installed", "apps"], false, friends: true).Select(l => l.Heading is { } heading ? $"[{heading}]" : l.Id)));

        [Fact]
        public void TheCoversFillTheWidthAndNeverWrapEarly()
        {
            for (double room = 124; room < 4000; room += 0.5)
            {
                double each = WindowSections.CoverWidth(room);
                double beside = Math.Floor(room / WindowSections.LeastCover);
                Assert.InRange(each, WindowSections.LeastCover, WindowSections.LeastCover * 2);
                Assert.InRange(room - each * beside, 0, beside); // under a pixel for each cover
            }
            Assert.Equal(WindowSections.LeastCover, WindowSections.CoverWidth(0));
        }

        [Fact]
        public void APluginsCollectionIsOneOfGamesWhereverItStands() =>
            Assert.Equal("[Games],installed,maker.plugin/backlog,[WindowMore],apps,downloads", Lines(false, "installed", "apps", "maker.plugin/backlog"));
    }
}
