using Scarlett.Services.Library;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>A service's friends are never just missing: the page says why, and the Xbox list keeps everyone Xbox Live gave.</summary>
    public sealed class FriendsStatusTests
    {
        private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

        [Theory]
        [InlineData(false, false, false, null, false, "SignedOut")]
        [InlineData(false, true, false, null, false, "SignInLost")]
        [InlineData(true, false, true, null, false, "Failed")]
        [InlineData(true, false, true, null, true, "Kept")]
        [InlineData(false, false, true, null, false, "Failed")]   // Windows couldn't say whether there is a sign-in
        [InlineData(true, false, false, null, false, "NoList")]
        [InlineData(true, false, false, 0, false, "Empty")]
        [InlineData(true, false, false, 3, false, "Listed")]
        public void EveryOutcomeReadsDifferently(bool signedIn, bool lost, bool failed, int? count, bool keptFresh, string state) =>
            Assert.Equal(state, FriendsStatus.Of(signedIn, lost, failed, count, keptFresh).ToString());

        private static Dictionary<FriendService, FriendServiceState> States(FriendServiceState steam, FriendServiceState epic, FriendServiceState xbox) =>
            new() { [FriendService.Steam] = steam, [FriendService.Epic] = epic, [FriendService.Xbox] = xbox };

        [Fact]
        public void TheLineOverTheListIsForFriendsThatAreMissing()
        {
            Assert.Null(FriendsStatus.Notice(States(FriendServiceState.Listed, FriendServiceState.SignedOut, FriendServiceState.Empty)));
            Assert.Null(FriendsStatus.Notice(States(FriendServiceState.Listed, FriendServiceState.NoList, FriendServiceState.Kept)));

            var lost = FriendsStatus.Notice(States(FriendServiceState.Listed, FriendServiceState.Failed, FriendServiceState.SignInLost));
            Assert.Equal(FriendServiceState.SignInLost, lost?.State);
            Assert.Equal(new[] { FriendService.Xbox }, lost?.Services);

            var failed = FriendsStatus.Notice(States(FriendServiceState.Failed, FriendServiceState.Listed, FriendServiceState.Failed));
            Assert.Equal(FriendServiceState.Failed, failed?.State);
            Assert.Equal(new[] { FriendService.Steam, FriendService.Xbox }.OrderBy(s => s), failed?.Services);
        }

        [Fact]
        public void KeptFriendsAreFreshForMinutesOnly()
        {
            var last = new FriendsLastKnown();
            Assert.False(last.IsFresh(FriendService.Xbox, null, Now));
            last.Take(FriendService.Xbox, null, new[] { new Person(FriendService.Xbox, "1", "Ada", null, true, null, null, null) }, linked: true, Now);
            Assert.True(last.IsFresh(FriendService.Xbox, null, Now.AddMinutes(4)));
            Assert.False(last.IsFresh(FriendService.Xbox, "another account", Now.AddMinutes(4)));
            Assert.False(last.IsFresh(FriendService.Xbox, null, Now.AddHours(1)));
        }

        [Fact]
        public void AFailureIsTriedAgainSoonerAFewTimesForEachService()
        {
            var pace = new FriendsRefreshPace();
            long now = 1_000_000;
            bool DueAfter(long ms) => pace.Due(now + ms);
            void Refresh(params FriendService[] failed)
            {
                Assert.True(pace.Due(now));
                pace.Started(now);
                Assert.False(DueAfter(FriendsRefreshPace.EveryMs)); // one at a time
                Assert.False(pace.Ended(now, failed));
            }
            // Epic never can be read: sooner three times, then every 2 minutes.
            for (int i = 0; i < 3; i++)
            {
                Refresh(FriendService.Epic);
                Assert.False(DueAfter(FriendsRefreshPace.SoonerMs - 1));
                Assert.True(DueAfter(FriendsRefreshPace.SoonerMs));
                now += FriendsRefreshPace.SoonerMs;
            }
            Refresh(FriendService.Epic);
            Assert.False(DueAfter(FriendsRefreshPace.SoonerMs));
            Assert.True(DueAfter(FriendsRefreshPace.EveryMs));
            // That doesn't use up Xbox's.
            now += FriendsRefreshPace.EveryMs;
            Refresh(FriendService.Epic, FriendService.Xbox);
            Assert.True(DueAfter(FriendsRefreshPace.SoonerMs));
        }

        [Fact]
        public void AskingWhileARefreshRunsIsntForgotten()
        {
            var pace = new FriendsRefreshPace();
            pace.Started(0);
            pace.Soon();
            Assert.True(pace.Ended(20_000, new[] { FriendService.Epic }));
            Assert.True(pace.Due(20_000));
            pace.Started(20_000);
            Assert.False(pace.Ended(21_000, null)); // once
            Assert.False(pace.Due(50_000));
        }

        [Fact]
        public void AnXboxFriendWithMissingFieldsIsStillAFriend()
        {
            var answer = XboxFriendsData.Parse("""
                { "people": [
                  { "xuid": "1", "modernGamertag": "Ada", "presenceState": "Online", "isFollowedByCaller": true,
                    "presenceDetails": [ { "TitleName": "Home", "IsGame": false, "State": "Active" }, { "TitleName": "Hades", "IsGame": true, "State": "Active" } ] },
                  { "xuid": 2 },
                  { "xuid": "3", "gamertag": "Cy", "modernGamertag": null, "presenceState": null, "presenceDetails": null, "presenceText": 5, "lastSeenDateTimeUtc": "soon", "isFollowedByCaller": null },
                  { "xuid": "4", "gamertag": "Di", "presenceText": "Last seen 3h ago: Tunic", "presenceDetails": [ 1, null ] },
                  { "xuid": "5", "gamertag": "Eve", "isFollowedByCaller": false, "isFriend": true },
                  { "xuid": "6", "gamertag": "Not followed", "isFollowedByCaller": false },
                  { "gamertag": "Nobody" }, null ] }
                """, Now);
            Assert.Equal(8, answer?.People);
            var friends = answer!.Value.Friends;
            Assert.Equal(new[] { "Ada", "Xbox player", "Cy", "Di", "Eve" }, friends.Select(f => f.Gamertag));
            Assert.Equal("2", friends[1].Xuid);
            Assert.Equal("Hades", friends[0].Playing);
            Assert.False(friends[2].Online);
            Assert.Equal(("Tunic", Now.AddHours(-3)), (friends[3].LastGame, friends[3].LastSeen!.Value));
        }

        [Fact]
        public void AnAnswerWithoutAListIsNotAnEmptyList()
        {
            Assert.Empty(XboxFriendsData.Parse("""{ "people": [] }""", Now)!.Value.Friends);
            Assert.Null(XboxFriendsData.Parse("""{ "people": null }""", Now));
            Assert.Null(XboxFriendsData.Parse("{}", Now));
            Assert.Null(XboxFriendsData.Parse("<html>Sign in to the hotel's network</html>", Now));
            Assert.Null(XboxFriendsData.Parse("", Now));
        }

        [Theory]
        [InlineData("""{ "error": "invalid_grant", "error_description": "AADSTS70000: The grant has expired." }""", true)]
        [InlineData("""{ "error": "interaction_required" }""", true)]
        [InlineData("""{ "error": "temporarily_unavailable" }""", false)]
        [InlineData("""{ "error": "invalid_request" }""", false)]
        [InlineData("""{ "error": 5 }""", false)]
        [InlineData("<html>Bad request</html>", false)]
        [InlineData("", false)]
        public void OnlyMicrosoftSayingSoEndsTheXboxSignIn(string body, bool ends) =>
            Assert.Equal(ends, XboxSignInAnswers.EndsSignIn(body));
    }
}
