using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using System;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>A start that goes on without its loading screen, and the keyboard on that screen.</summary>
    public sealed class OngoingStartTests
    {
        private static Game Game(string id) => new() { Key = "steam:" + id, Source = GameSource.Steam, SourceId = id, Name = id };

        [Fact]
        public void HomeKnowsAStartOnlyWhileThePlayerIsAwayFromIt()
        {
            var start = new OngoingStart(Game("a"), () => TimeSpan.FromSeconds(34));
            Assert.Null(OngoingStart.Current);
            start.Leave();
            Assert.True(start.Away && OngoingStart.GoesOn("steam:a") && !OngoingStart.GoesOn("steam:b"));
            start.ComeBack();
            Assert.False(start.Away || OngoingStart.GoesOn("steam:a"));
        }

        [Fact]
        public void AnEarlierStartThatEndsLeavesTheLaterOneAlone()
        {
            var first = new OngoingStart(Game("a"), () => default);
            var second = new OngoingStart(Game("b"), () => default);
            first.Leave();
            second.Leave();
            first.ComeBack();
            Assert.Same(second, OngoingStart.Current);
            second.ComeBack();
            Assert.Null(OngoingStart.Current);
        }

        [Fact]
        public void AQuestionIsToldOnceAndHomeHearsOfItAndOfItsEnd()
        {
            int changes = 0;
            void Count() => changes++;
            OngoingStart.Changed += Count;
            try
            {
                var start = new OngoingStart(Game("a"), () => default);
                start.Leave();
                Assert.Equal(1, changes);
                Assert.True(start.Needs("Steam"));
                Assert.False(start.Needs("Steam"));
                Assert.Equal((2, "Steam"), (changes, start.NeededBy));
                Assert.False(start.Needs(null)); // answered: nothing to tell, but the tile changes
                Assert.Equal((3, (string?)null), (changes, start.NeededBy));
                start.ComeBack();
            }
            finally { OngoingStart.Changed -= Count; }
        }

        /// <summary>
        /// Home can be in front while a game starts. What closes Scarlett, is heavy or asks by itself waits for the start, also
        /// without its loading screen.
        /// </summary>
        [Theory]
        [InlineData("Scarlett/Pages/ShellPage.xaml.cs", "private bool GoodMomentToUpdate() =>", ";", "!LaunchUnderWay")]
        [InlineData("Scarlett/Pages/ShellPage.xaml.cs", "private async Task AnnounceDriversAsync()", "return;", "LaunchUnderWay")]
        [InlineData("Scarlett/Pages/ShellPage.xaml.cs", "bool ask = o.RestartNeeded", ";", "!LaunchUnderWay")]
        [InlineData("Scarlett/Pages/ShellPage.WarmTabs.cs", "if (!_perfWarming && (", "return;", "LaunchUnderWay")]
        [InlineData("Scarlett/Pages/ShellPage.Hibernate.cs", "if (!_shellActive ||", "return;", "LaunchUnderWay")]
        [InlineData("Scarlett/Services/Drivers/DriverUpdates.cs", "DriverMatching.Block(", ";", "GameLaunching?.Invoke() == true")]
        [InlineData("Scarlett/Services/Drivers/DriverUpdates.Fetch.cs", "private static bool MayFetchNow()", ";", "GameLaunching?.Invoke() == true")]
        [InlineData("Scarlett/Surfaces/GameOptions/GameOptionsPanels.Artwork.cs", "private void OfferArtworkRefreshCore()", "return;", "_host.Launching")]
        [InlineData("Scarlett/Surfaces/ControlSwitch/ControlSwitchFlow.cs", "if (reason == null ||", "return;", "_host.Launching")]
        [InlineData("Scarlett/Surfaces/ControlSwitch/ControlSwitchFlow.cs", "if (!auto ||", "return;", "_host.Launching")]
        [InlineData("Scarlett/Surfaces/ControlSwitch/ControlSwitchFlow.cs", "if (!unfinished ||", "return;", "_host.Launching")]
        [InlineData("Scarlett/Pages/ShellPage.Surfaces.cs", "internal bool LaunchUnderWay =>", ";", "_launch.Starting")]
        [InlineData("Scarlett/Surfaces/Launch/LaunchSurface.cs", "public bool Starting =>", ";", "Failed: false")] // a tile that says "Didn't start" holds nothing up
        [InlineData("Scarlett/Pages/ShellPage.Surfaces.cs", "bool IShellHost.Launching =>", ";", "LaunchUnderWay")]
        public void WhatMustNotCutAStartShortWaitsForItBehindHomeToo(string file, string from, string to, string asks)
        {
            string text = System.IO.File.ReadAllText(System.IO.Path.Combine(ThemeSchemaTests.RepoRoot(), file));
            int at = text.IndexOf(from, StringComparison.Ordinal);
            Assert.True(at >= 0, $"{file}: no {from}");
            Assert.Contains(asks, text[at..text.IndexOf(to, at, StringComparison.Ordinal)]);
        }

        [Theory]
        [InlineData(-3, "0:00")]
        [InlineData(4.9, "0:04")]
        [InlineData(34, "0:34")]
        [InlineData(725, "12:05")]
        [InlineData(3723, "1:02:03")]
        public void TheTimeReadsAsAClock(double seconds, string text) => Assert.Equal(text, OngoingStart.Time(TimeSpan.FromSeconds(seconds)));

        [Fact]
        public void TheKeyboardIsTheLoadingScreensOnlyWhileItCoversAnotherProgram()
        {
            foreach (var place in Enum.GetValues<LaunchPlace>())
                foreach (bool options in new[] { false, true })
                {
                    Assert.Equal(place == LaunchPlace.Shown, LoadingKeyRules.For(place, scarlettInFront: false, options).Count > 0);
                    Assert.Empty(LoadingKeyRules.For(place, scarlettInFront: true, options)); // they arrive by themselves
                }
        }

        [Fact]
        public void AfterATapOnTheLoadingScreenItsKeysStillWork()
        {
            IntPtr main = new(1), surface = new(2), other = new(3);
            Assert.True(LoadingKeyRules.Arrive(main, surface, scarlettInFront: true));
            Assert.True(LoadingKeyRules.Arrive(other, surface, scarlettInFront: true)); // Quick access over it
            Assert.True(LoadingKeyRules.Arrive(main, IntPtr.Zero, scarlettInFront: true));
            Assert.False(LoadingKeyRules.Arrive(surface, surface, scarlettInFront: true));
            Assert.False(LoadingKeyRules.Arrive(other, surface, scarlettInFront: false));
        }

        [Fact]
        public void EnterAndTheArrowsAreTakenOnlyForACardWithOptions()
        {
            PadButton[] Buttons(bool options) => LoadingKeyRules.For(LaunchPlace.Shown, scarlettInFront: false, options).Select(k => k.Button).ToArray();
            Assert.Equal(new[] { PadButton.Y, PadButton.B }, Buttons(options: false));
            Assert.Equal(new[] { PadButton.Y, PadButton.B, PadButton.A, PadButton.Up, PadButton.Down }, Buttons(options: true));
        }
    }
}
