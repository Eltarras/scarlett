using Scarlett.Models;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class HomeViewModelTests
    {
        private static Game Game(string name) => new() { Key = "steam:" + name.ToLowerInvariant(), Source = GameSource.Steam, SourceId = name, Name = name };

        private sealed class Harness
        {
            public readonly List<Game> QuickResume = new();
            public readonly List<Game> Recent = new();
            public int RecentCount = 10;
            public QuickResumePlacement Placement = QuickResumePlacement.Row;
            public readonly List<string> Done = new();
            public readonly HomeViewModel Model;

            public Harness()
            {
                Model = new HomeViewModel(() => QuickResume, () => Recent, () => RecentCount, () => Placement,
                    game => Done.Add("play:" + game.Name), game => Done.Add("close:" + game.Name), () => Done.Add("library"));
            }

            public string[] Row() => Model.Games.Select(g => g.Name).ToArray();
        }

        /// <summary>Played last: Alpha, Bravo, Charlie, Delta, Echo. In Quick Resume: Charlie (running), then Echo.</summary>
        private static Harness Home(QuickResumePlacement placement = QuickResumePlacement.Row)
        {
            var h = new Harness { Placement = placement };
            foreach (var name in new[] { "Alpha", "Bravo", "Charlie", "Delta", "Echo" }) h.Recent.Add(Game(name));
            h.QuickResume.Add(h.Recent[2]);
            h.QuickResume.Add(h.Recent[4]);
            h.Model.Refresh();
            return h;
        }

        [Fact]
        public void TheContractIdsNeverChange()
        {
            // A theme's layout binds to these (phase 4): a renamed ID would break every theme that uses it.
            var model = new Harness().Model;
            Assert.Equal(
                new[] { "home.games", "home.hero", "home.quick-resume", "home.quick-resume.in-row", "home.quick-resume.placement",
                    "home.quick-resume.selected", "home.selected" },
                model.FeedIds.OrderBy(id => id, StringComparer.Ordinal));
            Assert.Equal(
                new[] { "home.close", "home.library", "home.next", "home.open", "home.previous", "home.quick-resume.close",
                    "home.quick-resume.next", "home.quick-resume.open", "home.quick-resume.previous", "home.quick-resume.select",
                    "home.select" },
                model.ActionIds.OrderBy(id => id, StringComparer.Ordinal));
            Assert.Equal("home:library", HomeViewModel.LibraryTileId);
        }

        [Fact]
        public void QuickResumeLeadsTheRowWhenItSharesIt()
        {
            var h = Home(QuickResumePlacement.Row);
            Assert.Equal(new[] { "Charlie", "Echo", "Alpha", "Bravo", "Delta" }, h.Row());
            Assert.Equal(2, h.Model.QuickResumeInRow);
            Assert.Equal(2, h.Model.Read(HomeViewModel.InRowFeed));
            Assert.Equal(QuickResumePlacement.Row, h.Model.Read(HomeViewModel.PlacementFeed));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void QuickResumeLeavesTheRowWhenItHasItsOwnPlace(bool dock)
        {
            var h = Home(dock ? QuickResumePlacement.Dock : QuickResumePlacement.Strip);
            Assert.Equal(new[] { "Alpha", "Bravo", "Delta" }, h.Row());
            Assert.Equal(0, h.Model.QuickResumeInRow);
        }

        [Fact]
        public void TheRowShowsBetweenThreeAndThirtyGamesPlayedLast()
        {
            var h = new Harness { Placement = QuickResumePlacement.Strip, RecentCount = 1 };
            for (int i = 0; i < 40; i++) h.Recent.Add(Game("Game" + i));
            h.Model.Refresh();
            Assert.Equal(3, h.Model.Games.Count);

            h.RecentCount = 100;
            h.Model.Refresh();
            Assert.Equal(30, h.Model.Games.Count);

            // The games in Quick Resume don't count against it.
            h.Placement = QuickResumePlacement.Row;
            h.RecentCount = 5;
            h.QuickResume.Add(h.Recent[0]);
            h.Model.Refresh();
            Assert.Equal(new[] { "Game0", "Game1", "Game2", "Game3", "Game4", "Game5" }, h.Row());
        }

        [Fact]
        public void TheTilePickedStaysOnItsGameAcrossARefresh()
        {
            var h = Home();
            Assert.True(h.Model.Run(HomeViewModel.Select, 3)); // Bravo
            Assert.Equal("Bravo", h.Model.Selected!.Name);

            // Echo leaves Quick Resume and drops back among the games played last.
            h.QuickResume.RemoveAt(1);
            h.Model.Refresh();
            Assert.Equal(new[] { "Charlie", "Alpha", "Bravo", "Delta", "Echo" }, h.Row());
            Assert.Equal("Bravo", h.Model.Selected!.Name);
            Assert.Equal(2, h.Model.Read(HomeViewModel.SelectedFeed));
        }

        [Fact]
        public void TheFirstTileIsPickedWhenItsGameLeavesTheRowOrOnTheLibraryTile()
        {
            var h = Home();
            h.Model.Run(HomeViewModel.Select, 4); // Delta
            h.Recent.RemoveAt(3);
            h.Model.Refresh();
            Assert.Equal(0, h.Model.Index);

            h.Model.Run(HomeViewModel.Select, h.Model.Games.Count); // Full library
            h.Model.Refresh();
            Assert.Equal(0, h.Model.Index);
        }

        [Fact]
        public void MovingAlongTheRowStopsAtItsEnds()
        {
            var h = Home();
            Assert.False(h.Model.Run(HomeViewModel.Previous));
            Assert.Equal(0, h.Model.Index);
            for (int i = 0; i < h.Model.Games.Count; i++) Assert.True(h.Model.Run(HomeViewModel.Next));
            Assert.Equal(h.Model.Games.Count, h.Model.Index); // the Full library tile ends the row
            Assert.False(h.Model.OnGame);
            Assert.Null(h.Model.Selected);
            Assert.False(h.Model.Run(HomeViewModel.Next));
            Assert.True(h.Model.Run(HomeViewModel.Previous));
            Assert.Equal("Delta", h.Model.Selected!.Name);

            Assert.False(h.Model.Run(HomeViewModel.Select, -1));
            Assert.False(h.Model.Run(HomeViewModel.Select, h.Model.Games.Count + 1));
            Assert.False(h.Model.Run(HomeViewModel.Select, "1"));
        }

        [Fact]
        public void APlaysTheGamePickedOrOpensTheLibrary()
        {
            var h = Home();
            h.Model.Run(HomeViewModel.Select, 2);
            Assert.True(h.Model.Run(HomeViewModel.Open));
            h.Model.Run(HomeViewModel.Select, h.Model.Games.Count);
            Assert.True(h.Model.Run(HomeViewModel.Open));
            Assert.True(h.Model.Run(HomeViewModel.OpenLibrary));
            Assert.Equal(new[] { "play:Alpha", "library", "library" }, h.Done);
        }

        [Fact]
        public void YClosesTheGamePickedOnly()
        {
            var h = Home();
            Assert.True(h.Model.Run(HomeViewModel.Close));
            h.Model.Run(HomeViewModel.Select, h.Model.Games.Count);
            Assert.False(h.Model.Run(HomeViewModel.Close));
            Assert.Equal(new[] { "close:Charlie" }, h.Done);
        }

        [Fact]
        public void TheQuickResumeCardPickedStaysInRangeAndStopsAtTheEnds()
        {
            var h = Home(QuickResumePlacement.Strip);
            Assert.Empty(h.Model.QuickResume);
            Assert.False(h.Model.Run(HomeViewModel.QuickResumeOpen));
            Assert.False(h.Model.Run(HomeViewModel.QuickResumeClose));

            h.Model.ShowQuickResume(h.QuickResume.ToList());
            Assert.Same(h.Model.QuickResume, h.Model.Read(HomeViewModel.QuickResumeFeed));
            Assert.False(h.Model.Run(HomeViewModel.QuickResumePrevious));
            Assert.True(h.Model.Run(HomeViewModel.QuickResumeNext));
            Assert.False(h.Model.Run(HomeViewModel.QuickResumeNext));
            Assert.Equal(1, h.Model.Read(HomeViewModel.QuickResumeSelectedFeed));
            Assert.True(h.Model.Run(HomeViewModel.QuickResumeOpen));
            Assert.True(h.Model.Run(HomeViewModel.QuickResumeClose));
            Assert.Equal(new[] { "play:Echo", "close:Echo" }, h.Done);

            // Echo was resumed: the card picked moves back onto the one left.
            h.Model.ShowQuickResume(new[] { h.QuickResume[0] });
            Assert.Equal(0, h.Model.QuickResumeIndex);
            // None left: the place is kept for when the strip comes back.
            h.Model.ShowQuickResume(Array.Empty<Game>());
            Assert.Equal(0, h.Model.QuickResumeIndex);

            Assert.False(h.Model.Run(HomeViewModel.QuickResumeSelect, 0));
            h.Model.ShowQuickResume(h.QuickResume.ToList());
            Assert.True(h.Model.Run(HomeViewModel.QuickResumeSelect, 1));
            Assert.False(h.Model.Run(HomeViewModel.QuickResumeSelect, 2));
        }

        [Fact]
        public void TheHeroShowsTheCardTheCursorCameFromOtherwiseTheTile()
        {
            var h = Home(QuickResumePlacement.Strip);
            h.Model.ShowQuickResume(h.QuickResume.ToList());
            h.Model.Run(HomeViewModel.QuickResumeSelect, 1);
            Assert.Equal("Alpha", h.Model.Hero!.Name);

            h.Model.HeroFromQuickResume = true;
            Assert.Equal("Echo", h.Model.Hero!.Name);
            Assert.Same(h.Model.Hero, h.Model.Read(HomeViewModel.HeroFeed));

            // The strip emptied while the hero still followed it: back to the row's tile.
            h.Model.ShowQuickResume(Array.Empty<Game>());
            Assert.Equal("Alpha", h.Model.Hero!.Name);

            h.Model.HeroFromQuickResume = false;
            h.Model.Run(HomeViewModel.Select, h.Model.Games.Count);
            Assert.Null(h.Model.Hero);
        }

        [Fact]
        public void AnEmptyHomeHasOnlyTheLibraryTile()
        {
            var h = new Harness();
            h.Model.Refresh();
            Assert.Empty(h.Model.Games);
            Assert.Equal(0, h.Model.Index);
            Assert.False(h.Model.OnGame);
            Assert.Null(h.Model.Hero);
            Assert.False(h.Model.Run(HomeViewModel.Next));
            Assert.False(h.Model.Run(HomeViewModel.Previous));
            Assert.False(h.Model.Run(HomeViewModel.Close));
            Assert.True(h.Model.Run(HomeViewModel.Open));
            Assert.Equal(new[] { "library" }, h.Done);
        }
    }
}
