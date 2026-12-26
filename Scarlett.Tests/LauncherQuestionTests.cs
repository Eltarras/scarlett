using Scarlett.Services;
using System;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// The windows Steam, Epic and Ubisoft Connect opened during real starts on a Legion Go 2 (1920 × 1200), by their titles
    /// and sizes: none is a question. Taken for one, the loading screen would say "Steam needs you" at every start.
    /// </summary>
    public sealed class LauncherQuestionTests
    {
        private static bool Is(string title, int width, int height, string owner = "Steam", double up = 4, bool sinceTheLaunch = true,
            bool running = true, bool expected = false) =>
            LauncherQuestion.Is(title, owner, width, height, 1920, 1200, TimeSpan.FromSeconds(up), sinceTheLaunch, running, expected);

        [Theory]
        [InlineData("Launching...", 900, 429, "Steam")]
        [InlineData("Steam", 1920, 1200, "Steam")]
        [InlineData("Steam", 1942, 1222, "Steam")]
        [InlineData("Steam", 1050, 660, "Steam")]
        [InlineData("Steam", 600, 194, "Steam")]
        [InlineData("Special Offers", 1059, 1200, "Steam")]
        [InlineData("", 178, 396, "Steam")]
        [InlineData("Epic Games Launcher", 1942, 1093, "Epic Games")]
        [InlineData("Ubisoft Connect", 1071, 681, "Ubisoft Connect")]
        public void WhatClientsOpenAnywayIsNoQuestion(string title, int width, int height, string owner) =>
            Assert.False(Is(title, width, height, owner));

        [Fact]
        public void AWindowOpenedForTheLaunchIsAQuestionAfterAFewSeconds()
        {
            Assert.True(Is("Cloud conflict", 700, 400));
            Assert.False(Is("Cloud conflict", 700, 400, up: 3));
            Assert.False(Is("Cloud conflict", 700, 400, sinceTheLaunch: false));
        }

        [Fact]
        public void AQuestionCanBeWideAtAHighDisplayScale()
        {
            Assert.True(LauncherQuestion.Is("Cloud conflict", "Steam", 1800, 858, 2560, 1440, TimeSpan.FromSeconds(4), true, true, false));
            Assert.False(LauncherQuestion.Is("Launching...", "Steam", 1800, 858, 2560, 1440, TimeSpan.FromSeconds(4), true, true, false));
        }

        [Fact]
        public void AClientThatIsStillStartingOpensWindowsOfItsOwn()
        {
            Assert.False(Is("Sign in to Steam", 1050, 660, running: false));
            Assert.True(Is("Sign in to Steam", 1050, 660, running: false, expected: true));
        }

        [Fact]
        public void WhenSteamAsksForTheVersionItsLaunchWindowMayBeTheQuestion()
        {
            Assert.True(Is("Launching...", 900, 429, expected: true));
            Assert.False(Is("Launching...", 900, 429, up: 2, expected: true));
            Assert.False(Is("Steam", 1920, 1200, expected: true));
        }
    }
}
