using Scarlett.HostApi;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class ContributionRegistryTests
    {
        private static readonly ContributionPoint<string, int> Rows = new("test.rows");
        private static readonly ContributionPoint<string, int> Tiles = new("test.tiles");

        private static string[] Ids<TValue, TContext>(IEnumerable<Contribution<TValue, TContext>> items) =>
            items.Select(c => c.Id).ToArray();

        [Fact]
        public void LookupsGoByOrderHint()
        {
            var registry = new ContributionRegistry();
            registry.Add(Rows, "c", "C", order: 300);
            registry.Add(Rows, "a", "A", order: 100);
            registry.Add(Rows, "b", "B", order: 200);

            Assert.Equal(new[] { "a", "b", "c" }, Ids(registry.All(Rows)));
            Assert.Equal(new[] { "A", "B", "C" }, registry.All(Rows).Select(c => c.Value));
        }

        [Fact]
        public void EqualHintsKeepTheOrderTheyWereAddedIn()
        {
            var registry = new ContributionRegistry();
            registry.Add(Rows, "second", "", order: 10);
            registry.Add(Rows, "first", "", order: 0);
            registry.Add(Rows, "third", "", order: 10);
            registry.Add(Rows, "fourth", "", order: 10);

            Assert.Equal(new[] { "first", "second", "third", "fourth" }, Ids(registry.All(Rows)));
            // The same on every lookup.
            Assert.Equal(Ids(registry.All(Rows)), Ids(registry.All(Rows)));
        }

        [Fact]
        public void ASecondContributionWithTheSameIdIsRefused()
        {
            var registry = new ContributionRegistry();
            Assert.True(registry.Add(Rows, "play", "built-in", order: 0));
            Assert.False(registry.Add(Rows, "play", "plugin's", order: -100, owner: "example.plugin"));

            var play = Assert.Single(registry.All(Rows));
            Assert.Equal("built-in", play.Value);
            Assert.Equal(ContributionRegistry.ScarlettOwner, play.Owner);
        }

        [Fact]
        public void AnIdIsUniqueOnItsPointOnly()
        {
            // The Home tab and Settings' Home category are both "home".
            var registry = new ContributionRegistry();
            Assert.True(registry.Add(Rows, "home", "row"));
            Assert.True(registry.Add(Tiles, "home", "tile"));
            Assert.Equal("row", registry.Find(Rows, "home")!.Value);
            Assert.Equal("tile", registry.Find(Tiles, "home")!.Value);
        }

        [Fact]
        public void APointIdKeepsTheTypesItWasFirstUsedWith()
        {
            var registry = new ContributionRegistry();
            registry.Add(Rows, "a", "A");
            var other = new ContributionPoint<int, string>("test.rows");
            Assert.Throws<InvalidOperationException>(() => registry.Add(other, "b", 2));
            Assert.Throws<InvalidOperationException>(() => registry.All(other));
            Assert.Single(registry.All(Rows));
        }

        [Fact]
        public void VisibleAsksEachPredicateAboutTheContext()
        {
            var registry = new ContributionRegistry();
            registry.Add(Rows, "always", "", order: 0);
            registry.Add(Rows, "even", "", order: 1, visible: n => n % 2 == 0);
            registry.Add(Rows, "big", "", order: 2, visible: n => n > 10);

            Assert.Equal(new[] { "always", "even" }, Ids(registry.Visible(Rows, 4)));
            Assert.Equal(new[] { "always", "big" }, Ids(registry.Visible(Rows, 11)));
            Assert.Equal(new[] { "always", "even", "big" }, Ids(registry.Visible(Rows, 12)));
            // Hidden ones stay in All, in their place.
            Assert.Equal(new[] { "always", "even", "big" }, Ids(registry.All(Rows)));
            Assert.False(registry.Find(Rows, "big")!.IsVisible(3));
        }

        [Fact]
        public void APredicateThatThrowsHidesOnlyItsOwnContribution()
        {
            var registry = new ContributionRegistry();
            registry.Add(Rows, "fine", "", order: 0);
            registry.Add(Rows, "broken", "", order: 1, visible: _ => throw new InvalidOperationException("plugin bug"), owner: "example.plugin");
            registry.Add(Rows, "after", "", order: 2);

            Assert.Equal(new[] { "fine", "after" }, Ids(registry.Visible(Rows, 0)));
        }

        [Fact]
        public void RemovingAnOwnerTakesItsContributionsFromEveryPoint()
        {
            var registry = new ContributionRegistry();
            registry.Add(Rows, "play", "", order: 0);
            registry.Add(Rows, "steamdb", "", order: 50, owner: "example.plugin");
            registry.Add(Rows, "rename", "", order: 100);
            registry.Add(Tiles, "backlog", "", owner: "example.plugin");
            registry.Add(Tiles, "other", "", owner: "other.plugin");

            Assert.Equal(2, registry.RemoveOwner("example.plugin"));
            Assert.Equal(new[] { "play", "rename" }, Ids(registry.All(Rows)));
            Assert.Equal(new[] { "other" }, Ids(registry.All(Tiles)));
            Assert.Equal(0, registry.RemoveOwner("example.plugin"));

            // The ID is free again, and the contribution goes where its hint puts it.
            Assert.True(registry.Add(Rows, "steamdb", "", order: 50, owner: "example.plugin"));
            Assert.Equal(new[] { "play", "steamdb", "rename" }, Ids(registry.All(Rows)));
        }

        [Fact]
        public void ALookupIsASnapshot()
        {
            var registry = new ContributionRegistry();
            registry.Add(Rows, "a", "");
            var before = registry.All(Rows);
            registry.Add(Rows, "b", "");
            registry.RemoveOwner(ContributionRegistry.ScarlettOwner);

            Assert.Equal(new[] { "a" }, Ids(before));
            Assert.Empty(registry.All(Rows));
        }

        [Fact]
        public void AnEmptyPointHasNothing()
        {
            var registry = new ContributionRegistry();
            Assert.Empty(registry.All(Rows));
            Assert.Empty(registry.Visible(Rows, 0));
            Assert.Null(registry.Find(Rows, "a"));
        }

        [Fact]
        public void IdsAndOwnersCantBeEmpty()
        {
            var registry = new ContributionRegistry();
            Assert.ThrowsAny<ArgumentException>(() => registry.Add(Rows, "", ""));
            Assert.ThrowsAny<ArgumentException>(() => registry.Add(Rows, "a", "", owner: ""));
            Assert.ThrowsAny<ArgumentException>(() => new ContributionPoint<string, int>(""));
            Assert.Empty(registry.All(Rows));
        }
    }
}
