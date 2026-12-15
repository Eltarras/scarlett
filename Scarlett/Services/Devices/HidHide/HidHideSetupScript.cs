using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Scarlett.Services.Sleep;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// The steps of the HidHide set-up, in order. Each is the script's exit code when it fails, so the log and the result
    /// say where it stopped (<see cref="HidHideSetupRules.SetUpResult"/>).
    /// </summary>
    internal enum HidHideSetupStep
    {
        Done = 0,
        /// <summary>Not a 64-bit Windows on x64: the bundled installer is built for nothing else. Nothing changed.</summary>
        Architecture = 10,
        Folder = 11,
        Copy = 12,
        /// <summary>The copy isn't the pinned file, or isn't signed by the pinned signer. Nothing was run.</summary>
        Verify = 13,
        /// <summary>HidHide's settings couldn't be read through its tool.</summary>
        Read = 14,
        /// <summary>Another app's entries are in HidHide's settings (read again inside the script). Nothing changed.</summary>
        InUse = 15,
        /// <summary>HidHide's installer gave an exit code other than 0 or 3010.</summary>
        Install = 16,
        /// <summary>After the installer, HidHide's tool doesn't answer: the installer rolled back.</summary>
        Tool = 17,
        Configure = 18,
        /// <summary>The start-up clean-up task (or its script) couldn't be put in place.</summary>
        Cleanup = 19,
        Record = 20,
        Unexpected = 29,
    }

    /// <summary>The steps of the removal; each is its exit code when it fails.</summary>
    internal enum HidHideRemoveStep
    {
        Done = 0,
        Folder = 40,
        Read = 41,
        Configure = 42,
        Record = 43,
        Cleanup = 44,
        /// <summary>Scarlett's entries are out and recorded as removed, but HidHide's uninstaller didn't finish.</summary>
        Uninstall = 45,
        Unexpected = 49,
    }

    /// <summary>
    /// The PowerShell of the HidHide set-up (<see cref="HidHideSetup"/>): the set-up, its removal, and the clean-up the
    /// start-up task runs. Windows PowerShell 5.1, run elevated through <see cref="ElevatedCommand"/>, which puts the
    /// script on the command line (compressed) rather than in a file any program could change. Free of Windows calls so
    /// the texts can be checked anywhere.
    /// <para>
    /// The installer is used only from a folder only administrators can write to (Program Files\Scarlett\HidHide, as the
    /// screen-off set-up does): it is copied there from the app's package and checked against the pinned SHA-256 and the
    /// pinned signer before it runs. HidHide's settings are read again inside the script, because the app's check ran
    /// before the prompt; every step is logged to setup.log in that folder, which the app reads afterwards.
    /// </para>
    /// </summary>
    internal static class HidHideSetupScript
    {
        /// <summary>The bundled installer (Assets\HidHide), HidHide 1.5.230 by Nefarius Software Solutions (MIT).</summary>
        public const string InstallerName = "HidHide_1.5.230_x64.exe";
        /// <summary>The version the bundled installer installs, as Scarlett records it.</summary>
        public const string BundledVersion = "1.5.230";
        public const string InstallerSha256 = "F4BBBCB82E6258641B887C74BC81C4C5F66E4AA811808DFC304347687B7605F6";
        /// <summary>The thumbprint of the certificate the installer is signed with: CN=Nefarius Software Solutions e.U.</summary>
        public const string SignerThumbprint = "1F431092EC96A80B41AB5317F53AC02EA6F9B89B";

        /// <summary>Under Program Files, where only administrators can write.</summary>
        public const string FolderUnderProgramFiles = @"Scarlett\HidHide";
        /// <summary>The log of every set-up and removal, in that folder.</summary>
        public const string LogName = "setup.log";
        /// <summary>Scarlett's record (64-bit view of HKLM), see <see cref="HidHideRecord"/>.</summary>
        public const string RecordKey = @"SOFTWARE\Scarlett\HidHide";
        /// <summary>The SYSTEM task that runs <see cref="CleanupScript"/> at every start-up.</summary>
        public const string CleanupTask = "ScarlettHidHideCleanup";
        public const string CleanupName = "cleanup.ps1";

        /// <summary>The longest instance path, program path or package name taken into a script.</summary>
        private const int MaxText = 400;

        private static readonly string[] SetUpOptions = { HidHideCall.InverseOn, HidHideCall.Hide, HidHideCall.Register, HidHideCall.CloakOn };
        private static readonly string[] RemoveOptions = { HidHideCall.Unhide, HidHideCall.Unregister, HidHideCall.CloakOff, HidHideCall.InverseOff };

        // ── Inputs ────────────────────────────────────────────────────────

        /// <summary>
        /// A device instance path as Windows' device manager has it (HID\VID_…\…): starts with a letter (so the tool never
        /// takes it for an option), has a backslash, no control characters and no double quotes.
        /// </summary>
        public static bool ValidDevice(string? id) =>
            !string.IsNullOrWhiteSpace(id) && id.Length <= MaxText && char.IsAsciiLetter(id[0]) && id.Contains('\\')
            && id.All(c => !char.IsControl(c) && c != '"');

        /// <summary>A program path: absolute, as <see cref="PanelOffSetupScript.ValidFolder"/> takes it, and never dwm.exe.</summary>
        public static bool ValidProgram(string? path) =>
            PanelOffSetupScript.ValidFolder(path) && !path!.EndsWith(@"\dwm.exe", StringComparison.OrdinalIgnoreCase);

        /// <summary>A package name (letters, digits, dots and hyphens, as Windows allows), or empty when there is none.</summary>
        public static bool ValidPackageName(string? name) =>
            name != null && name.Length <= 64 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-');

        /// <summary>A version as Scarlett records it ("1.5.230"), or empty.</summary>
        public static bool ValidVersion(string? version) =>
            version != null && version.Length <= 32 && version.All(c => char.IsAsciiDigit(c) || c == '.');

        /// <summary>A run's id: 32 hex digits (Guid "N"), which marks the run's lines in the log.</summary>
        public static bool ValidRunId(string? runId) => runId is { Length: 32 } && runId.All(Uri.IsHexDigit);

        private static bool ValidCall(HidHideCall call, string[] allowed)
        {
            if (!allowed.Contains(call.Option)) return false;
            return call.Option switch
            {
                HidHideCall.Hide or HidHideCall.Unhide => ValidDevice(call.Value),
                HidHideCall.Register or HidHideCall.Unregister => ValidProgram(call.Value),
                _ => call.Value == null,
            };
        }

        private static string Quote(string value) => PanelOffSetupScript.Quote(value);
        private static string List(IEnumerable<string> values) => string.Join(", ", values.Select(v => "'" + Quote(v) + "'"));
        private static string Bool(bool value) => value ? "$true" : "$false";

        /// <summary>The calls as PowerShell lines that fill the list <c>$calls</c>.</summary>
        private static string Calls(IEnumerable<HidHideCall> calls) =>
            string.Join("\n", calls.Select(c => $"    $calls.Add(@('{c.Option}', '{Quote(c.Value ?? "")}'))"));

        /// <summary>The step an exit code names, for the log.</summary>
        public static string StepName(int? exitCode)
        {
            if (exitCode is not { } code) return "none";
            if (code == 0) return "done";
            if (code is >= 10 and < 40 && Enum.IsDefined(typeof(HidHideSetupStep), code)) return Name((HidHideSetupStep)code);
            if (code is >= 40 and < 60 && Enum.IsDefined(typeof(HidHideRemoveStep), code)) return Name((HidHideRemoveStep)code);
            return "exit " + code.ToString(CultureInfo.InvariantCulture);
        }

        public static string Name(HidHideSetupStep step) => step.ToString().ToLowerInvariant();
        public static string Name(HidHideRemoveStep step) => step.ToString().ToLowerInvariant();

        private static string StepTable<T>(params T[] leftOut) where T : struct, Enum =>
            string.Join("; ", Enum.GetValues<T>().Where(s => !leftOut.Contains(s))
                .Select(s => $"'{s.ToString().ToLowerInvariant()}' = {Convert.ToInt32(s, CultureInfo.InvariantCulture)}"));

        // ── The set-up ────────────────────────────────────────────────────

        /// <summary>
        /// The set-up, as the elevated command: copies and checks the installer and runs it when HidHide isn't installed
        /// (or is older than 1.5), reads HidHide's settings again and refuses on another app's entries, runs the plan's
        /// calls (each skipped when already so), checks the result, puts the start-up clean-up task in place and writes
        /// the record. A failure after the settings were touched takes back what this run changed. Ends with <c>exit</c>
        /// and the failed step's code (<see cref="HidHideSetupStep"/>), 0 when done. Null when an input can't go into a
        /// script.
        /// </summary>
        /// <param name="runId">Marks this run's lines in the log (<see cref="ValidRunId"/>).</param>
        /// <param name="installerSource">The bundled installer in the app's package; only its verified copy runs.</param>
        /// <param name="packageName">Scarlett's package name (empty when not packaged), for the clean-up task.</param>
        /// <param name="plan">What to run and what to record (<see cref="HidHideSetupRules.SetUpPlan"/>).</param>
        /// <param name="padPaths">The controller's paths: all must be hidden when it ends, and only these (and earlier recorded ones) count as Scarlett's.</param>
        /// <param name="programs">The two programs: both must be listed when it ends, and no other program counts as Scarlett's.</param>
        public static string? SetUpScript(string runId, string installerSource, string packageName, HidHideSetUpPlan plan,
            IReadOnlyCollection<string> padPaths, IReadOnlyCollection<string> programs)
        {
            if (!ValidRunId(runId) || !PanelOffSetupScript.ValidFolder(installerSource) || !ValidPackageName(packageName)) return null;
            if (padPaths.Count == 0 || !padPaths.All(ValidDevice) || programs.Count == 0 || !programs.All(ValidProgram)) return null;
            if (!plan.KeptDevices.All(ValidDevice) || !plan.KeptApps.All(ValidProgram)) return null;
            if (plan.KeptInstalledVersion is { } kept && !ValidVersion(kept)) return null;
            if (!plan.Calls.All(c => ValidCall(c, SetUpOptions))) return null;
            // Hiding on comes last, so nothing is hidden before everything else is in place.
            if (plan.Calls.Any(c => c.Option == HidHideCall.CloakOn) && plan.Calls[^1].Option != HidHideCall.CloakOn) return null;

            string steps = StepTable(HidHideSetupStep.Done, HidHideSetupStep.Unexpected);
            return $$"""
                function Invoke-ScarlettHidHideSetup($run) {
                    $ErrorActionPreference = 'Stop'
                    $steps = @{ {{steps}} }
                    $runId = '{{runId}}'
                    $source = '{{Quote(installerSource)}}'
                    $packageName = '{{Quote(packageName)}}'
                    $padPaths = @({{List(padPaths)}})
                    $programs = @({{List(programs)}})
                    $keptDevices = @({{List(plan.KeptDevices)}})
                    $keptApps = @({{List(plan.KeptApps)}})
                    $keptInverse = {{Bool(plan.KeptInverse)}}
                    $keptCloak = {{Bool(plan.KeptCloak)}}
                    $keptInstalled = '{{plan.KeptInstalledVersion ?? ""}}'
                    $hadSetUp = {{Bool(plan.HadSetUp)}}
                    $calls = New-Object System.Collections.Generic.List[object]
                {{Calls(plan.Calls)}}
                {{Common}}
                    function Ours([string]$device) { ($padPaths -contains $device) -or ($keptDevices -contains $device) }
                    # The same rule as the app's (HidHideSetupRules.Assess), on what HidHide says now.
                    function CheckShared($state) {
                        $foreign = @(@($state.Devices) | Where-Object { -not (Ours $_) }) + @(@($state.Apps) | Where-Object { $programs -notcontains $_ })
                        if ($foreign.Count -gt 0) { throw "another app's entries are in HidHide's settings: $($foreign -join ', ')" }
                        $entries = @($state.Devices).Count + @($state.Apps).Count
                        if ($state.Inverse -ne $true -and $entries -gt 0 -and -not $hadSetUp) { throw 'HidHide has entries in normal mode, whose meaning inverse mode would change' }
                    }
                    # What this run changed in HidHide's settings, so a failure takes back exactly that.
                    $did = @{ Devices = (New-Object System.Collections.Generic.List[string]); Apps = (New-Object System.Collections.Generic.List[string]); Inverse = $false; Cloak = $false }
                    function Undo([string]$cli) {
                        foreach ($d in $did.Devices) { Cli $cli @('{{HidHideCall.Unhide}}', $d) | Out-Null }
                        foreach ($a in $did.Apps) { Cli $cli @('{{HidHideCall.Unregister}}', $a) | Out-Null }
                        $now = ReadState $cli
                        if ($did.Cloak -and $now -and @($now.Devices).Count -eq 0) { Cli $cli @('{{HidHideCall.CloakOff}}') | Out-Null }
                        if ($did.Inverse -and $now -and @($now.Devices).Count -eq 0 -and @($now.Apps).Count -eq 0) { Cli $cli @('{{HidHideCall.InverseOff}}') | Out-Null }
                        Log 'took back what this run changed in the settings'
                    }
                    $current = 'architecture'
                    $cli = $null
                    $installedNow = $false
                    try {
                        Log "run $runId - set-up: bundled HidHide {{BundledVersion}}, controller $($padPaths -join ', ')"
                        if (-not [Environment]::Is64BitProcess -or $env:PROCESSOR_ARCHITECTURE -ne 'AMD64') { throw "not an x64 Windows ($env:PROCESSOR_ARCHITECTURE)" }
                {{FolderStep}}
                        $current = 'read'
                        $cli = FindCli
                        $version = HidHideVersion
                        $install = (-not $cli) -or ($version -and $version -lt [version]'{{HidHideSetupRules.MinimumVersion}}')
                        Log "HidHide's tool: $cli; version: $version; install: $install"
                        if ($cli) {
                            $before = ReadState $cli
                            if (-not $before) { if (-not $install) { throw "HidHide's tool did not answer" } }
                            else {
                                $current = 'inuse'
                                CheckShared $before
                                if ($install -and (@($before.Devices).Count + @($before.Apps).Count) -gt 0) { throw "HidHide $version has entries; another app's older HidHide is left alone" }
                            }
                        }

                        if ($install) {
                            $current = 'copy'
                            if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "$source is missing" }
                            $copy = Join-Path $folder '{{InstallerName}}'
                            Copy-Item -LiteralPath $source -Destination $copy -Force

                            # Only the copy counts from here: the app's own folder may be one any program can change.
                            $current = 'verify'
                            $hash = (Get-FileHash -LiteralPath $copy -Algorithm SHA256).Hash
                            if ($hash -ne '{{InstallerSha256}}') { throw "the copy has SHA-256 $hash, not the pinned one" }
                            $signature = Get-AuthenticodeSignature -LiteralPath $copy
                            if ($signature.Status -ne 'Valid') { throw "the signature is $($signature.Status): $($signature.StatusMessage)" }
                            if (-not $signature.SignerCertificate -or $signature.SignerCertificate.Thumbprint -ne '{{SignerThumbprint}}') { throw "signed by $($signature.SignerCertificate.Subject), not the pinned signer" }
                            Log "the copy matches the pinned hash; signed by $($signature.SignerCertificate.Subject)"

                            $current = 'install'
                            $process = Start-Process -FilePath $copy -ArgumentList @('/quiet', '/norestart') -Wait -PassThru -WindowStyle Hidden
                            $exit = $process.ExitCode
                            Log "the installer ended with code $exit"
                            if ($exit -ne 0 -and $exit -ne 3010) { throw "the installer gave code $exit" }
                            $installedNow = $true
                            Remove-Item -LiteralPath $copy -Force -ErrorAction SilentlyContinue

                            # The installer's code alone doesn't say it worked: it rolls back on some Windows builds.
                            $current = 'tool'
                            $answered = $false
                            $sw = [Diagnostics.Stopwatch]::StartNew()
                            do {
                                $cli = FindCli
                                if ($cli) { $answer = Cli $cli @('--cloak-state'); if ((@($answer.Lines) -join ' ') -match '--cloak-(on|off)') { $answered = $true; break } }
                                Start-Sleep -Milliseconds 500
                            } while ($sw.ElapsedMilliseconds -lt 15000)
                            if (-not $answered) { throw "HidHide's tool does not answer after the installer; it rolled back or did not finish" }
                            # Recorded at once, so a later removal knows Scarlett installed it, whatever happens next.
                            $key = [Microsoft.Win32.Registry]::LocalMachine.CreateSubKey('{{RecordKey}}')
                            try { $key.SetValue('{{HidHideRecord.InstalledVersionValue}}', '{{BundledVersion}}', [Microsoft.Win32.RegistryValueKind]::String) } finally { $key.Close() }
                        }

                        # Read again here: the app's check ran before the prompt, and the installer may have changed things.
                        $current = 'read'
                        $state = ReadState $cli
                        if (-not $state) { throw "HidHide's settings could not be read" }
                        $current = 'inuse'
                        CheckShared $state

                        $current = 'configure'
                        foreach ($call in $calls) {
                            $option = $call[0]
                            $value = $call[1]
                            $now = ReadState $cli
                            if (-not $now) { throw "HidHide's settings could not be read before $option" }
                            $skip = $false
                            if ($option -eq '{{HidHideCall.InverseOn}}') { $skip = $now.Inverse -eq $true }
                            elseif ($option -eq '{{HidHideCall.CloakOn}}') { $skip = $now.Cloak -eq $true }
                            elseif ($option -eq '{{HidHideCall.Hide}}') { $skip = @($now.Devices) -contains $value }
                            elseif ($option -eq '{{HidHideCall.Register}}') {
                                if ((Split-Path $value -Leaf) -ieq 'dwm.exe') { throw 'dwm.exe is never listed' }
                                $skip = @($now.Apps) -contains $value
                            }
                            else { throw "$option is not a set-up step" }
                            if ($skip) { Log "$option $value - there already"; continue }
                            $arguments = @($option)
                            if ($value) { $arguments += $value }
                            Cli $cli $arguments | Out-Null
                            if ($option -eq '{{HidHideCall.InverseOn}}') { $did.Inverse = $true }
                            elseif ($option -eq '{{HidHideCall.CloakOn}}') { $did.Cloak = $true }
                            elseif ($option -eq '{{HidHideCall.Hide}}') { $did.Devices.Add($value) }
                            else { $did.Apps.Add($value) }
                        }
                        $after = ReadState $cli
                        if (-not $after) { throw "HidHide's settings could not be read after the set-up" }
                        $missing = @(@($padPaths) | Where-Object { @($after.Devices) -notcontains $_ }) + @(@($programs) | Where-Object { @($after.Apps) -notcontains $_ })
                        if ($after.Inverse -ne $true -or $after.Cloak -ne $true -or $missing.Count -gt 0) { throw "the settings did not take: inverse $($after.Inverse), hiding $($after.Cloak), missing $($missing -join ', ')" }

                        # Before the record: a set-up without its clean-up task is taken back.
                        $current = 'cleanup'
                        WriteCleanup

                        $current = 'record'
                        $installedVersion = $keptInstalled
                        if ($installedNow) { $installedVersion = '{{BundledVersion}}' }
                        $key = [Microsoft.Win32.Registry]::LocalMachine.CreateSubKey('{{RecordKey}}')
                        try {
                            $key.SetValue('{{HidHideRecord.AddedDevicesValue}}', [string[]](Union $keptDevices $did.Devices), [Microsoft.Win32.RegistryValueKind]::MultiString)
                            $key.SetValue('{{HidHideRecord.AddedAppsValue}}', [string[]](Union $keptApps $did.Apps), [Microsoft.Win32.RegistryValueKind]::MultiString)
                            if ($installedVersion) { $key.SetValue('{{HidHideRecord.InstalledVersionValue}}', $installedVersion, [Microsoft.Win32.RegistryValueKind]::String) }
                            else { $key.DeleteValue('{{HidHideRecord.InstalledVersionValue}}', $false) }
                            $key.SetValue('{{HidHideRecord.TurnedOnInverseValue}}', [int]($keptInverse -or $did.Inverse), [Microsoft.Win32.RegistryValueKind]::DWord)
                            $key.SetValue('{{HidHideRecord.TurnedOnCloakValue}}', [int]($keptCloak -or $did.Cloak), [Microsoft.Win32.RegistryValueKind]::DWord)
                            $key.SetValue('{{HidHideRecord.PackageNameValue}}', $packageName, [Microsoft.Win32.RegistryValueKind]::String)
                            $key.DeleteValue('{{HidHideRecord.WasInEffectValue}}', $false)
                            $key.SetValue('{{HidHideRecord.ChangedAtValue}}', [DateTime]::UtcNow.ToString('o'), [Microsoft.Win32.RegistryValueKind]::String)
                            $key.SetValue('{{HidHideRecord.ChangeValue}}', '{{HidHideRecord.SetUpWord}}', [Microsoft.Win32.RegistryValueKind]::String)
                        } finally { $key.Close() }
                        Log "recorded: added devices $($did.Devices -join ', '); added programs $($did.Apps -join ', '); inverse $($did.Inverse); hiding $($did.Cloak); installed $installedNow"
                        Log 'done; takes effect at the next restart'
                        $run.Code = 0
                    } catch {
                        $why = $_.Exception.Message
                        $failed = $steps[$current]
                        if ($null -eq $failed) { $failed = {{(int)HidHideSetupStep.Unexpected}} }
                        $run.Code = $failed
                        Log "FAILED at the step '$current' (code $failed): $why"
                        if ($cli -and ($did.Devices.Count -gt 0 -or $did.Apps.Count -gt 0 -or $did.Inverse -or $did.Cloak)) {
                            try { Undo $cli } catch { Log "undoing stopped: $($_.Exception.Message)" }
                        }
                        if ($installedNow) { Log 'HidHide stays installed; the record says Scarlett installed it' }
                    }
                }
                $scarlettHidHideRun = @{ Code = {{(int)HidHideSetupStep.Unexpected}} }
                try { Invoke-ScarlettHidHideSetup $scarlettHidHideRun | Out-Null } catch { }
                exit $scarlettHidHideRun.Code
                """;
        }

        // ── The removal ───────────────────────────────────────────────────

        /// <summary>
        /// The removal, as the elevated command: runs the plan's calls (entries only while still there; hiding off only
        /// with the device list empty and inverse mode off only with both lists empty, checked again here), writes the
        /// Removed record (the change time, <c>Change</c> = Removed and whether the set-up was in effect), keeps the
        /// start-up task so the record goes at the next boot, then uninstalls HidHide when the plan says so and both lists
        /// are still empty. Ends with <c>exit</c> and the failed step's code (<see cref="HidHideRemoveStep"/>), 0 when
        /// done. Null when an input can't go into a script.
        /// </summary>
        /// <param name="runId">Marks this run's lines in the log.</param>
        /// <param name="plan">What to run (<see cref="HidHideSetupRules.RemovePlan"/>).</param>
        /// <param name="wasInEffect">The set-up being removed was in effect (Windows had restarted since it was made).</param>
        public static string? RemoveScript(string runId, HidHideRemovePlan plan, bool wasInEffect)
        {
            if (!ValidRunId(runId) || !plan.Calls.All(c => ValidCall(c, RemoveOptions))) return null;
            string steps = StepTable(HidHideRemoveStep.Done, HidHideRemoveStep.Unexpected);
            return $$"""
                function Invoke-ScarlettHidHideRemove($run) {
                    $ErrorActionPreference = 'Stop'
                    $steps = @{ {{steps}} }
                    $runId = '{{runId}}'
                    $uninstall = {{Bool(plan.Uninstall)}}
                    $wasInEffect = {{Bool(wasInEffect)}}
                    $calls = New-Object System.Collections.Generic.List[object]
                {{Calls(plan.Calls)}}
                {{Common}}
                    $current = 'folder'
                    try {
                        Log "run $runId - removal: uninstall $uninstall, in effect $wasInEffect"
                {{FolderStep}}
                        $current = 'read'
                        $cli = FindCli
                        if (-not $cli) { Log "HidHide's tool is not here; nothing to take out of its settings" }
                        else {
                            $current = 'configure'
                            foreach ($call in $calls) {
                                $option = $call[0]
                                $value = $call[1]
                                $now = ReadState $cli
                                if (-not $now) { throw "HidHide's settings could not be read before $option" }
                                $needed = $false
                                if ($option -eq '{{HidHideCall.Unhide}}') { $needed = @($now.Devices) -contains $value }
                                elseif ($option -eq '{{HidHideCall.Unregister}}') { $needed = @($now.Apps) -contains $value }
                                elseif ($option -eq '{{HidHideCall.CloakOff}}') { $needed = $now.Cloak -eq $true -and @($now.Devices).Count -eq 0 }
                                elseif ($option -eq '{{HidHideCall.InverseOff}}') { $needed = $now.Inverse -eq $true -and @($now.Devices).Count -eq 0 -and @($now.Apps).Count -eq 0 }
                                else { throw "$option is not a removal step" }
                                if (-not $needed) { Log "$option $value - not needed (or another app's entries are there)"; continue }
                                $arguments = @($option)
                                if ($value) { $arguments += $value }
                                Cli $cli $arguments | Out-Null
                            }
                            $after = ReadState $cli
                            if (-not $after) { throw "HidHide's settings could not be read after the removal" }
                            $left = @($calls | Where-Object { ($_[0] -eq '{{HidHideCall.Unhide}}' -and @($after.Devices) -contains $_[1]) -or ($_[0] -eq '{{HidHideCall.Unregister}}' -and @($after.Apps) -contains $_[1]) } | ForEach-Object { $_[1] })
                            if ($left.Count -gt 0) { throw "still in the settings: $($left -join ', ')" }
                        }

                        # Only the change time and what changed: a start before the restart knows it is pending, and the
                        # start-up task removes the key at the next boot.
                        $current = 'record'
                        Remove-Item -LiteralPath 'HKLM:\{{RecordKey}}' -Recurse -Force -ErrorAction SilentlyContinue
                        $key = [Microsoft.Win32.Registry]::LocalMachine.CreateSubKey('{{RecordKey}}')
                        try {
                            $key.SetValue('{{HidHideRecord.ChangedAtValue}}', [DateTime]::UtcNow.ToString('o'), [Microsoft.Win32.RegistryValueKind]::String)
                            $key.SetValue('{{HidHideRecord.ChangeValue}}', '{{HidHideRecord.RemovedWord}}', [Microsoft.Win32.RegistryValueKind]::String)
                            $key.SetValue('{{HidHideRecord.WasInEffectValue}}', [int]$wasInEffect, [Microsoft.Win32.RegistryValueKind]::DWord)
                        } finally { $key.Close() }
                        Log 'recorded the removal'

                        $current = 'cleanup'
                        WriteCleanup
                        Remove-Item -LiteralPath (Join-Path $folder '{{InstallerName}}') -Force -ErrorAction SilentlyContinue

                        if (-not $uninstall) { Log 'HidHide stays installed (Scarlett did not install it, or another app uses it)' }
                        else {
                            $current = 'uninstall'
                            $now = $null
                            if ($cli) { $now = ReadState $cli }
                            if ($cli -and (-not $now -or (@($now.Devices).Count + @($now.Apps).Count) -gt 0)) { Log 'HidHide stays installed: its settings are not empty, so another app uses it' }
                            else { UninstallHidHide }
                        }
                        Log 'done; takes effect at the next restart'
                        $run.Code = 0
                    } catch {
                        $why = $_.Exception.Message
                        $failed = $steps[$current]
                        if ($null -eq $failed) { $failed = {{(int)HidHideRemoveStep.Unexpected}} }
                        $run.Code = $failed
                        Log "FAILED at the step '$current' (code $failed): $why"
                    }
                }
                $scarlettHidHideRun = @{ Code = {{(int)HidHideRemoveStep.Unexpected}} }
                try { Invoke-ScarlettHidHideRemove $scarlettHidHideRun | Out-Null } catch { }
                exit $scarlettHidHideRun.Code
                """;
        }

        // ── The start-up clean-up ─────────────────────────────────────────

        /// <summary>
        /// cleanup.ps1, which the SYSTEM task <see cref="CleanupTask"/> runs at every start-up. After a removal it deletes
        /// Scarlett's record, the task and its folder. When Scarlett's package is installed for no user any more (an MSIX
        /// package has no uninstall hook), it takes Scarlett's recorded entries out of HidHide's settings (only those still
        /// there; inverse mode and hiding off only if Scarlett turned them on and the lists are empty), then deletes the
        /// same. It never uninstalls HidHide, and changes nothing when it can't tell whether Scarlett is installed.
        /// </summary>
        internal static string CleanupScript => $$"""
            # Scarlett: run at start-up by the SYSTEM task {{CleanupTask}}. Written by Scarlett's HidHide set-up.
            # After Scarlett's removal of its set-up, it clears Scarlett's record. Once Scarlett is uninstalled for every user,
            # it takes Scarlett's own entries out of HidHide's settings (never another app's) and then itself.
            # It never uninstalls HidHide.
            $ErrorActionPreference = 'Continue'
            $folder = $PSScriptRoot
            $logFile = Join-Path $folder 'cleanup.log'
            try {
                if ((Test-Path -LiteralPath $logFile) -and (Get-Item -LiteralPath $logFile).Length -gt 262144) { Remove-Item -LiteralPath $logFile -Force }
            } catch { }
            function Log([string]$text) {
                $line = '{0:yyyy-MM-dd HH:mm:ss.fff}  {1}' -f (Get-Date), $text
                Add-Content -LiteralPath $logFile -Value $line -ErrorAction SilentlyContinue
            }
            {{Helpers}}
            function Finish {
                Unregister-ScheduledTask -TaskName '{{CleanupTask}}' -TaskPath '\' -Confirm:$false -ErrorAction SilentlyContinue
                Remove-Item -LiteralPath 'HKLM:\{{RecordKey}}' -Recurse -Force -ErrorAction SilentlyContinue
                Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue
                # Program Files\Scarlett holds other helpers on some devices: it goes only when empty.
                $parent = Split-Path $folder
                if ((Test-Path -LiteralPath $parent) -and @(Get-ChildItem -LiteralPath $parent -Force).Count -eq 0) { Remove-Item -LiteralPath $parent -Force -ErrorAction SilentlyContinue }
            }
            try {
                $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('{{RecordKey}}')
                if (-not $key) { Log 'no record; removing the task'; Finish; exit 0 }
                try {
                    $change = [string]$key.GetValue('{{HidHideRecord.ChangeValue}}')
                    $packageName = [string]$key.GetValue('{{HidHideRecord.PackageNameValue}}')
                    $devices = @($key.GetValue('{{HidHideRecord.AddedDevicesValue}}') | Where-Object { $_ })
                    $apps = @($key.GetValue('{{HidHideRecord.AddedAppsValue}}') | Where-Object { $_ })
                    $turnedOnInverse = $key.GetValue('{{HidHideRecord.TurnedOnInverseValue}}') -eq 1
                    $turnedOnCloak = $key.GetValue('{{HidHideRecord.TurnedOnCloakValue}}') -eq 1
                } finally { $key.Close() }
                if ($change -eq '{{HidHideRecord.RemovedWord}}') { Log 'the set-up was removed; clearing the record'; Finish; exit 0 }
                if (-not $packageName) { Log 'no package name recorded; nothing to check'; exit 0 }
                try { $packages = @(Get-AppxPackage -AllUsers -Name $packageName -ErrorAction Stop) }
                catch { Log "the installed packages could not be listed: $($_.Exception.Message)"; exit 0 }
                if ($packages.Count -gt 0) { exit 0 }
                Log "$packageName is installed for no user: taking its entries out of HidHide's settings"
                $cli = FindCli
                if ($cli) {
                    $state = ReadState $cli
                    if (-not $state) { Log 'the settings could not be read; trying again at the next start'; exit 1 }
                    foreach ($d in $devices) { if (@($state.Devices) -contains $d) { Cli $cli @('{{HidHideCall.Unhide}}', $d) | Out-Null } }
                    foreach ($a in $apps) { if (@($state.Apps) -contains $a) { Cli $cli @('{{HidHideCall.Unregister}}', $a) | Out-Null } }
                    $now = ReadState $cli
                    if ($now) {
                        if ($turnedOnCloak -and $now.Cloak -eq $true -and @($now.Devices).Count -eq 0) { Cli $cli @('{{HidHideCall.CloakOff}}') | Out-Null }
                        if ($turnedOnInverse -and $now.Inverse -eq $true -and @($now.Devices).Count -eq 0 -and @($now.Apps).Count -eq 0) { Cli $cli @('{{HidHideCall.InverseOff}}') | Out-Null }
                    }
                } else { Log "HidHide's tool is not here; nothing to take out" }
                Finish
                exit 0
            } catch { Log "FAILED: $($_.Exception.Message)"; exit 1 }
            """;

        // ── Pieces ────────────────────────────────────────────────────────

        /// <summary>
        /// What the set-up and the removal share, inside their function: the folder, the log (kept in memory until the
        /// folder is there), the helpers, the clean-up task and the uninstall.
        /// </summary>
        private static string Common => $$"""
                $folder = Join-Path $env:ProgramFiles '{{FolderUnderProgramFiles}}'
                $pending = New-Object System.Collections.Generic.List[string]
                $logFile = $null
                function Log([string]$text) {
                    $line = '{0:yyyy-MM-dd HH:mm:ss.fff}  {1}' -f (Get-Date), $text
                    if ($logFile) { Add-Content -LiteralPath $logFile -Value $line -ErrorAction SilentlyContinue } else { $pending.Add($line) }
                }
                function Native([string]$program, [string[]]$arguments) {
                    $ErrorActionPreference = 'Continue'
                    $text = (& $program @arguments 2>&1 | Out-String).Trim() -replace '\s+', ' '
                    $result = $LASTEXITCODE
                    Log ('{0} {1}: code {2} ({3})' -f $program, ($arguments -join ' '), $result, $text)
                    $result
                }
                function Union([string[]]$first, [string[]]$second) {
                    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
                    $list = New-Object System.Collections.Generic.List[string]
                    foreach ($item in @($first) + @($second)) { if ($item -and $seen.Add($item)) { $list.Add($item) } }
                    ,$list.ToArray()
                }
            {{Helpers}}
                function WriteCleanup {
                    $cleanupFile = Join-Path $folder '{{CleanupName}}'
                    [IO.File]::WriteAllText($cleanupFile, '{{Quote(CleanupScript)}}', (New-Object System.Text.UTF8Encoding($false)))
                    $parseErrors = $null
                    [void][System.Management.Automation.Language.Parser]::ParseFile($cleanupFile, [ref]$null, [ref]$parseErrors)
                    if ($parseErrors) { throw "{{CleanupName}} does not parse: $($parseErrors[0].Message)" }
                    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$cleanupFile`""
                    $trigger = New-ScheduledTaskTrigger -AtStartup
                    $principal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
                    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 5)
                    Register-ScheduledTask -TaskName '{{CleanupTask}}' -TaskPath '\' -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
                    $check = Get-ScheduledTask -TaskName '{{CleanupTask}}' -TaskPath '\'
                    if (-not $check -or -not $check.Actions[0].Arguments.Contains($cleanupFile)) { throw 'the start-up task did not read back' }
                    Log 'the start-up task {{CleanupTask}} runs {{CleanupName}}'
                }
                # HidHide's own uninstall entry: its Windows Installer product code, else its quiet uninstall command, else left.
                function UninstallHidHide {
                    $entry = HidHideEntry
                    if (-not $entry) { Log 'HidHide has no uninstall entry; left as it is'; return }
                    if ($entry.Key -match '^\{[0-9A-Fa-f-]{36}\}$') {
                        $process = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\msiexec.exe') -ArgumentList @('/x', $entry.Key, '/qn', '/norestart') -Wait -PassThru -WindowStyle Hidden
                        Log "msiexec /x $($entry.Key) ended with code $($process.ExitCode)"
                        if (@(0, 1605, 3010) -notcontains $process.ExitCode) { throw "HidHide's uninstaller gave code $($process.ExitCode)" }
                        return
                    }
                    $command = [string]$entry.QuietUninstallString
                    if (-not $command) { Log 'HidHide has no quiet uninstall; left installed'; return }
                    if ($command -match '^\s*"([^"]+)"\s*(.*)$' -or $command -match '^\s*(\S+)\s*(.*)$') { $program = $Matches[1]; $rest = $Matches[2] }
                    else { Log "the uninstall command '$command' could not be read; left installed"; return }
                    if ($rest) { $process = Start-Process -FilePath $program -ArgumentList $rest -Wait -PassThru -WindowStyle Hidden }
                    else { $process = Start-Process -FilePath $program -Wait -PassThru -WindowStyle Hidden }
                    Log "$command ended with code $($process.ExitCode)"
                    if ($process.ExitCode -ne 0 -and $process.ExitCode -ne 3010) { throw "HidHide's uninstaller gave code $($process.ExitCode)" }
                }
            """;

        /// <summary>
        /// The folder step, inline in the set-up and the removal (it sets their log file): Program Files\Scarlett\HidHide,
        /// never through a link, writable by administrators and SYSTEM only (everyone else may read it, which is how the
        /// app reads the log).
        /// </summary>
        private static string FolderStep => """
                        $current = 'folder'
                        if (Test-Path -LiteralPath $folder) {
                            if ((Get-Item -LiteralPath $folder -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "$folder is a link; not using it" }
                        } else {
                            New-Item -ItemType Directory -Path $folder -Force | Out-Null
                        }
                        $code = Native 'icacls.exe' @($folder, '/inheritance:r', '/grant:r', '*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F', '*S-1-5-32-545:(OI)(CI)RX')
                        if ($code -ne 0) { throw "icacls gave code $code" }
                        $logFile = Join-Path $folder 'setup.log'
                        if ((Test-Path -LiteralPath $logFile) -and (Get-Item -LiteralPath $logFile).Length -gt 262144) { Move-Item -LiteralPath $logFile -Destination (Join-Path $folder 'setup.old.log') -Force }
                        Add-Content -LiteralPath $logFile -Value $pending.ToArray()
                        $pending.Clear()
            """;

        /// <summary>
        /// Finding and running HidHide's tool and reading its settings, shared by every script (each defines <c>Log</c>
        /// first). The tool: in HidHide's default folder (with or without x64, which a later release drops), else where
        /// its uninstall entry says it was installed, as the app's HidHideTool looks.
        /// </summary>
        private static string Helpers => """
                function HidHideEntry {
                    foreach ($root in @('HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall')) {
                        foreach ($item in @(Get-ChildItem -LiteralPath $root -ErrorAction SilentlyContinue)) {
                            $p = Get-ItemProperty -LiteralPath $item.PSPath -ErrorAction SilentlyContinue
                            if ($p -and ([string]$p.DisplayName) -like '*HidHide*') {
                                return [pscustomobject]@{ Key = $item.PSChildName; DisplayVersion = [string]$p.DisplayVersion; InstallLocation = [string]$p.InstallLocation; QuietUninstallString = [string]$p.QuietUninstallString }
                            }
                        }
                    }
                    $null
                }
                function HidHideVersion {
                    $entry = HidHideEntry
                    $parsed = $null
                    if ($entry -and $entry.DisplayVersion -and [version]::TryParse($entry.DisplayVersion, [ref]$parsed)) { return $parsed }
                    $null
                }
                function FindCli {
                    $name = 'HidHideCLI.exe'
                    $roots = @(Join-Path $env:ProgramFiles 'Nefarius Software Solutions\HidHide')
                    $entry = HidHideEntry
                    if ($entry -and $entry.InstallLocation) { $roots += $entry.InstallLocation }
                    foreach ($root in $roots) {
                        foreach ($candidate in @((Join-Path $root "x64\$name"), (Join-Path $root $name))) {
                            if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
                        }
                    }
                    $null
                }
                function Cli([string]$cli, [string[]]$arguments, [switch]$Quiet) {
                    $ErrorActionPreference = 'Continue'
                    try {
                        $lines = @(& $cli @arguments 2>&1 | ForEach-Object { [string]$_ })
                        $result = $LASTEXITCODE
                    } catch { $lines = @($_.Exception.Message); $result = -1 }
                    if (-not $Quiet) { Log ('HidHideCLI {0}: code {1} ({2})' -f ($arguments -join ' '), $result, ((($lines -join ' ') -replace '\s+', ' ').Trim())) }
                    @{ Code = $result; Lines = $lines }
                }
                # HidHide's settings as its tool prints them, as the app's HidHideState reads them; null when it does not say.
                function ReadState([string]$cli) {
                    $state = @{ Cloak = $null; Inverse = $null; Devices = @(); Apps = @() }
                    $devices = New-Object System.Collections.Generic.List[string]
                    $apps = New-Object System.Collections.Generic.List[string]
                    foreach ($argument in @('--cloak-state', '--inv-state', '--dev-list', '--app-list')) {
                        $out = Cli $cli @($argument) -Quiet
                        foreach ($raw in @($out.Lines)) {
                            $line = ([string]$raw).Trim()
                            if ($line -ieq '--cloak-on') { $state.Cloak = $true }
                            elseif ($line -ieq '--cloak-off') { $state.Cloak = $false }
                            elseif ($line -ieq '--inv-on') { $state.Inverse = $true }
                            elseif ($line -ieq '--inv-off') { $state.Inverse = $false }
                            elseif ($line -match '^--dev-hide\s+(.+)$') { $v = $Matches[1].Trim().Trim('"').Trim(); if ($v) { $devices.Add($v) } }
                            elseif ($line -match '^--app-reg\s+(.+)$') { $v = $Matches[1].Trim().Trim('"').Trim(); if ($v) { $apps.Add($v) } }
                        }
                    }
                    if ($null -eq $state.Cloak -or $null -eq $state.Inverse) { Log "HidHide's settings could not be read"; return $null }
                    $state.Devices = $devices.ToArray()
                    $state.Apps = $apps.ToArray()
                    Log ('HidHide: hiding {0}, inverse {1}, devices [{2}], programs [{3}]' -f $state.Cloak, $state.Inverse, ($state.Devices -join ', '), ($state.Apps -join ', '))
                    $state
                }
            """;
    }
}
