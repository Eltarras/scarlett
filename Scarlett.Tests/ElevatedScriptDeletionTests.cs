using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>
    /// What Scarlett's administrator scripts may delete. Run as administrator, one wrong path takes somebody's files, so every
    /// removal in every script is on a reviewed list here with what it takes, and every variable in it holds only the reviewed
    /// values, back to a constant or to Program Files. <see cref="ElevatedScriptRunTests"/> runs the ones that delete folders.
    /// </summary>
    public sealed class ElevatedScriptDeletionTests
    {
        /// <param name="Builder">The source file that builds the script.</param>
        /// <param name="Statement">The removal as the script has it, with the pipeline that feeds it.</param>
        /// <param name="Takes">What goes, and why that is Scarlett's to take.</param>
        /// <param name="Source">For a removal of "$_": the variable whose contents it goes through.</param>
        private sealed record Reviewed(string Builder, string Statement, string Takes, string? Source = null);

        private const string Drivers = "DriverScripts.cs", PanelOff = "PanelOffSetupScript.cs", HidHide = "HidHideSetupScript.cs";
        private const string GameBarSlot = @"Remove-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\GamingConfiguration' OEMGameBarWidget -ErrorAction SilentlyContinue";

        private static readonly Reviewed[] List =
        {
            new("ArmouryCrateScripts.cs", GameBarSlot, "Game Bar's device slot, one value, where the maker has no widget to put back"),
            new("LegionScripts.cs", GameBarSlot, "the same value on a Legion Go"),
            new("LegionScripts.cs", "Remove-Item -LiteralPath $helper -Force -ErrorAction SilentlyContinue", "Scarlett's own helper script, one file"),
            new("FpsSetup.cs", "Remove-ItemProperty -LiteralPath $ftKey -Name $ftName", "a trace rule this run wrote where there was none"),
            new("PowerButtonAccess.cs", "Remove-ItemProperty -LiteralPath $ftKey -Name $ftName", "the same, inside the set-up"),

            new(Drivers, "Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue", "the checked copy of one driver's installer, in a folder named after this run"),
            new(Drivers, "Get-ChildItem -LiteralPath $results -Filter *.txt -File -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -lt (Get-Date).AddDays(-14) } | Remove-Item -Force -ErrorAction SilentlyContinue",
                "result files of runs over two weeks old"),
            new(Drivers, "Remove-Item -LiteralPath $_.FullName -Recurse -Force", "the kept driver of the same device, before the new one is kept", Source: "backups"),
            new(Drivers, "Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue", "the backup folder this run just made, when Windows couldn't fill it"),

            new(PanelOff, "'/delete-driver', $package, '/uninstall'", "the virtual display's own driver package"),
            new(PanelOff, @"Remove-Item -LiteralPath ""Cert:\LocalMachine\TrustedPublisher\$thumbprint"" -ErrorAction SilentlyContinue", "the pinned signer, when this run added it"),
            new(PanelOff, "Remove-Item -LiteralPath $certPath", "the pinned signer, when the set-up recorded adding it"),
            new(PanelOff, "Remove-ItemProperty -LiteralPath $markerKey -Name 'CertificateAdded' -ErrorAction SilentlyContinue", "a value of Scarlett's record"),
            new(PanelOff, "Remove-ItemProperty -LiteralPath $markerKey -Name 'DriverVersion', 'Layout' -ErrorAction SilentlyContinue", "values of Scarlett's record"),
            new(PanelOff, "Remove-ItemProperty -LiteralPath $vendorKey -Name 'VDDPATH' -ErrorAction SilentlyContinue", "the driver's settings path this run wrote"),
            new(PanelOff, "Remove-ItemProperty -LiteralPath $vendorKey -Name 'VDDPATH'", "the driver's settings path, when it is Scarlett's folder"),
            new(PanelOff, "RemoveEmptyKey $vendorKey", "the driver's key, only when nothing is in it"),
            new(PanelOff, "RemoveEmptyKey (Split-Path $vendorKey)", "the key above it, only when nothing is in it"),
            new(PanelOff, "Remove-Item -LiteralPath $path", "an empty registry key, without -Recurse (RemoveEmptyKey)"),
            new(PanelOff, "Get-ChildItem -LiteralPath $folder -Force | Where-Object { $_.Name -notlike 'setup*.log' } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue",
                "what a failed set-up put in its own folder, but not its log"),
            new(PanelOff, "Remove-Item -LiteralPath $folder -Recurse -Force", "the set-up's own folder"),
            new(PanelOff, "Remove-Item -LiteralPath $parent -Force", @"Program Files\Scarlett, only when it is empty"),
            new(PanelOff, "Remove-Item -LiteralPath $markerKey -Recurse -Force", "Scarlett's record of the set-up"),

            new(HidHide, "Remove-Item -LiteralPath $copy -Force -ErrorAction SilentlyContinue", "the checked copy of HidHide's installer, one file"),
            new(HidHide, "Remove-Item -LiteralPath (Join-Path $folder 'HidHide_1.5.230_x64.exe') -Force -ErrorAction SilentlyContinue", "the same copy, left by an earlier run"),
            new(HidHide, @"Remove-Item -LiteralPath 'HKLM:\SOFTWARE\Scarlett\HidHide' -Recurse -Force -ErrorAction SilentlyContinue", "Scarlett's record of the set-up"),
            new(HidHide, "Remove-Item -LiteralPath $logFile -Force", "the clean-up's own log, once it is long"),
            new(HidHide, "Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue", "the folder the clean-up script itself is in"),
            new(HidHide, "Remove-Item -LiteralPath $parent -Force -ErrorAction SilentlyContinue", @"Program Files\Scarlett, only when it is empty"),
            new(HidHide, "$key.DeleteValue('InstalledAt', $false)", "a value of Scarlett's record"),
            new(HidHide, "$key.DeleteValue('InstalledVersion', $false)", "a value of Scarlett's record"),
            new(HidHide, "$key.DeleteValue('WasInEffect', $false)", "a value of Scarlett's record"),
        };

        /// <summary>Every value a variable in a removal may have, by builder. "parameter": the function's callers are reviewed above.</summary>
        private static readonly Dictionary<string, Dictionary<string, string[]>> Values = new()
        {
            ["LegionScripts.cs"] = new() { ["helper"] = new[] { @"'C:\Program Files\Scarlett\legion-power.ps1'" } },
            ["FpsSetup.cs"] = TraceRule,
            ["PowerButtonAccess.cs"] = TraceRule,
            [Drivers] = new()
            {
                ["root"] = new[] { "Join-Path $env:ProgramFiles 'Scarlett'" },
                ["staging"] = new[] { "Join-Path $root 'Drivers'" },
                ["backups"] = new[] { "Join-Path $root 'DriverBackups'" },
                ["results"] = new[] { "Join-Path $root 'DriverResults'" },
                ["stage"] = new[] { "Join-Path $staging \"$run-$item\"" },
                ["run"] = new[] { "'11111111-2222-3333-4444-555555555555'" },
                ["item"] = new[] { "0", "$n" },
                ["n"] = new[] { "parameter" },
                ["dir"] = new[] { "Join-Path $backups ((Get-Date).ToString('yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8))" },
            },
            [PanelOff] = new()
            {
                ["folder"] = new[] { @"Join-Path $env:ProgramFiles 'Scarlett\VirtualDisplay'" },
                ["parent"] = new[] { "Split-Path $folder" },
                ["markerKey"] = new[] { @"'HKLM:\SOFTWARE\Scarlett\VirtualDisplay'" },
                ["vendorKey"] = new[] { @"'HKLM:\SOFTWARE\MikeTheTech\VirtualDisplayDriver'" },
                ["thumbprint"] = new[] { "'3CF8CF26D8BA266C3A483AB7D26D4A818E317D76'" },
                ["certPath"] = new[] { @"""Cert:\LocalMachine\TrustedPublisher\$thumbprint""" },
                ["package"] = new[] { "in $did.Packages", "in @(MttPackages)" },
                // The removal also reads VDDPATH into a $path of its own, which RemoveEmptyKey's parameter hides.
                ["path"] = new[] { "parameter", "(Get-Item -LiteralPath $vendorKey).GetValue('VDDPATH')" },
            },
            [HidHide] = new()
            {
                ["folder"] = new[] { @"Join-Path $env:ProgramFiles 'Scarlett\HidHide'", "$PSScriptRoot" },
                ["parent"] = new[] { "Split-Path $folder" },
                ["copy"] = new[] { "$null", "Join-Path $folder 'HidHide_1.5.230_x64.exe'" },
                ["logFile"] = new[] { "Join-Path $folder 'cleanup.log'" },
                ["key"] = new[] { @"[Microsoft.Win32.Registry]::LocalMachine.CreateSubKey('SOFTWARE\Scarlett\HidHide')" },
            },
        };

        private static Dictionary<string, string[]> TraceRule => new()
        {
            ["ftKey"] = new[] { @"'HKLM:\SYSTEM\CurrentControlSet\Control\WMI\Security'" },
            ["ftName"] = new[] { "[string]$ftRule.Key" },
        };

        // PowerShell's own, and the record of what a run added (which is what its undo takes back).
        private static readonly string[] Given = { "_", "null", "false", "true", "PSScriptRoot", "did", "ftRule" };

        private const string WhatToDo = "\nIf it is meant, check that it can only take what Scarlett put there, then add it to the list in ElevatedScriptDeletionTests"
            + " with what it takes, and run it beside other files in ElevatedScriptRunTests when it deletes a folder.";

        [Fact]
        public void EveryRemovalInAnAdministratorScriptIsReviewed()
        {
            var problems = new List<string>();
            foreach (var script in ElevatedScripts.All)
                foreach (var (statement, line) in ElevatedScripts.Removals(script.Text))
                {
                    if (List.Any(r => r.Builder == script.Builder && r.Statement == statement)) continue;
                    problems.Add($"{script.Builder}, {script.Name}: a removal nobody reviewed: {statement}\n    in: {line}");
                }
            Assert.True(problems.Count == 0, string.Join("\n", problems.Distinct()) + WhatToDo);

            var gone = List.Where(r => !ElevatedScripts.All.Any(s => r.Builder == s.Builder && ElevatedScripts.Removals(s.Text).Any(x => x.Statement == r.Statement))).ToList();
            Assert.True(gone.Count == 0, "No script has these removals any more; take them off the list in ElevatedScriptDeletionTests:\n"
                + string.Join("\n", gone.Select(r => $"{r.Builder}: {r.Statement}")));
        }

        [Fact]
        public void EveryRemovalNamesALiteralPathThatHoldsOnlyReviewedValues()
        {
            var problems = new List<string>();
            foreach (var script in ElevatedScripts.All)
                foreach (var (statement, line) in ElevatedScripts.Removals(script.Text))
                {
                    string at = $"{script.Builder}, {script.Name}: \"{statement}\"";
                    // Without -LiteralPath a [ or * in a path is a pattern. A registry value's constant key has neither.
                    if (Regex.IsMatch(statement, @"^(Remove-Item|Get-ChildItem)\b") && !statement.Contains(" -LiteralPath ", StringComparison.Ordinal))
                        problems.Add($"{at} doesn't use -LiteralPath, so a path with [ ] or * in it takes other files too");
                    var reviewed = List.FirstOrDefault(r => r.Builder == script.Builder && r.Statement == statement);
                    var next = new Queue<string>(VariablesIn(statement));
                    if (reviewed?.Source is { } source) next.Enqueue(source);
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    while (next.TryDequeue(out var variable))
                    {
                        if (Given.Contains(variable, StringComparer.OrdinalIgnoreCase) || !seen.Add(variable)) continue;
                        var allowed = Values.GetValueOrDefault(script.Builder)?.GetValueOrDefault(variable) ?? Array.Empty<string>();
                        var values = ElevatedScripts.ValuesOf(script.Text, variable).ToList();
                        if (values.Count == 0) problems.Add($"{at}: ${variable} is never set in the script, so what goes is unknown");
                        foreach (var value in values)
                        {
                            if (!allowed.Contains(value)) problems.Add($"{at}: ${variable} can be {value}, which nobody reviewed");
                            foreach (var inside in VariablesIn(value)) next.Enqueue(inside);
                        }
                    }
                }
            Assert.True(problems.Count == 0, string.Join("\n", problems.Distinct()) + WhatToDo);
        }

        private static IEnumerable<string> VariablesIn(string text) =>
            Regex.Matches(text, @"\$(?:script:|global:)?([A-Za-z_]\w*)\b(?!:)").Select(m => m.Groups[1].Value);

        // ── Nothing builds a script unseen ───────────────────────────────

        /// <summary>The files with PowerShell in them. True: builds scripts that <see cref="ElevatedScripts"/> has. False: only starts one, or has a line or two of its own that remove nothing.</summary>
        private static readonly Dictionary<string, bool> PowerShellFiles = new(StringComparer.Ordinal)
        {
            ["Scarlett/Services/Devices/HidHide/HidHideSetup.cs"] = false,
            ["Scarlett/Services/Devices/HidHide/HidHideSetupScript.cs"] = true,
            ["Scarlett/Services/Drivers/DriverScripts.cs"] = true,
            ["Scarlett/Services/Drivers/DriverUpdates.cs"] = false,
            ["Scarlett/Services/ElevatedCommand.cs"] = true,
            ["Scarlett/Services/FpsService.cs"] = false,
            ["Scarlett/Services/FpsSetup.cs"] = true,
            ["Scarlett/Services/GamepadRestart.cs"] = false,
            ["Scarlett/Services/GamepadRestartScript.cs"] = true,
            ["Scarlett/Services/Power/ArmouryCrateScripts.cs"] = true,
            ["Scarlett/Services/Power/ArmouryCrateServices.cs"] = false,
            ["Scarlett/Services/Power/ControlSoftware.cs"] = true,
            ["Scarlett/Services/Power/LegionScripts.cs"] = true,
            ["Scarlett/Services/Power/ServiceScripts.cs"] = true,
            ["Scarlett/Services/Sleep/PanelOffSetup.cs"] = false,
            ["Scarlett/Services/Sleep/PanelOffSetupScript.cs"] = true,
            ["Scarlett/Services/Sleep/PowerButtonAccess.cs"] = true,
            ["Installer/Setup.cs"] = false,
        };

        private static readonly Regex PowerShell = new(
            @"\$ErrorActionPreference|-LiteralPath|Out-Null|ElevatedCommand\.|(powershell|pwsh|cmd)\.exe""|Verb\s*=\s*""runas"""
            + @"|\b(Get|Set|New|Remove|Start|Stop|Copy|Move|Clear|Register|Unregister|Enable|Disable)-(Item|ItemProperty|ChildItem|Content|Process|Service|ScheduledTask|CimInstance|WmiObject|AppxPackage|PnpDevice)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        [Fact]
        public void EveryFileWithPowerShellInItIsKnown()
        {
            var found = ElevatedScripts.Sources().Where(f => f.Lines.Any(PowerShell.IsMatch)).Select(f => f.Path).ToList();
            var unknown = found.Where(f => !PowerShellFiles.ContainsKey(f)).ToList();
            Assert.True(unknown.Count == 0, "These files build or start a PowerShell script that no test looks at:\n" + string.Join("\n", unknown)
                + "\nAdd each to PowerShellFiles in ElevatedScriptDeletionTests, and every script it builds to ElevatedScripts.");
            foreach (var (file, builds) in PowerShellFiles)
            {
                Assert.True(found.Contains(file), $"{file} has no PowerShell in it any more; take it off the list in ElevatedScriptDeletionTests.");
                Assert.True(!builds || ElevatedScripts.All.Any(s => file.EndsWith("/" + s.Builder, StringComparison.Ordinal)), $"{file} builds scripts, but ElevatedScripts has none of them.");
            }
        }

        /// <summary>
        /// A removal written in a builder that none of the listed scripts has (a variant nobody added to ElevatedScripts)
        /// would pass the tests above unseen, and so would one in a file that isn't a builder.
        /// </summary>
        [Fact]
        public void EveryRemovalInTheSourceIsInAScriptTheTestsRead()
        {
            var problems = new List<string>();
            foreach (var (path, lines) in ElevatedScripts.Sources().Where(f => PowerShellFiles.ContainsKey(f.Path)))
            {
                var scripts = ElevatedScripts.All.Where(s => path.EndsWith("/" + s.Builder, StringComparison.Ordinal)).ToList();
                foreach (string line in lines.Where(l => !l.StartsWith('#')))
                    foreach (Match m in ElevatedScripts.Removal.Matches(line))
                    {
                        if (Regex.IsMatch(m.Value, @"^\[|^\$\w+\.") && !PowerShellFiles[path]) continue;
                        // Up to the first value the C# puts in, which the script has filled in.
                        string start = line[m.Index..].Split('{')[0];
                        if (!scripts.Any(s => s.Text.Contains(start, StringComparison.Ordinal))) problems.Add($"{path}: {line}");
                    }
            }
            Assert.True(problems.Count == 0, "No script in ElevatedScripts has these removals, so nothing checks what they take:\n" + string.Join("\n", problems)
                + "\nAdd the script (or the variant) that has them to ElevatedScripts.");
        }
    }
}
