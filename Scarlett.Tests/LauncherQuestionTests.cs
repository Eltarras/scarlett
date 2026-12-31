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
            bool running = true) =>
            LauncherQuestion.Is(title, owner, width, height, 1920, 1200, TimeSpan.FromSeconds(up), sinceTheLaunch, running);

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
            Assert.True(LauncherQuestion.Is("Cloud conflict", "Steam", 1800, 858, 2560, 1440, TimeSpan.FromSeconds(4), true, true));
            Assert.False(LauncherQuestion.Is("Launching...", "Steam", 1800, 858, 2560, 1440, TimeSpan.FromSeconds(4), true, true));
        }

        [Fact]
        public void AClientThatIsStillStartingOpensWindowsOfItsOwn() =>
            Assert.False(Is("Sign in to Steam", 1050, 660, running: false));

        // ── The window to show once Steam's log says that Steam waits for the player ──

        private static readonly DateTime Before = new(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
        private static readonly SteamWindow Main = new(1, "Steam", 1920, 1200, Before, false, false),
            Friends = new(2, "Friends List", 400, 1000, Before, false, false),
            Launching = new(3, "Launching...", 900, 429, Before.AddSeconds(5), true, false);

        private static IntPtr? Asking(params SteamWindow[] windows) => SteamQuestionWindow.Of(windows, 1200);

        [Fact]
        public void AQuestionWithNoWindowOfItsOwnIsInSteamsMainWindow()
        {
            Assert.Equal(1, Asking(Launching, Friends, Main));
            Assert.Equal(1, Asking(Launching, Friends, Main with { Width = 0, Height = 0, Minimized = true }));
        }

        [Fact]
        public void AQuestionsOwnWindowComesBeforeTheMainOne()
        {
            var version = new SteamWindow(4, "Batman: Arkham Origins", 714, 645, Before.AddSeconds(6), true, false);
            Assert.Equal(4, Asking(Main, version, Launching));
            // A license while Steam has no main window, on a small screen at a high display scale: nearly as tall as the screen.
            Assert.Equal(5, Asking(Launching, new SteamWindow(5, "Steam Dialog", 1800, 1100, Before.AddSeconds(7), true, false)));
        }

        [Fact]
        public void AStorePageThatCameUpWithSteamIsNotTheQuestion() =>
            Assert.Equal(1, Asking(new SteamWindow(6, "Special Offers", 1059, 1200, Before.AddSeconds(8), true, false), Main with { SinceTheLaunch = true }));

        [Fact]
        public void WithNothingButProgressThereIsNothingToShow()
        {
            Assert.Null(Asking());
            Assert.Null(Asking(Launching, new SteamWindow(7, "", 178, 396, Before.AddSeconds(8), true, false)));
        }
    }
}
