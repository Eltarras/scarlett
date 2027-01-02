using Scarlett.Services.AdminSetup;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The list before the one administrator prompt: what is on it, what starts on, and what it says afterwards.</summary>
    public sealed class AdminPlanTests
    {
        private static readonly AdminItem[] Everything = AdminItems.All.ToArray();

        private static AdminItem[] On(AdminChoices choices, params AdminItem[] missing) =>
            AdminPlan.Lines(missing.Length == 0 ? Everything : missing, choices).Where(line => line.On).Select(line => line.Item).ToArray();

        [Fact]
        public void WhatWasChosenStartsOnAndNothingElse()
        {
            Assert.Equal(new[] { AdminItem.Control, AdminItem.Access, AdminItem.ScreenOff }, On(new(Control: true, EnhancedSleep: true, PowerButton: true, DownloadMode: true)));
            Assert.Equal(new[] { AdminItem.Control, AdminItem.Access }, On(new(Control: true, EnhancedSleep: false, PowerButton: true, DownloadMode: true)));
            Assert.Equal(new[] { AdminItem.Access, AdminItem.ScreenOff }, On(new(Control: false, EnhancedSleep: true, PowerButton: true, DownloadMode: true)));
            // A handheld whose power button needs no access, and someone without download mode.
            Assert.Equal(new[] { AdminItem.ScreenOff }, On(new(Control: false, EnhancedSleep: true, PowerButton: false, DownloadMode: true)));
            Assert.Equal(new[] { AdminItem.Access }, On(new(Control: false, EnhancedSleep: true, PowerButton: true, DownloadMode: false)));
            Assert.Equal(new[] { AdminItem.Access }, On(new(Control: false, EnhancedSleep: false, PowerButton: false, DownloadMode: false, FrameCounter: true)));
            Assert.Empty(On(default));
        }

        [Fact]
        public void TheGamepadTasksAndTheXboxButtonAreListedButNeverStartOn()
        {
            var all = AdminPlan.Lines(Everything, new(true, true, true, true, true));
            Assert.Equal(Everything, all.Select(line => line.Item));
            Assert.False(all.Single(line => line.Item == AdminItem.GamepadOnly).On);
            Assert.False(all.Single(line => line.Item == AdminItem.SystemButton).On);
            // So they never bring the page up by themselves.
            Assert.False(AdminPlan.Needed(AdminPlan.Lines(new[] { AdminItem.GamepadOnly, AdminItem.SystemButton }, new(true, true, true, true, true))));
        }

        [Fact]
        public void OnlyWhatIsMissingIsListedAndControlOnlyWhenItWasChosen()
        {
            Assert.Equal(new[] { AdminItem.ScreenOff }, AdminPlan.Lines(new[] { AdminItem.ScreenOff }, new(true, true, true, true)).Select(line => line.Item));
            Assert.DoesNotContain(AdminItem.Control, AdminPlan.Lines(Everything, new(false, true, true, true)).Select(line => line.Item));
            Assert.False(AdminPlan.Needed(AdminPlan.Lines(System.Array.Empty<AdminItem>(), new(true, true, true, true))));
        }

        [Fact]
        public void TheResultCountsAndOffersOnlyWhatDidntWorkAgain()
        {
            var first = new Dictionary<AdminItem, AdminOutcome>
                { [AdminItem.Control] = AdminOutcome.Done, [AdminItem.Access] = AdminOutcome.Done, [AdminItem.ScreenOff] = AdminOutcome.Failed };
            var (done, asked, again) = AdminPlan.Result(first);
            Assert.Equal((2, 3), (done, asked));
            Assert.Equal(new[] { AdminItem.ScreenOff }, again);
            Assert.Null(AdminPlan.Stopped(first));
            // A second try goes over the first: what worked stays done, also when the second prompt is declined.
            var declined = AdminPlan.Merge(first, new Dictionary<AdminItem, AdminOutcome> { [AdminItem.ScreenOff] = AdminOutcome.Declined });
            Assert.Equal((2, 3), (AdminPlan.Result(declined).Done, AdminPlan.Result(declined).Asked));
            Assert.Null(AdminPlan.Stopped(declined));
            var worked = AdminPlan.Merge(first, new Dictionary<AdminItem, AdminOutcome> { [AdminItem.ScreenOff] = AdminOutcome.Done });
            Assert.Empty(AdminPlan.Result(worked).Again);
        }

        [Fact]
        public void APromptThatStoppedEverythingSaysSo()
        {
            Dictionary<AdminItem, AdminOutcome> Both(AdminOutcome outcome) => new() { [AdminItem.Control] = outcome, [AdminItem.Access] = outcome };
            Assert.Equal(AdminOutcome.Declined, AdminPlan.Stopped(Both(AdminOutcome.Declined)));
            Assert.Equal(AdminOutcome.Blocked, AdminPlan.Stopped(Both(AdminOutcome.Blocked)));
            Assert.Null(AdminPlan.Stopped(Both(AdminOutcome.Failed)));
            Assert.Null(AdminPlan.Stopped(new Dictionary<AdminItem, AdminOutcome>()));
        }

        [Fact]
        public void SettingsListsOnlyWhereOnePressNeedsSeveralChanges()
        {
            Assert.Equal(new[] { AdminItem.Control, AdminItem.Access }, AdminPlan.Concerned(Everything, AdminItem.Access, AdminItem.Control));
            Assert.Empty(AdminPlan.Concerned(new[] { AdminItem.Control, AdminItem.ScreenOff }, AdminItem.Control, AdminItem.Access));
            Assert.Empty(AdminPlan.Concerned(System.Array.Empty<AdminItem>(), AdminItem.Control, AdminItem.Access));
        }

        [Fact]
        public void NothingRidesAlongUnlisted()
        {
            // The scripts that used to add the access and the screen-off to another change's prompt are gone, and stay gone.
            foreach (string file in Directory.EnumerateFiles(Path.Combine(Root(), "Scarlett"), "*.cs", SearchOption.AllDirectories))
            {
                string code = File.ReadAllText(file);
                Assert.False(code.Contains("RideAlongScript") || code.Contains("AccessService.HandoffScript"), file);
            }
        }

        [Fact]
        public void SetupAsksWindowsForControlOnlyOnTheListPage()
        {
            string page = File.ReadAllText(Path.Combine(Root(), "Scarlett/Pages/OnboardingPage.xaml.cs"));
            int noted = page.IndexOf("_wantsControl = true;", System.StringComparison.Ordinal), asks = page.IndexOf("PowerService.SwitchControlAsync(target)", System.StringComparison.Ordinal);
            Assert.True(noted > 0 && asks > noted);
            Assert.Contains("target == null && !PowerService.ScarlettControl && PowerService.Supported", page[..noted]);
            Assert.DoesNotContain("PowerButtonAccessService.SetupAsync", page);
        }

        private static string Root([CallerFilePath] string path = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, ".."));
    }
}
