using Scarlett.Surfaces;
using System;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class FriendsPlayingTests
    {
        private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        private static string Key(string title) => new(title.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

        private static Person Friend(string name, string? game = null, string? last = null, int? daysAgo = null) =>
            new(FriendService.Steam, name, name, null, game != null, game, last, daysAgo is int days ? Now.AddDays(-days) : null);

        [Fact]
        public void GamesPlayedNowComeFirstThenTheOnesMoreFriendsPlay()
        {
            var keys = FriendsPlaying.Keys(new[]
            {
                Friend("ana", last: "Sea of Thieves", daysAgo: 2),
                Friend("ben", last: "Sea of Thieves™", daysAgo: 5),
                Friend("cy", last: "Hades", daysAgo: 1),
                Friend("dee", game: "Forza Horizon 5", last: "Hades"),
            }, Key, Now);
            // One friend plays Forza right now; two played Sea of Thieves lately (the same key); one played Hades.
            Assert.Equal(new[] { "forzahorizon5", "seaofthieves", "hades" }, keys);
        }

        [Fact]
        public void ALastGameCountsWhileTheFriendWasSeenLatelyOrTheServiceDoesNotSay()
        {
            var keys = FriendsPlaying.Keys(new[]
            {
                Friend("old", last: "Long Ago", daysAgo: 31),
                Friend("edge", last: "Just In Time", daysAgo: 30),
                Friend("undated", last: "No Date"),
                Friend("nothing"),
                Friend("blank", game: " ", last: "Blank Now", daysAgo: 1),
            }, Key, Now);
            Assert.Equal(new[] { "justintime", "nodate", "blanknow" }, keys);
        }

        [Fact]
        public void ATitleWithNoKeyIsLeftOutAndNoFriendsGiveNoGames()
        {
            Assert.Empty(FriendsPlaying.Keys(new[] { Friend("odd", game: "™ ®") }, Key, Now));
            Assert.Empty(FriendsPlaying.Keys(Array.Empty<Person>(), Key, Now));
        }
    }
}
