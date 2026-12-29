using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Scarlett.Services.Drivers;

namespace Scarlett.Services.WindowsUpdates
{
    /// <summary>How one Windows update's install ended.</summary>
    internal enum WindowsUpdateResult
    {
        Installed, InstalledNeedsRestart, Declined, CouldNotStart,
        /// <summary>Windows Update didn't answer, or no longer offers it.</summary>
        NotOffered,
        /// <summary>It has terms to accept or may ask something: Windows Settings.</summary>
        Terms,
        DownloadFailed, InstallFailed,
        /// <summary>Windows wants its restart before this one.</summary>
        RestartFirst,
        /// <summary>Windows is installing something by itself.</summary>
        WindowsBusy,
        /// <summary>Another install from Scarlett is running.</summary>
        Busy,
        Failed,
    }

    /// <summary>Where one update of a run is, as the result file says.</summary>
    /// <param name="Held">Not installed, because something started meanwhile (a game).</param>
    /// <param name="Fraction">How much of the step under way is done, when Windows says.</param>
    internal readonly record struct WindowsUpdateState(bool Started, bool Held, bool Installing, double? Fraction, WindowsUpdateResult? Result);

    /// <summary>
    /// The PowerShell script that installs Windows updates as administrator, one after another with one admin prompt for all
    /// (<see cref="DriverScripts"/> has the parts it shares with the drivers' installs, and the lock that keeps the two
    /// apart). Windows Update downloads, checks and installs each update itself. Nothing here restarts the PC, accepts terms
    /// or changes a setting. Kept free of Windows calls so the tests can read it.
    /// </summary>
    internal static class WindowsUpdateScripts
    {
        /// <param name="holdFile">There once the rest should wait.</param>
        /// <param name="scarlett">Scarlett's process: without it nobody holds anything back, so the rest waits then too.</param>
        internal static string? Install(IReadOnlyList<string> ids, Guid run, string? holdFile, int scarlett)
        {
            if (ids.Count == 0) return null;
            string? hold = holdFile == null ? "$null" : DriverScripts.Quoted(holdFile);
            if (hold == null) return null;
            var script = new StringBuilder(DriverScripts.Folders(run)).Append(DriverScripts.RunItems(hold))
                .Append(CultureInfo.InvariantCulture, $"$scarlett = {scarlett}\n").Append(Functions);
            for (int i = 0; i < ids.Count; i++)
            {
                if (!Guid.TryParse(ids[i], out var id)) return null;
                script.Append(CultureInfo.InvariantCulture, $"RunItem {i} {{ InstallUpdate '{id:D}' }}\n");
            }
            return script.Append("exit 0\n").ToString();
        }

        /// <summary>
        /// One update, by its ID. It is looked up again here, so what the page listed is only installed if Windows still offers
        /// it and it still is what the page may install (WindowsUpdateRules.Sort). The steps' percentages come through Windows'
        /// own progress interface; where that can't be used, the step runs without them.
        /// </summary>
        private const string Functions = $$"""
            function Hr($e) {
                $x = $e.Exception
                while ($x.InnerException) { $x = $x.InnerException }
                return ('0x{0:X8}' -f $x.HResult)
            }
            # Windows refuses an install while its own runs, or while its restart is due.
            function Refused([string]$hr) { return ($hr -eq '0x80240016' -or $hr -eq '0x80240009') }
            # What Windows calls while it works. It has to be there for the percentages, and has nothing to do.
            function Watcher {
                if (-not ('ScarlettUpdateWatcher' -as [type])) {
                    # Compiled in a folder only administrators can write to.
                    $temp = $env:TEMP, $env:TMP
                    $env:TEMP = $staging; $env:TMP = $staging
                    try {
                        Add-Type -TypeDefinition @'
            using System;
            using System.Runtime.InteropServices;
            [ComImport, Guid("8C3F1CDD-6173-4591-AEBD-A56A53CA77C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            public interface IScarlettDownloadProgress { void Invoke([MarshalAs(UnmanagedType.IUnknown)] object job, [MarshalAs(UnmanagedType.IUnknown)] object args); }
            [ComImport, Guid("77254866-9F5B-4C8E-B9E2-C77A8530D64B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            public interface IScarlettDownloadDone { void Invoke([MarshalAs(UnmanagedType.IUnknown)] object job, [MarshalAs(UnmanagedType.IUnknown)] object args); }
            [ComImport, Guid("E01402D5-F8DA-43BA-A012-38894BD048F1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            public interface IScarlettInstallProgress { void Invoke([MarshalAs(UnmanagedType.IUnknown)] object job, [MarshalAs(UnmanagedType.IUnknown)] object args); }
            [ComImport, Guid("45F4F6F3-D602-4F98-9A8A-3EFA152AD2D3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            public interface IScarlettInstallDone { void Invoke([MarshalAs(UnmanagedType.IUnknown)] object job, [MarshalAs(UnmanagedType.IUnknown)] object args); }
            [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
            public class ScarlettUpdateWatcher : IScarlettDownloadProgress, IScarlettDownloadDone, IScarlettInstallProgress, IScarlettInstallDone
            {
                void IScarlettDownloadProgress.Invoke(object job, object args) { }
                void IScarlettDownloadDone.Invoke(object job, object args) { }
                void IScarlettInstallProgress.Invoke(object job, object args) { }
                void IScarlettInstallDone.Invoke(object job, object args) { }
            }
            '@
                    } finally { $env:TEMP, $env:TMP = $temp }
                }
                return (New-Object ScarlettUpdateWatcher)
            }
            # Waits for a job, noting its percentage when that changes.
            function Follow($job, [string]$step) {
                $last = -1
                while (-not $job.IsCompleted) {
                    try { $now = [int]$job.GetProgress().PercentComplete; if ($now -ne $last) { $last = $now; Result "$step=$now" } } catch { }
                    Start-Sleep -Seconds 1
                }
            }
            # Asked to hold the rest (a game started, the charger came out), or Scarlett is gone and nobody would ask.
            function HeldBack {
                if ($hold -and (Test-Path -LiteralPath $hold)) { return $true }
                return (-not (Get-Process -Id $scarlett -ErrorAction SilentlyContinue))
            }
            # The restart that is due comes first, or Windows is busy by itself.
            function NotNow {
                if ((New-Object -ComObject Microsoft.Update.SystemInfo).RebootRequired) { Fail 60 'restart first' }
                Fail 61 'Windows is busy'
            }
            function InstallUpdate([string]$id) {
                if (HeldBack) { Fail 62 'held' }
                $session = New-Object -ComObject Microsoft.Update.Session
                $session.ClientApplicationID = 'Scarlett'
                try { $found = $session.CreateUpdateSearcher().Search("(UpdateID='$id') or (UpdateID='$id' and DeploymentAction='OptionalInstallation')") } catch { Result "hresult=$(Hr $_)"; Fail 30 'search' }
                $update = $null
                foreach ($u in $found.Updates) { if ($u.Identity.UpdateID -eq $id) { $update = $u } }
                if (-not $update -or $update.IsInstalled) { Fail 31 'not offered' }
                if ($update.Type -ne 1) { Fail 32 'not software' }
                foreach ($c in $update.Categories) { if ($c.CategoryID -eq '{{WindowsUpdateRules.Upgrades}}') { Fail 32 'a new Windows version' } }
                if (-not $update.EulaAccepted) { Fail 33 'terms' }
                if ($update.InstallationBehavior -and $update.InstallationBehavior.CanRequestUserInput) { Fail 33 'asks questions' }
                $updates = New-Object -ComObject Microsoft.Update.UpdateColl
                [void]$updates.Add($update)
                $watch = $null
                try { $watch = Watcher } catch { Result "watcher=$($_.Exception.Message)" }
                if (-not $update.IsDownloaded) {
                    Result 'download=0'
                    $downloader = $session.CreateUpdateDownloader()
                    $downloader.Updates = $updates
                    try {
                        $job = $null
                        if ($watch) { try { $job = $downloader.BeginDownload($watch, $watch, $null) } catch { Result "begin=$(Hr $_)" } }
                        if ($job) { Follow $job 'download'; $r = $downloader.EndDownload($job); try { $job.CleanUp() } catch { } }
                        else { $r = $downloader.Download() }
                    } catch { Result "hresult=$(Hr $_)"; Fail 34 'download' }
                    if ($r.ResultCode -ne 2 -and $r.ResultCode -ne 3) { Result ('hresult=0x{0:X8}' -f $r.GetUpdateResult(0).HResult); Fail 34 "download $($r.ResultCode)" }
                }
                # A game started while it came down: it keeps, and is installed another time.
                if (HeldBack) { Fail 62 'held' }
                $installer = $session.CreateUpdateInstaller()
                $installer.Updates = $updates
                try { $installer.AllowSourcePrompts = $false; $installer.ForceQuiet = $true } catch { }
                if ($installer.RebootRequiredBeforeInstallation) { Fail 60 'restart first' }
                if ($installer.IsBusy) { Fail 61 'Windows is busy' }
                Result 'install=0'
                try {
                    $job = $null
                    if ($watch) { try { $job = $installer.BeginInstall($watch, $watch, $null) } catch { $hr = Hr $_; Result "begin=$hr"; if (Refused $hr) { throw } } }
                    if ($job) { Follow $job 'install'; $r = $installer.EndInstall($job); try { $job.CleanUp() } catch { } }
                    else { $r = $installer.Install() }
                } catch { $hr = Hr $_; Result "hresult=$hr"; if (Refused $hr) { NotNow }; Fail 20 'install' }
                $one = $r.GetUpdateResult(0)
                Result "installer=$($r.ResultCode)"
                if ($one.ResultCode -ne 2 -and $one.ResultCode -ne 3) {
                    $hr = '0x{0:X8}' -f $one.HResult
                    Result "hresult=$hr"
                    if (Refused $hr) { NotNow }
                    return 20
                }
                if ($r.RebootRequired) { return 3010 }
                return 0
            }

            """;

        /// <summary>The codes an update ends with, as a result; <see cref="Held"/> isn't one.</summary>
        internal static WindowsUpdateResult ResultOf(int code) => code switch
        {
            0 => WindowsUpdateResult.Installed,
            3010 => WindowsUpdateResult.InstalledNeedsRestart,
            30 or 31 => WindowsUpdateResult.NotOffered,
            32 or 33 => WindowsUpdateResult.Terms,
            34 => WindowsUpdateResult.DownloadFailed,
            20 => WindowsUpdateResult.InstallFailed,
            57 => WindowsUpdateResult.Busy,
            60 => WindowsUpdateResult.RestartFirst,
            61 => WindowsUpdateResult.WindowsBusy,
            _ => WindowsUpdateResult.Failed,
        };

        private const int Held = 62;

        /// <summary>How a run that never reached its updates ended.</summary>
        internal static WindowsUpdateResult ResultOf(DriverScriptResult run) => run switch
        {
            DriverScriptResult.Declined => WindowsUpdateResult.Declined,
            DriverScriptResult.CouldNotStart => WindowsUpdateResult.CouldNotStart,
            DriverScriptResult.Busy => WindowsUpdateResult.Busy,
            _ => WindowsUpdateResult.Failed,
        };

        /// <summary>Where update <paramref name="n"/> of a run is, from its result file's lines (<see cref="DriverScripts.ReadResult"/>).</summary>
        internal static WindowsUpdateState StateOf(IReadOnlyDictionary<string, string> lines, int n)
        {
            string at = n.ToString(CultureInfo.InvariantCulture);
            if (!lines.TryGetValue(at, out var value)) return default;
            if (value == "held") return new(false, true, false, null, null);
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
                return code == Held ? new(true, true, false, null, null) : new(true, false, false, null, ResultOf(code));
            bool installing = lines.ContainsKey(at + ".install");
            // Nothing done yet is shown as the step alone.
            double? fraction = lines.TryGetValue(at + (installing ? ".install" : ".download"), out var text)
                && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int percent) && percent is > 0 and <= 100 ? percent / 100.0 : null;
            return new(true, false, installing, fraction, null);
        }

        /// <summary>A failure that counts towards leaving the update to Windows Settings: not one that only came at a bad time.</summary>
        internal static bool Counts(WindowsUpdateResult result) => result is WindowsUpdateResult.DownloadFailed or WindowsUpdateResult.InstallFailed or WindowsUpdateResult.Failed;
    }
}
