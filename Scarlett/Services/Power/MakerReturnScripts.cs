using Scarlett.Services.Devices;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// Gives the device back to the maker's software (Armoury Crate, Legion Space) once Scarlett is uninstalled. Scarlett's
    /// handoff leaves the maker's services disabled, and Windows runs nothing of an app's own when it is uninstalled: the
    /// services stayed disabled, and Armoury Crate then set itself up over and over without ever starting. So the handoff
    /// to Scarlett also registers a task of Windows' own that looks, at start-up and at sign-in, whether Scarlett is still
    /// there, and turns the services back on when it isn't. Scarlett's Game Bar widget, a package of its own that Windows
    /// leaves behind too, goes with it then. Handing the device back takes the task away again.
    /// Free of Windows calls so the scripts can be checked anywhere.
    /// </summary>
    internal static class MakerReturnScripts
    {
        /// <summary>The SYSTEM task that runs <see cref="ReturnScript"/>.</summary>
        public const string ReturnTask = "ScarlettReturnDevice";
        /// <summary>Under Program Files, where only administrators can write.</summary>
        public const string FolderUnderProgramFiles = @"Scarlett\ReturnDevice";
        public const string ScriptName = "return.ps1";

        private const string GamingKey = @"HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\GamingConfiguration";

        /// <summary>
        /// The maker's software a switch to Scarlett turns off, so it is to be given back: it had the device, or another app
        /// did (G-Helper) while the maker's services were still on. Null when they were off already, or it was removed.
        /// </summary>
        public static ControlAppState? TakenFrom(IReadOnlyList<ControlAppState> apps, ControlAppState owner)
        {
            if (owner.Maker) return owner.Installed ? owner : null;
            foreach (var app in apps) if (app is { Maker: true, Installed: true, Off: false }) return app;
            return null;
        }

        /// <summary>
        /// The part of a handoff that sees to the task. Scarlett takes the device: <paramref name="add"/> when it takes it
        /// from the maker's software, else nothing. A task that is there then stays: the maker's services can be off because
        /// an earlier handoff to Scarlett turned them off (G-Helper was opened since, and Scarlett chosen again). The device
        /// goes to another app: the task goes.
        /// </summary>
        public static string Handoff(bool toScarlett, IReadOnlyList<ControlAppState> apps, ControlAppState owner, Func<ControlAppState, string> add) =>
            !toScarlett ? RemoveScript : TakenFrom(apps, owner) is { } maker ? add(maker) : "";

        /// <summary>
        /// Scarlett has the device from the maker's software without the task being there (taken by an older version):
        /// choosing Scarlett again under Performance control registers it.
        /// </summary>
        public static bool Missing(bool scarlettControls, ControlAppState owner, bool registered) =>
            scarlettControls && owner is { Maker: true, Installed: true } && !registered;

        /// <summary>
        /// What the handoff to Scarlett runs, in the same prompt: writes the script and registers its task. Empty when
        /// Scarlett's own package name isn't known, since nothing could then tell that it is gone. It never fails the handoff.
        /// </summary>
        /// <param name="services">The maker's services the handoff disables.</param>
        /// <param name="packageName">Scarlett's package name.</param>
        /// <param name="widgetFamily">Scarlett's widget package family, which the handoff puts in Game Bar's device slot.</param>
        /// <param name="makersWidget">The maker's own widget, or null when it has none.</param>
        internal static string AddScript(string[] services, string? packageName, string widgetFamily, string? makersWidget)
        {
            if (string.IsNullOrEmpty(packageName) || !HidHideSetupScript.ValidPackageName(packageName)) return "";
            return $$"""
                # The maker's software comes back by itself if Scarlett is uninstalled: never part of the handoff's result.
                try {
                    $returnFolder = Join-Path $env:ProgramFiles '{{FolderUnderProgramFiles}}'
                    New-Item -ItemType Directory -Path $returnFolder -Force | Out-Null
                    $returnFile = Join-Path $returnFolder '{{ScriptName}}'
                    [IO.File]::WriteAllText($returnFile, '{{Quote(ReturnScript(services, packageName, widgetFamily, makersWidget))}}', (New-Object System.Text.UTF8Encoding($false)))
                    $returnAction = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$returnFile`""
                    # At sign-in too: Windows' fast start-up is a sign-in without a start-up. Some time in, so Windows'
                    # package store answers before the task asks whether Scarlett is installed.
                    $returnTriggers = @((New-ScheduledTaskTrigger -AtStartup), (New-ScheduledTaskTrigger -AtLogOn))
                    foreach ($returnTrigger in $returnTriggers) { $returnTrigger.Delay = 'PT1M' }
                    $returnPrincipal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
                    $returnSettings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 5)
                    Register-ScheduledTask -TaskName '{{ReturnTask}}' -TaskPath '\' -Action $returnAction -Trigger $returnTriggers -Principal $returnPrincipal -Settings $returnSettings -Force | Out-Null
                } catch { }
                """;
        }

        /// <summary>
        /// <paramref name="script"/>, which has an admin prompt of its own, with the task registered first: how someone whose
        /// device an older version took gets it without being asked anything more. <paramref name="add"/> is empty when there is
        /// nothing to register. It runs in a scope of its own and never fails, so the script does what it does without it.
        /// </summary>
        internal static string RideAlong(string add, string script) => add.Length == 0 ? script : "& {\n" + add + "\n}\n" + script;

        /// <summary>What a handoff to another app runs: the device is no longer Scarlett's, so there is nothing to give back.</summary>
        internal static string RemoveScript => $$"""
            # Nothing of the maker's is left for Scarlett to give back: never part of the handoff's result.
            try {
                Unregister-ScheduledTask -TaskName '{{ReturnTask}}' -TaskPath '\' -Confirm:$false -ErrorAction SilentlyContinue
                $returnFolder = Join-Path $env:ProgramFiles '{{FolderUnderProgramFiles}}'
                Remove-Item -LiteralPath $returnFolder -Recurse -Force -ErrorAction SilentlyContinue
            } catch { }
            """;

        /// <summary>
        /// The script the task runs. Does nothing while Scarlett is installed for any user, and looks twice, a minute apart,
        /// since an update takes the package away for a moment. Only services that are still disabled are touched, and Game
        /// Bar's slot only while Scarlett's widget is still in it. A service that can't be set keeps the task, so the next
        /// start tries again; otherwise the task and its folder go.
        /// </summary>
        internal static string ReturnScript(string[] services, string packageName, string widgetFamily, string? makersWidget) => $$"""
            # Scarlett: run at start-up and sign-in by the SYSTEM task {{ReturnTask}}. Written when Scarlett took control of
            # the device. Once Scarlett is uninstalled for every user, it turns the maker's services back on,
            # removes Scarlett's Game Bar widget and then itself.
            $ErrorActionPreference = 'Continue'
            $folder = $PSScriptRoot
            # Scarlett's package is missing: only when the list comes back whole (no error, not empty) and lacks it.
            function PackageMissing {
                try { $all = @(Get-AppxPackage -AllUsers -ErrorAction Stop) } catch { return $false }
                if ($all.Count -eq 0) { return $false }
                @($all | Where-Object { $_.Name -eq '{{Quote(packageName)}}' }).Count -eq 0
            }
            if (-not (PackageMissing)) { exit 0 }
            Start-Sleep -Seconds 60
            if (-not (PackageMissing)) { exit 0 }
            $sc = Join-Path $env:SystemRoot 'System32\sc.exe'
            $failed = $false
            foreach ($service in @(Get-Service -Name @({{string.Join(",", services.Select(s => $"'{Quote(s)}'"))}}) -ErrorAction SilentlyContinue)) {
                if ($service.StartType -ne 'Disabled') { continue }
                try {
                    Set-Service -Name $service.Name -StartupType Automatic -ErrorAction Stop
                    Start-Process -FilePath $sc -ArgumentList 'start', $service.Name -WindowStyle Hidden -ErrorAction SilentlyContinue
                } catch { $failed = $true }
            }
            if ((Get-ItemProperty '{{GamingKey}}' -ErrorAction SilentlyContinue).OEMGameBarWidget -eq '{{Quote(widgetFamily)}}') {
                {{ArmouryCrateScripts.SlotScript(scarlett: false, widgetInstalled: false, widgetFamily, makersWidget)}}
            }
            # Scarlett's own Game Bar widget, for every user: it does nothing without Scarlett.
            $widget = '{{Quote(widgetFamily)}}'
            try {
                Get-AppxPackage -AllUsers -ErrorAction Stop | Where-Object { $_.PackageFamilyName -eq $widget } | Remove-AppxPackage -AllUsers -ErrorAction Stop
            } catch { }
            if ($failed) { exit 1 }
            Unregister-ScheduledTask -TaskName '{{ReturnTask}}' -TaskPath '\' -Confirm:$false -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue
            # Program Files\Scarlett holds other helpers on some devices: it goes only when empty.
            $parent = Split-Path $folder
            if ((Test-Path -LiteralPath $parent) -and @(Get-ChildItem -LiteralPath $parent -Force).Count -eq 0) { Remove-Item -LiteralPath $parent -Force -ErrorAction SilentlyContinue }
            exit 0
            """;

        /// <summary>A value inside a single-quoted PowerShell string.</summary>
        private static string Quote(string value) => value.Replace("'", "''");
    }
}
