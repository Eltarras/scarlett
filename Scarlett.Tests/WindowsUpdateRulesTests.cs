using Scarlett.Models;
using Scarlett.Services.WindowsUpdates;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>What Settings → Updates and about → Windows updates lists, what holds an install back, and when a restart is asked about.</summary>
    public sealed class WindowsUpdateRulesTests
    {
        private static readonly DateTime Now = new(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
        private static readonly IReadOnlyDictionary<string, int> NoFailures = new Dictionary<string, int>();
        private const string Ordinary = "cd5ffd1e-e932-4e3a-bf74-18bf0b1bbd83"; // Updates

        private static FoundUpdate Update(string title = "2026-12 Update (KB5143899) (26300.10253)", int n = 1, string category = Ordinary, int action = 1) =>
            new($"00000000-0000-0000-0000-{n:000000000000}", title, new[] { "5143899" }, new[] { category }, action, BrowseOnly: false, TermsAccepted: true, AsksQuestions: false, IsSoftware: true, RestartBehavior: 2, RestartWaiting: false);

        private static WindowsUpdateGroup GroupOf(FoundUpdate u) => WindowsUpdateRules.Sort(u).Group;

        [Fact]
        public void SortsWhatWindowsOffers()
        {
            Assert.Equal(WindowsUpdateGroup.Normal, GroupOf(Update()));
            // As the test PC was offered December 2026's update: only with the search for optional ones.
            Assert.Equal(WindowsUpdateGroup.Optional, GroupOf(Update(action: 4)));
            Assert.Equal(WindowsUpdateGroup.Optional, GroupOf(Update() with { BrowseOnly = true }));
            Assert.Equal(WindowsUpdateGroup.Hidden, GroupOf(Update("Security Intelligence Update for Microsoft Defender Antivirus - KB2267602 (Version 1.469.17.0)", category: WindowsUpdateRules.DefinitionUpdates.ToUpperInvariant())));
            Assert.Equal(WindowsUpdateGroup.Hidden, GroupOf(Update() with { IsSoftware = false }));
            Assert.Equal(WindowsUpdateGroup.Hidden, GroupOf(Update() with { RestartWaiting = true }));
        }

        [Fact]
        public void LeavesToWindowsSettingsWhatScarlettMayNotDo()
        {
            Assert.Equal((WindowsUpdateGroup.InWindowsSettings, WindowsSettingsReason.NewVersion), WindowsUpdateRules.Sort(Update("Something in another language", category: WindowsUpdateRules.Upgrades)));
            Assert.Equal((WindowsUpdateGroup.InWindowsSettings, WindowsSettingsReason.NewVersion), WindowsUpdateRules.Sort(Update("Windows 11, version 26H2", action: 4)));
            Assert.Equal((WindowsUpdateGroup.InWindowsSettings, WindowsSettingsReason.Terms), WindowsUpdateRules.Sort(Update() with { TermsAccepted = false }));
            Assert.Equal((WindowsUpdateGroup.InWindowsSettings, WindowsSettingsReason.Terms), WindowsUpdateRules.Sort(Update() with { AsksQuestions = true }));
            Assert.Equal(WindowsUpdateGroup.Normal, WindowsUpdateRules.Sort(Update(), failures: 1).Group);
            Assert.Equal((WindowsUpdateGroup.InWindowsSettings, WindowsSettingsReason.FailedTwice), WindowsUpdateRules.Sort(Update(), failures: 2));
        }

        [Theory]
        [InlineData("Windows 11, version 26H2", true)]
        [InlineData("Feature update to Windows 11, version 26H2", true)]
        [InlineData("2026-12 Cumulative Update for Windows 11, version 26H2 for x64-based Systems (KB5143899)", false)]
        [InlineData("Windows Malicious Software Removal Tool x64 - v5.140 (KB890830)", false)]
        public void TellsANewWindowsVersionFromAnUpdateForOne(string title, bool newVersion) => Assert.Equal(newVersion, WindowsUpdateRules.NewWindowsVersion(title));

        [Fact]
        public void ListsEachUpdateOnceWithTheRestartsLast()
        {
            var found = new[]
            {
                Update(n: 1) with { RestartBehavior = 1 }, Update(n: 2), Update(n: 3) with { RestartBehavior = 0 }, Update(n: 3), Update() with { Id = "not an id" },
                Update(n: 4, category: WindowsUpdateRules.DefinitionUpdates),
            };
            var offers = WindowsUpdateRules.Offers(found, NoFailures);
            Assert.Equal(new[] { 3, 2, 1 }, offers.Select(o => int.Parse(o.Id[^4..])));
            Assert.Equal(new[] { RestartNeed.No, RestartNeed.Maybe, RestartNeed.Yes }, offers.Select(o => o.Restart));
            var failed = WindowsUpdateRules.Offers(found, new Dictionary<string, int> { [Update(n: 2).Id] = 2 });
            Assert.Equal(WindowsUpdateGroup.InWindowsSettings, failed.Single(o => o.Id == Update(n: 2).Id).Group);
        }

        [Theory]
        [InlineData("2026-12 Update (KB5143899) (26300.10253)", "2026-12 Update (26300.10253)")]
        [InlineData("Windows Malicious Software Removal Tool x64 - v5.140 (KB890830)", "Windows Malicious Software Removal Tool x64 - v5.140")]
        [InlineData("Update for Something - KB1234567", "Update for Something")]
        [InlineData("KB1234567", "KB1234567")]
        [InlineData("Обновление (KB1234567) для Windows", "Обновление для Windows")]
        public void NamesAnUpdateWithoutItsNumber(string title, string name) => Assert.Equal(name, WindowsUpdateRules.Name(title));

        [Fact]
        public void GivesTheNumberFromWindowsOrFromTheTitle()
        {
            string? Kb(FoundUpdate u) => WindowsUpdateRules.Offers(new[] { u }, NoFailures)[0].Kb;
            Assert.Equal("KB5143899", Kb(Update()));
            Assert.Equal("KB890830", Kb(Update("A tool (KB890830)") with { Kbs = Array.Empty<string>() }));
            Assert.Null(Kb(Update("A tool") with { Kbs = Array.Empty<string>() }));
        }

        private static WindowsUpdateBlock Block(bool busy = false, bool managed = false, bool paused = false, bool gameRunning = false, bool pluggedIn = true, int? battery = 80, bool metered = false, bool downloading = false) =>
            WindowsUpdateRules.Block(busy, managed, paused, gameRunning, pluggedIn, battery, metered, downloading);

        [Fact]
        public void HoldsAnInstallBack()
        {
            Assert.Equal(WindowsUpdateBlock.None, Block());
            Assert.Equal(WindowsUpdateBlock.None, Block(battery: null)); // a PC without a battery
            Assert.Equal(WindowsUpdateBlock.None, Block(battery: 30));
            Assert.Equal(WindowsUpdateBlock.BatteryLow, Block(battery: 29));
            Assert.Equal(WindowsUpdateBlock.OnBattery, Block(pluggedIn: false));
            Assert.Equal(WindowsUpdateBlock.GameRunning, Block(gameRunning: true, pluggedIn: false));
            Assert.Equal(WindowsUpdateBlock.Metered, Block(metered: true));
            Assert.Equal(WindowsUpdateBlock.Downloading, Block(downloading: true));
            Assert.Equal(WindowsUpdateBlock.Paused, Block(paused: true));
            Assert.Equal(WindowsUpdateBlock.Managed, Block(managed: true, paused: true));
            Assert.Equal(WindowsUpdateBlock.Busy, Block(busy: true, gameRunning: true));
        }

        [Fact]
        public void KnowsWhenSomebodyElseDecides()
        {
            static bool Managed(Dictionary<string, object> policy, Dictionary<string, object>? automatic = null) =>
                WindowsUpdateRules.Managed(n => policy.GetValueOrDefault(n), n => automatic?.GetValueOrDefault(n));
            Assert.False(Managed(new()));
            Assert.True(Managed(new() { ["WUServer"] = "https://updates.example" }, new() { ["UseWUServer"] = 1 }));
            Assert.False(Managed(new() { ["WUServer"] = "https://updates.example" }, new() { ["UseWUServer"] = 0 }));
            Assert.True(Managed(new() { ["SetDisableUXWUAccess"] = 1 }));
            Assert.True(Managed(new() { ["DisableWindowsUpdateAccess"] = 1 }));
            Assert.False(Managed(new() { ["DisableWindowsUpdateAccess"] = 0 }));
            // Only the automatic installs are off: the player still decides.
            Assert.False(Managed(new(), new() { ["NoAutoUpdate"] = 1 }));
        }

        [Fact]
        public void ReadsUntilWhenUpdatesArePaused()
        {
            Assert.Null(WindowsUpdateRules.PausedUntil(new[] { null, "", "nonsense", "2026-12-20T10:00:00Z" }, Now));
            Assert.Equal(new DateTime(2027, 1, 5, 10, 0, 0, DateTimeKind.Utc), WindowsUpdateRules.PausedUntil(new[] { "2026-12-30T10:00:00Z", "2027-01-05T10:00:00Z" }, Now));
        }

        [Fact]
        public void ARestartIsPendingByWindowsWordOrAnInstallFromThisRunOfWindows()
        {
            var record = new WindowsUpdateRecord { Boot = "boot 7" };
            Assert.False(WindowsUpdateRules.RestartPending(null, Array.Empty<WindowsUpdateRecord>(), "boot 7"));
            Assert.False(WindowsUpdateRules.RestartPending(false, new[] { record }, "boot 8"));
            Assert.True(WindowsUpdateRules.RestartPending(false, new[] { record }, "boot 7"));
            Assert.True(WindowsUpdateRules.RestartPending(true, Array.Empty<WindowsUpdateRecord>(), "boot 8"));
        }

        [Fact]
        public void AsksOnceAndThenAtMostOnceADay()
        {
            Assert.False(WindowsUpdateRules.AskDue(false, false, null, Now));
            Assert.True(WindowsUpdateRules.AskDue(true, false, null, Now));
            Assert.False(WindowsUpdateRules.AskDue(true, false, Now, Now));
            Assert.False(WindowsUpdateRules.AskDue(true, false, Now.AddHours(-23), Now)); // also right after a restart that didn't finish it
            Assert.True(WindowsUpdateRules.AskDue(true, false, Now.AddHours(-24), Now));
            Assert.True(WindowsUpdateRules.AskDue(true, false, Now.AddDays(3), Now)); // the clock was set back
            Assert.False(WindowsUpdateRules.AskDue(true, true, null, Now)); // managed or paused, and not Scarlett's own install
        }

        [Fact]
        public void ReadsTheActiveHours()
        {
            Assert.Equal((9, 3), WindowsUpdateRules.ActiveHours(9, 3));
            Assert.Null(WindowsUpdateRules.ActiveHours(null, 3));
            Assert.Null(WindowsUpdateRules.ActiveHours(8, 8));
            Assert.Null(WindowsUpdateRules.ActiveHours(8, 24));
        }

        [Fact]
        public void JudgesAnUpdateAfterTheRestart()
        {
            Assert.Equal(UpdateVerdict.Waiting, WindowsUpdateRules.AfterRestart(answered: true, stillWaiting: true, stillOffered: false, historyResult: 2));
            Assert.Equal(UpdateVerdict.Unknown, WindowsUpdateRules.AfterRestart(answered: false, stillWaiting: false, stillOffered: true, historyResult: 2));
            Assert.Equal(UpdateVerdict.Failed, WindowsUpdateRules.AfterRestart(answered: true, stillWaiting: false, stillOffered: true, historyResult: 2));
            Assert.Equal(UpdateVerdict.Failed, WindowsUpdateRules.AfterRestart(answered: true, stillWaiting: false, stillOffered: false, historyResult: 4));
            Assert.Equal(UpdateVerdict.Updated, WindowsUpdateRules.AfterRestart(answered: true, stillWaiting: false, stillOffered: false, historyResult: 2));
            Assert.Equal(UpdateVerdict.Updated, WindowsUpdateRules.AfterRestart(answered: true, stillWaiting: false, stillOffered: false, historyResult: null));
        }
    }
}
