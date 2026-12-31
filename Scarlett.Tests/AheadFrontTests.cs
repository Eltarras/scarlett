using Scarlett.Services;
using System;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>A launcher Scarlett started ahead doesn't keep the front over Home, and is left alone once the player went to it.</summary>
    public sealed class AheadFrontTests
    {
        private const AheadWindow Nothing = AheadWindow.Nothing, Home = AheadWindow.Scarlett, Launcher = AheadWindow.Launcher, Other = AheadWindow.Other;

        private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);
        private static TimeSpan? S(double? seconds) => seconds is double s ? TimeSpan.FromSeconds(s) : null;

        private static AheadAct Look(AheadFront front, double at, AheadWindow window, double? input = null, double? opened = null, bool game = false) =>
            front.Look(S(at), window, S(input), S(opened), game);

        // Legion Go 2, 27 December 2026, 15:11:33: Ubisoft Connect's splash came to the front 9.6 s after its start and was put
        // behind; 1.5 s later it was there again, then as its main window, and nobody pressed anything for 11 minutes.
        [Fact]
        public void UbisoftConnectTakingTheFrontASecondTimeIsPutBehindAgain()
        {
            var front = new AheadFront(home: true);
            Assert.Equal(AheadAct.None, Look(front, 0, Home, input: -20));
            Assert.Equal(AheadAct.Behind, Look(front, 9.6, Launcher, input: -20));
            Assert.Equal(AheadAct.None, Look(front, 10.3, Home, input: -20));
            Assert.Equal(AheadAct.Behind, Look(front, 11.8, Launcher, input: -20));
            Assert.Equal(AheadAct.None, Look(front, 11.9, Home, input: -20));
            Assert.Equal(AheadAct.Behind, Look(front, 13.4, Launcher, input: -20));
            Assert.False(front.Theirs);
        }

        [Fact]
        public void OneThatKeepsComingBackIsMinimisedAndNeverLeftInFront()
        {
            var front = new AheadFront(home: true);
            var acts = new System.Collections.Generic.List<(double At, AheadAct Act)>();
            // It is back a moment after each try, and Windows refuses Scarlett the front in between.
            for (double at = 0; at <= 660; at += 0.5) acts.Add((at, Look(front, at, Launcher)));
            var tries = acts.Where(a => a.Act != AheadAct.None).ToList();
            Assert.Equal(new[] { AheadAct.Behind, AheadAct.Behind, AheadAct.Behind, AheadAct.Minimise }, tries.Take(4).Select(t => t.Act));
            Assert.InRange(tries.Count(t => t.At <= 10), 4, 6);             // no flicker
            Assert.Contains(tries, t => t.At > 620);                        // and never given up on
            Assert.All(tries.Zip(tries.Skip(1)), pair => Assert.True(pair.Second.At - pair.First.At <= 31));
        }

        // Seen in a Windows test PC: at the news of a change nothing was in front yet, and no more news came once the launcher was.
        [Fact]
        public void AChangeWithNothingInFrontIsLookedAtAgainUntilItHasSettled()
        {
            Assert.True(AheadFront.LookAgain(Nothing, 1));
            Assert.True(AheadFront.LookAgain(Nothing, 50));
            Assert.True(AheadFront.LookAgain(Launcher, 50));
            Assert.True(AheadFront.LookAgain(Home, 1));
            Assert.False(AheadFront.LookAgain(Home, 3));
            Assert.False(AheadFront.LookAgain(Other, 3)); // a game or another program: no clock runs beside it

            var front = new AheadFront(home: true);
            Look(front, 20, Home, input: -20);
            Assert.Equal(AheadAct.None, Look(front, 29.2, Nothing, input: -20));
            Assert.Equal(AheadAct.Behind, Look(front, 30.2, Launcher, input: -20));
        }

        [Fact]
        public void WhileItStaysInFrontTheNextTryWaitsASecond()
        {
            var front = new AheadFront(home: true);
            Assert.Equal(AheadAct.Behind, Look(front, 5, Launcher));
            Assert.Equal(AheadAct.None, Look(front, 5.3, Launcher));
            Assert.Equal(AheadAct.Behind, Look(front, 6, Launcher));
        }

        // Somebody goes through Home as the launcher comes up: those presses were for Scarlett.
        [Fact]
        public void PressesOnHomeDoNotMakeItThePlayers()
        {
            var front = new AheadFront(home: true);
            Look(front, 9, Home, input: 9);
            Assert.Equal(AheadAct.Behind, Look(front, 9.6, Launcher, input: 9.5));
            Look(front, 9.7, Home, input: 9.8);
            Assert.Equal(AheadAct.Behind, Look(front, 11, Launcher, input: 10.9));
            Assert.False(front.Theirs);
        }

        [Fact]
        public void ChosenInTaskViewItIsThePlayersForGood()
        {
            var front = new AheadFront(home: true);
            Look(front, 40, Home, input: 40);
            Look(front, 41, Other, input: 40.5);
            Look(front, 41.2, Nothing, input: 42.9);
            Assert.Equal(AheadAct.None, Look(front, 43, Launcher, input: 42.9));
            Assert.True(front.Theirs);
            Look(front, 60, Home, input: 60);
            Assert.Equal(AheadAct.None, Look(front, 61, Launcher)); // its own second window: they use it now
        }

        [Fact]
        public void OpenedFromScarlettItIsThePlayers()
        {
            var front = new AheadFront(home: true);
            Look(front, 40, Home, input: 40);
            Assert.Equal(AheadAct.None, Look(front, 48, Launcher, input: 40, opened: 40));
            Assert.True(front.Theirs);
        }

        [Fact]
        public void SomethingOpenedLongBeforeSaysNothing() =>
            Assert.Equal(AheadAct.Behind, Look(new AheadFront(home: true), 100, Launcher, input: 40, opened: 40));

        [Fact]
        public void AGameThatStartsMayNeedIt()
        {
            var front = new AheadFront(home: true);
            Assert.Equal(AheadAct.None, Look(front, 20, Launcher, input: 12, game: true));
            Assert.True(front.Theirs);
        }

        // Windows' own screens come and go without anybody pressing something.
        [Fact]
        public void AnotherWindowPassingByDoesNotLetItStay()
        {
            var front = new AheadFront(home: true);
            Look(front, 5, Home, input: 1);
            Look(front, 8, Other, input: 1);
            Assert.Equal(AheadAct.Behind, Look(front, 9, Launcher, input: 1));
        }

        [Fact]
        public void OverAnotherProgramItIsNotScarlettsToMove()
        {
            var front = new AheadFront(home: true);
            Look(front, 5, Home, input: 1);
            Look(front, 20, Other, input: 19);
            Look(front, 30, Other, input: 25);
            Assert.Equal(AheadAct.None, Look(front, 40, Launcher, input: 25)); // a while after their last input: not chosen, but not over Home
            Assert.False(front.Theirs);
            Look(front, 50, Home, input: 49);
            Assert.Equal(AheadAct.Behind, Look(front, 55, Launcher, input: 49)); // over Home it is
        }

        [Fact]
        public void UsedOverAnotherProgramItIsThePlayers()
        {
            var front = new AheadFront(home: true);
            Look(front, 20, Other, input: 21);
            Look(front, 30, Launcher, input: 24);
            Assert.False(front.Theirs);
            Look(front, 31, Launcher, input: 30.9);
            Assert.True(front.Theirs);
        }

        [Fact]
        public void ScarlettNeverInFrontHasNothingToTakeBack() =>
            Assert.Equal(AheadAct.None, Look(new AheadFront(home: false), 5, Launcher));

        // Nothing helped, and now they click in it: no more pulling it away from under their hands.
        [Fact]
        public void OneThatCannotBeKeptAwayIsLeftWhenThePlayerUsesIt()
        {
            var front = new AheadFront(home: true);
            for (double at = 0; at <= 12; at += 0.5) Look(front, at, Launcher);
            Assert.False(front.Theirs);
            Look(front, 14, Launcher, input: 13.8);
            Assert.True(front.Theirs);
        }
    }
}
