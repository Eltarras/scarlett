using Scarlett.Services;
using System.Collections.Generic;
using Xunit;

namespace Scarlett.Tests
{
    public class HoldShortcutsTests
    {
        private const byte ArmouryCrate = 56, Library = 147, CommandCenter = 166;

        private static Dictionary<string, string> Saved(string slot, string action) => new() { [slot] = action };

        [Fact]
        public void NothingSavedMeansTaskViewForLibraryAndTheQuickMenuForCommandCenter()
        {
            Assert.Equal("taskview", HoldShortcuts.ActionForButton(Library, null));
            Assert.Equal("taskview", HoldShortcuts.ActionForButton(ArmouryCrate, null));
            Assert.Equal("quickmenu", HoldShortcuts.ActionForButton(CommandCenter, null));
            Assert.Equal("taskview", HoldShortcuts.ActionForButton(Library, new Dictionary<string, string>()));
        }

        [Fact]
        public void ArmouryCrateAndLibraryReadTheSameSlot()
        {
            var saved = Saved(HoldShortcuts.LibrarySlot, "screenshot");
            Assert.Equal("screenshot", HoldShortcuts.ActionForButton(ArmouryCrate, saved));
            Assert.Equal("screenshot", HoldShortcuts.ActionForButton(Library, saved));
            Assert.Equal("quickmenu", HoldShortcuts.ActionForButton(CommandCenter, saved));
        }

        [Fact]
        public void ASavedActionWins()
        {
            var saved = Saved(HoldShortcuts.CommandCenterSlot, "keyboard");
            Assert.Equal("keyboard", HoldShortcuts.ActionForButton(CommandCenter, saved));
            Assert.Equal("taskview", HoldShortcuts.ActionForButton(Library, saved));
        }

        [Fact]
        public void NothingMeansNoHoldShortcut()
        {
            var saved = Saved(HoldShortcuts.LibrarySlot, HoldShortcuts.Nothing);
            Assert.Null(HoldShortcuts.ActionForButton(Library, saved));
            Assert.Null(HoldShortcuts.ActionForButton(ArmouryCrate, saved));
            Assert.Equal(HoldShortcuts.Nothing, HoldShortcuts.ActionFor(HoldShortcuts.LibrarySlot, saved));
        }

        [Fact]
        public void AnUnknownSavedValueFallsBackToTheDefault()
        {
            Assert.Equal("taskview", HoldShortcuts.ActionForButton(Library, Saved(HoldShortcuts.LibrarySlot, "launch-rockets")));
            Assert.Equal("quickmenu", HoldShortcuts.ActionForButton(CommandCenter, Saved(HoldShortcuts.CommandCenterSlot, "")));
        }

        [Fact]
        public void CommandCenterHasNoHoldOnTheAllysWithoutAnXboxButton()
        {
            // The Ally and Ally X type Ctrl+Alt+Del themselves on a Command Center hold.
            Assert.False(HoldShortcuts.SlotCanHold(HoldShortcuts.CommandCenterSlot, hasXboxButton: false));
            Assert.True(HoldShortcuts.SlotCanHold(HoldShortcuts.LibrarySlot, hasXboxButton: false));
            Assert.True(HoldShortcuts.SlotCanHold(HoldShortcuts.CommandCenterSlot, hasXboxButton: true));
            Assert.True(HoldShortcuts.SlotCanHold(HoldShortcuts.LibrarySlot, hasXboxButton: true));
        }

        [Fact]
        public void OtherButtonsHaveNoHoldShortcut()
        {
            Assert.Null(HoldShortcuts.ActionForButton(165, null));
            Assert.Null(HoldShortcuts.ActionForButton(0, null));
        }

        [Fact]
        public void OnlyChangedSlotsAreSaved()
        {
            var saved = HoldShortcuts.With(null, HoldShortcuts.CommandCenterSlot, "record");
            Assert.Equal(Saved(HoldShortcuts.CommandCenterSlot, "record"), saved);
            Assert.Null(HoldShortcuts.With(saved, HoldShortcuts.CommandCenterSlot, "quickmenu"));
            // An unknown value left in the file is dropped once another slot changes.
            Assert.Equal(Saved(HoldShortcuts.LibrarySlot, "none"),
                HoldShortcuts.With(Saved(HoldShortcuts.CommandCenterSlot, "bogus"), HoldShortcuts.LibrarySlot, "none"));
        }

        [Fact]
        public void GameBarStaysAChoiceAfterTheQuickMenu()
        {
            Assert.Equal("gamebar", HoldShortcuts.Step(HoldShortcuts.LibrarySlot, Saved(HoldShortcuts.LibrarySlot, "quickmenu"), +1));
            Assert.Equal("gamebar", HoldShortcuts.ActionForButton(CommandCenter, Saved(HoldShortcuts.CommandCenterSlot, "gamebar")));
            Assert.Equal(Saved(HoldShortcuts.CommandCenterSlot, "gamebar"), HoldShortcuts.With(null, HoldShortcuts.CommandCenterSlot, "gamebar"));
        }

        [Fact]
        public void TheChoicesStepAroundInBothDirections()
        {
            Assert.Equal("quickmenu", HoldShortcuts.Step(HoldShortcuts.LibrarySlot, null, +1));
            Assert.Equal("none", HoldShortcuts.Step(HoldShortcuts.LibrarySlot, null, -1));
            Assert.Equal("desktop", HoldShortcuts.Step(HoldShortcuts.LibrarySlot, Saved(HoldShortcuts.LibrarySlot, "none"), -1));
            Assert.Equal("desktop", HoldShortcuts.Step(HoldShortcuts.LibrarySlot, Saved(HoldShortcuts.LibrarySlot, "taskmgr"), +1));
            Assert.Equal("none", HoldShortcuts.Step(HoldShortcuts.LibrarySlot, Saved(HoldShortcuts.LibrarySlot, "desktop"), +1));
        }
    }
}
