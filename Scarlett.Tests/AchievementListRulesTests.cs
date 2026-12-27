using Scarlett.Services.Library;
using System;
using Xunit;

namespace Scarlett.Tests
{
    public class AchievementListRulesTests
    {
        [Fact]
        public void OnlyAListOnItsWayIsWaitedFor()
        {
            Assert.Equal(AchievementListState.Loading, AchievementListRules.StateOf(signedIn: true, loading: true, failed: false));
            // Asked again after a failure: on its way again.
            Assert.Equal(AchievementListState.Loading, AchievementListRules.StateOf(signedIn: true, loading: true, failed: true));
            // These three said "aren't ready yet" for good.
            Assert.Equal(AchievementListState.None, AchievementListRules.StateOf(signedIn: true, loading: false, failed: false));
            Assert.Equal(AchievementListState.Failed, AchievementListRules.StateOf(signedIn: true, loading: false, failed: true));
            Assert.Equal(AchievementListState.SignedOut, AchievementListRules.StateOf(signedIn: false, loading: false, failed: false));
            Assert.Equal(AchievementListState.SignedOut, AchievementListRules.StateOf(signedIn: false, loading: true, failed: true));
        }

        [Theory]
        [InlineData(true, 0, true)]
        [InlineData(true, 12, false)]
        [InlineData(true, null, false)] // the store hasn't said: not asked yet, the read failed, or no Steam file yet
        [InlineData(false, 0, false)]   // signed out: the tab says to sign in
        [InlineData(false, null, false)]
        public void OnlyAnEmptyAnswerMeansAGameHasNoAchievements(bool signedIn, int? listed, bool none) =>
            Assert.Equal(none, AchievementListRules.KnownNone(signedIn, listed));

        [Fact]
        public void AFailureIsTriedAgainSoonerThanAnAnswer()
        {
            Assert.Equal(TimeSpan.FromMinutes(1), AchievementListRules.KeepFor(failed: true));
            Assert.Equal(TimeSpan.FromMinutes(10), AchievementListRules.KeepFor(failed: false));
        }
    }
}
