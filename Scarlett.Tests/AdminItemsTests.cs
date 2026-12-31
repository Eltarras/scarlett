using Scarlett.Services.AdminSetup;
using Scarlett.Services.Devices;
using Scarlett.Services.Sleep;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Settings → System → Administrator set-up: what is listed on a device, and what of it is Scarlett's to remove.</summary>
    public sealed class AdminItemsTests
    {
        [Theory]
        [InlineData(true, true, false, "SetUp")]
        [InlineData(true, true, true, "SetUp")] // a living-room PC can still give it back
        [InlineData(false, true, false, "NotSetUp")]
        [InlineData(false, true, true, "NotOffered")]
        [InlineData(false, false, false, "NotOffered")]
        public void Control(bool scarlett, bool supported, bool livingRoom, string expected) =>
            Assert.Equal(expected, AdminItems.Control(scarlett, supported, livingRoom).ToString());

        [Theory]
        [InlineData(false, "ok", false, true, "SetUp")]
        [InlineData(false, "signin", false, true, "SetUp")]
        [InlineData(false, "setup", false, false, "NotSetUp")]
        [InlineData(false, "setup", false, true, "NotSetUp")]
        // It works, and nothing says Scarlett did that (an administrator's own doing): not Scarlett's to list or remove.
        [InlineData(false, "ok", false, false, "NotOffered")]
        // The account stayed in the group after a removal, so it may still work.
        [InlineData(true, "ok", false, true, "NotSetUp")]
        [InlineData(false, "ok", true, false, "NotSetUp")]
        [InlineData(false, "ok", true, true, "SetUp")]
        public void Access(bool takenBack, string status, bool needsPowerButton, bool traces, string expected) =>
            Assert.Equal(expected, AdminItems.Access(takenBack, status, needsPowerButton, traces).ToString());

        [Theory]
        [InlineData(PanelOffSetupState.NotOffered, "NotOffered")]
        [InlineData(PanelOffSetupState.NotSetUp, "NotSetUp")]
        [InlineData(PanelOffSetupState.NeedsUpdate, "SetUp")]
        [InlineData(PanelOffSetupState.SetUp, "SetUp")]
        internal void ScreenOff(PanelOffSetupState state, string expected) => Assert.Equal(expected, AdminItems.ScreenOff(state).ToString());

        [Theory]
        [InlineData(true, false, false, "SetUp")] // set up on a Legion Go before it was withdrawn there
        [InlineData(false, true, true, "NotSetUp")]
        [InlineData(false, true, false, "NotOffered")]
        [InlineData(false, false, true, "NotOffered")]
        public void GamepadOnly(bool installed, bool available, bool offered, string expected) =>
            Assert.Equal(expected, AdminItems.GamepadOnly(installed, available, offered).ToString());

        [Theory]
        [InlineData(SystemButtonSetupState.SetUp, false, false, "SetUp")] // made on Experimental, Stable now
        [InlineData(SystemButtonSetupState.SetUpPendingRestart, true, false, "SetUpAtRestart")]
        [InlineData(SystemButtonSetupState.RemovedPendingRestart, false, false, "RemovedAtRestart")]
        [InlineData(SystemButtonSetupState.NotInstalled, true, false, "NotSetUp")]
        [InlineData(SystemButtonSetupState.NotInstalled, false, false, "NotOffered")]
        [InlineData(SystemButtonSetupState.SetUpElsewhere, true, false, "NotOffered")]
        [InlineData(SystemButtonSetupState.InUseByAnotherApp, true, false, "NotOffered")]
        [InlineData(SystemButtonSetupState.Unknown, true, false, "NotOffered")]
        [InlineData(SystemButtonSetupState.Unknown, false, true, "SetUp")]
        internal void SystemButton(SystemButtonSetupState state, bool offered, bool repairFailed, string expected) =>
            Assert.Equal(expected, AdminItems.SystemButton(state, offered, repairFailed).ToString());

        [Theory]
        [InlineData("Done", "Ran", "Done")]
        [InlineData("Failed", "Ran", "Failed")]
        [InlineData("Failed", "Declined", "Declined")]
        [InlineData("Failed", "Blocked", "Blocked")]
        // The prompt was approved, so nobody declined this one: its script never came to run.
        [InlineData("Declined", "Ran", "Failed")]
        [InlineData("Declined", "NotAsked", "Declined")]
        [InlineData("Done", "Declined", "Done")] // it needed no approval after all
        public void WhatAChangeCameTo(string own, string shared, string expected) =>
            Assert.Equal(expected, AdminItems.Outcome(System.Enum.Parse<AdminOutcome>(own), System.Enum.Parse<ElevatedBatchEnd>(shared)).ToString());

        [Fact]
        public void ThePreviewNamesItsStates()
        {
            var states = AdminItems.Preview("control:set access:not systembutton:restart nonsense other:set decline");
            Assert.Equal(3, states.Count);
            Assert.Equal(AdminItemState.SetUp, states[AdminItem.Control]);
            Assert.Equal(AdminItemState.SetUpAtRestart, states[AdminItem.SystemButton]);
        }
    }
}
