using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class FriendsViewModelTests
    {
        private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

        private static Person Steam(string name, bool online = false, string? game = null, string? last = null, int hoursAgo = 0) =>
            new(FriendService.Steam, name.ToLowerInvariant(), name, null, online, game, last, hoursAgo > 0 ? Now.AddHours(-hoursAgo) : null);

        private static Person Xbox(string name, bool online = false, string? game = null) =>
            new(FriendService.Xbox, name.ToLowerInvariant(), name, null, online, game, null, null);

        private sealed class Harness
        {
            public List<Person> People = new();
            public readonly List<string> Opened = new(), Profiles = new();
            public readonly FriendsViewModel Model;

            public Harness(params Person[] people)
            {
                People.AddRange(people);
                Model = new FriendsViewModel(() => People, Opened.Add, Profiles.Add);
                Model.Refresh();
            }

            public string[] Names => Model.List.Select(p => p.Name).ToArray();
        }

        [Fact]
        public void TheContractIdsNeverChange()
        {
            // A theme's layout binds to these (phase 4): a renamed ID would break every theme that uses it.
            var model = new Harness().Model;
            Assert.Equal(
                new[] { "friends.filter", "friends.filters", "friends.offline", "friends.online", "friends.people", "friends.playing", "friends.selected" },
                model.FeedIds.OrderBy(id => id, StringComparer.Ordinal));
            Assert.Equal(
                new[]
                {
                    "friends.filter.next", "friends.filter.previous", "friends.filter.set", "friends.play", "friends.profile", "friends.select",
                    "friends.select.next", "friends.select.previous",
                },
                model.ActionIds.OrderBy(id => id, StringComparer.Ordinal));
        }

        [Fact]
        public void PlayingComesFirstThenOnlineThenOfflineWithALastGameFirst()
        {
            var h = new Harness(
                Steam("Zed"), Steam("Mia", last: "Hades", hoursAgo: 5), Steam("Bo", online: true), Steam("Ann", online: true, game: "Celeste"),
                Steam("Kai", last: "Tunic", hoursAgo: 1), Steam("Al", online: true), Steam("Lu", online: true, game: "Balatro"));
            Assert.Equal(new[] { "Ann", "Lu", "Al", "Bo", "Kai", "Mia", "Zed" }, h.Names);
            Assert.Equal(new[] { "Ann", "Lu" }, h.Model.Playing.Select(p => p.Name));
            Assert.Equal(new[] { "Al", "Bo" }, h.Model.Online.Select(p => p.Name));
            Assert.Same(h.Model.List, h.Model.Read(FriendsViewModel.PeopleFeed));
        }

        [Fact]
        public void TheSameFriendStaysSelectedWhenARefreshMovesThem()
        {
            var h = new Harness(Steam("Ann", online: true), Steam("Bo", online: true), Steam("Cy", online: true));
            Assert.True(h.Model.Run(FriendsViewModel.SelectAt, 2));
            Assert.Equal("Cy", h.Model.Selected?.Name);
            // Cy starts a game: playing comes first, and the selection follows.
            h.People[2] = Steam("Cy", online: true, game: "Celeste");
            h.Model.Refresh();
            Assert.Equal(0, h.Model.Index);
            Assert.Equal("Cy", h.Model.Selected?.Name);
            Assert.Equal("steam:cy", h.Model.SelectedKey);
        }

        [Fact]
        public void SelectionStopsAtTheEnds()
        {
            var h = new Harness(Steam("Ann", online: true), Steam("Bo", online: true));
            Assert.False(h.Model.Run(FriendsViewModel.SelectPrevious));
            Assert.True(h.Model.Run(FriendsViewModel.SelectNext));
            Assert.Equal("Bo", h.Model.Selected?.Name);
            Assert.False(h.Model.Run(FriendsViewModel.SelectNext));
            Assert.False(h.Model.Run(FriendsViewModel.SelectAt, 5));
            Assert.False(h.Model.Run("friends.unknown"));
        }

        [Fact]
        public void TheFilterNarrowsTheListStartsAtTheTopAndWrapsAround()
        {
            var h = new Harness(Steam("Ann", online: true), Xbox("Bo", online: true), Steam("Cy", online: true));
            Assert.Equal(new (FriendService?, int)[] { (null, 3), (FriendService.Steam, 2), (FriendService.Xbox, 1) }, h.Model.FilterOptions());
            h.Model.Run(FriendsViewModel.SelectAt, 2);

            Assert.True(h.Model.Run(FriendsViewModel.FilterNext));
            Assert.Equal(FriendService.Steam, h.Model.Filter);
            Assert.Equal(new[] { "Ann", "Cy" }, h.Names);
            Assert.Equal(0, h.Model.Index);

            Assert.True(h.Model.Run(FriendsViewModel.FilterNext));
            Assert.Equal(new[] { "Bo" }, h.Names);
            Assert.True(h.Model.Run(FriendsViewModel.FilterNext));
            Assert.Null(h.Model.Filter);
            Assert.True(h.Model.Run(FriendsViewModel.FilterPrevious));
            Assert.Equal(FriendService.Xbox, h.Model.Filter);

            Assert.False(h.Model.Run(FriendsViewModel.FilterSet, FriendService.Xbox));
            Assert.True(h.Model.Run(FriendsViewModel.FilterSet, null));
            Assert.Equal(3, h.Model.List.Count);
        }

        [Fact]
        public void OneServiceHasNothingToFilter()
        {
            var h = new Harness(Steam("Ann", online: true), Steam("Bo"));
            Assert.Equal(2, h.Model.FilterOptions().Count); // All and Steam: the same list
            var none = new Harness();
            Assert.Single(none.Model.FilterOptions());
            Assert.False(none.Model.Run(FriendsViewModel.FilterNext));
        }

        [Fact]
        public void PlayOpensTheGameShownAndProfileTheFriendsPage()
        {
            var h = new Harness(Steam("Ann", online: true, game: "Celeste"), Steam("Bo", last: "Hades", hoursAgo: 2), Steam("Cy"));
            Assert.True(h.Model.Run(FriendsViewModel.Play));
            h.Model.Run(FriendsViewModel.SelectNext);
            Assert.True(h.Model.Run(FriendsViewModel.Play));
            Assert.Equal(new[] { "Celeste", "Hades" }, h.Opened);

            h.Model.Run(FriendsViewModel.SelectNext);
            Assert.False(h.Model.Run(FriendsViewModel.Play)); // nothing known to play
            Assert.True(h.Model.Run(FriendsViewModel.Profile));
            Assert.Equal(new[] { "https://steamcommunity.com/profiles/cy/" }, h.Profiles);
        }

        [Fact]
        public void NobodyMeansNothingSelectedAndNothingToDo()
        {
            var h = new Harness();
            Assert.Null(h.Model.Selected);
            Assert.Null(h.Model.SelectedKey);
            Assert.False(h.Model.Run(FriendsViewModel.Play));
            Assert.False(h.Model.Run(FriendsViewModel.Profile));
            Assert.False(h.Model.Run(FriendsViewModel.SelectNext));
        }
    }
}
