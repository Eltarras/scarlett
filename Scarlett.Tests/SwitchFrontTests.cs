using System;
using Scarlett.Services.Power;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>When Scarlett takes the front back after a control switch (Scarlett.Services.Power.SwitchFront).</summary>
    public sealed class SwitchFrontTests
    {
        private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

        /// <summary>Scarlett in front as the switch ended, then not: what the look at <paramref name="at"/> says.</summary>
        private static bool Loses(string? program, double at, double sinceInput)
        {
            var front = new SwitchFront(wasInFront: true);
            Assert.False(front.Look(true, "Scarlett", S(0.25), S(20)));
            bool takes = front.Look(false, program, S(at), S(sinceInput));
            Assert.Equal(1, front.Lost);
            return takes;
        }

        [Fact]
        public void TheMakersWindowComingUpByItselfIsPutBehindAgain()
        {
            // The Legion Go 2's log: the front was lost 3.5 s after the handoff to Legion Space.
            Assert.True(Loses("LegionSpace", 3.5, sinceInput: 12));
            Assert.True(Loses("ArmouryCrateSE", 3.5, sinceInput: 12));
            // A press in between, on a screen that didn't answer, doesn't make it the player's window.
            Assert.True(Loses("ArmouryCrateSE", 3.5, sinceInput: 2));
            Assert.True(Loses(null, 1, sinceInput: 12));
        }

        [Fact]
        public void WhatThePlayerOpenedStaysInFront()
        {
            Assert.False(Loses("ArmouryCrateSE", 5, sinceInput: 0.3)); // just asked for
            Assert.False(Loses("steam", 5, sinceInput: 0.3));
            Assert.False(Loses("Balatro", 9, sinceInput: 6)); // a game started since the switch takes a while to show
        }

        [Fact]
        public void AnyWindowIsPutBehindWhileThePlayerDidNothing() => Assert.True(Loses("SomeUpdater", 5, sinceInput: 20));

        [Fact]
        public void TheFrontLostToTheAdminPromptIsTakenBack()
        {
            Assert.True(new SwitchFront(true).Look(false, null, S(0.25), S(0.5)));
            Assert.True(new SwitchFront(true).Look(false, "powershell", S(0.25), S(0.5)));
            // Another program came up while the switch ran: opened by the player, or a game.
            Assert.False(new SwitchFront(true).Look(false, "Balatro", S(0.25), S(20)));
        }

        [Fact]
        public void OverAGameNothingIsTaken()
        {
            var front = new SwitchFront(wasInFront: false);
            Assert.False(front.Look(false, null, S(1), S(20)));
            Assert.False(front.Look(true, "Scarlett", S(2), S(20)));
            Assert.False(front.Look(false, "ArmouryCrateSE", S(3), S(20)));
        }

        [Fact]
        public void ItIsTakenTwiceAtMostAndOnlyForAWhile()
        {
            var front = new SwitchFront(true);
            for (int i = 0; i < 4; i++)
            {
                front.Look(true, "Scarlett", S(1 + i), S(20));
                Assert.Equal(i < SwitchFront.MostTimes, front.Look(false, "ArmouryCrateSE", S(1.5 + i), S(20)));
            }
            Assert.Equal(2, front.TakenBack);
            Assert.False(Loses("ArmouryCrateSE", SwitchFront.Watched.TotalSeconds + 1, sinceInput: 30));
        }

        [Fact]
        public void OnceLeftToThePlayerItStaysSo()
        {
            var front = new SwitchFront(true);
            front.Look(true, "Scarlett", S(1), S(20));
            Assert.False(front.Look(false, "ArmouryCrateSE", S(2), S(0.2)));
            Assert.False(front.Look(false, "ArmouryCrateSE", S(4), S(2.2)));
        }
    }
}
