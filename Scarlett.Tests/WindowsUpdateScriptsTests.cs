using Scarlett.Services.Drivers;
using Scarlett.Services.WindowsUpdates;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The script that installs Windows updates: what it says, and its steps run by PowerShell with a Windows Update of the test's own.</summary>
    public sealed class WindowsUpdateScriptsTests
    {
        private const string First = "11111111-0000-0000-0000-000000000001", Second = "11111111-0000-0000-0000-000000000002";

        [Fact]
        public void OnlyIdsGoIntoTheScript()
        {
            Assert.Null(WindowsUpdateScripts.Install(Array.Empty<string>(), Guid.Empty, null, 1));
            Assert.Null(WindowsUpdateScripts.Install(new[] { First, "'; Restart-Computer; '" }, Guid.Empty, null, 1));
            Assert.Null(WindowsUpdateScripts.Install(new[] { First }, Guid.Empty, @"C:\Users\o'brien\hold.txt", 1));
            string script = WindowsUpdateScripts.Install(new[] { First, Second }, Guid.Empty, null, 1)!;
            Assert.True(script.IndexOf($"RunItem 0 {{ InstallUpdate '{First}' }}", StringComparison.Ordinal) < script.IndexOf($"RunItem 1 {{ InstallUpdate '{Second}' }}", StringComparison.Ordinal));
        }

        [Fact]
        public void TheScriptNeverRestartsAcceptsTermsOrChangesASetting()
        {
            string script = WindowsUpdateScripts.Install(new[] { First }, Guid.Empty, @"C:\hold.txt", 1)!;
            Assert.DoesNotMatch(new Regex(@"shutdown|Restart-|Stop-Computer|AcceptEula|\bCommit\(|HKLM|HKCU|Set-ItemProperty|Registry|Set-Service|Stop-Service", RegexOptions.IgnoreCase), script);
            // It waits its turn with the drivers' scripts.
            Assert.Contains(DriverScripts.ScriptMutex, script);
        }

        [Fact]
        public void ReadsWhereEachUpdateIs()
        {
            static WindowsUpdateState State(params string[] lines) => WindowsUpdateScripts.StateOf(DriverScripts.ReadResult(lines), 0);
            Assert.Equal(default, State());
            Assert.Equal(new WindowsUpdateState(true, false, false, null, null), State("0=start"));
            Assert.Equal(new WindowsUpdateState(true, false, false, null, null), State("0=start", "0.download=0"));
            Assert.Equal(new WindowsUpdateState(true, false, false, 0.4, null), State("0=start", "0.download=0", "0.download=40"));
            Assert.Equal(new WindowsUpdateState(true, false, true, 0.07, null), State("0=start", "0.download=100", "0.install=7"));
            Assert.Equal(new WindowsUpdateState(true, false, false, null, WindowsUpdateResult.InstalledNeedsRestart), State("0=start", "0.install=100", "0=3010"));
            Assert.True(State("0=held").Held);
            Assert.True(State("0=start", "0=62").Held);
            Assert.Equal(default, State("1=start"));
        }

        [Fact]
        public void OnlyRealFailuresCount()
        {
            Assert.True(WindowsUpdateScripts.Counts(WindowsUpdateResult.InstallFailed));
            Assert.True(WindowsUpdateScripts.Counts(WindowsUpdateResult.DownloadFailed));
            foreach (var r in new[] { WindowsUpdateResult.WindowsBusy, WindowsUpdateResult.RestartFirst, WindowsUpdateResult.Declined, WindowsUpdateResult.Busy, WindowsUpdateResult.NotOffered, WindowsUpdateResult.Installed })
                Assert.False(WindowsUpdateScripts.Counts(r));
            Assert.Equal(WindowsUpdateResult.Declined, WindowsUpdateScripts.ResultOf(DriverScriptResult.Declined));
            Assert.Equal(WindowsUpdateResult.Busy, WindowsUpdateScripts.ResultOf(DriverScriptResult.Busy));
        }

        /// <summary>Windows Update as functions and objects of the test's. What it does is in $wrong, set in front of the script; what it was asked goes to asked.txt.</summary>
        private const string Stubs = """
            $global:test = Split-Path $env:ProgramFiles
            function Asked([string]$what) { Add-Content -LiteralPath (Join-Path $global:test 'asked.txt') -Value $what }
            function Start-Sleep { $global:slept++; if ($global:slept -gt 50) { exit 96 } }
            function Add-Type { if ($global:wrong -eq 'no watcher') { throw 'no compiler' } }
            function Get-CimInstance { exit 95 }
            function pnputil.exe { exit 95 }
            function Checkpoint-Computer { exit 95 }
            function Get-Process([int]$Id) { $global:looked++; if ($Id -ne 4321) { exit 95 }; if ($global:wrong -eq 'gone' -or ($global:wrong -eq 'closed' -and $global:looked -gt 1)) { return }; 'Scarlett' }
            function Ends([int]$code) {
                $one = [pscustomobject]@{ ResultCode = $code; HResult = -2145124318 }
                [pscustomobject]@{ ResultCode = $code; RebootRequired = ($global:wrong -eq 'restart'); One = $one } | Add-Member ScriptMethod GetUpdateResult { $this.One } -PassThru
            }
            function Job {
                $global:looks = 0
                [pscustomobject]@{} | Add-Member ScriptProperty IsCompleted { $global:looks++; $global:looks -gt 2 } -PassThru |
                    Add-Member ScriptMethod GetProgress { [pscustomobject]@{ PercentComplete = $global:looks * 30 } } -PassThru | Add-Member ScriptMethod CleanUp { } -PassThru
            }
            function Downloads { Asked 'download'; if ($global:wrong -eq 'held') { Set-Content -LiteralPath (Join-Path $global:test 'hold.txt') -Value 'x' }; Ends $(if ($global:wrong -eq 'download') { 4 } else { 2 }) }
            function Installs {
                Asked 'install'
                if ($global:wrong -eq 'busy' -or $global:wrong -eq 'due') { [Runtime.InteropServices.Marshal]::ThrowExceptionForHR(-2145124330) }
                Ends $(if ($global:wrong -eq 'install') { 4 } else { 2 })
            }
            function Update {
                [pscustomobject]@{
                    Identity = [pscustomobject]@{ UpdateID = '11111111-0000-0000-0000-000000000001' }; IsInstalled = $false
                    Type = $(if ($global:wrong -eq 'driver') { 2 } else { 1 }); EulaAccepted = ($global:wrong -ne 'terms'); IsDownloaded = ($global:wrong -eq 'there already')
                    Categories = @([pscustomobject]@{ CategoryID = $(if ($global:wrong -eq 'version') { '3689bdc8-b205-4af4-8d4a-a63924c5e9d5' } else { 'other' }) })
                    InstallationBehavior = [pscustomobject]@{ CanRequestUserInput = ($global:wrong -eq 'questions') }
                }
            }
            function New-Object {
                $what = "$($args[-1])"
                if ($args[0] -eq 'Threading.Mutex') { [pscustomobject]@{} | Add-Member ScriptMethod WaitOne { $true } -PassThru }
                elseif ($what -eq 'ScarlettUpdateWatcher') { 'a watcher' }
                elseif ($what -eq 'Microsoft.Update.SystemInfo') { [pscustomobject]@{ RebootRequired = ($global:wrong -eq 'due') } }
                elseif ($what -eq 'Microsoft.Update.UpdateColl') { [pscustomobject]@{} | Add-Member ScriptMethod Add { 0 } -PassThru }
                elseif ($what -eq 'Microsoft.Update.Session') {
                    [pscustomobject]@{ ClientApplicationID = '' } |
                        Add-Member ScriptMethod CreateUpdateSearcher { [pscustomobject]@{} | Add-Member ScriptMethod Search { [pscustomobject]@{ Updates = $(if ($global:wrong -eq 'not offered') { @() } else { @(Update) }) } } -PassThru } -PassThru |
                        Add-Member ScriptMethod CreateUpdateDownloader {
                            [pscustomobject]@{ Updates = $null } | Add-Member ScriptMethod BeginDownload { if ($global:wrong -eq 'no percentages') { [Runtime.InteropServices.Marshal]::ThrowExceptionForHR(-2147467262) }; Job } -PassThru |
                                Add-Member ScriptMethod EndDownload { Downloads } -PassThru | Add-Member ScriptMethod Download { Asked 'plain'; Downloads } -PassThru
                        } -PassThru |
                        Add-Member ScriptMethod CreateUpdateInstaller {
                            [pscustomobject]@{ Updates = $null; AllowSourcePrompts = $true; ForceQuiet = $false; RebootRequiredBeforeInstallation = ($global:wrong -eq 'before'); IsBusy = $false } |
                                Add-Member ScriptMethod BeginInstall { if ($global:wrong -eq 'no percentages') { [Runtime.InteropServices.Marshal]::ThrowExceptionForHR(-2147467262) }; Job } -PassThru |
                                Add-Member ScriptMethod EndInstall { Installs } -PassThru | Add-Member ScriptMethod Install { Asked 'plain'; Installs } -PassThru
                        } -PassThru
                }
                else { exit 94 }
            }
            """;

        [FactOnWindows]
        public void AnUpdateIsInstalledOnlyWhenItMayBe()
        {
            var cases = new[]
            {
                new Case("nothing", 0, "download,install"),
                new Case("restart", 3010, "download,install"),
                new Case("there already", 0, "install"),
                new Case("no watcher", 0, "plain,download,plain,install"), // without percentages it installs all the same
                new Case("no percentages", 0, "plain,download,plain,install"),
                new Case("not offered", 31, ""),
                new Case("driver", 32, ""),
                new Case("version", 32, ""),
                new Case("terms", 33, ""),
                new Case("questions", 33, ""),
                new Case("download", 34, "download"),
                new Case("held", 62, "download"),                           // a game started while it came down
                new Case("gone", 62, ""),                                   // Scarlett closed: nobody would hold it back for a game
                new Case("closed", 62, "download"),
                new Case("before", 60, "download"),
                new Case("install", 20, "download,install"),
                new Case("busy", 61, "download,install"),                   // Windows refused: its own install runs
                new Case("due", 60, "download,install"),                    // Windows refused: its restart is due
            };
            try
            {
                var ran = HarmlessScript.RunInFolders(Stubs, cases.Select(c => (c.Root, c.Script())).ToArray());
                Assert.All(cases.Zip(ran), c => c.First.Check(c.Second.Code, c.Second.Output));
            }
            finally { foreach (var c in cases) c.Dispose(); }
        }

        private sealed class Case(string GoesWrong, int Code, string Asks) : ScriptFolder
        {
            internal string Root => _root;
            public override string ToString() => $"what goes wrong: {GoesWrong}";

            internal string Script()
            {
                Directory.CreateDirectory(ProgramFiles);
                return $"$global:wrong = '{GoesWrong}'\n" + WindowsUpdateScripts.Install(new[] { First }, ElevatedScripts.Run, Path.Combine(_root, "hold.txt"), 4321);
            }

            internal void Check(int exit, string output)
            {
                string file = Path.Combine(ProgramFiles, "Scarlett", "DriverResults", $"{ElevatedScripts.Run:D}.txt");
                var said = File.Exists(file) ? File.ReadAllLines(file) : Array.Empty<string>();
                string all = $"exit code {exit}: {output}\n{string.Join("\n", said)}";
                Assert.True(exit == 0 && said.Length > 0 && said[^1] == $"0={Code}", all);
                string log = Path.Combine(_root, "asked.txt");
                Assert.True(Asks == (File.Exists(log) ? string.Join(",", File.ReadAllLines(log)) : ""), all);
                if (GoesWrong == "nothing")
                {
                    Assert.Contains("0.download=30", said);
                    Assert.Contains("0.install=30", said);
                }
                if (GoesWrong is "busy" or "due") Assert.Contains("0.hresult=0x80240016", said);
            }
        }
    }
}
