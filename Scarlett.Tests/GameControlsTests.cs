using Scarlett.Models;
using Scarlett.Services.FrameLimiter;
using Scarlett.Services.MouseControls;
using System.Collections.Generic;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>What Steam says about controllers, and which Controls choices a game has.</summary>
    public sealed class GameControlsTests
    {
        private static Dictionary<string, object> Common(string? support, params int[] categories)
        {
            var listed = new Dictionary<string, object>();
            foreach (int id in categories) listed["category_" + id] = 1;
            var common = new Dictionary<string, object> { ["name"] = "A game", ["category"] = listed };
            if (support != null) common["controller_support"] = support;
            return common;
        }

        // The categories are the ones Steam gave for these games on 2026-12-22, shortened.
        [Fact]
        public void SteamsOwnFileSaysFullPartialOrNothing()
        {
            Assert.Equal(new SteamControls(ControllerSupport.Full, false), SteamControls.FromAppInfo(Common("full", 2, 28, 29)));               // Hades
            Assert.Equal(new SteamControls(ControllerSupport.Partial, false), SteamControls.FromAppInfo(Common("partial", 1, 18, 55, 57)));     // Factorio
            Assert.Equal(new SteamControls(ControllerSupport.NotListed, false), SteamControls.FromAppInfo(Common(null, 2, 22, 29, 30)));        // Cities: Skylines
            Assert.Equal(new SteamControls(ControllerSupport.NotListed, true), SteamControls.FromAppInfo(Common(null, 1, 8, 9, 68)));           // Dota 2
        }

        [Fact]
        public void AnAppWithoutEitherFieldIsUnknownNotUnsupported()
        {
            Assert.Equal(SteamControls.Unknown, SteamControls.FromAppInfo(null));
            Assert.Equal(SteamControls.Unknown, SteamControls.FromAppInfo(new Dictionary<string, object> { ["name"] = "A game" }));
            Assert.Equal(ControllerSupport.Partial, SteamControls.FromAppInfo(new Dictionary<string, object> { ["controller_support"] = "partial" }).Support);
        }

        [Fact]
        public void CategoriesSwitchedOffOrMisnamedDoNotCount()
        {
            var common = new Dictionary<string, object>
            {
                ["category"] = new Dictionary<string, object> { ["category_28"] = 0, ["category_18"] = "0", ["category_x"] = 1, ["other"] = 1 },
            };
            Assert.Equal(ControllerSupport.NotListed, SteamControls.FromAppInfo(common).Support);
            common["category"] = new Dictionary<string, object> { ["category_18"] = "1" };
            Assert.Equal(ControllerSupport.Partial, SteamControls.FromAppInfo(common).Support);
        }

        [Theory]
        [InlineData("""{"categories":{"feature_categoryids":[22,29],"controller_categoryids":[28]}}""", ControllerSupport.Full, false)]
        [InlineData("""{"categories":{"feature_categoryids":[22],"controller_categoryids":[55,18]}}""", ControllerSupport.Partial, false)]
        [InlineData("""{"categories":{"feature_categoryids":[29,8,63]}}""", ControllerSupport.NotListed, true)]
        [InlineData("""{"name":"No categories asked for"}""", ControllerSupport.Unknown, false)]
        public void AStoreItem(string json, object support, bool vac)
        {
            using var doc = JsonDocument.Parse(json);
            Assert.Equal(new SteamControls((ControllerSupport)support, vac), SteamControls.FromStoreItem(doc.RootElement));
        }

        [Theory]
        [InlineData("""{"controller_support":"full","categories":[{"id":28}]}""", ControllerSupport.Full, false)]
        [InlineData("""{"categories":[{"id":1},{"id":18}]}""", ControllerSupport.Partial, false)]
        [InlineData("""{"categories":[{"id":1},{"id":8}]}""", ControllerSupport.NotListed, true)]
        [InlineData("""{"name":"Bare"}""", ControllerSupport.Unknown, false)]
        [InlineData("null", ControllerSupport.Unknown, false)]
        public void TheStorePage(string json, object support, bool vac)
        {
            using var doc = JsonDocument.Parse(json);
            Assert.Equal(new SteamControls((ControllerSupport)support, vac), SteamControls.FromAppDetails(doc.RootElement));
        }

        private static readonly AntiCheatFacts Clean = new()
        {
            Source = GameSource.Steam, SourceId = "255710", Program = "Cities.exe", Folder = @"D:\Games\Cities_Skylines",
            Files = new FolderScan(FolderOutcome.Clean), Processes = new[] { "explorer", "steam" },
        };

        [Fact]
        public void MouseControlsRefuseAntiCheat()
        {
            Assert.Equal(MouseControlsAllowed.Yes, GameControlsRules.ForMouse(Clean, vac: false));
            Assert.Equal(MouseControlsAllowed.AntiCheat, GameControlsRules.ForMouse(Clean, vac: true));
            Assert.Equal(MouseControlsAllowed.AntiCheat, GameControlsRules.ForMouse(Clean with { SourceId = "570" }, vac: false));
            Assert.Equal(MouseControlsAllowed.AntiCheat, GameControlsRules.ForMouse(
                Clean with { Files = new FolderScan(FolderOutcome.Found, "BattlEye", "BattlEye") }, vac: false));
            Assert.Equal(MouseControlsAllowed.AntiCheat, GameControlsRules.ForMouse(Clean with { Processes = new[] { "BEService" } }, vac: false));
        }

        [Fact]
        public void TheCantSuspendMarkIsNotAntiCheatAndDoesNotHideIt()
        {
            Assert.Equal(MouseControlsAllowed.Yes, GameControlsRules.ForMouse(Clean with { PlayerMark = true }, vac: false));
            Assert.Equal(MouseControlsAllowed.AntiCheat, GameControlsRules.ForMouse(Clean with { PlayerMark = true, SourceId = "570" }, vac: false));
        }

        [Theory]
        [InlineData(FolderOutcome.Unknown)]
        [InlineData(FolderOutcome.Unreadable)]
        public void AGameThatCannotBeCheckedIsAllowedUnlessAntiCheatRuns(object outcome)
        {
            var facts = Clean with { Files = new FolderScan((FolderOutcome)outcome) };
            Assert.Equal(MouseControlsAllowed.Unchecked, GameControlsRules.ForMouse(facts, vac: false));
            Assert.Equal(MouseControlsAllowed.AntiCheat, GameControlsRules.ForMouse(facts with { Processes = new[] { "EasyAntiCheat" } }, vac: false));
            // Vanguard runs beside every game once installed, and only means something for Riot's.
            Assert.Equal(MouseControlsAllowed.Unchecked, GameControlsRules.ForMouse(facts with { Processes = new[] { "vgc" } }, vac: false));
            Assert.Equal(MouseControlsAllowed.AntiCheat, GameControlsRules.ForMouse(facts with { Folder = @"C:\Riot Games\New Game" }, vac: false));
        }

        [Fact]
        public void TheOfferComesOnceAndOnlyWhereSteamListsNothing()
        {
            Assert.True(GameControlsRules.ShouldOffer(ControllerSupport.NotListed, chosen: false, offeredBefore: false, MouseControlsAllowed.Yes));
            Assert.False(GameControlsRules.ShouldOffer(ControllerSupport.NotListed, chosen: false, offeredBefore: true, MouseControlsAllowed.Yes));
            Assert.False(GameControlsRules.ShouldOffer(ControllerSupport.NotListed, chosen: true, offeredBefore: false, MouseControlsAllowed.Yes));
            foreach (var allowed in new[] { MouseControlsAllowed.AntiCheat, MouseControlsAllowed.Unchecked })
                Assert.False(GameControlsRules.ShouldOffer(ControllerSupport.NotListed, chosen: false, offeredBefore: false, allowed));
            foreach (var support in new[] { ControllerSupport.Unknown, ControllerSupport.Partial, ControllerSupport.Full })
                Assert.False(GameControlsRules.ShouldOffer(support, chosen: false, offeredBefore: false, MouseControlsAllowed.Yes));
        }

        [Fact]
        public void AChoiceThatCannotRunLeavesTheGameItsOwnControls()
        {
            Assert.Equal(GameControls.Mouse, GameControlsRules.InUse(GameControls.Mouse, MouseControlsAllowed.Unchecked, startedBySteam: false));
            Assert.Equal(GameControls.Own, GameControlsRules.InUse(GameControls.Mouse, MouseControlsAllowed.AntiCheat, startedBySteam: true));
            Assert.Equal(GameControls.SteamLayout, GameControlsRules.InUse(GameControls.SteamLayout, MouseControlsAllowed.AntiCheat, startedBySteam: true));
            Assert.Equal(GameControls.Own, GameControlsRules.InUse(GameControls.SteamLayout, MouseControlsAllowed.Yes, startedBySteam: false));
        }

        [Fact]
        public void OnlyGamesThatTakeAControllerGetTheWarning()
        {
            Assert.True(GameControlsRules.MayActTwice(ControllerSupport.Partial));
            Assert.True(GameControlsRules.MayActTwice(ControllerSupport.Full));
            Assert.False(GameControlsRules.MayActTwice(ControllerSupport.NotListed));
            Assert.False(GameControlsRules.MayActTwice(ControllerSupport.Unknown));
        }

        [Fact]
        public void GamesOnTheListWhileTheSwitchWasOffStayOff()
        {
            Assert.Null(GameControlsRules.CarryOver(null));
            Assert.Null(GameControlsRules.CarryOver(new DesktopControlsSettings { Enabled = false }));
            var on = new DesktopControlsSettings { Enabled = true };
            on.OnGames.Add("manual:chrome");
            Assert.Null(GameControlsRules.CarryOver(on));

            var off = new DesktopControlsSettings { Enabled = false, PointerSpeed = 150 };
            off.OnGames.Add("manual:chrome");
            off.OnApps.Add("vlc.exe");
            var carried = GameControlsRules.CarryOver(off)!;
            Assert.Empty(carried.OnGames);
            Assert.Equal(new[] { "vlc.exe" }, carried.OnApps);
            Assert.False(carried.Enabled);
            Assert.Equal(150, carried.PointerSpeed);
            Assert.Single(off.OnGames); // settings in use are never changed in place
        }

        [Fact]
        public void OnlyTheDesktopMapKeepsEscBack()
        {
            Assert.True(GameControlsRules.KeepsEscBack(GameControls.Mouse, null));
            Assert.True(GameControlsRules.KeepsEscBack(GameControls.Mouse, MouseLayouts.SameAsDesktop));
            Assert.False(GameControlsRules.KeepsEscBack(GameControls.Mouse, MouseLayouts.CityBuilder));
            Assert.False(GameControlsRules.KeepsEscBack(GameControls.Own, null));
            Assert.False(GameControlsRules.KeepsEscBack(GameControls.SteamLayout, MouseLayouts.SameAsDesktop));
        }
    }
}
