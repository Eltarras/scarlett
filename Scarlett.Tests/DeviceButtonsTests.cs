using Scarlett.Models;
using Scarlett.Services;
using System.Collections.Generic;
using Xunit;

namespace Scarlett.Tests
{
    public class DeviceButtonsTests
    {
        private const string CC = DeviceButtons.CommandCenter, Lib = DeviceButtons.Library;
        private const string Game = "steam:620", OtherGame = "steam:400";
        private const byte ArmouryCrateCode = 56, LibraryCode = 147, CommandCenterCode = 166, OtherCode = 165;
        private static readonly int CtrlA = KeyCombo.Pack(0x41, ctrl: true);

        private static DeviceFunction Of(string action) => DeviceFunction.Of(action);

        private static DeviceFunction Resolve(DeviceButtonSettings? s, string button, DeviceSlot slot, string? gameKey) =>
            DeviceButtons.Resolve(s, button, slot, gameKey);

        private static DeviceButtonFunction Unknown() => new() { Action = "teleport", Key = 0 };

        private static Dictionary<string, string> Saved(params (string Slot, string Action)[] entries)
        {
            var saved = new Dictionary<string, string>();
            foreach (var (slot, action) in entries) saved[slot] = action;
            return saved;
        }

        // ------------------------------------------------------------------ defaults

        [Fact]
        public void CommandCenterPressDefaultsToScarlettsMenu()
        {
            Assert.Equal(Of(DeviceButtons.Menu), DeviceButtons.Default(CC, DeviceSlot.Press));
        }

        [Fact]
        public void CommandCenterHoldIsTheQuickMenuEverywhere()
        {
            Assert.Equal(Of(HoldShortcuts.QuickMenu), DeviceButtons.Default(CC, DeviceSlot.Hold));
        }

        [Fact]
        public void LibraryPressOpensScarlettsLibraryEverywhere()
        {
            Assert.Equal(Of(DeviceButtons.OpenLibrary), DeviceButtons.Default(Lib, DeviceSlot.Press));
        }

        [Fact]
        public void LibraryHoldIsTaskViewEverywhere()
        {
            Assert.Equal(Of(HoldShortcuts.TaskView), DeviceButtons.Default(Lib, DeviceSlot.Hold));
        }

        [Fact]
        public void NoButtonHasASecondaryByDefault()
        {
            Assert.Equal(DeviceFunction.None, DeviceButtons.Default(CC, DeviceSlot.Secondary));
            Assert.Equal(DeviceFunction.None, DeviceButtons.Default(Lib, DeviceSlot.Secondary));
            Assert.Equal(DeviceFunction.None, DeviceButtons.SecondaryOf(null, CC));
            Assert.Equal(DeviceFunction.None, DeviceButtons.SecondaryOf(null, Lib));
        }

        // ------------------------------------------------------------------ resolving

        [Fact]
        public void NoSettingsResolveToTheDefaultsOfTheContext()
        {
            Assert.Equal(Of(DeviceButtons.Menu), Resolve(null, CC, DeviceSlot.Press, Game));
            Assert.Equal(Of(DeviceButtons.Menu), Resolve(null, CC, DeviceSlot.Press, null));
            Assert.Equal(Of(DeviceButtons.OpenLibrary), Resolve(null, Lib, DeviceSlot.Press, Game));
            Assert.Equal(Of(DeviceButtons.OpenLibrary), Resolve(null, Lib, DeviceSlot.Press, null));
            Assert.Equal(Of(HoldShortcuts.QuickMenu), Resolve(null, CC, DeviceSlot.Hold, Game));
            Assert.Equal(Of(HoldShortcuts.QuickMenu), Resolve(null, CC, DeviceSlot.Hold, null));
            Assert.Equal(Of(HoldShortcuts.TaskView), Resolve(null, Lib, DeviceSlot.Hold, Game));
            Assert.Equal(Of(HoldShortcuts.TaskView), Resolve(null, Lib, DeviceSlot.Hold, null));
        }

        [Fact]
        public void AnInGamesValueAppliesOnlyInGames()
        {
            var s = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot));
            Assert.Equal(Of(HoldShortcuts.Screenshot), Resolve(s, CC, DeviceSlot.Press, Game));
            Assert.Equal(Of(HoldShortcuts.Screenshot), Resolve(s, CC, DeviceSlot.Press, OtherGame));
            Assert.Equal(Of(DeviceButtons.Menu), Resolve(s, CC, DeviceSlot.Press, null));
        }

        [Fact]
        public void AnOutsideGamesValueAppliesOnlyOutsideGames()
        {
            var s = DeviceButtons.WithBase(null, false, Lib, DeviceSlot.Hold, Of(HoldShortcuts.Record));
            Assert.Equal(Of(HoldShortcuts.Record), Resolve(s, Lib, DeviceSlot.Hold, null));
            Assert.Equal(Of(HoldShortcuts.TaskView), Resolve(s, Lib, DeviceSlot.Hold, Game));
        }

        [Fact]
        public void AGamesOwnValueOverridesOnlyThatButtonAndSlot()
        {
            var s = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot));
            s = DeviceButtons.WithBase(s, true, CC, DeviceSlot.Hold, Of(HoldShortcuts.Keyboard));
            s = DeviceButtons.WithGame(s, Game, CC, DeviceSlot.Press, Of(HoldShortcuts.Record));

            Assert.Equal(Of(HoldShortcuts.Record), Resolve(s, CC, DeviceSlot.Press, Game));
            // The other slot and the other button still follow the In games map.
            Assert.Equal(Of(HoldShortcuts.Keyboard), Resolve(s, CC, DeviceSlot.Hold, Game));
            Assert.Equal(Of(DeviceButtons.OpenLibrary), Resolve(s, Lib, DeviceSlot.Press, Game));
            Assert.Equal(Of(HoldShortcuts.TaskView), Resolve(s, Lib, DeviceSlot.Hold, Game));
        }

        [Fact]
        public void AnotherGameDoesNotGetAGamesOwnValue()
        {
            var s = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot));
            s = DeviceButtons.WithGame(s, Game, CC, DeviceSlot.Press, Of(HoldShortcuts.Record));
            Assert.Equal(Of(HoldShortcuts.Screenshot), Resolve(s, CC, DeviceSlot.Press, OtherGame));
        }

        [Fact]
        public void AGamesMapNeverAppliesOutsideGames()
        {
            var s = DeviceButtons.WithGame(null, Game, CC, DeviceSlot.Press, Of(HoldShortcuts.Record));
            s = DeviceButtons.WithGame(s, Game, Lib, DeviceSlot.Hold, Of(HoldShortcuts.Screenshot));
            Assert.Equal(Of(DeviceButtons.Menu), Resolve(s, CC, DeviceSlot.Press, null));
            Assert.Equal(Of(HoldShortcuts.TaskView), Resolve(s, Lib, DeviceSlot.Hold, null));
        }

        [Fact]
        public void UnknownSavedValuesCountAsNotSet()
        {
            var s = new DeviceButtonSettings
            {
                InGames = new()
                {
                    [CC] = new DeviceButtonSlots { Press = Unknown(), Hold = new DeviceButtonFunction { Action = HoldShortcuts.Record } },
                },
                OutsideGames = new() { [CC] = new DeviceButtonSlots { Press = Unknown() } },
                Games = new() { [Game] = new() { [CC] = new DeviceButtonSlots { Press = Unknown(), Hold = Unknown() } } },
                Secondary = new() { [CC] = Unknown() },
            };

            Assert.Equal(Of(DeviceButtons.Menu), Resolve(s, CC, DeviceSlot.Press, Game));
            Assert.Equal(Of(HoldShortcuts.Record), Resolve(s, CC, DeviceSlot.Hold, Game));
            Assert.Equal(Of(DeviceButtons.Menu), Resolve(s, CC, DeviceSlot.Press, null));
            Assert.Null(DeviceButtons.GameOwn(s, Game, CC, DeviceSlot.Press));
            Assert.Null(DeviceButtons.BaseOwn(s, false, CC, DeviceSlot.Press));
            Assert.Equal(DeviceFunction.None, DeviceButtons.SecondaryOf(s, CC));
            Assert.Equal<DeviceFunction?>(Of(DeviceButtons.Menu), DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, CC, Game, layerHeld: true));
            Assert.Equal(1, DeviceButtons.ChangeCount(s, true, null));
            Assert.Equal(0, DeviceButtons.ChangeCount(s, false, null));
            Assert.Equal(0, DeviceButtons.ChangeCount(s, true, Game));
        }

        [Fact]
        public void AKeyboardValueRoundTripsThroughEveryMap()
        {
            var key = DeviceFunction.Keyboard(CtrlA);
            Assert.True(key.IsKey);
            Assert.False(key.IsNothing);

            var s = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Press, key);
            Assert.Equal(CtrlA, s!.InGames[CC].Press!.Key);
            Assert.Null(s.InGames[CC].Press!.Action);
            s = DeviceButtons.WithGame(s, Game, Lib, DeviceSlot.Hold, key);
            s = DeviceButtons.WithSecondary(s, Lib, key);

            Assert.Equal(key, Resolve(s, CC, DeviceSlot.Press, OtherGame));
            Assert.True(Resolve(s, CC, DeviceSlot.Press, OtherGame).IsKey);
            Assert.Equal(key, Resolve(s, Lib, DeviceSlot.Hold, Game));
            Assert.True(Resolve(s, Lib, DeviceSlot.Hold, Game).IsKey);
            Assert.Equal(key, DeviceButtons.SecondaryOf(s, Lib));
            Assert.True(DeviceButtons.SecondaryOf(s, Lib).IsKey);
            Assert.Equal<DeviceFunction?>(key, DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, CC, Game, layerHeld: false));
        }

        // ------------------------------------------------------------------ press

        [Fact]
        public void APressWithNothingSetRunsItsDefault()
        {
            Assert.Equal<DeviceFunction?>(Of(DeviceButtons.Menu), DeviceButtons.ForPress(null, DeviceButtonFamily.XboxAlly, CC, Game, false));
            Assert.Equal<DeviceFunction?>(Of(DeviceButtons.Menu), DeviceButtons.ForPress(null, DeviceButtonFamily.Ally, CC, null, false));
            Assert.Equal<DeviceFunction?>(Of(DeviceButtons.OpenLibrary), DeviceButtons.ForPress(null, DeviceButtonFamily.LegionGo, Lib, Game, false));
        }

        [Fact]
        public void APressSetToNothingRunsNothing()
        {
            var s = DeviceButtons.WithBase(null, true, Lib, DeviceSlot.Press, DeviceFunction.None);
            Assert.Null(DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, Lib, Game, false));
            Assert.Equal<DeviceFunction?>(Of(DeviceButtons.OpenLibrary), DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, Lib, null, false));
        }

        [Fact]
        public void WhileTheLayerIsHeldASecondaryReplacesThePress()
        {
            var s = DeviceButtons.WithSecondary(null, CC, Of(HoldShortcuts.Screenshot));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.Screenshot), DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, CC, Game, layerHeld: true));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.Screenshot), DeviceButtons.ForPress(s, DeviceButtonFamily.Ally, CC, null, layerHeld: true));
        }

        [Fact]
        public void WhileTheLayerIsHeldAButtonWithoutASecondaryKeepsItsPress()
        {
            var s = DeviceButtons.WithSecondary(null, CC, Of(HoldShortcuts.Screenshot));
            Assert.Equal<DeviceFunction?>(Of(DeviceButtons.OpenLibrary), DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, Lib, Game, layerHeld: true));
        }

        [Fact]
        public void WithoutTheLayerTheSecondaryIsIgnored()
        {
            var s = DeviceButtons.WithSecondary(null, CC, Of(HoldShortcuts.Screenshot));
            Assert.Equal<DeviceFunction?>(Of(DeviceButtons.Menu), DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, CC, Game, layerHeld: false));
        }

        [Fact]
        public void TheLegionGoIgnoresAStoredSecondary()
        {
            var s = DeviceButtons.WithSecondary(null, CC, Of(HoldShortcuts.Screenshot));
            Assert.Equal<DeviceFunction?>(Of(DeviceButtons.Menu), DeviceButtons.ForPress(s, DeviceButtonFamily.LegionGo, CC, Game, layerHeld: true));
        }

        // ------------------------------------------------------------------ hold

        [Fact]
        public void AHoldWithNothingSetRunsItsDefault()
        {
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.QuickMenu), DeviceButtons.ForHold(null, DeviceButtonFamily.XboxAlly, CC, Game));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.QuickMenu), DeviceButtons.ForHold(null, DeviceButtonFamily.XboxAlly, CC, null));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.TaskView), DeviceButtons.ForHold(null, DeviceButtonFamily.XboxAlly, Lib, Game));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.TaskView), DeviceButtons.ForHold(null, DeviceButtonFamily.Ally, Lib, null));
        }

        [Fact]
        public void TheLegionGoHasNoHolds()
        {
            var s = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Hold, Of(HoldShortcuts.Screenshot));
            Assert.Null(DeviceButtons.ForHold(null, DeviceButtonFamily.LegionGo, CC, Game));
            Assert.Null(DeviceButtons.ForHold(null, DeviceButtonFamily.LegionGo, Lib, null));
            Assert.Null(DeviceButtons.ForHold(s, DeviceButtonFamily.LegionGo, CC, Game));
        }

        [Fact]
        public void TheAllyHasNoCommandCenterHoldButKeepsTheLibraryHold()
        {
            // The Ally and Ally X type Ctrl+Alt+Del on that hold themselves.
            Assert.Null(DeviceButtons.ForHold(null, DeviceButtonFamily.Ally, CC, Game));
            Assert.Null(DeviceButtons.ForHold(null, DeviceButtonFamily.Ally, CC, null));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.TaskView), DeviceButtons.ForHold(null, DeviceButtonFamily.Ally, Lib, Game));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.QuickMenu), DeviceButtons.ForHold(null, DeviceButtonFamily.XboxAlly, CC, Game));
        }

        [Fact]
        public void AHoldSetToNothingRunsNothing()
        {
            var s = DeviceButtons.WithBase(null, true, Lib, DeviceSlot.Hold, DeviceFunction.None);
            Assert.Null(DeviceButtons.ForHold(s, DeviceButtonFamily.XboxAlly, Lib, Game));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.TaskView), DeviceButtons.ForHold(s, DeviceButtonFamily.XboxAlly, Lib, null));
        }

        [Fact]
        public void AGamesOwnHoldOverridesTheInGamesMap()
        {
            var s = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Hold, Of(HoldShortcuts.Keyboard));
            s = DeviceButtons.WithGame(s, Game, CC, DeviceSlot.Hold, Of(HoldShortcuts.Screenshot));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.Screenshot), DeviceButtons.ForHold(s, DeviceButtonFamily.XboxAlly, CC, Game));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.Keyboard), DeviceButtons.ForHold(s, DeviceButtonFamily.XboxAlly, CC, OtherGame));
        }

        // ------------------------------------------------------------------ devices

        [Fact]
        public void TheLegionGoButtonsHaveOnlyAPress()
        {
            foreach (var button in DeviceButtons.Buttons)
            {
                Assert.True(DeviceButtons.SlotExists(DeviceButtonFamily.LegionGo, button, DeviceSlot.Press));
                Assert.False(DeviceButtons.SlotExists(DeviceButtonFamily.LegionGo, button, DeviceSlot.Hold));
                Assert.False(DeviceButtons.SlotExists(DeviceButtonFamily.LegionGo, button, DeviceSlot.Secondary));
            }
        }

        [Fact]
        public void TheAllyHasEverySlotButTheCommandCenterHold()
        {
            Assert.True(DeviceButtons.SlotExists(DeviceButtonFamily.Ally, CC, DeviceSlot.Press));
            Assert.False(DeviceButtons.SlotExists(DeviceButtonFamily.Ally, CC, DeviceSlot.Hold));
            Assert.True(DeviceButtons.SlotExists(DeviceButtonFamily.Ally, CC, DeviceSlot.Secondary));
            Assert.True(DeviceButtons.SlotExists(DeviceButtonFamily.Ally, Lib, DeviceSlot.Press));
            Assert.True(DeviceButtons.SlotExists(DeviceButtonFamily.Ally, Lib, DeviceSlot.Hold));
            Assert.True(DeviceButtons.SlotExists(DeviceButtonFamily.Ally, Lib, DeviceSlot.Secondary));
        }

        [Fact]
        public void TheXboxAllyHasEverySlot()
        {
            foreach (var button in DeviceButtons.Buttons)
            {
                Assert.True(DeviceButtons.SlotExists(DeviceButtonFamily.XboxAlly, button, DeviceSlot.Press));
                Assert.True(DeviceButtons.SlotExists(DeviceButtonFamily.XboxAlly, button, DeviceSlot.Hold));
                Assert.True(DeviceButtons.SlotExists(DeviceButtonFamily.XboxAlly, button, DeviceSlot.Secondary));
            }
        }

        [Fact]
        public void NoFamilyMeansNoButtonApplies()
        {
            foreach (var code in new[] { ArmouryCrateCode, LibraryCode, CommandCenterCode })
                Assert.False(DeviceButtons.Applies(code, null, scarlettControl: true, thirdPartyHasButtons: false));
        }

        [Fact]
        public void TheXboxAllyButtonsApplyOnlyWhileScarlettIsInControl()
        {
            Assert.False(DeviceButtons.Applies(LibraryCode, DeviceButtonFamily.XboxAlly, false, false));
            Assert.False(DeviceButtons.Applies(CommandCenterCode, DeviceButtonFamily.XboxAlly, false, false));
            Assert.True(DeviceButtons.Applies(LibraryCode, DeviceButtonFamily.XboxAlly, true, false));
            Assert.True(DeviceButtons.Applies(CommandCenterCode, DeviceButtonFamily.XboxAlly, true, false));
        }

        [Fact]
        public void TheArmouryCrateCodeAppliesWithoutScarlettsControl()
        {
            Assert.True(DeviceButtons.Applies(ArmouryCrateCode, DeviceButtonFamily.Ally, false, false));
            Assert.True(DeviceButtons.Applies(ArmouryCrateCode, DeviceButtonFamily.XboxAlly, false, false));
            Assert.False(DeviceButtons.Applies(CommandCenterCode, DeviceButtonFamily.Ally, false, false));
            Assert.True(DeviceButtons.Applies(CommandCenterCode, DeviceButtonFamily.Ally, true, false));
        }

        [Fact]
        public void AThirdPartyAppInControlKeepsTheLibrarySlotButNotCommandCenter()
        {
            Assert.False(DeviceButtons.Applies(ArmouryCrateCode, DeviceButtonFamily.Ally, true, thirdPartyHasButtons: true));
            Assert.False(DeviceButtons.Applies(LibraryCode, DeviceButtonFamily.XboxAlly, true, thirdPartyHasButtons: true));
            Assert.True(DeviceButtons.Applies(CommandCenterCode, DeviceButtonFamily.XboxAlly, true, thirdPartyHasButtons: true));
            Assert.True(DeviceButtons.Applies(CommandCenterCode, DeviceButtonFamily.Ally, true, thirdPartyHasButtons: true));
        }

        [Fact]
        public void TheLegionGoButtonsApplyOnlyWhileScarlettIsInControl()
        {
            Assert.False(DeviceButtons.Applies(LibraryCode, DeviceButtonFamily.LegionGo, false, false));
            Assert.False(DeviceButtons.Applies(CommandCenterCode, DeviceButtonFamily.LegionGo, false, false));
            Assert.False(DeviceButtons.Applies(ArmouryCrateCode, DeviceButtonFamily.LegionGo, false, false));
            Assert.True(DeviceButtons.Applies(LibraryCode, DeviceButtonFamily.LegionGo, true, false));
            Assert.True(DeviceButtons.Applies(CommandCenterCode, DeviceButtonFamily.LegionGo, true, false));
        }

        [Fact]
        public void AnUnrelatedCodeNeverApplies()
        {
            Assert.False(DeviceButtons.Applies(OtherCode, DeviceButtonFamily.XboxAlly, true, false));
            Assert.False(DeviceButtons.Applies(OtherCode, DeviceButtonFamily.Ally, true, false));
            Assert.False(DeviceButtons.Applies(OtherCode, DeviceButtonFamily.LegionGo, true, false));
        }

        [Fact]
        public void TheFamilyFollowsTheHardware()
        {
            Assert.Equal<DeviceButtonFamily?>(DeviceButtonFamily.XboxAlly, DeviceButtons.FamilyFor(ally: true, hasXboxButton: true, legion: false, livingRoom: false));
            Assert.Equal<DeviceButtonFamily?>(DeviceButtonFamily.Ally, DeviceButtons.FamilyFor(ally: true, hasXboxButton: false, legion: false, livingRoom: false));
            Assert.Equal<DeviceButtonFamily?>(DeviceButtonFamily.LegionGo, DeviceButtons.FamilyFor(ally: false, hasXboxButton: false, legion: true, livingRoom: false));
            Assert.Null(DeviceButtons.FamilyFor(ally: false, hasXboxButton: false, legion: false, livingRoom: false));
        }

        [Fact]
        public void ALivingRoomPcHasNoFamily()
        {
            Assert.Null(DeviceButtons.FamilyFor(ally: true, hasXboxButton: true, legion: false, livingRoom: true));
            Assert.Null(DeviceButtons.FamilyFor(ally: false, hasXboxButton: false, legion: true, livingRoom: true));
        }

        [Fact]
        public void TheXboxAllyNamesArmouryCrateOnTheLeftAndLibraryOnTheRight()
        {
            Assert.Equal("DeviceButtonArmouryCrate", DeviceButtons.NameKey(DeviceButtonFamily.XboxAlly, CC));
            Assert.Equal("DeviceButtonLibrary", DeviceButtons.NameKey(DeviceButtonFamily.XboxAlly, Lib));
            Assert.True(DeviceButtons.IsLeft(DeviceButtonFamily.XboxAlly, CC));
            Assert.False(DeviceButtons.IsLeft(DeviceButtonFamily.XboxAlly, Lib));
        }

        [Fact]
        public void TheAllyNamesCommandCenterOnTheLeftAndArmouryCrateOnTheRight()
        {
            Assert.Equal("DeviceButtonCommandCenter", DeviceButtons.NameKey(DeviceButtonFamily.Ally, CC));
            Assert.Equal("DeviceButtonArmouryCrate", DeviceButtons.NameKey(DeviceButtonFamily.Ally, Lib));
            Assert.True(DeviceButtons.IsLeft(DeviceButtonFamily.Ally, CC));
            Assert.False(DeviceButtons.IsLeft(DeviceButtonFamily.Ally, Lib));
        }

        [Fact]
        public void TheLegionGoNamesLegionLOnTheLeftAndLegionROnTheRight()
        {
            Assert.Equal("DeviceButtonLegionL", DeviceButtons.NameKey(DeviceButtonFamily.LegionGo, Lib));
            Assert.Equal("DeviceButtonLegionR", DeviceButtons.NameKey(DeviceButtonFamily.LegionGo, CC));
            Assert.True(DeviceButtons.IsLeft(DeviceButtonFamily.LegionGo, Lib));
            Assert.False(DeviceButtons.IsLeft(DeviceButtonFamily.LegionGo, CC));
        }

        // ------------------------------------------------------------------ the menu warning

        [Fact]
        public void TheDefaultPressRunsTheMenuActionInBothMaps()
        {
            Assert.True(DeviceButtons.PressOpensMenu(null, Game));
            Assert.True(DeviceButtons.PressOpensMenu(null, null));
        }

        [Fact]
        public void AnExplicitWidgetShortcutOverridesTheMenuOutsideGames()
        {
            var settings = DeviceButtons.WithBase(null, false, CC, DeviceSlot.Press, Of(DeviceButtons.Widget));
            Assert.Equal<DeviceFunction?>(Of(DeviceButtons.Widget),
                DeviceButtons.ForPress(settings, DeviceButtonFamily.XboxAlly, CC, null, false));
            Assert.True(DeviceButtons.PressOpensMenu(settings, Game));
        }

        [Fact]
        public void ThePressNoLongerOpensTheMenuOnceTheInGamesPressChanges()
        {
            var s = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot));
            Assert.False(DeviceButtons.PressOpensMenu(s, Game));
            s = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Press, DeviceFunction.Keyboard(CtrlA));
            Assert.False(DeviceButtons.PressOpensMenu(s, Game));
        }

        [Fact]
        public void AGameWhosePressIsTheMenuStillOpensIt()
        {
            var s = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot));
            s = DeviceButtons.WithGame(s, Game, CC, DeviceSlot.Press, Of(DeviceButtons.Menu));
            Assert.True(DeviceButtons.PressOpensMenu(s, Game));
            Assert.False(DeviceButtons.PressOpensMenu(s, OtherGame));
        }

        // ------------------------------------------------------------------ changing

        [Fact]
        public void ABaseValueEqualToTheDefaultIsNotStored()
        {
            Assert.Null(DeviceButtons.WithBase(null, true, CC, DeviceSlot.Press, Of(DeviceButtons.Menu)));
            Assert.Null(DeviceButtons.WithBase(null, false, CC, DeviceSlot.Press, Of(DeviceButtons.Menu)));
            Assert.Null(DeviceButtons.WithBase(null, true, Lib, DeviceSlot.Hold, Of(HoldShortcuts.TaskView)));

            var s = DeviceButtons.WithBase(null, true, Lib, DeviceSlot.Hold, Of(HoldShortcuts.Record));
            s = DeviceButtons.WithBase(s, true, CC, DeviceSlot.Press, Of(DeviceButtons.Menu));
            Assert.NotNull(s);
            Assert.False(s!.InGames.ContainsKey(CC));
            Assert.Equal(1, DeviceButtons.ChangeCount(s, true, null));
        }

        [Fact]
        public void ANullBaseValueReturnsToTheDefault()
        {
            var s = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot));
            Assert.Null(DeviceButtons.WithBase(s, true, CC, DeviceSlot.Press, null));

            s = DeviceButtons.WithBase(s, true, Lib, DeviceSlot.Hold, Of(HoldShortcuts.Record));
            s = DeviceButtons.WithBase(s, true, CC, DeviceSlot.Press, null);
            Assert.Equal(Of(DeviceButtons.Menu), Resolve(s, CC, DeviceSlot.Press, Game));
            Assert.Null(DeviceButtons.BaseOwn(s, true, CC, DeviceSlot.Press));
        }

        [Fact]
        public void AGameValueEqualToTheInGamesMapsIsKeptThroughALaterChange()
        {
            var s = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot));
            s = DeviceButtons.WithGame(s, Game, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot));
            Assert.True(DeviceButtons.HasGameMap(s, Game));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.Screenshot), DeviceButtons.GameOwn(s, Game, CC, DeviceSlot.Press));

            s = DeviceButtons.WithBase(s, true, CC, DeviceSlot.Press, Of(HoldShortcuts.Record));
            Assert.Equal(Of(HoldShortcuts.Screenshot), Resolve(s, CC, DeviceSlot.Press, Game));
            Assert.Equal(Of(HoldShortcuts.Record), Resolve(s, CC, DeviceSlot.Press, OtherGame));
        }

        [Fact]
        public void ANullGameValueInheritsAgainAndDropsTheEmptyGame()
        {
            var s = DeviceButtons.WithGame(null, Game, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot));
            Assert.Null(DeviceButtons.WithGame(s, Game, CC, DeviceSlot.Press, null));

            s = DeviceButtons.WithBase(null, true, Lib, DeviceSlot.Hold, Of(HoldShortcuts.Record));
            s = DeviceButtons.WithGame(s, Game, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot));
            s = DeviceButtons.WithGame(s, Game, CC, DeviceSlot.Press, null);
            Assert.NotNull(s);
            Assert.False(s!.Games.ContainsKey(Game));
            Assert.False(DeviceButtons.HasGameMap(s, Game));
            Assert.Equal(Of(DeviceButtons.Menu), Resolve(s, CC, DeviceSlot.Press, Game));
        }

        [Fact]
        public void ASecondaryOfNothingOrNullIsRemoved()
        {
            var s = DeviceButtons.WithSecondary(null, CC, Of(HoldShortcuts.Screenshot));
            Assert.NotNull(s);
            Assert.Null(DeviceButtons.WithSecondary(s, CC, DeviceFunction.None));
            Assert.Null(DeviceButtons.WithSecondary(s, CC, null));
            Assert.Null(DeviceButtons.WithSecondary(null, Lib, DeviceFunction.None));
        }

        [Fact]
        public void WithoutBaseClearsOnlyThatMap()
        {
            var s = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot));
            s = DeviceButtons.WithBase(s, false, CC, DeviceSlot.Press, Of(HoldShortcuts.Record));

            var cleared = DeviceButtons.WithoutBase(s, true);
            Assert.Equal(Of(DeviceButtons.Menu), Resolve(cleared, CC, DeviceSlot.Press, Game));
            Assert.Equal(Of(HoldShortcuts.Record), Resolve(cleared, CC, DeviceSlot.Press, null));
            Assert.Null(DeviceButtons.WithoutBase(cleared, false));
        }

        [Fact]
        public void WithoutGameRemovesOnlyThatGamesMap()
        {
            var s = DeviceButtons.WithGame(null, Game, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot));
            s = DeviceButtons.WithGame(s, OtherGame, Lib, DeviceSlot.Hold, Of(HoldShortcuts.Record));

            var removed = DeviceButtons.WithoutGame(s, Game);
            Assert.False(DeviceButtons.HasGameMap(removed, Game));
            Assert.True(DeviceButtons.HasGameMap(removed, OtherGame));
            Assert.Equal(Of(DeviceButtons.Menu), Resolve(removed, CC, DeviceSlot.Press, Game));
            Assert.Null(DeviceButtons.WithoutGame(removed, OtherGame));
        }

        [Fact]
        public void ChangeCountCountsTheSlotsAMapSets()
        {
            Assert.Equal(0, DeviceButtons.ChangeCount(null, true, null));

            var s = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot));
            s = DeviceButtons.WithBase(s, true, CC, DeviceSlot.Hold, Of(HoldShortcuts.Record));
            s = DeviceButtons.WithBase(s, true, Lib, DeviceSlot.Press, DeviceFunction.None);
            s = DeviceButtons.WithGame(s, Game, CC, DeviceSlot.Press, Of(DeviceButtons.Menu));
            s = DeviceButtons.WithGame(s, Game, Lib, DeviceSlot.Hold, DeviceFunction.Keyboard(CtrlA));

            Assert.Equal(3, DeviceButtons.ChangeCount(s, true, null));
            Assert.Equal(0, DeviceButtons.ChangeCount(s, false, null));
            Assert.Equal(2, DeviceButtons.ChangeCount(s, false, Game));
            Assert.Equal(0, DeviceButtons.ChangeCount(s, true, OtherGame));
        }

        [Fact]
        public void HasGameMapIsTrueOnlyForAGameWithItsOwnSetting()
        {
            Assert.False(DeviceButtons.HasGameMap(null, Game));
            var s = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot));
            Assert.False(DeviceButtons.HasGameMap(s, Game));
            s = DeviceButtons.WithGame(s, Game, CC, DeviceSlot.Hold, Of(HoldShortcuts.Record));
            Assert.True(DeviceButtons.HasGameMap(s, Game));
            Assert.False(DeviceButtons.HasGameMap(s, OtherGame));
        }

        // ------------------------------------------------------------------ immutability

        [Fact]
        public void WithBaseLeavesTheSettingsPassedInUnchanged()
        {
            var original = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot))!;

            var next = DeviceButtons.WithBase(original, true, CC, DeviceSlot.Press, Of(HoldShortcuts.Record));
            Assert.NotSame(original, next);
            Assert.Equal(HoldShortcuts.Screenshot, original.InGames[CC].Press!.Action);

            // Changing another slot still copies the untouched entries rather than sharing them.
            next = DeviceButtons.WithBase(original, true, Lib, DeviceSlot.Hold, Of(HoldShortcuts.Record));
            Assert.NotSame(original, next);
            Assert.NotSame(original.InGames[CC], next!.InGames[CC]);
            Assert.NotSame(original.InGames[CC].Press, next.InGames[CC].Press);
            Assert.False(original.InGames.ContainsKey(Lib));

            Assert.Null(DeviceButtons.WithBase(original, true, CC, DeviceSlot.Press, null));
            Assert.Equal(HoldShortcuts.Screenshot, original.InGames[CC].Press!.Action);
        }

        [Fact]
        public void WithGameLeavesTheSettingsPassedInUnchanged()
        {
            var original = DeviceButtons.WithGame(null, Game, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot))!;

            var next = DeviceButtons.WithGame(original, Game, CC, DeviceSlot.Press, Of(HoldShortcuts.Record));
            Assert.NotSame(original, next);
            Assert.NotSame(original.Games[Game], next!.Games[Game]);
            Assert.Equal(HoldShortcuts.Screenshot, original.Games[Game][CC].Press!.Action);

            next = DeviceButtons.WithGame(original, OtherGame, CC, DeviceSlot.Press, Of(HoldShortcuts.Record));
            Assert.NotSame(original, next);
            Assert.False(original.Games.ContainsKey(OtherGame));

            Assert.Null(DeviceButtons.WithGame(original, Game, CC, DeviceSlot.Press, null));
            Assert.True(original.Games.ContainsKey(Game));
        }

        [Fact]
        public void WithSecondaryLeavesTheSettingsPassedInUnchanged()
        {
            var original = DeviceButtons.WithSecondary(null, CC, Of(HoldShortcuts.Screenshot))!;

            var next = DeviceButtons.WithSecondary(original, CC, Of(HoldShortcuts.Record));
            Assert.NotSame(original, next);
            Assert.NotSame(original.Secondary[CC], next!.Secondary[CC]);
            Assert.Equal(HoldShortcuts.Screenshot, original.Secondary[CC].Action);

            next = DeviceButtons.WithSecondary(original, Lib, DeviceFunction.Keyboard(CtrlA));
            Assert.NotSame(original, next);
            Assert.False(original.Secondary.ContainsKey(Lib));

            Assert.Null(DeviceButtons.WithSecondary(original, CC, null));
            Assert.True(original.Secondary.ContainsKey(CC));
        }

        [Fact]
        public void WithoutBaseAndWithoutGameLeaveTheSettingsPassedInUnchanged()
        {
            var original = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Press, Of(HoldShortcuts.Screenshot));
            original = DeviceButtons.WithGame(original, Game, Lib, DeviceSlot.Hold, Of(HoldShortcuts.Record))!;

            var next = DeviceButtons.WithoutBase(original, true);
            Assert.NotSame(original, next);
            Assert.True(original.InGames.ContainsKey(CC));

            next = DeviceButtons.WithoutGame(original, Game);
            Assert.NotSame(original, next);
            Assert.True(original.Games.ContainsKey(Game));
        }

        // ------------------------------------------------------------------ migrating

        [Fact]
        public void MigratingNothingGivesNothing()
        {
            Assert.Null(DeviceButtons.Migrate(null, null, null));
            Assert.Null(DeviceButtons.Migrate(new Dictionary<string, string>(), new Dictionary<string, string>(), null));
        }

        [Fact]
        public void AnOldHoldLandsInBothBaseMaps()
        {
            var s = DeviceButtons.Migrate(null, Saved((Lib, HoldShortcuts.Screenshot)), null);
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.Screenshot), DeviceButtons.BaseOwn(s, true, Lib, DeviceSlot.Hold));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.Screenshot), DeviceButtons.BaseOwn(s, false, Lib, DeviceSlot.Hold));
            Assert.Null(DeviceButtons.BaseOwn(s, true, Lib, DeviceSlot.Press));
            Assert.Null(DeviceButtons.BaseOwn(s, true, CC, DeviceSlot.Hold));
        }

        [Fact]
        public void AnOldPressLandsInBothBaseMaps()
        {
            var s = DeviceButtons.Migrate(Saved((CC, HoldShortcuts.GameBar)), null, null);
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.GameBar), DeviceButtons.BaseOwn(s, true, CC, DeviceSlot.Press));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.GameBar), DeviceButtons.BaseOwn(s, false, CC, DeviceSlot.Press));
            Assert.False(DeviceButtons.PressOpensMenu(s, Game));
        }

        [Fact]
        public void AnOldPressOfNothingLandsInBothBaseMaps()
        {
            var s = DeviceButtons.Migrate(Saved((CC, HoldShortcuts.Nothing)), null, null);
            Assert.Equal<DeviceFunction?>(DeviceFunction.None, DeviceButtons.BaseOwn(s, true, CC, DeviceSlot.Press));
            Assert.Equal<DeviceFunction?>(DeviceFunction.None, DeviceButtons.BaseOwn(s, false, CC, DeviceSlot.Press));
            Assert.Null(DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, CC, Game, false));
            Assert.Null(DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, CC, null, false));
        }

        [Fact]
        public void AnOldDefaultPressWritesNothingAndKeepsTheContextDefaults()
        {
            var s = DeviceButtons.Migrate(Saved((CC, "default"), (Lib, "default")), null, null);
            Assert.Null(s);
            Assert.Equal(Of(DeviceButtons.Menu), Resolve(s, CC, DeviceSlot.Press, Game));
            Assert.Equal(Of(DeviceButtons.Menu), Resolve(s, CC, DeviceSlot.Press, null));
            Assert.Equal(Of(DeviceButtons.OpenLibrary), Resolve(s, Lib, DeviceSlot.Press, Game));
        }

        [Fact]
        public void AnUnknownOldValueWritesNothing()
        {
            Assert.Null(DeviceButtons.Migrate(Saved((CC, "teleport")), Saved((Lib, "teleport")), null));
        }

        [Fact]
        public void AnOldHoldEqualToTheDefaultWritesNothing()
        {
            Assert.Null(DeviceButtons.Migrate(null, Saved((CC, HoldShortcuts.QuickMenu), (Lib, HoldShortcuts.TaskView)), null));
        }

        [Fact]
        public void AnExistingMapValueIsNotOverwritten()
        {
            var existing = DeviceButtons.WithBase(null, true, Lib, DeviceSlot.Hold, Of(HoldShortcuts.Record));
            var s = DeviceButtons.Migrate(null, Saved((Lib, HoldShortcuts.Screenshot)), existing);

            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.Record), DeviceButtons.BaseOwn(s, true, Lib, DeviceSlot.Hold));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.Screenshot), DeviceButtons.BaseOwn(s, false, Lib, DeviceSlot.Hold));
            Assert.Null(DeviceButtons.BaseOwn(existing, false, Lib, DeviceSlot.Hold));
        }

        [Fact]
        public void BothPressesAndHoldsMigrateAtOnce()
        {
            var s = DeviceButtons.Migrate(
                Saved((CC, HoldShortcuts.Screenshot), (Lib, HoldShortcuts.Nothing)),
                Saved((CC, HoldShortcuts.Keyboard), (Lib, HoldShortcuts.TaskManager)),
                null);

            foreach (bool inGames in new[] { true, false })
            {
                Assert.Equal(Of(HoldShortcuts.Screenshot), DeviceButtons.BaseValue(s, inGames, CC, DeviceSlot.Press));
                Assert.Equal(DeviceFunction.None, DeviceButtons.BaseValue(s, inGames, Lib, DeviceSlot.Press));
                Assert.Equal(Of(HoldShortcuts.Keyboard), DeviceButtons.BaseValue(s, inGames, CC, DeviceSlot.Hold));
                Assert.Equal(Of(HoldShortcuts.TaskManager), DeviceButtons.BaseValue(s, inGames, Lib, DeviceSlot.Hold));
                Assert.Equal(4, DeviceButtons.ChangeCount(s, inGames, null));
            }
        }

        [Fact]
        public void MigratedSettingsResolveTheSameInEveryContext()
        {
            var s = DeviceButtons.Migrate(
                Saved((CC, HoldShortcuts.Record), (Lib, HoldShortcuts.GameBar)),
                Saved((CC, HoldShortcuts.Screenshot), (Lib, HoldShortcuts.Nothing)),
                null);

            foreach (var button in DeviceButtons.Buttons)
                foreach (var slot in new[] { DeviceSlot.Press, DeviceSlot.Hold })
                {
                    var inGames = Resolve(s, button, slot, Game);
                    Assert.Equal(inGames, Resolve(s, button, slot, null));
                    Assert.Equal(inGames, Resolve(s, button, slot, OtherGame));
                }
            Assert.False(DeviceButtons.HasGameMap(s, Game));
        }

        // ── Setup and update screens (one hold per button, everywhere) ──

        [Fact]
        public void TheSetupScreenReadsItsHoldsFromTheInGamesMap()
        {
            Assert.Null(DeviceButtons.SetupHolds(null));

            var s = DeviceButtons.WithBase(null, true, Lib, DeviceSlot.Hold, Of(HoldShortcuts.Screenshot));
            s = DeviceButtons.WithBase(s, false, CC, DeviceSlot.Hold, Of(HoldShortcuts.Record)); // outside games only: not what the screen shows
            var holds = DeviceButtons.SetupHolds(s);

            Assert.NotNull(holds);
            Assert.Equal(HoldShortcuts.Screenshot, HoldShortcuts.ActionFor(Lib, holds));
            Assert.Equal(HoldShortcuts.QuickMenu, HoldShortcuts.ActionFor(CC, holds));
        }

        [Fact]
        public void AHoldTheSetupScreenCannotShowReadsAsTheDefault()
        {
            var s = DeviceButtons.WithBase(null, true, Lib, DeviceSlot.Hold, DeviceFunction.Keyboard(CtrlA));
            s = DeviceButtons.WithBase(s, true, CC, DeviceSlot.Hold, Of(DeviceButtons.Widget));

            Assert.Null(DeviceButtons.SetupHolds(s));
        }

        [Fact]
        public void AHoldChangedOnTheSetupScreenGoesIntoBothBaseMaps()
        {
            var before = DeviceButtons.SetupHolds(null);
            var after = HoldShortcuts.With(before, Lib, HoldShortcuts.Keyboard);
            var s = DeviceButtons.WithSetupHolds(null, before, after);

            Assert.Equal(Of(HoldShortcuts.Keyboard), Resolve(s, Lib, DeviceSlot.Hold, Game));
            Assert.Equal(Of(HoldShortcuts.Keyboard), Resolve(s, Lib, DeviceSlot.Hold, null));
            Assert.Equal(Of(HoldShortcuts.QuickMenu), Resolve(s, CC, DeviceSlot.Hold, Game));
        }

        [Fact]
        public void AHoldLeftAloneOnTheSetupScreenKeepsWhatTheMapsSay()
        {
            // A key in games, something else outside, a game of its own: none of it is the screen's to change.
            var s = DeviceButtons.WithBase(null, true, Lib, DeviceSlot.Hold, DeviceFunction.Keyboard(CtrlA));
            s = DeviceButtons.WithBase(s, false, Lib, DeviceSlot.Hold, Of(HoldShortcuts.Record));
            s = DeviceButtons.WithGame(s, Game, CC, DeviceSlot.Hold, Of(HoldShortcuts.Screenshot));
            var before = DeviceButtons.SetupHolds(s);
            var after = HoldShortcuts.With(before, CC, HoldShortcuts.TaskManager);
            var next = DeviceButtons.WithSetupHolds(s, before, after);

            Assert.Equal(DeviceFunction.Keyboard(CtrlA), Resolve(next, Lib, DeviceSlot.Hold, OtherGame));
            Assert.Equal(Of(HoldShortcuts.Record), Resolve(next, Lib, DeviceSlot.Hold, null));
            Assert.Equal(Of(HoldShortcuts.TaskManager), Resolve(next, CC, DeviceSlot.Hold, OtherGame));
            Assert.Equal(Of(HoldShortcuts.TaskManager), Resolve(next, CC, DeviceSlot.Hold, null));
            Assert.Equal(Of(HoldShortcuts.Screenshot), Resolve(next, CC, DeviceSlot.Hold, Game)); // the game's own stays
        }

        [Fact]
        public void TheSetupScreenWithNothingChangedChangesNothing()
        {
            var s = DeviceButtons.WithBase(null, true, Lib, DeviceSlot.Hold, Of(HoldShortcuts.Screenshot));
            var holds = DeviceButtons.SetupHolds(s);

            Assert.Same(s, DeviceButtons.WithSetupHolds(s, holds, holds));
            Assert.Null(DeviceButtons.WithSetupHolds(null, null, null));
        }

        // ── The Xbox Allys' Xbox button ──

        private const string Xbox = DeviceButtons.Xbox;
        private static DeviceFunction Windows => DeviceFunction.LeftToWindows;

        [Fact]
        public void TheXboxButtonIsLeftToWindowsByDefault()
        {
            Assert.Equal(Windows, DeviceButtons.Default(Xbox, DeviceSlot.Press));
            Assert.Equal(Windows, DeviceButtons.Default(Xbox, DeviceSlot.Hold));
            Assert.Equal(DeviceFunction.None, DeviceButtons.Default(Xbox, DeviceSlot.Secondary));
            Assert.Equal(Windows, Resolve(null, Xbox, DeviceSlot.Press, Game));
            Assert.Equal(Windows, Resolve(null, Xbox, DeviceSlot.Hold, null));
        }

        [Fact]
        public void WhileTheXboxButtonIsNotFreeItsWindowsRunsNothing()
        {
            Assert.Null(DeviceButtons.ForPress(null, DeviceButtonFamily.XboxAlly, Xbox, Game, false));
            Assert.Null(DeviceButtons.ForHold(null, DeviceButtonFamily.XboxAlly, Xbox, null));
            Assert.Null(DeviceButtons.ForPress(null, DeviceButtonFamily.XboxAlly, Xbox, Game, false, quickAccess: true));
        }

        [Fact]
        public void WhileTheXboxButtonIsFreeItsWindowsDoesWhatWindowsWould()
        {
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.GameBar),
                DeviceButtons.ForPress(null, DeviceButtonFamily.XboxAlly, Xbox, Game, false, quickAccess: false, systemButtonFree: true));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.TaskView),
                DeviceButtons.ForHold(null, DeviceButtonFamily.XboxAlly, Xbox, null, quickAccess: false, systemButtonFree: true));
            // With Quick access in place of Game Bar the press opens Quick access; the hold stays Task View.
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.QuickMenu),
                DeviceButtons.ForPress(null, DeviceButtonFamily.XboxAlly, Xbox, null, false, quickAccess: true, systemButtonFree: true));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.TaskView),
                DeviceButtons.ForHold(null, DeviceButtonFamily.XboxAlly, Xbox, Game, quickAccess: true, systemButtonFree: true));
        }

        [Fact]
        public void OnlyTheXboxButtonOffersWindows()
        {
            Assert.True(DeviceButtons.IsChoice(Xbox, DeviceButtons.Windows));
            Assert.False(DeviceButtons.IsChoice(CC, DeviceButtons.Windows));
            Assert.False(DeviceButtons.IsChoice(Lib, DeviceButtons.Windows));
            Assert.False(DeviceButtons.IsKnownAction(DeviceButtons.Windows));
            // The Xbox button has every other choice too.
            Assert.True(DeviceButtons.IsChoice(Xbox, DeviceButtons.Widget));
            Assert.True(DeviceButtons.IsChoice(Xbox, HoldShortcuts.TaskView));
            Assert.True(DeviceButtons.IsChoice(Xbox, DeviceButtons.Nothing));
        }

        [Fact]
        public void ASavedWindowsOnAnotherButtonReadsAsTheDefault()
        {
            var s = new DeviceButtonSettings
            {
                InGames = new()
                {
                    [CC] = new DeviceButtonSlots { Press = new DeviceButtonFunction { Action = DeviceButtons.Windows } },
                    [Xbox] = new DeviceButtonSlots { Press = new DeviceButtonFunction { Action = DeviceButtons.Windows } },
                },
            };
            Assert.Equal(Of(DeviceButtons.Menu), Resolve(s, CC, DeviceSlot.Press, Game));
            Assert.Equal(Windows, Resolve(s, Xbox, DeviceSlot.Press, Game));
            Assert.Equal(1, DeviceButtons.ChangeCount(s, true, null));
        }

        [Fact]
        public void TheXboxButtonIsOnTheXboxAllyOnlyWithAPressAndAHold()
        {
            Assert.True(DeviceButtons.SlotExists(DeviceButtonFamily.XboxAlly, Xbox, DeviceSlot.Press));
            Assert.True(DeviceButtons.SlotExists(DeviceButtonFamily.XboxAlly, Xbox, DeviceSlot.Hold));
            Assert.False(DeviceButtons.SlotExists(DeviceButtonFamily.XboxAlly, Xbox, DeviceSlot.Secondary));
            foreach (var family in new[] { DeviceButtonFamily.Ally, DeviceButtonFamily.LegionGo })
            {
                foreach (var slot in new[] { DeviceSlot.Press, DeviceSlot.Hold, DeviceSlot.Secondary })
                    Assert.False(DeviceButtons.SlotExists(family, Xbox, slot));
                Assert.DoesNotContain(Xbox, DeviceButtons.ButtonsOn(family));
            }
            // The Xbox button is listed only while it is free (a driver keeps it from Windows' shell).
            Assert.Equal<string>(new[] { CC, Lib }, DeviceButtons.ButtonsOn(DeviceButtonFamily.XboxAlly));
            Assert.Equal<string>(new[] { CC, Lib }, DeviceButtons.ButtonsOn(DeviceButtonFamily.XboxAlly, systemButtonFree: false));
            Assert.Equal<string>(new[] { Xbox, CC, Lib }, DeviceButtons.ButtonsOn(DeviceButtonFamily.XboxAlly, systemButtonFree: true));
            Assert.Equal<string>(new[] { CC, Lib }, DeviceButtons.ButtonsOn(DeviceButtonFamily.Ally, systemButtonFree: true));
            Assert.DoesNotContain(Xbox, DeviceButtons.Buttons);
        }

        [Fact]
        public void TheXboxButtonIsNamedAndOnTheLeftAndNeedsNoScarlettControl()
        {
            Assert.Equal("DeviceButtonXbox", DeviceButtons.NameKey(DeviceButtonFamily.XboxAlly, Xbox));
            Assert.True(DeviceButtons.IsLeft(DeviceButtonFamily.XboxAlly, Xbox));
            Assert.False(DeviceButtons.NeedsScarlettControl(DeviceButtonFamily.XboxAlly, Xbox));
        }

        [Fact]
        public void TheXboxButtonsPressFollowsTheMapInFront()
        {
            var s = DeviceButtons.WithBase(null, true, Xbox, DeviceSlot.Press, Of(DeviceButtons.Widget));

            Assert.Equal<DeviceFunction?>(Of(DeviceButtons.Widget), DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, Xbox, Game, false));
            Assert.Null(DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, Xbox, null, false));
            // The secondary layer never touches it.
            Assert.Equal<DeviceFunction?>(Of(DeviceButtons.Widget), DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, Xbox, Game, true));
        }

        [Fact]
        public void AGameCanGiveTheXboxButtonBackToWindows()
        {
            var s = DeviceButtons.WithBase(null, true, Xbox, DeviceSlot.Press, Of(DeviceButtons.Menu));
            s = DeviceButtons.WithGame(s, Game, Xbox, DeviceSlot.Press, Windows);

            Assert.Equal(Windows, Resolve(s, Xbox, DeviceSlot.Press, Game));
            Assert.Equal(Of(DeviceButtons.Menu), Resolve(s, Xbox, DeviceSlot.Press, OtherGame));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.GameBar),
                DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, Xbox, Game, false, systemButtonFree: true));
            Assert.Equal(1, DeviceButtons.ChangeCount(s, true, Game));
        }

        [Fact]
        public void NothingOnTheXboxButtonsPressRunsNothing()
        {
            var s = DeviceButtons.WithBase(null, false, Xbox, DeviceSlot.Press, DeviceFunction.None);

            Assert.Null(DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, Xbox, null, false));
            Assert.Null(DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, Xbox, null, false, quickAccess: true, systemButtonFree: true));
        }

        [Fact]
        public void AnXboxButtonHoldRunsWhateverThePress()
        {
            var s = DeviceButtons.WithBase(null, false, Xbox, DeviceSlot.Hold, Of(HoldShortcuts.Screenshot));

            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.Screenshot), DeviceButtons.ForHold(s, DeviceButtonFamily.XboxAlly, Xbox, null));
            Assert.Null(DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, Xbox, null, false));
        }

        [Fact]
        public void WindowsInABaseMapIsTheDefaultAndNotKept()
        {
            var s = DeviceButtons.WithBase(null, true, Xbox, DeviceSlot.Press, Of(DeviceButtons.Widget));
            Assert.Null(DeviceButtons.WithBase(s, true, Xbox, DeviceSlot.Press, Windows));
        }

        [Fact]
        public void TheOldSettingsAndTheSetupScreensIgnoreTheXboxButton()
        {
            Assert.Null(DeviceButtons.Migrate(Saved((Xbox, HoldShortcuts.Screenshot)), Saved((Xbox, HoldShortcuts.Record)), null));

            var s = DeviceButtons.WithBase(null, true, Xbox, DeviceSlot.Hold, Of(HoldShortcuts.Screenshot));
            Assert.Null(DeviceButtons.SetupHolds(s));
            Assert.Same(s, DeviceButtons.WithSetupHolds(s, null, Saved((Xbox, HoldShortcuts.Record))));
        }

        // ── Quick access instead of Game Bar ──

        [Fact]
        public void QuickAccessStandsInForWhatOpensGameBar()
        {
            Assert.Equal(HoldShortcuts.QuickMenu, DeviceButtons.EffectiveAction(HoldShortcuts.GameBar, quickAccess: true));
            Assert.Equal(HoldShortcuts.QuickMenu, DeviceButtons.EffectiveAction(DeviceButtons.Widget, quickAccess: true));
            Assert.Equal(HoldShortcuts.QuickMenu, DeviceButtons.EffectiveAction(HoldShortcuts.QuickMenu, quickAccess: true));
            // Everything else is itself, and with the setting off nothing changes.
            foreach (var action in new[] { DeviceButtons.Menu, DeviceButtons.OpenLibrary, HoldShortcuts.TaskView, HoldShortcuts.Screenshot, DeviceButtons.Nothing })
                Assert.Equal(action, DeviceButtons.EffectiveAction(action, quickAccess: true));
            Assert.Equal(HoldShortcuts.GameBar, DeviceButtons.EffectiveAction(HoldShortcuts.GameBar, quickAccess: false));
            Assert.Equal(DeviceButtons.Widget, DeviceButtons.EffectiveAction(DeviceButtons.Widget, quickAccess: false));
        }

        [Fact]
        public void EffectiveLeavesKeysAndNothingAlone()
        {
            var key = DeviceFunction.Keyboard(CtrlA);
            Assert.Equal(key, DeviceButtons.Effective(key, DeviceSlot.Press, true, true));
            Assert.Equal(DeviceFunction.None, DeviceButtons.Effective(DeviceFunction.None, DeviceSlot.Press, true, true));
            // Windows stays Windows while the button isn't free: Windows keeps it.
            Assert.Equal(Windows, DeviceButtons.Effective(Windows, DeviceSlot.Press, true, false));
            Assert.Equal(Windows, DeviceButtons.Effective(Windows, DeviceSlot.Hold, false, false));
        }

        [Fact]
        public void TheSettingRunsQuickAccessWithoutRewritingTheMaps()
        {
            var s = DeviceButtons.WithBase(null, true, CC, DeviceSlot.Hold, Of(HoldShortcuts.GameBar));
            s = DeviceButtons.WithBase(s, true, Lib, DeviceSlot.Press, Of(DeviceButtons.Widget));
            var before = DeviceButtons.ChangeCount(s, true, null);

            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.QuickMenu), DeviceButtons.ForHold(s, DeviceButtonFamily.XboxAlly, CC, Game, quickAccess: true));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.QuickMenu), DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, Lib, Game, false, quickAccess: true));
            // Off again: as saved.
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.GameBar), DeviceButtons.ForHold(s, DeviceButtonFamily.XboxAlly, CC, Game));
            Assert.Equal<DeviceFunction?>(Of(DeviceButtons.Widget), DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, Lib, Game, false));
            Assert.Equal(Of(HoldShortcuts.GameBar), Resolve(s, CC, DeviceSlot.Hold, Game));
            Assert.Equal(before, DeviceButtons.ChangeCount(s, true, null));
            // Other actions stay as they are.
            Assert.Equal<DeviceFunction?>(Of(DeviceButtons.Menu), DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, CC, Game, false, quickAccess: true));
        }

        [Fact]
        public void ASecondaryThatOpensGameBarOpensQuickAccess()
        {
            var s = DeviceButtons.WithSecondary(null, CC, Of(HoldShortcuts.GameBar));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.QuickMenu), DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, CC, Game, true, quickAccess: true));
            Assert.Equal<DeviceFunction?>(Of(HoldShortcuts.GameBar), DeviceButtons.ForPress(s, DeviceButtonFamily.XboxAlly, CC, Game, true));
        }

        [Fact]
        public void TheXboxButtonsWindowsIsShownAsQuickAccessOnlyWhereItOpensIt()
        {
            Assert.Equal(Of(HoldShortcuts.QuickMenu), DeviceButtons.Displayed(Windows, DeviceSlot.Press, quickAccess: true, systemButtonFree: true));
            Assert.Equal(Windows, DeviceButtons.Displayed(Windows, DeviceSlot.Press, quickAccess: false, systemButtonFree: true));
            Assert.Equal(Windows, DeviceButtons.Displayed(Windows, DeviceSlot.Hold, quickAccess: true, systemButtonFree: true));
            Assert.Equal(Windows, DeviceButtons.Displayed(Windows, DeviceSlot.Press, quickAccess: true, systemButtonFree: false));
            Assert.Equal(Of(HoldShortcuts.QuickMenu), DeviceButtons.Displayed(Of(DeviceButtons.Widget), DeviceSlot.Press, true, false));
            Assert.Equal(Of(HoldShortcuts.GameBar), DeviceButtons.Displayed(Of(HoldShortcuts.GameBar), DeviceSlot.Hold, false, true));
        }

        [Fact]
        public void ThePickersDropGameBarAndTheWidgetWhileQuickAccessReplacesThem()
        {
            var on = DeviceButtons.ChoicesFor(CC, DeviceSlot.Press, quickAccess: true, systemButtonFree: true);
            Assert.False(on.Windows);
            Assert.DoesNotContain(DeviceButtons.Widget, on.ScarlettActions);
            Assert.DoesNotContain(HoldShortcuts.GameBar, on.WindowsActions);
            Assert.Contains(HoldShortcuts.QuickMenu, on.WindowsActions);
            Assert.Contains(DeviceButtons.Menu, on.ScarlettActions);

            var off = DeviceButtons.ChoicesFor(CC, DeviceSlot.Press, quickAccess: false, systemButtonFree: true);
            Assert.Equal<string>(DeviceButtons.ScarlettActions, off.ScarlettActions);
            Assert.Equal<string>(DeviceButtons.WindowsActions, off.WindowsActions);

            Assert.Equal<string>(DeviceButtons.WindowsActions, DeviceButtons.WindowsActionChoices(false));
            Assert.DoesNotContain(HoldShortcuts.GameBar, DeviceButtons.WindowsActionChoices(true));
        }

        [Fact]
        public void TheXboxButtonOffersWindowsExceptWherePressingItOpensQuickAccess()
        {
            Assert.True(DeviceButtons.ChoicesFor(Xbox, DeviceSlot.Press, quickAccess: false, systemButtonFree: true).Windows);
            Assert.True(DeviceButtons.ChoicesFor(Xbox, DeviceSlot.Hold, quickAccess: true, systemButtonFree: true).Windows);
            Assert.False(DeviceButtons.ChoicesFor(Xbox, DeviceSlot.Press, quickAccess: true, systemButtonFree: true).Windows);
            Assert.False(DeviceButtons.ChoicesFor(CC, DeviceSlot.Hold, quickAccess: false, systemButtonFree: true).Windows);
        }
    }
}
