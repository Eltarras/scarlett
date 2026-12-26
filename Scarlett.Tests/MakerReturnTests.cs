using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Armoury Crate went into an installation loop after Scarlett was uninstalled: its services were still disabled.
    /// The handoff to Scarlett now leaves a task that turns them back on once Scarlett is gone.
    /// </summary>
    public sealed class MakerReturnTests
    {
        private const string Widget = "ScarlettWidget_33vtajdqryaqa";
        private static readonly ControlAppState ArmouryCrate = new(ControlSoftware.ArmouryCrate, "Armoury Crate", true, false, true, Maker: true, Off: true);
        private static readonly ControlAppState GHelper = new(ControlSoftware.GHelper, "G-Helper", true, true, true);

        private static string Add(string? package = "Scarlett") => MakerReturnScripts.AddScript(ArmouryCrateScripts.Services, package, Widget, ArmouryCrateScripts.ArmouryCrateWidget);
        private static string Return() => MakerReturnScripts.ReturnScript(ArmouryCrateScripts.Services, "Scarlett", Widget, ArmouryCrateScripts.ArmouryCrateWidget);

        public static IEnumerable<object[]> Handoffs()
        {
            yield return new object[] { true, ArmouryCrate, true };
            yield return new object[] { false, ArmouryCrate, false }; // given back by hand
            yield return new object[] { true, GHelper, false }; // Armoury Crate was off before Scarlett
            yield return new object[] { true, ArmouryCrate with { Installed = false }, false }; // nothing to give it back to
        }

        [Theory]
        [MemberData(nameof(Handoffs))]
        internal void OnlyWhatScarlettTookFromTheMakerIsGivenBack(bool toScarlett, object owner, bool wanted)
        {
            Assert.Equal(wanted, MakerReturnScripts.Wanted(toScarlett, (ControlAppState)owner));
            // An older version took the device without the task: said in Settings until it is there.
            Assert.Equal(wanted, MakerReturnScripts.Missing(toScarlett, (ControlAppState)owner, registered: false));
            Assert.False(MakerReturnScripts.Missing(toScarlett, (ControlAppState)owner, registered: true));
        }

        [Fact]
        public void TheTaskLooksAtStartUpAndAtSignIn()
        {
            string add = Add();
            Assert.Contains("Register-ScheduledTask -TaskName 'ScarlettReturnDevice'", add);
            Assert.Contains("New-ScheduledTaskTrigger -AtStartup", add);
            Assert.Contains("New-ScheduledTaskTrigger -AtLogOn", add);
            Assert.Contains(Return().Replace("'", "''"), add);
            // It rides along in the handoff, which it must never fail.
            Assert.EndsWith("} catch { }", add.TrimEnd());
            Assert.EndsWith("} catch { }", MakerReturnScripts.RemoveScript.TrimEnd());
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("Scarlett' }; evil")]
        public void WithoutScarlettsNameNothingIsRegistered(string? package) => Assert.Equal("", Add(package));

        [Fact]
        public void NothingChangesWhileScarlettIsInstalled()
        {
            string script = Return();
            int first = script.IndexOf("if (-not (PackageMissing)) { exit 0 }", StringComparison.Ordinal);
            int wait = script.IndexOf("Start-Sleep -Seconds 60", StringComparison.Ordinal);
            int second = script.IndexOf("if (-not (PackageMissing)) { exit 0 }", first + 1, StringComparison.Ordinal);
            int change = script.IndexOf("Set-Service", StringComparison.Ordinal);
            // An update takes the package away for a moment, so it looks twice before it changes anything.
            Assert.True(first > 0 && first < wait && wait < second && second < change, $"{first} {wait} {second} {change}");
            // A list that failed, or came back empty, isn't an uninstall.
            Assert.Contains("-ErrorAction Stop) } catch { return $false }", script);
            Assert.Contains("if ($all.Count -eq 0) { return $false }", script);
        }

        [Fact]
        public void ArmouryCratesServicesAndWidgetComeBack()
        {
            string script = Return();
            Assert.Contains("@('ArmouryCrateSEService','ArmouryCrateControlInterface')", script);
            Assert.Contains("if ($service.StartType -ne 'Disabled') { continue }", script);
            Assert.Contains("Set-Service -Name $service.Name -StartupType Automatic", script);
            Assert.Contains($"$saved = '{ArmouryCrateScripts.ArmouryCrateWidget}'", script);
            // A slot that isn't Scarlett's any more is somebody else's choice.
            Assert.Contains($".OEMGameBarWidget -eq '{Widget}') {{", script);
            // A service that couldn't be set keeps the task for the next start.
            Assert.True(script.IndexOf("if ($failed) { exit 1 }", StringComparison.Ordinal) < script.IndexOf("Unregister-ScheduledTask", StringComparison.Ordinal));
        }

        [Fact]
        public void LegionSpaceComesBackToo()
        {
            string script = MakerReturnScripts.ReturnScript(LegionScripts.Services, "Scarlett", Widget, makersWidget: null);
            Assert.Contains("@('DAService')", script);
            Assert.DoesNotContain("ASUS", script);
        }

        [FactOnWindows]
        public void PowerShellAcceptsTheScripts()
        {
            foreach (string script in new[] { Add(), Return(), MakerReturnScripts.RemoveScript,
                ArmouryCrateScripts.ChangeScript(false, "", Add()), ArmouryCrateScripts.ChangeScript(true, "", MakerReturnScripts.RemoveScript),
                LegionScripts.ChangeScript(false, @"HANDHELD\player", @"C:\Program Files\Scarlett\legion-power.ps1", "", "", Add()) })
                Assert.Equal("", LegionScriptsTests.ParseErrors(script));
        }
    }
}
