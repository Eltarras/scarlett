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

        private static string Handoff(bool toScarlett, ControlAppState owner, params ControlAppState[] apps) =>
            MakerReturnScripts.Handoff(toScarlett, apps, owner, maker => "add " + maker.Id);

        [Fact]
        public void TakingTheDeviceFromTheMakerRegistersTheTask()
        {
            Assert.Equal("add armoury-crate", Handoff(true, ArmouryCrate, ArmouryCrate, GHelper));
            // Nothing to give it back to.
            Assert.Equal("", Handoff(true, ArmouryCrate with { Installed = false }, ArmouryCrate with { Installed = false }));
        }

        [Fact]
        public void GivingTheDeviceAwayTakesTheTaskAway()
        {
            Assert.Equal(MakerReturnScripts.RemoveScript, Handoff(false, ArmouryCrate, ArmouryCrate));
            Assert.Equal(MakerReturnScripts.RemoveScript, Handoff(false, GHelper, ArmouryCrate, GHelper));
        }

        [Fact]
        public void TakingTheDeviceBackFromGHelperKeepsATaskThatIsThere()
        {
            // Scarlett had turned Armoury Crate off; G-Helper was opened and Scarlett chosen again. Off before Scarlett ever
            // had the device looks the same, and then there is no task to keep.
            Assert.Equal("", Handoff(true, GHelper, ArmouryCrate, GHelper));
        }

        [Fact]
        public void ArmouryCrateStillOnBesideGHelperIsGivenBackToo() =>
            Assert.Equal("add armoury-crate", Handoff(true, GHelper, ArmouryCrate with { Off = false }, GHelper));

        [Fact]
        public void ATaskAnOlderVersionDidntRegisterIsMissed()
        {
            Assert.True(MakerReturnScripts.Missing(true, ArmouryCrate, registered: false));
            Assert.False(MakerReturnScripts.Missing(true, ArmouryCrate, registered: true));
            Assert.False(MakerReturnScripts.Missing(false, ArmouryCrate, registered: false));
            Assert.False(MakerReturnScripts.Missing(true, GHelper, registered: false));
            Assert.False(MakerReturnScripts.Missing(true, ArmouryCrate with { Installed = false }, registered: false));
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
        public void TheWidgetGoesOnlyOnceScarlettIsGone()
        {
            string script = Return();
            int missing = script.LastIndexOf("if (-not (PackageMissing)) { exit 0 }", StringComparison.Ordinal);
            int remove = script.IndexOf("Remove-AppxPackage", StringComparison.Ordinal);
            Assert.True(missing > 0 && missing < remove, $"{missing} {remove}");
            // Scarlett's own widget by its whole family name, publisher included, and nothing else.
            Assert.Contains($"$widget = '{Widget}'", script);
            Assert.Contains("Where-Object { $_.PackageFamilyName -eq $widget } | Remove-AppxPackage", script);
            Assert.Equal(remove, script.LastIndexOf("Remove-AppxPackage", StringComparison.Ordinal));
            // A widget that can't be removed keeps neither the maker's services nor the task's own clean-up waiting.
            Assert.True(script.IndexOf("Set-Service", StringComparison.Ordinal) < remove && remove < script.IndexOf("Unregister-ScheduledTask", StringComparison.Ordinal));
        }

        [Fact]
        public void AnotherPromptCarriesTheTaskOnlyWhenThereIsOne()
        {
            Assert.Equal("exit 0\n", MakerReturnScripts.RideAlong("", "exit 0\n"));
            string script = MakerReturnScripts.RideAlong(Add(), "exit 0\n");
            // In a scope of its own, before the script's work, which it can't fail or end.
            Assert.StartsWith("& {\n", script);
            Assert.EndsWith("} catch { }\n}\nexit 0\n", script.Replace("\r\n", "\n"));
            Assert.DoesNotContain("exit", Add().Replace(Return().Replace("'", "''"), ""));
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
                MakerReturnScripts.RideAlong(Add(), ElevatedScripts.DriverPutBack), MakerReturnScripts.RideAlong(Add(), ElevatedScripts.DriverInstall(@"C:\Drivers\a.exe", new string('A', 64))),
                ArmouryCrateScripts.ChangeScript(false, "", Add()), ArmouryCrateScripts.ChangeScript(true, "", MakerReturnScripts.RemoveScript),
                LegionScripts.ChangeScript(false, @"HANDHELD\player", @"C:\Program Files\Scarlett\legion-power.ps1", "", "", Add()) })
                Assert.Equal("", LegionScriptsTests.ParseErrors(script));
        }
    }
}
