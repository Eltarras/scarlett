using Scarlett.Services;
using Scarlett.Surfaces;
using Xunit;

namespace Scarlett.Tests
{
    public class ReturnHomeRulesTests
    {
        // Each look: what was in front, and whether the title still had a window (or was in Quick Resume).
        private static bool In(params (TitleFront Front, bool Held)[] looks)
        {
            bool wasIn = true; // just handed over
            foreach (var (front, held) in looks) wasIn = ReturnHomeRules.StillIn(wasIn, front, held);
            return wasIn;
        }

        [Theory]
        [InlineData((int)TitleFront.Unclear)]  // the desktop, Explorer, a launcher, the in-game menu
        [InlineData((int)TitleFront.OtherApp)] // a launcher that is in Library → Apps
        [InlineData((int)TitleFront.Scarlett)]
        public void AGameThatEndsInFrontReturnsHome(int under)
        {
            var front = (TitleFront)under;
            // Its window goes first, its process a few seconds later.
            bool wasIn = In((TitleFront.Title, true), (front, false), (front, false));
            Assert.True(ReturnHomeRules.GoHome(wasIn, front, usedScarlett: false));
        }

        [Fact]
        public void AnotherGameBeingPlayedKeepsTheScreen()
        {
            bool wasIn = In((TitleFront.Title, true), (TitleFront.OtherGame, true), (TitleFront.OtherGame, false));
            Assert.False(ReturnHomeRules.GoHome(wasIn, TitleFront.OtherGame, usedScarlett: false));
            // Nor when it is out of sight for a moment as the first one goes: Game Bar, or the menu over it.
            Assert.False(ReturnHomeRules.GoHome(ReturnHomeRules.StillIn(wasIn, TitleFront.Unclear, false), TitleFront.Unclear, usedScarlett: false));
        }

        [Fact]
        public void AnotherGameBroughtUpSinceTheLastLookKeepsTheScreen()
        {
            Assert.False(ReturnHomeRules.GoHome(wasIn: true, TitleFront.OtherGame, usedScarlett: false));
        }

        [Fact]
        public void ScarlettInFrontOfTheGameStaysWhereItIs()
        {
            // On Home, another tab, a panel or a game's page, with the game behind: it was left.
            bool wasIn = In((TitleFront.Title, true), (TitleFront.Scarlett, true), (TitleFront.Scarlett, false));
            Assert.False(ReturnHomeRules.GoHome(wasIn, TitleFront.Scarlett, usedScarlett: false));
        }

        [Fact]
        public void WhatThePlayerOpenedAsTheGameEndedStaysOpen()
        {
            bool wasIn = In((TitleFront.Title, true), (TitleFront.Scarlett, false));
            Assert.False(ReturnHomeRules.GoHome(wasIn, TitleFront.Scarlett, usedScarlett: true));
        }

        [Fact]
        public void ClosingTheGameFromTheMenuOverItReturnsHome()
        {
            Assert.True(ReturnHomeRules.GoHome(In((TitleFront.Unclear, true)), TitleFront.Unclear, usedScarlett: true));
        }

        [Fact]
        public void AnAppInFrontOfARunningGameWasGoneTo()
        {
            Assert.False(In((TitleFront.Title, true), (TitleFront.OtherApp, true)));
        }

        [Fact]
        public void BackInTheGameItCountsAgain()
        {
            Assert.True(In((TitleFront.Scarlett, true), (TitleFront.OtherGame, true), (TitleFront.Title, true)));
        }

        // ── The Quick Resume screen ──────────────────────────────────────

        [Fact]
        public void PressesAreIgnoredWhileAGameWakesButNeverForGood()
        {
            Assert.False(ResumeScreenRules.PressCloses(0));
            Assert.False(ResumeScreenRules.PressCloses(30_000)); // as long as the game's window is waited for
            Assert.True(ResumeScreenRules.PressCloses(ResumeScreenRules.StuckAfterMs));
        }
    }
}
