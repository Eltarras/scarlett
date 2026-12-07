using Scarlett.Services;
using Scarlett.Services.Sleep;
using System;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// The frame counter's one-time setup: the script run as administrator, and what its end means. In 0.2.0 the script
    /// ignored its own errors and always exited 0, so a setup that did nothing was reported as done.
    /// </summary>
    public sealed class FpsSetupTests
    {
        private const string Player = "S-1-5-21-1004336348-1177238915-682003330-1001";

        [Fact]
        public void TheScriptAddsThePlayerByIdentifierNotTheElevatedAccount()
        {
            string script = PowerButtonAccess.SetupScript(Player, grant: false);
            Assert.Contains($"$player = '{Player}'", script);
            Assert.Contains("Add-LocalGroupMember -SID 'S-1-5-32-559' -Member $player", script);
            // Nothing in the script reads who it runs as: the elevated session may be another administrator's.
            Assert.DoesNotContain("$env:USERNAME", script);
            Assert.DoesNotContain("$env:USERDOMAIN", script);
            Assert.DoesNotContain("WindowsIdentity", script);
            Assert.DoesNotContain("whoami", script);
        }

        [Fact]
        public void TheScriptReportsWhetherItWorked()
        {
            string script = PowerButtonAccess.SetupScript(Player, grant: false);
            // No error is swallowed into a success any more.
            Assert.DoesNotContain("SilentlyContinue; exit 0", script);
            Assert.Contains("$ErrorActionPreference = 'Stop'", script);
            // An account already in the group is left as it is; the end is decided by reading the group again.
            int check = script.IndexOf("if (-not (Test-Member))", StringComparison.Ordinal);
            int add = script.IndexOf("Add-LocalGroupMember", StringComparison.Ordinal);
            int verify = script.IndexOf("$memberOk = [bool](Test-Member)", StringComparison.Ordinal);
            int done = script.IndexOf($"if ($memberOk -and $grantOk) {{ exit {FpsSetup.MemberExit} }}", StringComparison.Ordinal);
            int fail = script.IndexOf($"exit {FpsSetup.NotMemberExit}", StringComparison.Ordinal);
            Assert.True(check > 0 && check < add && add < verify && verify < done && done < fail, $"check {check}, add {add}, verify {verify}, done {done}, fail {fail}");
            Assert.NotEqual(FpsSetup.MemberExit, FpsSetup.NotMemberExit);
            // The group is found by its identifier, never by its English name.
            Assert.DoesNotContain("'Performance Log Users'", script);
        }

        [Theory]
        [InlineData("")]
        [InlineData("husse")]
        [InlineData("S-1-5-21-1'; Remove-Item C:\\ -Recurse; '")]
        [InlineData("DESKTOP\\player")]
        public void OnlyAnIdentifierGoesIntoTheScript(string notASid)
        {
            Assert.False(FpsSetup.IsSid(notASid));
            Assert.Throws<ArgumentException>(() => FpsSetup.MemberFragment(notASid));
            Assert.Throws<ArgumentException>(() => PowerButtonAccess.SetupScript(notASid, grant: true));
        }

        [Theory]
        [InlineData("S-1-5-21-1004336348-1177238915-682003330-1001")]
        [InlineData("S-1-12-1-1234567890-1234567890-1234567890-1234567890")] // a Microsoft Entra account
        public void AccountIdentifiersAreAccepted(string sid) => Assert.True(FpsSetup.IsSid(sid));

        [Fact]
        public void ADeclinedPromptIsNotAFailure()
        {
            Assert.Equal(FpsSetupResult.Declined, FpsSetup.Result(FpsSetup.PromptDeclined, null));
            Assert.Equal(FpsSetupResult.Failed, FpsSetup.Result(2, null)); // PowerShell missing, say
            Assert.Equal(FpsSetupResult.Failed, FpsSetup.Result(-1, null));
        }

        [Theory]
        [InlineData(0, null, FpsSetupResult.NeedsSignOut)]
        [InlineData(0, true, FpsSetupResult.NeedsSignOut)]
        [InlineData(0, false, FpsSetupResult.Failed)] // the app's own reading of the group wins over the script's word
        [InlineData(4, null, FpsSetupResult.NeedsSignOut)] // only Enhanced sleep's permission failed
        [InlineData(4, false, FpsSetupResult.Failed)]
        [InlineData(3, null, FpsSetupResult.Failed)]
        [InlineData(5, null, FpsSetupResult.Failed)]
        [InlineData(3, true, FpsSetupResult.Failed)]
        [InlineData(1, null, FpsSetupResult.Failed)] // a terminating error in the script
        public void TheScriptsEndAndTheAppsCheckDecide(int exitCode, bool? memberNow, FpsSetupResult expected) =>
            Assert.Equal(expected, FpsSetup.Result(null, exitCode, memberNow));

        [Theory]
        [InlineData(true, null, false, "ok")]
        [InlineData(true, false, false, "ok")]
        [InlineData(false, true, false, "signin")]
        [InlineData(false, false, true, "setup")] // set up in 0.2.0 by a script that didn't work: offered again
        [InlineData(false, false, false, "setup")]
        [InlineData(false, null, true, "signin")] // the group can't be read: the last setup's word
        [InlineData(false, null, false, "setup")]
        public void StatusFollowsTheGroup(bool ready, bool? member, bool setupDone, string expected) =>
            Assert.Equal(expected, FpsSetup.Status(ready, member, setupDone));

        [Fact]
        public void PowerShellAcceptsTheScript()
        {
            if (!OperatingSystem.IsWindows()) return;
            Assert.Equal("", LegionScriptsTests.ParseErrors(PowerButtonAccess.SetupScript(Player, grant: false)));
        }
    }
}
