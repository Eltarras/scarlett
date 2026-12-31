using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.FrameLimiter;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Where Enhanced trackpad moves the pointer, and by what (TrackpadStartGate).</summary>
    public sealed class TrackpadStartGateTests
    {
        private static readonly TrackpadNear Unknown = new(null), Running = new(true, Name: "Forza Horizon 6"), Held = Running with { Suspended = true };

        private static readonly TrackpadStartFacts OverScarlett = new(Chosen: true, UpdateChannel.Experimental, "legion-go-2",
            TrackpadFront.Scarlett, DesktopControls: false, FrontIsAdministrator: false, TrackpadNear.Nothing);

        private static readonly TrackpadStartFacts OverAProgram = OverScarlett with { Front = TrackpadFront.Program };
        private static readonly TrackpadStartFacts InAGame = OverScarlett with { Front = TrackpadFront.Game, Game = TrackpadGame.Fine };

        private static TrackpadWay Way(TrackpadStartFacts facts) => TrackpadStartGate.WayOf(facts);

        [Fact]
        public void OverScarlettAndProgramsThePointerIsPlacedAndInAGameMovementIsSent()
        {
            Assert.Equal(TrackpadWay.Place, Way(OverScarlett));
            Assert.Equal(TrackpadWay.Place, Way(OverAProgram));
            Assert.Equal(TrackpadWay.Place, Way(OverAProgram with { DesktopControls = true }));
            Assert.Equal(TrackpadWay.Send, Way(InAGame));
        }

        [Fact]
        public void OverScarlettWhateverRunsBehindIt()
        {
            foreach (var near in new[] { Unknown, Running, Held, Running with { Unchecked = true } })
                Assert.Equal(TrackpadWay.Place, Way(OverScarlett with { Near = near }));
        }

        [Fact]
        public void OverAProgramNextToASuspendedGameButNotNextToOneThatRuns()
        {
            Assert.Equal(TrackpadWay.Place, Way(OverAProgram with { Near = Held }));
            foreach (bool desktop in new[] { false, true })
            {
                Assert.Equal(TrackpadOff.NearAntiCheat, TrackpadStartGate.Why(OverAProgram with { Near = Running, DesktopControls = desktop }));
                Assert.Equal(TrackpadOff.NearUnchecked, TrackpadStartGate.Why(OverAProgram with { Near = Running with { Unchecked = true }, DesktopControls = desktop }));
                Assert.Equal(TrackpadOff.Looking, TrackpadStartGate.Why(OverAProgram with { Near = Unknown, DesktopControls = desktop }));
            }
        }

        [Fact]
        public void NothingIsEverSentWithAntiCheatNear()
        {
            foreach (var front in Enum.GetValues<TrackpadFront>())
                foreach (var game in Enum.GetValues<TrackpadGame>())
                    foreach (bool desktop in new[] { false, true })
                        foreach (var near in new[] { Unknown, Running, Held })
                            Assert.NotEqual(TrackpadWay.Send, Way(InAGame with { Front = front, Game = game, DesktopControls = desktop, Near = near }));
            Assert.Equal(TrackpadWay.Place, Way(InAGame with { Near = Held }));
            Assert.Equal(TrackpadWay.Off, Way(InAGame with { Near = Running }));
        }

        [Fact]
        public void InAGameUnlessItHasAntiCheatOrWasTurnedOff()
        {
            foreach (var (game, why) in new[]
            {
                (TrackpadGame.Unknown, TrackpadOff.Looking), (TrackpadGame.TurnedOff, TrackpadOff.TurnedOffInGame), (TrackpadGame.AntiCheat, TrackpadOff.GameAntiCheat),
                (TrackpadGame.Unchecked, TrackpadOff.GameUnchecked), (TrackpadGame.Stream, TrackpadOff.Stream),
            })
            {
                Assert.Equal(why, TrackpadStartGate.Why(InAGame with { Game = game }));
                // Next to a suspended one it is off for the same reasons.
                Assert.Equal(why, TrackpadStartGate.Why(InAGame with { Game = game, Near = Held }));
            }
        }

        [Fact]
        public void AGameWithMouseControlsHasItEitherWayButNotWithAntiCheat()
        {
            var mouse = InAGame with { DesktopControls = true };
            Assert.Equal(TrackpadWay.Send, Way(mouse with { Game = TrackpadGame.TurnedOff }));
            Assert.Equal(TrackpadWay.Send, Way(mouse with { Game = TrackpadGame.Stream }));
            Assert.Equal(TrackpadWay.Off, Way(mouse with { Game = TrackpadGame.AntiCheat }));
            Assert.Equal(TrackpadWay.Off, Way(mouse with { Game = TrackpadGame.Unchecked }));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(null)] // it doesn't let itself be looked at
        public void NeverOverAnAdministratorsProgram(bool? administrator)
        {
            Assert.Equal(TrackpadWay.Off, Way(OverAProgram with { FrontIsAdministrator = administrator }));
            Assert.Equal(TrackpadWay.Off, Way(InAGame with { FrontIsAdministrator = administrator }));
            Assert.Equal(administrator == true ? TrackpadOff.Administrator : TrackpadOff.Unreadable, TrackpadStartGate.Why(OverAProgram with { FrontIsAdministrator = administrator }));
        }

        [Fact]
        public void NotWhereItCannotBeTold() => // the lock screen, an approval screen
            Assert.Equal(TrackpadOff.Unreadable, TrackpadStartGate.Why(OverScarlett with { Front = TrackpadFront.Unknown, DesktopControls = true }));

        [Fact]
        public void SwitchedOffMeansOff()
        {
            foreach (var facts in new[] { OverScarlett, OverAProgram, InAGame, OverAProgram with { Near = Held } })
                Assert.Equal(TrackpadOff.SwitchedOff, TrackpadStartGate.Why(facts with { Chosen = false }));
        }

        [Fact]
        public void NeverOnTheStableChannelWhateverWasChosen()
        {
            Assert.Equal(TrackpadOff.NotOffered, TrackpadStartGate.Why(OverScarlett with { Channel = UpdateChannel.Stable }));
            Assert.False(TrackpadStartGate.Offered(UpdateChannel.Stable, "legion-go-2"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("legion-go")]
        [InlineData("legion-go-s")]
        public void OnlyOnAGo2(string? device)
        {
            Assert.Equal(TrackpadOff.NotOffered, TrackpadStartGate.Why(OverScarlett with { Device = device }));
            Assert.False(TrackpadStartGate.Offered(UpdateChannel.Experimental, device));
        }

        [Fact]
        public void CountingForPalmRejectionHasFewerPlaces()
        {
            Assert.True(TrackpadStartGate.Counts(OverScarlett));
            Assert.True(TrackpadStartGate.Counts(OverAProgram with { DesktopControls = true }));
            Assert.False(TrackpadStartGate.Counts(OverAProgram));
            Assert.False(TrackpadStartGate.Counts(InAGame));
            Assert.False(TrackpadStartGate.Counts(OverScarlett with { Channel = UpdateChannel.Stable }));
            Assert.False(TrackpadStartGate.Counts(OverScarlett with { Chosen = false }));
            foreach (var near in new[] { Unknown, Running, Held }) Assert.False(TrackpadStartGate.Counts(OverScarlett with { Near = near }));
            Assert.False(TrackpadStartGate.Offered(UpdateChannel.Experimental, "legion-go", ExperimentalFeature.TrackpadPalmRejection));
        }

        [Fact]
        public void WhatRunsIsLookedAtOnlyWhereItDecides()
        {
            Assert.True(TrackpadStartGate.NeedsLook(OverAProgram with { Near = Running }));
            Assert.True(TrackpadStartGate.NeedsLook(InAGame with { Game = TrackpadGame.Unknown, Near = Unknown }));
            Assert.False(TrackpadStartGate.NeedsLook(InAGame with { Game = TrackpadGame.AntiCheat }));
            Assert.False(TrackpadStartGate.NeedsLook(OverAProgram with { FrontIsAdministrator = true }));
            Assert.False(TrackpadStartGate.NeedsLook(OverScarlett with { Chosen = false }));
        }

        [Fact]
        public void AntiCheatThatRunsIsLookedAtAgainUntilItIsGone()
        {
            var off = OverAProgram with { Near = Running };
            Assert.Equal([2000, 4000, 8000, 15000, 15000], new[] { 0, 1, 2, 3, 40 }.Select(looks => TrackpadStartGate.LookAgainIn(off, looks)));
            Assert.Equal(2000, TrackpadStartGate.LookAgainIn(OverAProgram with { Near = Running with { Unchecked = true } }, 0));
            Assert.Equal(2000, TrackpadStartGate.LookAgainIn(InAGame with { Near = Running }, 0));
            Assert.Equal(2000, TrackpadStartGate.LookAgainIn(OverAProgram with { Near = Unknown }, 0)); // the look failed
        }

        [Fact]
        public void NothingIsLookedAtAgainWhereItWorksOrAnotherReasonDecides()
        {
            foreach (var facts in new[]
            {
                OverAProgram, OverAProgram with { Near = Held }, OverScarlett with { Near = Running }, OverScarlett with { Near = Unknown },
                OverAProgram with { Near = Running, Chosen = false }, OverAProgram with { Near = Running, FrontIsAdministrator = true },
                InAGame with { Near = Running, Game = TrackpadGame.AntiCheat }, InAGame with { Near = Unknown, Game = TrackpadGame.Unknown },
            })
                Assert.Null(TrackpadStartGate.LookAgainIn(facts, 0));
        }

        [Fact]
        public void PlacingGoesByWhatIsNear()
        {
            Assert.Equal(TrackpadPlaceNear.Nothing, TrackpadStartGate.PlaceNear(TrackpadNear.Nothing));
            Assert.Equal(TrackpadPlaceNear.Suspended, TrackpadStartGate.PlaceNear(Held));
            Assert.Equal(TrackpadPlaceNear.Running, TrackpadStartGate.PlaceNear(Running));
            Assert.Equal(TrackpadPlaceNear.Running, TrackpadStartGate.PlaceNear(Unknown));
        }

        // ── A game's own choice ──

        [Fact]
        public void AGameWithoutAChoiceHasNone() => Assert.Null(new GameTrackpad().Enhanced);

        [Theory]
        [InlineData("""{"Enhanced":false,"Trackball":"short"}""", false)]
        [InlineData("""{"Enhanced":true}""", true)]
        [InlineData("""{"Trackball":"long"}""", null)]
        public void AChoiceSavedForAGameStays(string saved, bool? enhanced) =>
            Assert.Equal(enhanced, JsonSerializer.Deserialize<GameTrackpad>(saved)!.Copy().Enhanced);

        // ── What is in front ──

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

        [Theory]
        [InlineData(0x17EF, 0x61EB, true)]
        [InlineData(0x17EF, 0x61EE, true)]
        [InlineData(0x17EF, 0x61EA, false)]
        [InlineData(0x17EF, 0x61EF, false)]
        [InlineData(0x17EF, 0x6182, false)] // the first Legion Go
        [InlineData(0x0488, 0x61EB, false)]
        public void OnlyTheGo2sPadIsRead(int vendor, int product, bool read) =>
            Assert.Equal(read, TrackpadStartGate.IsPad((uint)vendor, (uint)product));

        // ── Anti-cheat near ──

        private static TrackpadNearGame Game(FolderOutcome files, string name = "One", bool vac = false, string folder = @"C:\Games\One") =>
            new(name, new() { Source = GameSource.Steam, SourceId = "1086940", Folder = folder, Files = new(files) }, vac);

        private static TrackpadNear Near(TrackpadNearGame[] games, params string[] programs) =>
            TrackpadStartGate.NearOf(games, new HashSet<string>(programs, StringComparer.OrdinalIgnoreCase));

        [Fact]
        public void AGameWhoseFilesAreCleanIsFine() => Assert.Equal(TrackpadNear.Nothing, Near([Game(FolderOutcome.Clean)], "explorer", "bg3"));

        [Fact]
        public void AnyGameWithAntiCheatCountsByItsName() =>
            Assert.Equal(new TrackpadNear(true, Name: "Two"), Near([Game(FolderOutcome.Clean), Game(FolderOutcome.Found, "Two")]));

        [Fact]
        public void AGameSteamListsWithVacCountsThoughItsFilesAreClean() =>
            Assert.Equal(new TrackpadNear(true, Name: "Two"), Near([Game(FolderOutcome.Clean), Game(FolderOutcome.Clean, "Two", vac: true)]));

        [Theory]
        [InlineData("unknown")]
        [InlineData("unreadable")]
        public void AGameThatCannotBeLookedAtCountsAndSaysSo(string files)
        {
            var unclear = Game(files == "unknown" ? FolderOutcome.Unknown : FolderOutcome.Unreadable);
            Assert.Equal(new TrackpadNear(true, Unchecked: true, Name: "One"), Near([unclear]));
            // One known to have it says more.
            Assert.Equal(new TrackpadNear(true, Name: "Two"), Near([unclear, Game(FolderOutcome.Found, "Two")]));
        }

        [Theory]
        [InlineData("BEService", "BattlEye")]
        [InlineData("EasyAntiCheat_EOS", "Easy Anti-Cheat")]
        [InlineData("cs2", "Counter-Strike 2")] // protected, with nothing in its folder, and not in the library
        public void AntiCheatAmongTheProgramsCountsByItsOwnNameAndNotAnotherGames(string program, string name) =>
            Assert.Equal(new TrackpadNear(true, Name: name), Near([Game(FolderOutcome.Clean)], "explorer", program));

        [Fact]
        public void RiotsAntiCheatCountsNextToItsGamesOnly()
        {
            Assert.Equal(TrackpadNear.Nothing, Near([Game(FolderOutcome.Clean)], "vgc"));
            Assert.Equal(new TrackpadNear(true, Name: "One"), Near([Game(FolderOutcome.Clean, folder: @"C:\Riot Games\One")], "vgc"));
        }

        [Fact]
        public void NothingRunningIsFine() => Assert.Equal(TrackpadNear.Nothing, Near([], "explorer", "chrome", "Scarlett"));

        // ── A full-screen program that isn't in the library ──

        private static TrackpadGame Program(string path, FolderOutcome files, params string[] running) => TrackpadStartGate.OfProgram(
            new() { Source = GameSource.Manual, Program = path, Folder = @"C:\Games\One", Files = new(files), Processes = running });

        [Fact]
        public void AFullScreenProgramIsLookedAtAsAGame()
        {
            Assert.Equal(TrackpadGame.Fine, Program(@"C:\Games\One\one.exe", FolderOutcome.Clean, "explorer"));
            Assert.Equal(TrackpadGame.AntiCheat, Program(@"C:\Games\One\one.exe", FolderOutcome.Found));
            Assert.Equal(TrackpadGame.AntiCheat, Program(@"C:\Games\One\cs2.exe", FolderOutcome.Clean));
            Assert.Equal(TrackpadGame.AntiCheat, Program(@"C:\Games\One\one.exe", FolderOutcome.Clean, "BEService"));
            Assert.Equal(TrackpadGame.Unchecked, Program(@"C:\Games\One\one.exe", FolderOutcome.Unreadable));
            Assert.Equal(TrackpadGame.Unchecked, Program(@"C:\Games\One\one.exe", FolderOutcome.Unknown));
        }

        [Fact]
        public void ASteamGameMissingFromTheLibraryCannotBeTold() => // Valve's anti-cheat leaves nothing to find
            Assert.Equal(TrackpadGame.Unchecked, Program(@"D:\SteamLibrary\steamapps\common\One\one.exe", FolderOutcome.Clean));

        [Theory]
        [InlineData(@"D:\SteamLibrary\steamapps\common\One\bin\x64\one.exe", @"D:\SteamLibrary\steamapps\common\One")]
        [InlineData(@"C:\Program Files\Maker\One\one.exe", @"C:\Program Files\Maker")]
        [InlineData(@"D:\Games\One\Binaries\one.exe", @"D:\Games\One")]
        [InlineData(@"D:\One\one.exe", @"D:\One")]
        [InlineData(@"D:\one.exe", null)]
        [InlineData(@"C:\Users\me\Downloads\one.exe", null)]
        [InlineData(@"C:\Users\me\Stuff\one.exe", @"C:\Users\me\Stuff")]
        [InlineData("one.exe", null)]
        [InlineData(null, null)]
        public void ItsFolderIsTheHighestThatIsItsOwn(string? program, string? folder) =>
            Assert.Equal(folder, TrackpadStartGate.OwnFolder(program, shared => shared is @"C:\Program Files" or @"C:\Users\me\Downloads" or @"C:\Users\me"));
    }

    /// <summary>What is said about where Enhanced trackpad works (TrackpadStatus).</summary>
    public sealed class TrackpadStatusTests
    {
        private static readonly TrackpadStartFacts OverAProgram = new(Chosen: true, UpdateChannel.Experimental, "legion-go-2",
            TrackpadFront.Program, DesktopControls: false, FrontIsAdministrator: false, TrackpadNear.Nothing);
        private static readonly TrackpadStartFacts InAGame = OverAProgram with { Front = TrackpadFront.Game, Game = TrackpadGame.Fine };
        private static readonly TrackpadNear Running = new(true, Name: "Forza"), Held = Running with { Suspended = true };

        [Fact]
        public void TheLogNamesThePlaceTheWayAndTheReason()
        {
            Assert.Equal("on over explorer.exe, the pointer is placed", TrackpadStatus.Line(OverAProgram, "over explorer.exe"));
            Assert.Equal("on in One, movement is sent", TrackpadStatus.Line(InAGame, "in One"));
            Assert.Equal("on over explorer.exe, the pointer is placed (Forza is suspended)", TrackpadStatus.Line(OverAProgram with { Near = Held }, "over explorer.exe"));
            Assert.Equal("off over explorer.exe (Forza runs, which has anti-cheat)", TrackpadStatus.Line(OverAProgram with { Near = Running }, "over explorer.exe"));
            Assert.Equal("off in One (it has anti-cheat)", TrackpadStatus.Line(InAGame with { Game = TrackpadGame.AntiCheat }, "in One"));
            Assert.Equal("off (switched off)", TrackpadStatus.Line(OverAProgram with { Chosen = false }, "over explorer.exe"));
        }

        [Fact]
        public void TheSettingSaysWhichGameKeepsItToFewerPlaces()
        {
            Assert.Null(TrackpadStatus.Near(TrackpadNear.Nothing));
            Assert.Null(TrackpadStatus.Near(new TrackpadNear(null)));
            Assert.Equal(("EnhancedTrackpadNearAntiCheat0", "Forza"), TrackpadStatus.Near(Running));
            Assert.Equal(("EnhancedTrackpadNearUnchecked0", "Forza"), TrackpadStatus.Near(Running with { Unchecked = true }));
            Assert.Equal(("EnhancedTrackpadNearSuspended0", "Forza"), TrackpadStatus.Near(Held));
        }

        [Fact]
        public void EveryReasonHasATextInQuickAccess()
        {
            string? Key(TrackpadStartFacts facts) => TrackpadStatus.Behind(facts, "One")?.Key;
            Assert.Equal("EnhancedTrackpadBehindOn0", Key(InAGame));
            Assert.Equal("EnhancedTrackpadBehindOn0", Key(OverAProgram with { Near = Held }));
            Assert.Equal("EnhancedTrackpadBehindPointer01", Key(InAGame with { Near = Held }));
            Assert.Equal("EnhancedTrackpadBehindNearAntiCheat01", Key(OverAProgram with { Near = Running }));
            Assert.Equal("EnhancedTrackpadBehindNearUnchecked01", Key(OverAProgram with { Near = Running with { Unchecked = true } }));
            Assert.Equal("EnhancedTrackpadBehindAdministrator0", Key(OverAProgram with { FrontIsAdministrator = true }));
            Assert.Equal("EnhancedTrackpadBehindAntiCheat0", Key(InAGame with { Game = TrackpadGame.AntiCheat }));
            Assert.Equal("EnhancedTrackpadBehindUnchecked0", Key(InAGame with { Game = TrackpadGame.Unchecked }));
            Assert.Equal("EnhancedTrackpadBehindTurnedOff0", Key(InAGame with { Game = TrackpadGame.TurnedOff }));
            Assert.Equal("EnhancedTrackpadBehindStream0", Key(InAGame with { Game = TrackpadGame.Stream }));
            Assert.Null(Key(InAGame with { Game = TrackpadGame.Unknown }));
            Assert.Equal(new object[] { "One", "Forza" }, TrackpadStatus.Behind(OverAProgram with { Near = Running }, "One")!.Value.Names);
        }
    }
}
