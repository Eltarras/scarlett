using Scarlett.Services.Devices;
using Scarlett.Services.Drivers;
using Scarlett.Services.Sleep;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// The administrator scripts' folder deletions, run for real by PowerShell in a temporary folder that stands in for Program
    /// Files, with somebody else's files beside what should go. They run with the rights the tests have, which on GitHub are an
    /// administrator's. So what would touch the device (drivers, restore points, the installer) is replaced first by functions of
    /// the same name, and <see cref="HarmlessScript"/> reads each script before it runs and refuses one with anything else in it.
    /// </summary>
    public sealed class ElevatedScriptRunTests : IDisposable
    {
        private readonly string _root;
        private string ProgramFiles => Path.Combine(_root, "Program Files");

        public ElevatedScriptRunTests()
        {
            string root = Path.Combine(Path.GetTempPath(), "scarlett-elevated-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            // TEMP can be in Windows' short form (RUNNER~1). A full path of a folder that exists has the long names, as PowerShell gives them.
            _root = Path.GetFullPath(root);
        }

        public void Dispose()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }

        private string Add(string path, string text = "keep")
        {
            string file = Path.GetFullPath(Path.Combine(ProgramFiles, path.Replace('/', Path.DirectorySeparatorChar)));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
            return file;
        }

        private void AddOld(string path) => File.SetLastWriteTimeUtc(Add(path), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        /// <summary>The files under Program Files, with forward slashes, in order.</summary>
        private string[] Files() => Directory.GetFiles(ProgramFiles, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(ProgramFiles, f).Replace(Path.DirectorySeparatorChar, '/')).OrderBy(f => f, StringComparer.Ordinal).ToArray();

        private static string[] Sorted(params string[] files) => files.OrderBy(f => f, StringComparer.Ordinal).ToArray();

        private string RunFile => Path.Combine(_root, "run.ps1");

        private static string[] StandIns(string? stubs) => Regex.Matches(stubs ?? "", @"^function ([\w.-]+)", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToArray();

        /// <summary>The script as it runs: Program Files moved to the temporary folder and the stand-ins in place, or it ends at once.</summary>
        private string Prepared(string script, string? stubs) => $$"""
            $env:ProgramFiles = '{{ProgramFiles}}'
            {{stubs}}
            if ($env:ProgramFiles -ne '{{ProgramFiles}}') { exit 97 }
            foreach ($stub in @({{string.Join(", ", StandIns(stubs).Select(s => $"'{s}'"))}})) { if ((Get-Command $stub -ErrorAction SilentlyContinue).CommandType -ne 'Function') { exit 98 } }

            """ + script;

        /// <summary>Checks a script and runs it; returns its exit code and what it printed.</summary>
        private (int Code, string Output) Run(string script, string? stubs = null, string? at = null)
        {
            string file = at ?? RunFile, whole = Prepared(script, stubs);
            string refused = HarmlessScript.Refusals(_root, file, StandIns(stubs), whole)[0];
            Assert.True(refused.Length == 0, "The script was not run: it does something here that could reach past the test's folder.\n" + refused
                + "\nGive the test a stand-in for it (DriverStubs), or, when it can only touch the test's folder, add it to the lists in HarmlessScript.");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, whole, new System.Text.UTF8Encoding(true));
            var (code, output) = TestPowerShell.Run(file, TestPowerShell.Limit);
            Assert.True(code is not (97 or 98), "The stand-ins were not in place, so the script was not run.");
            return (code, output);
        }

        // ── What is refused ──────────────────────────────────────────────

        /// <summary>Only read, never run: each of these would reach past the test's folder, and the message names it.</summary>
        [FactOnWindows]
        public void AScriptThatCouldReachPastTheTestsFolderIsRefused()
        {
            const string stubs = "function pnputil.exe { }\nfunction Add-Type { }";
            const string fine = "if (Test-Path -LiteralPath $env:ProgramFiles) { Get-ChildItem -LiteralPath $env:ProgramFiles -File | Where-Object { $_.Length -gt 5 } | Remove-Item -Force }\n"
                + "$folder = Join-Path $env:ProgramFiles 'Scarlett'\nRemove-Item -LiteralPath $folder -Recurse\n& pnputil.exe /scan-devices | Out-Null\n";
            var refused = new (string Script, string Named)[]
            {
                // Commands nobody made a stand-in for.
                (@"Set-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Scarlett' -Name A -Value 1", "Set-ItemProperty has no stand-in"),
                ("Restart-Service Spooler", "Restart-Service has no stand-in"),
                ("if ($false) { try { Unregister-ScheduledTask -TaskName A } catch { } }", "Unregister-ScheduledTask has no stand-in"),
                ("function Undo { Stop-Computer }", "Stop-Computer has no stand-in"),
                ("\"now: $(Restart-Computer)\"", "Restart-Computer has no stand-in"),
                ("pnputil /scan-devices", "pnputil has no stand-in"),
                ("Invoke-Expression 'exit'", "Invoke-Expression has no stand-in"),
                ("Set-Alias Out-Null Restart-Computer", "Set-Alias has no stand-in"),
                ("rm $folder", "rm has no stand-in"),
                ("New-Object -ComObject Microsoft.Update.Session", "New-Object has no stand-in"),
                ("function pnputil.exe { }", "the stand-in pnputil.exe is missing or defined twice"),
                // Programs past the stand-ins, and names only known when it runs.
                (@"& 'C:\Windows\System32\pnputil.exe' /scan-devices", "started by its path"),
                (@"C:\Windows\System32\pnputil.exe /scan-devices", "started by its path"),
                (@"Microsoft.PowerShell.Management\Restart-Computer", "started by its path"),
                (@"& ""$env:SystemRoot\System32\pnputil.exe"" /scan-devices", "only known when it runs"),
                ("$tool = 'pnputil.exe'\n& $tool /scan-devices", "only known when it runs"),
                ("$tool = 'a.ps1'\n. $tool", "only known when it runs"),
                ("function RunIt([scriptblock]$body) { & $body }\nRunIt $other", "only known when it runs"),
                // .NET.
                ("[IO.Directory]::Delete($folder, $true)", "[IO.Directory]::Delete"),
                ("[Diagnostics.Process]::Start('cmd')", "[Diagnostics.Process]::Start"),
                (@"[Microsoft.Win32.Registry]::LocalMachine.DeleteSubKeyTree('SOFTWARE\Scarlett')", ".DeleteSubKeyTree()"),
                ("(Get-Item -LiteralPath $folder).Delete()", ".Delete()"),
                ("(Get-Item -LiteralPath $folder).Replace('a', 'b')", ".Replace()"),
                ("$name = 'Delete'\n(Get-Item -LiteralPath $folder).$name()", "a method whose name is only known when it runs"),
                ("(Get-Item -LiteralPath $folder).Attributes = 1", "a property set on an object"),
                ("Get-ChildItem -LiteralPath $folder | ForEach-Object Delete", "something other than a { } block"),
                ("[wmiclass]'Win32_Process'", "a conversion to [wmiclass]"),
                // Paths.
                (@"Remove-Item -LiteralPath 'C:\Users' -Recurse", "Remove-Item on a path"),
                (@"Set-Content -LiteralPath 'Env:\Path' -Value ''", "Set-Content on a path"),
                ("Remove-Item -LiteralPath $env:TEMP -Recurse", "Remove-Item on a path"),
                ("Remove-Item -LiteralPath (Split-Path (Split-Path $env:ProgramFiles)) -Recurse", "Remove-Item on a path"),
                (@"Remove-Item -LiteralPath (Join-Path $folder '..\..\..') -Recurse", "Remove-Item on a path"),
                ("Remove-Item -LiteralPath $nobodySetThis -Recurse", "Remove-Item on a path"),
                (@"$folder = 'C:\Users'" + "\nRemove-Item -LiteralPath $folder -Recurse", "Remove-Item on a path"),
                ("function Take($folder) { Remove-Item -LiteralPath $folder -Recurse }", "Remove-Item on a path"),
                ("Remove-Item -LiteralPath 'notes' -Recurse", "Remove-Item on a path"),
                ("Remove-Item * -Recurse", "Remove-Item with a value that has no parameter name"),
                ("Remove-Item -Path $folder", "Remove-Item with -Path"),
                ("$all = @{ LiteralPath = $folder }\nRemove-Item @all", "parameters only known when it runs"),
                ("$folder, $env:TEMP | Remove-Item -Recurse", "Remove-Item doesn't say on what"),
                ("New-Item -ItemType Junction -Path $folder", "something other than a folder"),
                ("'x' > $folder", "output sent to a file"),
                (@"${C:\a.txt} = 'x'", "a variable that is a drive's"),
                (@"$env:ProgramFiles = 'C:\Program Files'", "ProgramFiles must be set once"),
                ("if (", "it doesn't parse"),
            };
            string real = ElevatedScripts.DriverInstall(Path.Combine(_root, "Downloads", "driver.exe"), new string('A', 64));
            string[] said = HarmlessScript.Refusals(_root, RunFile, StandIns(stubs), refused.Select(r => fine + r.Script).Prepend(fine).Select(s => Prepared(s, stubs)).ToArray());
            Assert.True(said[0].Length == 0, "A harmless script was refused:\n" + said[0]);
            var passed = refused.Where((r, i) => !said[i + 1].Contains(r.Named, StringComparison.Ordinal)).Select((r, _) => $"{r.Script}\n    (nothing said \"{r.Named}\")").ToList();
            Assert.True(passed.Count == 0, "These would have run, or were refused for another reason:\n" + string.Join("\n", passed) + "\nWhat was said:\n" + string.Join("\n", said));

            // The same in a real script, which is fine as it is.
            string drivers = DriverStubs(exportWorks: true);
            said = HarmlessScript.Refusals(_root, RunFile, StandIns(drivers), Prepared(real, drivers), Prepared(Regex.Replace(real, @"Discard(?=\r?\n)", "Discard; Restart-Service Spooler"), drivers),
                Prepared(real, drivers.Replace("function Start-Process", "function Start-Other")));
            Assert.True(said[0].Length == 0, "The driver script as it is was refused:\n" + said[0]);
            Assert.Contains("Restart-Service has no stand-in", said[1]);
            Assert.Contains("the stand-in Start-Process is missing", said[2]);
        }

        [FactOnWindows]
        public void AScriptThatNeverEndsIsEndedAndSaidToBe()
        {
            File.WriteAllText(RunFile, "'started'\nStart-Sleep -Seconds 100");
            var limit = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => TestPowerShell.Run(RunFile, TimeSpan.FromSeconds(5)));
            Assert.Contains("run.ps1 was still running after 5 seconds", limit.Message);
        }

        // ── Drivers ──────────────────────────────────────────────────────

        /// <summary>Stands in for everything the driver scripts do to the device. The export leaves one file, or fails.</summary>
        private static string DriverStubs(bool exportWorks) => $$"""
            function Checkpoint-Computer { }
            function Get-CimInstance([string]$Class, [string]$Filter) {
                if ($Class -eq 'Win32_PnPSignedDriver') { [pscustomobject]@{ InfName = 'oem42.inf'; DeviceName = 'AMD Radeon'; DriverVersion = '32.0.1.1' } }
                else { [pscustomobject]@{ HardwareID = @('PCI\VEN_1002&DEV_150E') } }
            }
            function pnputil.exe { if ($args[2] -ne $dir) { exit 95 }; Set-Content -LiteralPath (Join-Path $dir 'oem42.inf') -Value 'PCI\VEN_1002&DEV_150E'; $global:LASTEXITCODE = {{(exportWorks ? 0 : 5)}} }
            function Get-AuthenticodeSignature { [pscustomobject]@{ Status = 'Valid'; SignerCertificate = [pscustomobject]@{ Subject = 'CN=ASUSTeK, O=ASUSTeK Computer Inc., C=TW' } } }
            function Start-Process { [pscustomobject]@{ ExitCode = 0 } }
            function Add-Type { exit 96 }
            """;

        private static string Manifest(string device) => JsonSerializer.Serialize(new { instanceId = device, infFile = "oem1.inf" });

        private static readonly string[] SomebodyElses =
        {
            "Other App/app.exe", "Scarlett/legion-power.ps1", "Scarlett/HidHide/cleanup.ps1", "Scarlett/Drivers/another-run/a.exe", "Scarlett/DriverBackups/note.txt",
            "Scarlett/DriverResults/old.log", "Scarlett/DriverResults/new.txt", "Scarlett/DriverResults/kept/old.txt",
        };

        private void AddDriverFolders()
        {
            foreach (string file in SomebodyElses) AddOld(file);
            Add("Scarlett/DriverResults/new.txt");
            AddOld("Scarlett/DriverResults/old.txt");
        }

        [FactOnWindows]
        public void InstallingADriverTakesOnlyItsCopyOldResultsAndTheSameDevicesBackup()
        {
            AddDriverFolders();
            const string same = "Scarlett/DriverBackups/20260101-000000-00000001", other = "Scarlett/DriverBackups/20260101-000000-00000002",
                garbled = "Scarlett/DriverBackups/20260101-000000-00000003", bare = "Scarlett/DriverBackups/20260101-000000-00000004";
            Add(same + "/backup.json", Manifest(ElevatedScripts.DriverDevice));
            Add(same + "/oem1.inf");
            Add(other + "/backup.json", Manifest(@"PCI\VEN_14C3&DEV_0616\4&2"));
            Add(other + "/oem2.inf");
            Add(garbled + "/backup.json", "{ not json");
            Add(bare + "/oem3.inf");
            string download = Add("../Downloads/driver.exe", "an installer");

            var (code, output) = Run(ElevatedScripts.DriverInstall(download, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(download)))), DriverStubs(exportWorks: true));

            Assert.True(code == 0, output);
            string result = $"Scarlett/DriverResults/{ElevatedScripts.Run:D}.txt";
            Assert.Contains("0=0", File.ReadAllLines(Path.Combine(ProgramFiles, result)));
            var files = Files();
            // The new backup's folder has a name of its own each time.
            var made = files.Where(f => f.StartsWith("Scarlett/DriverBackups/", StringComparison.Ordinal) && !Regex.IsMatch(f, "/(20260101-000000-|note)")).ToList();
            Assert.Equal(new[] { "backup.json", "oem42.inf" }, made.Select(f => f.Split('/')[^1]).OrderBy(f => f, StringComparer.Ordinal));
            Assert.Equal(Sorted(SomebodyElses.Concat(new[] { other + "/backup.json", other + "/oem2.inf", garbled + "/backup.json", bare + "/oem3.inf", result }).ToArray()),
                files.Except(made).ToArray());
            Assert.True(File.Exists(download), "The app's own download went with the checked copy.");
        }

        [FactOnWindows]
        public void ABackupWindowsCouldNotMakeGoesWithoutTheOtherDevices()
        {
            AddDriverFolders();
            const string other = "Scarlett/DriverBackups/20260101-000000-00000002";
            Add(other + "/backup.json", Manifest(@"PCI\VEN_14C3&DEV_0616\4&2"));
            string download = Add("../Downloads/driver.exe", "an installer");

            var (code, output) = Run(ElevatedScripts.DriverInstall(download, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(download)))), DriverStubs(exportWorks: false));

            Assert.True(code == 0, output);
            string result = $"Scarlett/DriverResults/{ElevatedScripts.Run:D}.txt";
            Assert.Contains("0.backup=failed 5", File.ReadAllLines(Path.Combine(ProgramFiles, result)));
            Assert.Equal(Sorted(SomebodyElses.Append(other + "/backup.json").Append(result).ToArray()), Files());
        }

        [FactOnWindows]
        public void ADownloadThatChangedIsRefusedAndOnlyItsCopyGoes()
        {
            AddDriverFolders();
            string download = Add("../Downloads/driver.exe", "not what was checked");

            var (code, output) = Run(ElevatedScripts.DriverInstall(download, new string('A', 64)), DriverStubs(exportWorks: true));

            Assert.True(code == 0, output);
            string result = $"Scarlett/DriverResults/{ElevatedScripts.Run:D}.txt";
            Assert.Contains("0=12", File.ReadAllLines(Path.Combine(ProgramFiles, result)));
            Assert.Equal(Sorted(SomebodyElses.Append(result).ToArray()), Files());
        }

        [FactOnWindows]
        public void PuttingBackADriverThatIsntKeptDeletesOnlyOldResults()
        {
            AddDriverFolders();
            var (code, output) = Run(ElevatedScripts.DriverPutBack, DriverStubs(exportWorks: true));
            Assert.True(code == 41, $"exit code {code}: {output}");
            Assert.Equal(Sorted(SomebodyElses.Append($"Scarlett/DriverResults/{ElevatedScripts.Run:D}.txt").ToArray()), Files());
        }

        // ── The screen-off set-up and HidHide ────────────────────────────

        private const string LogAndFail = "function Log($text) { }\nfunction Fail($code, $why) { \"failed: $why\" }\n";

        /// <summary>The line of a script that starts like this, alone.</summary>
        private static string Line(string script, string start) => script.Split('\n').Select(l => l.Trim()).First(l => l.StartsWith(start, StringComparison.Ordinal));

        /// <summary>The lines from one to another, both included; nothing in them may reach beyond the folder.</summary>
        private static string Part(string script, string first, string last)
        {
            int from = script.IndexOf(first, StringComparison.Ordinal);
            Assert.True(from >= 0, $"The script has no \"{first}\" any more; this test runs the part from there.");
            int to = script.IndexOf(last, from, StringComparison.Ordinal);
            Assert.True(to >= 0, $"The script has no \"{last}\" after \"{first}\" any more.");
            int end = script.IndexOf('\n', to);
            string part = script[from..(end < 0 ? script.Length : end)];
            Assert.DoesNotMatch(@"HKLM|HKCU|Cert:|pnputil|ScheduledTask|Start-Process|Registry", part);
            return part + "\n";
        }

        private static string PanelOffRemoval()
        {
            string script = PanelOffSetupScript.RemoveScript();
            return LogAndFail + Line(script, "$folder = ") + "\n"
                + Part(script, "if (Test-Path -LiteralPath $folder) { Remove-Item", "if ((Test-Path -LiteralPath $parent)");
        }

        [FactOnWindows]
        public void RemovingTheScreenOffSetUpTakesOnlyItsFolder()
        {
            foreach (string file in new[] { "Other App/app.exe", "Scarlett/legion-power.ps1", "Scarlett/VirtualDisplay2/a.txt", "Scarlett/HidHide/cleanup.ps1", "VirtualDisplay/a.txt" }) Add(file);
            Add("Scarlett/VirtualDisplay/switch.ps1");
            Add("Scarlett/VirtualDisplay/more/a.txt");
            var (code, output) = Run(PanelOffRemoval());
            Assert.True(code == 0 && !output.Contains("failed", StringComparison.Ordinal), output);
            Assert.Equal(Sorted("Other App/app.exe", "Scarlett/legion-power.ps1", "Scarlett/VirtualDisplay2/a.txt", "Scarlett/HidHide/cleanup.ps1", "VirtualDisplay/a.txt"), Files());
        }

        [FactOnWindows]
        public void ScarlettsFolderGoesWithTheLastThingInIt()
        {
            Add("Other App/app.exe");
            Add("Scarlett/VirtualDisplay/switch.ps1");
            var (code, output) = Run(PanelOffRemoval());
            Assert.True(code == 0 && !output.Contains("failed", StringComparison.Ordinal), output);
            Assert.Equal(new[] { "Other App" }, Directory.GetDirectories(ProgramFiles).Select(d => Path.GetFileName(d)));
        }

        [FactOnWindows]
        public void AFailedScreenOffSetUpTakesBackItsFilesButNotItsLogs()
        {
            foreach (string file in new[] { "Other App/app.exe", "Scarlett/legion-power.ps1", "Scarlett/VirtualDisplay/setup.log", "Scarlett/VirtualDisplay/setup.old.log" }) Add(file);
            Add("Scarlett/VirtualDisplay/MttVDD.dll");
            Add("Scarlett/VirtualDisplay/more/setup.txt");
            string script = PanelOffSetupScript.SetupBody(@"C:\Assets", @"HANDHELD\player", 1920, 1080)!;
            var (code, output) = Run(Line(script, "$folder = ") + "\n" + Part(script, "Get-ChildItem -LiteralPath $folder -Force", "Remove-Item"));
            Assert.True(code == 0, output);
            Assert.Equal(Sorted("Other App/app.exe", "Scarlett/legion-power.ps1", "Scarlett/VirtualDisplay/setup.log", "Scarlett/VirtualDisplay/setup.old.log"), Files());
        }

        [FactOnWindows]
        public void TheHidHideCleanUpTakesOnlyTheFolderItIsIn()
        {
            foreach (string file in new[] { "Other App/app.exe", "HidHide/HidHideCLI.exe", "Scarlett/legion-power.ps1", "Scarlett/VirtualDisplay/switch.ps1" }) Add(file);
            Add("Scarlett/HidHide/setup.log");
            string script = HidHideSetupScript.CleanupScript;
            var (code, output) = Run(Line(script, "$folder = ") + "\n" + Part(script, "Remove-Item -LiteralPath $folder", "if ((Test-Path -LiteralPath $parent)"),
                at: Path.Combine(ProgramFiles, "Scarlett", "HidHide", "cleanup.ps1"));
            Assert.True(code == 0, output);
            Assert.Equal(Sorted("Other App/app.exe", "HidHide/HidHideCLI.exe", "Scarlett/legion-power.ps1", "Scarlett/VirtualDisplay/switch.ps1"), Files());
        }
    }
}
