using Scarlett.Services;
using System;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    public class ExperimentalFeaturesTests
    {
        [Fact]
        public void EveryFeatureIsOffOnStable()
        {
            Assert.NotEmpty(ExperimentalFeatures.All);
            Assert.All(ExperimentalFeatures.All, feature => Assert.False(ExperimentalFeatures.IsOn(feature, UpdateChannel.Stable)));
        }

        [Fact]
        public void EveryFeatureIsOnOnExperimental()
        {
            Assert.All(ExperimentalFeatures.All, feature => Assert.True(ExperimentalFeatures.IsOn(feature, UpdateChannel.Experimental)));
        }

        [Fact]
        public void ListsTheZeroPointThreeSplit()
        {
            // The features held back from Stable in 0.3. A feature graduates by leaving this list (and the enum).
            Assert.Equal(new[]
            {
                ExperimentalFeature.SteamAccountPerGame, ExperimentalFeature.DiscordTiles, ExperimentalFeature.DiscordPresence,
                ExperimentalFeature.PcXboxButtonQuickAccess, ExperimentalFeature.XboxButtonSetup,
                ExperimentalFeature.RestWhilePlaying,
                ExperimentalFeature.GraphicsDriverRepair,
                ExperimentalFeature.MouseControls,
                ExperimentalFeature.SteamChat,
                ExperimentalFeature.EpicChat,
                ExperimentalFeature.EnhancedTrackpad,
                ExperimentalFeature.AutomaticGameUpdates,
                ExperimentalFeature.TrackpadPalmRejection,
                ExperimentalFeature.MouseWheelSecondary,
                ExperimentalFeature.EnhancedSleepOtherPcs,
                ExperimentalFeature.WindowsPower,
                ExperimentalFeature.SaveBackups, // after 0.2.9.1
                ExperimentalFeature.PcStreaming, // after 0.2.9.3
                ExperimentalFeature.ConsoleLibrary, // after 0.2.9.3
                ExperimentalFeature.FullSuspend,
                ExperimentalFeature.EpicHandover, // after 0.2.9.1
                ExperimentalFeature.XboxStoreTool, // after 0.2.9.1
                ExperimentalFeature.HibernateTile, // after 0.2.9.1
                ExperimentalFeature.GyroSource, // after 0.2.9.1
                ExperimentalFeature.QuickerGyro,
                ExperimentalFeature.X20BackButtons, // after 0.2.9.2
                ExperimentalFeature.LoadingScreenAnswers, // after 0.2.9.2
                ExperimentalFeature.ControllerAsAppKeys, // after 0.2.9.2
                ExperimentalFeature.HidePointerInGames, // after 0.2.9.3
                ExperimentalFeature.LauncherTiles, // after 0.2.9.3
                ExperimentalFeature.PlayStationTile, // after 0.2.9.3
                ExperimentalFeature.GeForceNowTile, // after 0.3.0
                ExperimentalFeature.LosslessAdaptive, // after 0.3
            }, ExperimentalFeatures.All);
        }

        [Fact]
        public void WhatGraduatedIsNotHeldBackAgain()
        {
            // Power limits that boost came to Stable in 0.2.9; Quick launch, preloading, the launchers' games,
            // the Allys' fan curve and matching stick lights, VRR, streaming from an Xbox or its cloud, the loading screen and
            // Windows updates in 0.3.
            foreach (var name in new[] { "PowerBoost", "QuickLaunch", "PreloadLaunchers", "LauncherGames", "FanCurve", "VariableRefreshRate", "Streaming",
                "LoadingScreenButtons", "LoadingScreenLook", "CloudSaveStatus", "StickLightsMatchScreen", "WindowsUpdates" })
                Assert.DoesNotContain(name, Enum.GetNames<ExperimentalFeature>());
        }

        [Fact]
        public void WhatGraduatedWithASwitchIsOffUntilChosen()
        {
            var fresh = new Scarlett.Models.ScarlettSettingsData();
            Assert.False(fresh.QuickLaunch ?? Scarlett.Services.Power.QuickLaunchRules.OnByDefault);
            Assert.False(fresh.PreloadLaunchers);
            Assert.False(Scarlett.Services.ScreenLights.ScreenLightRules.Wanted(fresh));
            Assert.False(new Scarlett.Services.StickLighting().MatchScreen);
            // The fans stay Automatic without a curve, and nothing says VRR was changed.
            Assert.Equal(Scarlett.Services.Power.FanProfiles.Automatic, Scarlett.Services.Power.FanProfiles.Normalize(fresh.FanMode, curve: true));
            Assert.Null(fresh.FanCurve);
            Assert.Empty(fresh.FreeSyncBefore);
        }

        [Fact]
        public void AnUnknownFeatureIsNeverOn()
        {
            // A value saved or passed from a build where the feature still existed.
            Assert.False(ExperimentalFeatures.IsOn((ExperimentalFeature)999, UpdateChannel.Experimental));
        }

        [Theory]
        [InlineData(null, UpdateChannel.Stable)]
        [InlineData("", UpdateChannel.Stable)]
        [InlineData("stable", UpdateChannel.Stable)]
        [InlineData("something else", UpdateChannel.Stable)]
        [InlineData("experimental", UpdateChannel.Experimental)]
        [InlineData(" Experimental ", UpdateChannel.Experimental)]
        public void ReadsTheSavedChannelWithStableAsTheDefault(string? saved, UpdateChannel channel)
        {
            Assert.Equal(channel, ExperimentalFeatures.ChannelFrom(saved));
        }

        [Fact]
        public void SavesStableAsNothing()
        {
            Assert.Null(ExperimentalFeatures.Saved(UpdateChannel.Stable));
            foreach (var channel in Enum.GetValues<UpdateChannel>())
                Assert.Equal(channel, ExperimentalFeatures.ChannelFrom(ExperimentalFeatures.Saved(channel)));
        }
    }
}
