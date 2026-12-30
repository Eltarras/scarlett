using System;
using Scarlett.Services;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>When a Scarlett that has just started takes the front (Scarlett.Services.StartFront).</summary>
    public sealed class StartFrontTests
    {
        private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

        /// <summary>Looks every quarter of a second, like AfterStart, and the times the front was asked for.</summary>
        private sealed class Start
        {
            private readonly StartFront _front;
            internal double Now;
            internal double? Input;
            internal readonly System.Collections.Generic.List<double> Asked = new();

            internal Start(bool firstSinceSignIn = true, double? input = null)
            {
                _front = new StartFront(firstSinceSignIn);
                Input = input;
            }

            internal StartFront Front => _front;

            /// <summary>This program in front until then ("Scarlett": Scarlett).</summary>
            internal Start Until(double end, string? program, string? windowClass = null, StartHold hold = StartHold.None, bool fullScreen = false)
            {
                while (Now + 0.25 <= end)
                {
                    Now += 0.25;
                    if (_front.Look(S(Now), program == "Scarlett", StartFront.Of(program, windowClass, fullScreen), $"{program} [{windowClass}]", hold,
                            Input is { } i ? S(i) : null))
                        Asked.Add(Now);
                }
                return this;
            }
        }

        [Fact]
        public void WindowsHandingTheFrontOverIsLeftToIt()
        {
            var start = new Start().Until(1.25, null).Until(3, "Scarlett").Until(4, null).Until(5, "Scarlett").Until(90, "Scarlett");
            Assert.Empty(start.Asked);
            Assert.Equal(S(1.5), start.Front.FirstInFront);
            Assert.Equal(1, start.Front.Lost);
        }

        [Fact]
        public void NobodyInFrontIsTakenAfterAMoment()
        {
            var start = new Start().Until(2, null);
            Assert.Equal(1.75, Assert.Single(start.Asked));
            Assert.Null(start.Front.FirstInFront);

            // Xbox mode's empty window is nobody too, and buttons pressed in vain meanwhile don't change that.
            Assert.Single(new Start(firstSinceSignIn: false, input: 1).Until(2, "explorer", "GamingFallbackWindow").Asked);
        }

        [Fact]
        public void WindowsOwnFrameLeftFromBeforeTheStartIsTaken()
        {
            // The Legion Go 2's log: ShellHost's frame in front for two minutes, until the screen was touched.
            Assert.Single(new Start(firstSinceSignIn: false, input: -4).Until(2, "ShellHost", "ShellUXFrameWindowClass").Asked);
            Assert.Single(new Start(input: 1).Until(2, "GameBar", "ApplicationFrameWindow").Asked);
        }

        [Fact]
        public void WindowsOwnScreenThePlayerOpenedStays()
        {
            var start = new Start().Until(5, "Scarlett");
            start.Input = 4.9;
            Assert.Empty(start.Until(60, "ShellHost", "ShellUXFrameWindowClass").Asked);

            // One that came up by itself goes, unless the player uses it.
            Assert.Single(new Start(input: 2).Until(5, "Scarlett").Until(7, "GameBar").Asked);
            var used = new Start().Until(5, "Scarlett").Until(6, "GameBar");
            used.Input = 6;
            Assert.Empty(used.Until(30, "GameBar").Asked);
        }

        [Fact]
        public void AProgramThatIsSlowToOpenGetsItsTime()
        {
            var start = new Start().Until(5, "Scarlett");
            start.Input = 5;
            Assert.Empty(start.Until(11, null).Asked);
            Assert.Single(start.Until(12, null).Asked);
        }

        [Fact]
        public void WhatOpensByItselfAtSignInIsPutBehind()
        {
            Assert.Single(new Start().Until(2, "LegionSpace").Asked);
            Assert.Single(new Start().Until(2, "explorer", "Progman").Asked);
            Assert.Single(new Start(input: -20).Until(20, "Scarlett").Until(22, "steamwebhelper", "SDL_app").Asked);

            // Not once there was input, not on a later start (the player may have been in it), not Steam's full-screen mode.
            Assert.Empty(new Start(input: 0.5).Until(30, "steamwebhelper", "SDL_app").Asked);
            Assert.Empty(new Start(firstSinceSignIn: false).Until(30, "steamwebhelper", "SDL_app").Asked);
            Assert.Empty(new Start().Until(30, "steamwebhelper", "SDL_app", fullScreen: true).Asked);
        }

        [Theory]
        [InlineData("forzahorizon6", "App")]
        [InlineData("consent", "$$$Secure UAP Dummy Window Class For Interim Dialog")]
        [InlineData("Taskmgr", "TaskManagerWindow")]
        [InlineData("explorer", "CabinetWClass")]
        [InlineData("SystemSettings", "ApplicationFrameWindow")]
        [InlineData("process 412", "")]
        public void AnythingElseIsNeverTakenFrom(string program, string windowClass)
        {
            Assert.Empty(new Start().Until(60, program, windowClass).Asked);
            Assert.Empty(new Start().Until(5, "Scarlett").Until(60, program, windowClass).Asked);
        }

        [Fact]
        public void NothingIsTakenWhileAGameStartsOrTheDeviceIsLocked()
        {
            Assert.Empty(new Start().Until(50, null, hold: StartHold.Busy).Asked);

            // The lock screen's time doesn't count, and the input that unlocked the device opened nothing.
            var locked = new Start().Until(300, "LockApp", hold: StartHold.Locked);
            Assert.Empty(locked.Asked);
            Assert.False(locked.Front.Over);
            locked.Input = 300;
            Assert.Equal(301.75, Assert.Single(locked.Until(302, null).Asked));
        }

        [Fact]
        public void AWindowThatKeepsTheFrontIsNotFoughtOver()
        {
            var start = new Start().Until(60, "ShellHost", "ShellUXFrameWindowClass");
            Assert.Equal(StartFront.MostTimes, start.Asked.Count);
            Assert.True(new Start().Until(3, "Taskmgr").Front.Stays);
            Assert.False(new Start().Until(1, "Taskmgr").Front.Stays); // may go by itself yet
        }

        [Fact]
        public void AfterAMinuteTheFrontIsNobodysBusiness()
        {
            var start = new Start().Until(61, "Scarlett");
            Assert.True(start.Front.Over);
            Assert.Empty(start.Until(90, null).Asked);
        }

        [Fact]
        public void AStartThatIsHeldUpStillGetsItsLooks()
        {
            var start = new Start();
            start.Now = 70; // Windows' own start kept Scarlett from its first look
            Assert.Single(start.Until(72, null).Asked);
        }

        [Fact]
        public void TheLogTellsTheThreeWaysApart()
        {
            Assert.Contains("isn't in front", StartFront.Outcome(inFront: false, pressed: false, input: true, reading: false, gamepads: 1));
            Assert.Contains("none of its screens", StartFront.Outcome(inFront: true, pressed: false, input: true, reading: false, gamepads: 1));
            Assert.Contains("no gamepad", StartFront.Outcome(inFront: true, pressed: false, input: true, reading: true, gamepads: 0));
            Assert.Contains("no press", StartFront.Outcome(inFront: true, pressed: false, input: true, reading: true, gamepads: 1));
            Assert.Contains("nobody pressed", StartFront.Outcome(inFront: true, pressed: false, input: false, reading: true, gamepads: 1));
            Assert.Contains("works", StartFront.Outcome(inFront: true, pressed: true, input: true, reading: true, gamepads: 1));
        }
    }
}
