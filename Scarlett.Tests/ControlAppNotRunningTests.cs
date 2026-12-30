using System.IO;
using System.Linq;
using Scarlett.Services.Power;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>A device control app that is installed but not running: what is said about it, and that a switch still deals with it.</summary>
    public sealed class ControlAppNotRunningTests
    {
        private const string Sid = "S-1-5-21-1004336348-1177238915-682003330-1001";

        private static ControlAppState ArmouryCrate(bool running) =>
            new(ControlSoftware.ArmouryCrate, "Armoury Crate", Installed: true, running, Scripted: true, Maker: true);

        [Fact]
        public void ArmouryCrateClosingIsNoticed()
        {
            // The status is announced (the Settings row follows it) only when this text differs from the last one.
            static string Said(bool running) =>
                ControlSoftware.Status(false, new[] { ArmouryCrate(running) }, ControlSoftware.ArmouryCrate, GHelperScripts.ModeGamepad).Describe();
            Assert.Equal("Armoury Crate in control", Said(running: true));
            Assert.Equal("Armoury Crate in control (not running)", Said(running: false));
        }

        [Fact]
        public void ASwitchedOffLegionSpaceIsNotInControl()
        {
            var off = new ControlAppState(ControlSoftware.LegionSpace, "Legion Space", Installed: true, Running: false, Scripted: true, Maker: true, Off: true);
            static ControlStatus Now(bool scarlett, params ControlAppState[] apps) => ControlSoftware.Status(scarlett, apps, null, null);
            Assert.True(ControlSoftware.NothingInControl(Now(false, off)));
            Assert.Equal("Legion Space in control (switched off)", Now(false, off).Describe());
            // As Scarlett keeps it while it has the device; only closed; opened by hand; or another app has the device.
            Assert.False(ControlSoftware.NothingInControl(Now(true, off)));
            Assert.False(ControlSoftware.NothingInControl(Now(false, off with { Off = false })));
            Assert.False(ControlSoftware.NothingInControl(Now(false, off with { Running = true })));
            Assert.False(ControlSoftware.NothingInControl(Now(false, off,
                new ControlAppState(ControlSoftware.HandheldCompanion, "Handheld Companion", true, true, Scripted: false))));
            Assert.False(ControlSoftware.NothingInControl(Now(false, off with { Installed = false, Off = false })));
        }

        // "Legion Space is in control" must not be said while it is off: those texts go through PowerService.OemInControlText.
        [Fact]
        public void NoTextSaysASwitchedOffAppIsInControl()
        {
            string app = Path.Combine(LayoutCatalogTests.RepoRoot(), "Scarlett");
            var shown = Directory.GetFiles(app, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                .SelectMany(f => File.ReadLines(f).Where(l => l.Contains("ArmouryCrateControlSwitchScarlettPerformance") || l.Contains("\"LegionControlBody\"")))
                .ToList();
            Assert.NotEmpty(shown);
            Assert.DoesNotContain(shown, l => l.Contains("L10n.Get(\"ArmouryCrateControlSwitch") || l.Contains("L10n.Get(LegionModel"));
        }

        [Fact]
        public void AClosedGHelperDoesNotComeBackAtTheNextSignIn()
        {
            // Not running now, but its startup task would bring it back beside Scarlett, and both would set the power limit.
            var apps = new[]
            {
                ArmouryCrate(running: true),
                new ControlAppState(ControlSoftware.GHelper, "G-Helper", Installed: true, Running: false, Scripted: true),
            };
            var (script, ends) = ControlSoftware.OthersScript(apps, target: null, Sid);
            Assert.Contains("Disable-ScheduledTask", script);
            // Nothing was ended, so an Ally's controls aren't reset for it.
            Assert.False(ends);
        }
    }
}
