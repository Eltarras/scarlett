using Scarlett.Models;
using Scarlett.Surfaces;
using System.Threading.Tasks;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class LibraryRefreshTests
    {
        [Fact]
        public async Task ManualRefreshChecksForNewPurchasesEvenWithAFreshCache()
        {
            var installed = new TaskCompletionSource();
            var owned = new TaskCompletionSource();
            bool forced = false;

            var refresh = LibraryRefresh.ManualAsync(() => installed.Task, force =>
            {
                forced = force;
                return owned.Task;
            });

            installed.SetResult();
            Assert.True(forced);
            Assert.False(refresh.IsCompleted);
            owned.SetResult();
            await refresh;
        }

        [Theory]
        [InlineData(null, true)] // Steam not asked yet in this run, only the list kept from before
        [InlineData(0L, false)]
        [InlineData(LibraryRefresh.OwnedAgainAfterMs - 1, false)]
        [InlineData(LibraryRefresh.OwnedAgainAfterMs, true)]
        [InlineData(24L * 60 * 60 * 1000, true)] // a day later, the handheld only slept
        public void SteamsListIsReadAgainOnceItIsAWhileOld(long? sinceReadMs, bool due) =>
            Assert.Equal(due, LibraryRefresh.OwnedDue(sinceReadMs, signedIn: true, playing: false));

        [Fact]
        public void NothingIsReadSignedOutOrBesideAGame()
        {
            Assert.False(LibraryRefresh.OwnedDue(null, signedIn: false, playing: false));
            Assert.False(LibraryRefresh.OwnedDue(LibraryRefresh.OwnedAgainAfterMs, signedIn: false, playing: false));
            Assert.False(LibraryRefresh.OwnedDue(LibraryRefresh.OwnedAgainAfterMs, signedIn: true, playing: true));
        }

        [Fact]
        public void TheLibraryIsLaidOutAgainOnlyForAnotherList()
        {
            static StoreItem Item(string id, string title) => new() { Id = id, Title = title, Source = GameSource.Steam };
            StoreItem[] before = [Item("10", "Alpha"), Item("30", "Gamma")];
            Assert.True(LibraryRefresh.SameGames(before, [Item("10", "Alpha"), Item("30", "Gamma")]));
            Assert.False(LibraryRefresh.SameGames(before, [Item("10", "Alpha"), Item("20", "Beta"), Item("30", "Gamma")]));
            Assert.False(LibraryRefresh.SameGames(before, [Item("10", "Alpha")]));
            Assert.False(LibraryRefresh.SameGames(before, [Item("10", "Alpha"), Item("30", "Gamma 2")]));
            // Bought meanwhile, so no longer only the family's.
            Assert.False(LibraryRefresh.SameGames([new StoreItem { Id = "10", Title = "Alpha", FamilyShared = true }], [Item("10", "Alpha")]));
            Assert.False(LibraryRefresh.SameGames(null, []));
            var played = Item("30", "Gamma");
            played.LastPlayed = 1_790_000_000; // on another device meanwhile
            Assert.False(LibraryRefresh.SameGames(before, [Item("10", "Alpha"), played]));
        }
    }
}
