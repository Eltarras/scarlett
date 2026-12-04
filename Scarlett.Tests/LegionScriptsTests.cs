using Scarlett.Services.Power;
using System;
using System.Diagnostics;
using System.IO;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// The scripts Scarlett runs as administrator on a Legion Go. Nobody can try them on a device here, so at least
    /// Windows PowerShell must accept every one of them, and the helper must refuse anything outside its two jobs.
    /// </summary>
    public sealed class LegionScriptsTests
    {
        private const string Request = @"C:\Users\O'Brien\AppData\Local\Packages\Scarlett_abc\LocalState\legion-power-request.txt";
        private const string HelperPath = @"C:\Program Files\Scarlett\legion-power.ps1";
        private const string Slot = "if ($true) { Set-ItemProperty 'HKLM:\\SOFTWARE\\Example' Name 'value' }";

        private static string Helper => LegionScripts.HelperScript(Request, LegionModel.MinWatts, 30);
        private static string Change(bool enabled) => LegionScripts.ChangeScript(enabled, @"HANDHELD\O'Brien", HelperPath, Helper, Slot);

        [Fact]
        public void HelperKeepsLimitsInsideTheModelsRange()
        {
            Assert.Contains("[Math]::Min(30, [Math]::Max(7, [int]$parts[2]))", Helper);
            Assert.Contains("0x0102FF00,0x0106FF00,0x0101FF00,0x0103FF00", Helper);
            Assert.Contains("SetSmartFanMode([uint32]255)", Helper); // Custom mode first: other modes ignore written limits
        }

        [Fact]
        public void HelperAnswersInTheRegistryNotInAFile()
        {
            Assert.Contains(@"Set-ItemProperty 'HKLM:\SOFTWARE\Scarlett' LegionPowerResult", Helper);
            Assert.DoesNotContain("Set-Content", Helper);
            Assert.DoesNotContain("Out-File", Helper);
        }

        [Fact]
        public void QuotesNamesWithApostrophes()
        {
            Assert.Contains(@"O''Brien\AppData", Helper);
            Assert.Contains(@"-UserId 'HANDHELD\O''Brien'", Change(enabled: false));
        }

        [Fact]
        public void TakingOverInstallsTheHelperAndHandingBackRemovesIt()
        {
            Assert.Contains("Register-ScheduledTask -TaskName 'ScarlettLegionPower'", Change(enabled: false));
            Assert.Contains("-RunLevel Highest", Change(enabled: false));
            Assert.Contains("$enable = $false", Change(enabled: false));
            Assert.Contains("$enable = $true", Change(enabled: true));
            Assert.Contains("Unregister-ScheduledTask -TaskName 'ScarlettLegionPower'", Change(enabled: true));
        }

        [Fact]
        public void PowerShellAcceptsEveryScript()
        {
            if (!OperatingSystem.IsWindows()) return;
            foreach (var script in new[] { Helper, Change(enabled: false), Change(enabled: true) })
                Assert.Equal("", ParseErrors(script));
        }

        [Fact]
        public void TheInstalledHelperIsTheHelperScript()
        {
            if (!OperatingSystem.IsWindows()) return;
            // Run only the part of the handoff that writes the helper file, pointed at a temporary folder.
            string folder = Path.Combine(Path.GetTempPath(), "scarlett-legion-" + Guid.NewGuid().ToString("N"));
            string target = Path.Combine(folder, "legion-power.ps1");
            try
            {
                string script = LegionScripts.ChangeScript(false, "user", target, Helper, Slot);
                int from = script.IndexOf("New-Item -ItemType Directory", StringComparison.Ordinal);
                int to = script.IndexOf("# conhost --headless", StringComparison.Ordinal);
                Assert.True(from > 0 && to > from);
                Run("$helper = '" + target + "'\n" + script[from..to]);
                Assert.Equal(Normalize(Helper), Normalize(File.ReadAllText(target)));
                Assert.Equal("", ParseErrors(File.ReadAllText(target)));
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        }

        private static string Normalize(string text) => text.Replace("\r\n", "\n").Trim('\uFEFF', '\n', ' ');

        private static string ParseErrors(string script)
        {
            string file = Path.Combine(Path.GetTempPath(), "scarlett-" + Guid.NewGuid().ToString("N") + ".ps1");
            File.WriteAllText(file, script, new System.Text.UTF8Encoding(true));
            try
            {
                return Run("$errors = $null; [void][System.Management.Automation.Language.Parser]::ParseFile('" + file
                    + "', [ref]$null, [ref]$errors); $errors | ForEach-Object { \"$($_.Extent.StartLineNumber): $($_.Message)\" }");
            }
            finally { File.Delete(file); }
        }

        private static string Run(string command)
        {
            string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(command));
            using var process = Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -EncodedCommand " + encoded)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            })!;
            string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            process.WaitForExit();
            return output.Trim();
        }
    }
}
