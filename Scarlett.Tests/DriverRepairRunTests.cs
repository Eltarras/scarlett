using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// The graphics driver's repair, the one script that takes a working driver off the device, run for real by PowerShell in a
    /// temporary folder. Windows' driver store, the device and the maker's package are functions of the test's, which note what
    /// the script asks for; <see cref="HarmlessScript"/> refuses anything else.
    /// </summary>
    public sealed class DriverRepairRunTests : ScriptFolder
    {
        private const string Device = ElevatedScripts.DriverDevice, Id = @"PCI\VEN_1002&DEV_150E", OtherId = @"PCI\VEN_1002&DEV_7480";
        private const string DisplayClass = "4d36e968-e325-11ce-bfc1-08002be10318", SoundClass = "4d36e96c-e325-11ce-bfc1-08002be10318";
        private const string Amd = "Advanced Micro Devices, Inc.";

        /// <summary>The packages in Windows' store, oem42.inf in use. Only the first two are AMD's display drivers for this device alone.</summary>
        private static readonly (string Name, string Provider, string Class, string[] Ids)[] Store =
        {
            ("oem40.inf", Amd, DisplayClass, new[] { Id }),
            ("oem42.inf", Amd, DisplayClass, new[] { Id }),
            ("oem44.inf", Amd, DisplayClass, new[] { OtherId }),
            ("oem45.inf", "Somebody Else", DisplayClass, new[] { Id }),
            ("oem46.inf", Amd, SoundClass, new[] { Id }),
            ("oem47.inf", Amd, DisplayClass, new[] { Id, OtherId }), // the other graphics device uses this one
            ("oem49.inf", Amd, DisplayClass, new[] { Id + "&SUBSYS_1" }),
        };

        private static string Inf(string deviceClass, params string[] ids) =>
            $"[Version]\r\nClassGUID = {{{deviceClass}}}\r\nDriverVer = 01/02/2026,32.0.1.2\r\n[SourceDisksFiles]\r\nnew.sys = 1\r\n[Models]\r\n" + string.Concat(ids.Select(i => $"%Name% = Install, {i}\r\n"));

        private string Beside(string path, string text)
        {
            string file = Path.Combine(_root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
            return file;
        }

        private static string Quoted(string text) => "'" + text.Replace("'", "''") + "'";

        private string Stubs(string goesWrong)
        {
            string stored = string.Join("\n", Store.Select(d => $"[pscustomobject]@{{ Driver = '{d.Name}'; ProviderName = '{d.Provider}'; Version = '1'; OriginalFileName = {Quoted(Beside(Path.Combine("store", d.Name), Inf(d.Class, d.Ids)))} }}"));
            foreach (string file in new[] { "new.cat", "new.sys" }) Beside(Path.Combine("package", file), "x");
            Beside(Path.Combine("package", "new.inf"), Inf(DisplayClass, Id));
            return $$"""
                $global:on = 'oem42.inf'
                $global:onVersion = '32.0.1.1'
                function Checkpoint-Computer { }
                function Start-Sleep { }
                function Add-Type { }
                function taskkill.exe { exit 93 }
                function New-Object {
                    if ($args[0] -eq 'IO.DriveInfo') { [pscustomobject]@{ AvailableFreeSpace = 100GB } }
                    elseif ($args[0] -eq 'Threading.Mutex') { [pscustomobject]@{} | Add-Member ScriptMethod WaitOne { $true } -PassThru }
                    else { exit 94 }
                }
                function Get-AuthenticodeSignature { [pscustomobject]@{ Status = 'Valid'; SignerCertificate = [pscustomobject]@{ Subject = 'CN=AMD, O=Advanced Micro Devices Inc., C=US' } } }
                function Get-CimInstance([string]$Class, [string]$Filter) {
                    if ($Class -eq 'Win32_PnPSignedDriver') { [pscustomobject]@{ InfName = $global:on; DeviceName = 'AMD Radeon'; DriverVersion = $global:onVersion } }
                    else { [pscustomobject]@{ HardwareID = @('{{Id}}'); CompatibleID = @('PCI\VEN_1002'); ConfigManagerErrorCode = 0 } }
                }
                function Get-WindowsDriver {
                    {{stored}}
                }
                function Get-PnpDevice { [pscustomobject]@{ InstanceId = '{{Device}}' }; [pscustomobject]@{ InstanceId = '{{OtherId}}\6&1' } }
                function Get-PnpDeviceProperty { [pscustomobject]@{ Data = '{{(goesWrong == "shared" ? "oem42.inf" : "oem47.inf")}}' } }
                function Start-Process([string]$FilePath, [string]$ArgumentList, [switch]$PassThru, [string]$WindowStyle) {
                    if ($ArgumentList -notlike '*/EXTRACT=YES*') { exit 95 }
                    New-Item -ItemType Directory -Path $open -Force | Out-Null
                    foreach ($f in @('new.inf', 'new.cat', 'new.sys')) { Copy-Item -LiteralPath (Join-Path {{Quoted(Path.Combine(_root, "package"))}} $f) -Destination (Join-Path $open $f) }
                    [pscustomobject]@{ ExitCode = {{(goesWrong == "not unpacked" ? 1 : 0)}}; Handle = 1 } | Add-Member ScriptMethod WaitForExit { $true } -PassThru
                }
                function pnputil.exe {
                    Add-Content -LiteralPath {{Quoted(Path.Combine(_root, "pnputil.txt"))}} -Value "$args"
                    $global:LASTEXITCODE = 0
                    if ($args[0] -eq '/export-driver') {
                        if ($args[2] -ne $dir) { exit 95 }
                        Copy-Item -LiteralPath {{Quoted(Path.Combine(_root, "store", "oem42.inf"))}} -Destination (Join-Path $dir 'oem42.inf')
                    }
                    elseif ($args[0] -eq '/delete-driver' -and $args[1] -eq 'oem42.inf') {
                        if ({{(goesWrong == "not removed" ? "$true" : "$false")}}) { $global:LASTEXITCODE = 5 } else { $global:on = 'display.inf'; $global:onVersion = '10.0' }
                    }
                    elseif ($args[0] -eq '/add-driver' -and $args[1] -notlike '*\open\new.inf') { $global:on = 'oem42.inf'; $global:onVersion = '32.0.1.1' }
                    elseif ($args[0] -eq '/add-driver' -and {{(goesWrong == "refused" ? "$true" : "$false")}}) { $global:LASTEXITCODE = 1 }
                    elseif ($args[0] -eq '/add-driver') { $global:on = 'oem48.inf'; $global:onVersion = '32.0.1.2' }
                }
                """;
        }

        /// <param name="removes">The deleting had begun: AMD's other display driver for this device, then the one in use. Otherwise nothing was deleted.</param>
        /// <param name="keeps">This run's copy of the driver that was in use is still there.</param>
        [TheoryOnWindows]
        [InlineData("nothing", 0, true, false)]
        [InlineData("refused", 21, true, true)]       // the kept copy is back on the device
        [InlineData("not removed", 54, true, false)]  // still in use, and works
        [InlineData("held", 55, false, false)]        // Scarlett asked it to stop
        [InlineData("shared", 53, false, false)]      // another graphics device uses the same driver
        [InlineData("not unpacked", 50, false, false)]
        public void ARepairDeletesOnlyThisDevicesDriversAndNoneBeforeAllIsReady(string goesWrong, int code, bool removes, bool keeps)
        {
            AddDriverFolders();
            const string backups = "Scarlett/DriverBackups/20260101-000000-0000000";
            Add(backups + "1/backup.json", Manifest(Device, "32.0.1.1"));                                      // the driver in use, kept before
            var stay = new[] { backups + "2/backup.json", backups + "3/backup.json", backups + "4/backup.json" };
            Add(stay[0], Manifest(Device, "31.0.0.1"));
            Add(stay[1], Manifest(OtherId + @"\6&1", "32.0.1.1"));
            Add(stay[2], "{ not json");
            string download = Beside(Path.Combine("Downloads", "driver.exe"), "an installer"), hold = Path.Combine(_root, "Downloads", "hold.txt");
            if (goesWrong == "held") File.WriteAllText(hold, "");

            var (exit, output) = HarmlessScript.Run(_root, ElevatedScripts.DriverRepair(download, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(download))), hold), Stubs(goesWrong));

            string result = $"Scarlett/DriverResults/{ElevatedScripts.Run:D}.txt", said = string.Join("\n", File.ReadAllLines(Path.Combine(ProgramFiles, result)));
            Assert.True(exit == code, $"exit code {exit} instead of {code}: {output}\n{said}");
            string log = Path.Combine(_root, "pnputil.txt");
            var asked = File.Exists(log) ? File.ReadAllLines(log) : Array.Empty<string>();
            Assert.Equal(removes ? new[] { "/delete-driver oem40.inf", "/delete-driver oem42.inf /uninstall /force" } : Array.Empty<string>(),
                asked.Where(a => a.StartsWith("/delete-driver", StringComparison.Ordinal)));
            if (removes) Assert.StartsWith("/export-driver oem42.inf", asked[0]);
            var files = Files();
            var made = files.Where(f => f.StartsWith("Scarlett/DriverBackups/", StringComparison.Ordinal) && !Regex.IsMatch(f, "/(20260101-000000-|note)")).ToList();
            Assert.Equal(keeps ? new[] { "backup.json", "oem42.inf" } : Array.Empty<string>(), made.Select(f => f.Split('/')[^1]).OrderBy(f => f, StringComparer.Ordinal));
            // The earlier copy of the same driver goes once this run has its own, and not before.
            bool copied = asked.Any(a => a.StartsWith("/export-driver", StringComparison.Ordinal));
            Assert.Equal(Sorted(SomebodyElses.Concat(stay).Append(result).Concat(copied ? Array.Empty<string>() : new[] { backups + "1/backup.json" })), files.Except(made));
            Assert.True(File.Exists(download), "The app's own download went with the checked copy.");
        }
    }
}
