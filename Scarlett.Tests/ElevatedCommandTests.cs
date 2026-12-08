using Scarlett.Services;
using Scarlett.Services.Power;
using Scarlett.Services.Sleep;
using System;
using System.Diagnostics;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// Scripts run as administrator go on powershell.exe's command line compressed. 0.2.1 sent the handoff to Scarlett
    /// as plain -EncodedCommand, which on an Ally without an Xbox button came to more than Windows' 32,767 characters:
    /// PowerShell never started and the admin prompt never showed.
    /// </summary>
    public sealed class ElevatedCommandTests
    {
        private const string Sid = "S-1-5-21-1111111111-2222222222-3333333333-1001";
        private const string Family = "ScarlettWidget_33vtajdqryaqa";

        /// <summary>The longest handoff there is: to Scarlett, G-Helper switched off, and all the access Enhanced sleep asks for.</summary>
        private static string LongestHandoff() =>
            // Stands in for ArmouryCrateServices.StepPrologue, which isn't in the test project (about 330 characters).
            new string('#', 400) + "\n"
            + ArmouryCrateScripts.ChangeScript(false, ArmouryCrateScripts.SlotScript(true, widgetInstalled: true, Family),
                GHelperScripts.Off(Sid) + "\n" + PowerButtonAccess.HandoffScript(Sid, grant: true));

        [Fact]
        public void TheScriptComesBackUnchanged()
        {
            string script = "Step 'approved'\r\n# Ünïcödé → kept\n" + LongestHandoff();
            Assert.Equal(script, ElevatedCommand.Unpack(ElevatedCommand.Arguments(script)!));
        }

        [Fact]
        public void TheLongestHandoffFitsWithRoomToSpare()
        {
            string? arguments = ElevatedCommand.Arguments(LongestHandoff());
            Assert.NotNull(arguments);
            Assert.True(arguments!.Length < ElevatedCommand.MaxArguments / 2, $"{arguments.Length} characters");
        }

        [Fact]
        public void TheSetupScriptFits()
        {
            Assert.NotNull(ElevatedCommand.Arguments(PowerButtonAccess.SetupScript(Sid, grant: true)));
            Assert.NotNull(ElevatedCommand.Arguments(PowerButtonAccess.SetupScript(Sid, grant: false)));
        }

        [Fact]
        public void TooLongEvenCompressedIsRefused()
        {
            // Random text doesn't compress.
            var random = new Random(7);
            var bytes = new byte[40000];
            random.NextBytes(bytes);
            Assert.Null(ElevatedCommand.Arguments(Convert.ToBase64String(bytes)));
        }

        [Fact]
        public void TheBootstrapParses()
        {
            if (!OperatingSystem.IsWindows()) return;
            Assert.Equal("", LegionScriptsTests.ParseErrors(ElevatedCommand.Bootstrap(ElevatedCommand.Pack("exit 0"))));
        }

        /// <summary>
        /// Run (not elevated): functions the script defines are there for the rest of it, its preference variables hold,
        /// and its exit code is PowerShell's, as the callers read it. With its streams redirected, Windows PowerShell writes
        /// anything besides output (such as progress while it prepares modules on a fresh machine) to stderr as CLIXML:
        /// only error records there fail the test.
        /// </summary>
        [Fact]
        public void PowerShellRunsTheScriptAndKeepsItsExitCode()
        {
            if (!OperatingSystem.IsWindows()) return;
            const string script = """
                $ErrorActionPreference = 'Stop'
                function Step($s) { [Console]::Out.Write("step $s;") }
                Step 'one'
                try { throw 'stop' } catch { Step 'caught' }
                if ($ErrorActionPreference -ne 'Stop') { exit 9 }
                exit 7
                """;
            using var process = Process.Start(new ProcessStartInfo("powershell.exe", ElevatedCommand.Arguments(script)!)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            })!;
            // Both streams at once: reading one to the end first could leave PowerShell stuck writing the other.
            var error = process.StandardError.ReadToEndAsync();
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            string errors = error.Result;
            Assert.True(!errors.Contains("S=\"Error\"", StringComparison.Ordinal), "PowerShell reported an error:\n" + errors);
            Assert.Equal("step one;step caught;", output.Trim());
            Assert.True(process.ExitCode == 7, $"exit code {process.ExitCode}, stderr:\n{errors}");
        }
    }
}
