using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.FrameLimiter;
using System;
using System.Collections.Generic;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Where Enhanced trackpad may send movement (TrackpadStartGate).</summary>
    public sealed class TrackpadStartGateTests
    {
        private static readonly TrackpadStartFacts OverScarlett = new(Chosen: true, UpdateChannel.Experimental, "legion-go-2",
            TrackpadFront.Scarlett, DesktopControls: false, FrontIsAdministrator: false, AntiCheat: false);

        private static readonly TrackpadStartFacts WithDesktopControls = OverScarlett with { Front = TrackpadFront.Program, DesktopControls = true };
        private static readonly TrackpadStartFacts OverAProgram = OverScarlett with { Front = TrackpadFront.Program };

        [Fact]
        public void OnOverScarlettProgramsAndWithDesktopControls()
        {
            Assert.True(TrackpadStartGate.On(OverAProgram));
            Assert.True(TrackpadStartGate.On(OverScarlett));
            Assert.True(TrackpadStartGate.On(WithDesktopControls));
        }

        [Theory]
        [InlineData("game")]
        [InlineData("unknown")] // the lock screen, an approval screen
        public void NotInAGameNorWhereItCannotBeTold(string front) =>
            Assert.False(TrackpadStartGate.On(OverScarlett with { Front = front == "game" ? TrackpadFront.Game : TrackpadFront.Unknown }));

        [Fact]
        public void AGameWithMouseControlsHasIt() =>
            Assert.True(TrackpadStartGate.On(OverScarlett with { Front = TrackpadFront.Game, DesktopControls = true }));

        [Fact]
        public void AGameItWasTurnedOnForHasItUnlessAntiCheatIsNear()
        {
            var game = OverScarlett with { Front = TrackpadFront.Game, ChosenInGame = true };
            Assert.True(TrackpadStartGate.On(game));
            Assert.False(TrackpadStartGate.On(game with { ChosenInGame = false }));
            Assert.False(TrackpadStartGate.On(game with { Chosen = false }));
            Assert.False(TrackpadStartGate.On(game with { AntiCheat = true }));
            Assert.False(TrackpadStartGate.On(game with { AntiCheat = null }));
            Assert.False(TrackpadStartGate.On(game with { Front = TrackpadFront.Unknown }));
            Assert.False(TrackpadStartGate.On(game with { Feature = ExperimentalFeature.TrackpadPalmRejection }));
            Assert.False(TrackpadStartGate.Places(game with { AntiCheat = true, AntiCheatSuspended = true }));
        }

        [Theory]
        [InlineData(@"C:\Windows\ImmersiveControlPanel\SystemSettings.exe", "ApplicationFrameWindow")]
        [InlineData(@"C:\Program Files\WindowsApps\Microsoft.WindowsStore_1_x64\WinStore.App.exe", "ApplicationFrameWindow")]
        [InlineData(@"C:\Program Files\WindowsApps\Microsoft.GamingApp_1_x64\XboxPcAppCE.exe", "WinUIDesktopWin32WindowClass")]
        [InlineData(@"C:\Windows\System32\ShellHost.exe", "ShellUXFrameWindowClass")]
        [InlineData(@"C:\Windows\SystemApps\StartMenuExperienceHost.exe", "Windows.UI.Core.CoreWindow")]
        [InlineData(@"C:\Windows\explorer.exe", "GamingFallbackWindow")]
        [InlineData(@"C:\Program Files (x86)\Steam\steamwebhelper.exe", "SDL_app")]
        [InlineData(@"C:\Apps\editor.exe", "Editor", false)]
        public void WindowsAndProgramsArePrograms(string path, string windowClass, bool fullScreen = true) =>
            Assert.Equal(TrackpadFront.Program, Front(path, windowClass, fullScreen));

        [Fact]
        public void WhatFillsTheScreenAndIsNotKnownIsAGame() => Assert.Equal(TrackpadFront.Game, Front(@"C:\Games\One\one.exe", "UnityWndClass", true));

        [Fact]
        public void AGameOfTheLibraryIsAGameInAWindowToo()
        {
            var window = new DesktopFacts { ProcessId = 500, ProgramPath = @"C:\Windows\explorer.exe", WindowClass = "x" };
            Assert.Equal(TrackpadFront.Game, TrackpadStartGate.FrontOf(screen: false, game: true, window));
            Assert.Equal(TrackpadFront.Scarlett, TrackpadStartGate.FrontOf(screen: true, game: false, new DesktopFacts()));
        }

        [Theory]
        [InlineData(0, null)]   // no window, an approval screen
        [InlineData(500, null)] // it doesn't let itself be looked at
        [InlineData(500, @"C:\Windows\SystemApps\LockApp.exe")]
        public void WithoutAProgramToReadItCannotBeTold(int pid, string? path) =>
            Assert.Equal(TrackpadFront.Unknown, TrackpadStartGate.FrontOf(screen: false, game: false, new DesktopFacts { ProcessId = pid, ProgramPath = path }));

        private static TrackpadFront Front(string path, string windowClass, bool fullScreen) => TrackpadStartGate.FrontOf(screen: false, game: false,
            new DesktopFacts { ProcessId = 500, ProgramPath = path, WindowClass = windowClass, FullScreen = fullScreen });

        [Fact]
        public void NeverOnTheStableChannelWhateverWasChosen()
        {
            Assert.False(TrackpadStartGate.On(OverScarlett with { Channel = UpdateChannel.Stable }));
            Assert.False(TrackpadStartGate.Offered(UpdateChannel.Stable, "legion-go-2"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("legion-go")]
        [InlineData("legion-go-s")]
        public void OnlyOnAGo2(string? device)
        {
            Assert.False(TrackpadStartGate.On(OverScarlett with { Device = device }));
            Assert.False(TrackpadStartGate.Offered(UpdateChannel.Experimental, device));
        }

        [Fact]
        public void CountingForPalmRejectionHasTheSamePlacesAndAFeatureOfItsOwn()
        {
            var counting = OverScarlett with { Feature = ExperimentalFeature.TrackpadPalmRejection };
            Assert.True(TrackpadStartGate.On(counting));
            Assert.False(TrackpadStartGate.On(counting with { Channel = UpdateChannel.Stable }));
            Assert.False(TrackpadStartGate.On(counting with { Front = TrackpadFront.Program }));
            Assert.False(TrackpadStartGate.On(counting with { AntiCheat = null }));
            Assert.False(TrackpadStartGate.Offered(UpdateChannel.Experimental, "legion-go", ExperimentalFeature.TrackpadPalmRejection));
        }

        [Fact]
        public void SwitchedOffMeansOff()
        {
            Assert.False(TrackpadStartGate.On(OverScarlett with { Chosen = false }));
            Assert.Equal("switched off", TrackpadStartGate.Why(OverScarlett with { Chosen = false }));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(null)] // not known yet, or it doesn't let itself be looked at
        public void NeverOverAnAdministratorsProgram(bool? administrator) =>
            Assert.False(TrackpadStartGate.On(OverAProgram with { FrontIsAdministrator = administrator }));

        [Theory]
        [InlineData(true)]
        [InlineData(null)]
        public void NeverWithAntiCheatNear(bool? antiCheat)
        {
            Assert.False(TrackpadStartGate.On(WithDesktopControls with { AntiCheat = antiCheat }));
            Assert.False(TrackpadStartGate.On(OverScarlett with { AntiCheat = antiCheat }));
            Assert.False(TrackpadStartGate.On(OverAProgram with { AntiCheat = antiCheat }));
        }

        private static readonly TrackpadStartFacts NextToASuspendedOne = OverScarlett with { AntiCheat = true, AntiCheatSuspended = true };

        [Fact]
        public void NextToASuspendedGameWithAntiCheatThePointerIsPlacedAndNothingIsSent()
        {
            Assert.True(TrackpadStartGate.Places(NextToASuspendedOne));
            Assert.False(TrackpadStartGate.On(NextToASuspendedOne));
        }

        [Fact]
        public void ItIsPlacedOverScarlettsOwnScreensOnly()
        {
            Assert.False(TrackpadStartGate.Places(NextToASuspendedOne with { Front = TrackpadFront.Program }));
            Assert.False(TrackpadStartGate.Places(NextToASuspendedOne with { Front = TrackpadFront.Program, DesktopControls = true }));
            Assert.False(TrackpadStartGate.Places(NextToASuspendedOne with { DesktopControls = true }));
            Assert.False(TrackpadStartGate.Places(NextToASuspendedOne with { FrontIsAdministrator = null }));
        }

        [Theory]
        [InlineData(false)] // it runs
        [InlineData(null)]  // it can't be told
        public void ItIsNotPlacedUnlessTheGameIsSeenSuspended(bool? suspended) =>
            Assert.False(TrackpadStartGate.Places(NextToASuspendedOne with { AntiCheatSuspended = suspended }));

        [Theory]
        [InlineData(false)] // movement is sent then, as before
        [InlineData(null)]
        public void ItIsNotPlacedWithoutAntiCheat(bool? antiCheat) =>
            Assert.False(TrackpadStartGate.Places(NextToASuspendedOne with { AntiCheat = antiCheat }));

        [Fact]
        public void PlacingFollowsTheSwitchTheChannelAndTheDevice()
        {
            Assert.False(TrackpadStartGate.Places(NextToASuspendedOne with { Chosen = false }));
            Assert.False(TrackpadStartGate.Places(NextToASuspendedOne with { Channel = UpdateChannel.Stable }));
            Assert.False(TrackpadStartGate.Places(NextToASuspendedOne with { Device = "legion-go" }));
        }

        [Fact]
        public void PalmCountingStaysOffNextToASuspendedOne()
        {
            var counting = NextToASuspendedOne with { Feature = ExperimentalFeature.TrackpadPalmRejection };
            Assert.False(TrackpadStartGate.On(counting));
            Assert.False(TrackpadStartGate.Places(counting));
        }

        [Theory]
        [InlineData(0x17EF, 0x61EB, true)]
        [InlineData(0x17EF, 0x61EE, true)]
        [InlineData(0x17EF, 0x61EA, false)]
        [InlineData(0x17EF, 0x61EF, false)]
        [InlineData(0x17EF, 0x6182, false)] // the first Legion Go
        [InlineData(0x0488, 0x61EB, false)]
        public void OnlyTheGo2sPadIsRead(int vendor, int product, bool read) =>
            Assert.Equal(read, TrackpadStartGate.IsPad((uint)vendor, (uint)product));

        private static AntiCheatFacts Game(FolderScan files) => new() { Source = GameSource.Steam, SourceId = "1086940", Folder = @"C:\Games\One", Files = files };

        private static bool Near(AntiCheatFacts[] games, params string[] programs) =>
            TrackpadStartGate.AntiCheatNear(games, new HashSet<string>(programs, StringComparer.OrdinalIgnoreCase));

        [Fact]
        public void AGameWhoseFilesAreCleanIsFine() => Assert.False(Near([Game(new(FolderOutcome.Clean))], "explorer", "bg3"));

        [Fact]
        public void AnyRunningGameWithAntiCheatCounts() =>
            Assert.True(Near([Game(new(FolderOutcome.Clean)), Game(new(FolderOutcome.Found, "BattlEye"))]));

        [Fact]
        public void AGameSteamListsWithVacCountsThoughItsFilesAreClean() =>
            Assert.True(TrackpadStartGate.AntiCheatNear([Game(new(FolderOutcome.Clean))], new HashSet<string>(), vac: true));

        [Fact]
        public void AGameThatCannotBeLookedAtCounts() => Assert.True(Near([Game(FolderScan.Unknown)]));

        [Theory]
        [InlineData("BEService")]
        [InlineData("EasyAntiCheat_EOS")]
        [InlineData("cs2")] // protected, with nothing in its folder, and not in the library
        public void AntiCheatAmongTheProgramsCountsWithoutAGameInTheLibrary(string program) =>
            Assert.True(Near([], "explorer", program));

        [Fact]
        public void NothingRunningIsFine() => Assert.False(Near([], "explorer", "chrome", "Scarlett"));
    }
}
