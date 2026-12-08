# Power button probe: what does Windows itself report when the power button is pressed?
#
# For Scarlett's Enhanced sleep. On the ROG Xbox Ally X the power button is a HID device Scarlett can listen to. On the
# ROG Ally and Ally X it is the plain ACPI power button, which no app can listen to directly. Windows' own kernel trace
# does report it (seen in a VM on 2026-12-07 with the button set to "Do nothing"): the ACPI driver logs the button
# (Microsoft-Windows-Kernel-Acpi, events 24 and 25) and the power manager logs the action it takes for it
# (Microsoft-Windows-Kernel-Power, event 555). This script checks that on a real device.
#
# What it does, for about a minute:
#   1. notes every power plan's power button action and sets it to "Do nothing", so a press does not sleep the device
#   2. records Windows' kernel power and ACPI trace while you press the power button three times
#   3. puts every plan back exactly as it was, and writes power-button-probe.txt next to this script
# A second, hidden process puts the plans back after three minutes whatever happens to this window.
#
# Run it from an administrator PowerShell, with Scarlett closed:
#   powershell -NoProfile -ExecutionPolicy Bypass -File power-button-probe.ps1
# -Presses 0 records for -Seconds without asking for presses (for a press sent some other way).

param([int]$Presses = 3, [int]$Seconds = 0, [switch]$AllowScarlett)

$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'
$Session = 'ScarlettPbtnProbe'
$Sub = '4f971e89-eebd-4455-a8de-9e59040e7347'   # power buttons and lid
$Set = '7648efa3-dd9c-4e3e-b566-50f929386280'   # power button action
$Out = if ($PSScriptRoot) { $PSScriptRoot } else { $env:TEMP }
try { [IO.File]::WriteAllText((Join-Path $Out 'power-button-probe.tmp'), 'x'); Remove-Item (Join-Path $Out 'power-button-probe.tmp') }
catch { $Out = $env:TEMP }
$Report = Join-Path $Out 'power-button-probe.txt'
$Etl = Join-Path $env:TEMP 'power-button-probe.etl'

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { Write-Host 'Run this from an administrator PowerShell (right-click, Run as administrator).'; exit 2 }
if (-not $AllowScarlett -and (Get-Process -Name Scarlett -ErrorAction SilentlyContinue)) {
    Write-Host 'Scarlett is running. Close it first (Enhanced sleep would act on the press itself), then run this again.'; exit 2
}

function Hex-Values($text) { [regex]::Matches($text, '0x[0-9a-fA-F]{8}') | ForEach-Object { [Convert]::ToInt32($_.Value, 16) } }

# Every plan's current action (AC, DC). The Allys have several plans and switch between them.
$plans = @()
foreach ($m in [regex]::Matches((powercfg /l | Out-String), '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}')) {
    $v = @(Hex-Values (powercfg /qh $m.Value $Sub $Set | Out-String))
    if ($v.Count -ge 2) { $plans += [pscustomobject]@{ Guid = $m.Value; Ac = $v[-2]; Dc = $v[-1] } }
}
$active = [regex]::Match((powercfg /getactivescheme | Out-String), '[0-9a-fA-F]{8}-[0-9a-fA-F-]{27}').Value
if ($plans.Count -eq 0 -or -not $active) { Write-Host 'Could not read the power plans; nothing was changed.'; exit 3 }

$restore = (($plans | ForEach-Object { "powercfg /setacvalueindex $($_.Guid) $Sub $Set $($_.Ac); powercfg /setdcvalueindex $($_.Guid) $Sub $Set $($_.Dc)" }) -join '; ') + "; powercfg /setactive $active"
$restoreFile = Join-Path $env:TEMP 'power-button-probe-restore.ps1'
Set-Content -Path $restoreFile -Value $restore -Encoding ascii
# The safety net: restores after three minutes even if this window is closed or the script is stopped.
$watchdog = Start-Process powershell -WindowStyle Hidden -PassThru -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command',
    "Start-Sleep 180; logman stop $Session -ets; & '$restoreFile'"

$lines = New-Object System.Collections.Generic.List[string]
function Say($text) { Write-Host $text; $lines.Add($text) }
function Stamp { (Get-Date).ToUniversalTime().ToString('HH:mm:ss.fff') }

$started = Get-Date
try {
    $bios = Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\BIOS' -ErrorAction SilentlyContinue
    Say "Power button probe, $((Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ss')) UTC"
    Say "Device: $($bios.SystemManufacturer) | $($bios.SystemProductName) | board $($bios.BaseBoardProduct) | BIOS $($bios.BIOSVersion)"
    Say "Windows: $([Environment]::OSVersion.Version) | session $([Diagnostics.Process]::GetCurrentProcess().SessionId)"
    foreach ($p in $plans) { Say "plan $($p.Guid): power button action AC $($p.Ac), DC $($p.Dc)$(if ($p.Guid -eq $active) { ' (active)' })" }
    # Which devices could carry the button: the ACPI buttons, and HID button collections.
    Get-CimInstance Win32_PnPEntity -ErrorAction SilentlyContinue |
        Where-Object { $_.PNPDeviceID -match 'PNP0C0C|PNP0C0E|PNP0C0D|ACPI0011|FixedButton|ACPI_FIXED' } |
        ForEach-Object { Say "button device: $($_.PNPDeviceID) | $($_.Name) | $($_.Status)" }

    foreach ($p in $plans) { powercfg /setacvalueindex $p.Guid $Sub $Set 0; powercfg /setdcvalueindex $p.Guid $Sub $Set 0 }
    powercfg /setactive $active
    $now = @(Hex-Values (powercfg /qh $active $Sub $Set | Out-String))
    if ($now.Count -lt 2 -or $now[-2] -ne 0 -or $now[-1] -ne 0) { Say 'The active plan did not take "Do nothing"; stopping without asking for a press.'; throw 'the plans did not change' }
    Say 'Every plan is on "Do nothing" for the test.'

    logman stop $Session -ets 2>&1 | Out-Null
    Remove-Item $Etl -ErrorAction SilentlyContinue
    logman start $Session -p Microsoft-Windows-Kernel-Acpi 0xffffffffffffffff 0xff -o $Etl -ets | Out-Null
    logman update $Session -p Microsoft-Windows-Kernel-Power 0xffffffffffffffff 0xff -ets | Out-Null
    Say "$(Stamp) trace started"
    Start-Sleep -Seconds 4

    for ($i = 1; $i -le $Presses; $i++) {
        Say "$(Stamp) >>> Press the power button briefly now ($i of $Presses). Do not hold it."
        Start-Sleep -Seconds 8
    }
    if ($Seconds -gt 0) { Say "$(Stamp) recording for $Seconds s"; Start-Sleep -Seconds $Seconds }
    Start-Sleep -Seconds 3
    Say "$(Stamp) trace stopped"
}
catch { Say "Stopped early: $_" }
finally {
    logman stop $Session -ets 2>&1 | Out-Null
    & $restoreFile
    if ($watchdog -and -not $watchdog.HasExited) { Stop-Process -Id $watchdog.Id -Force -ErrorAction SilentlyContinue }
    $ok = $true
    foreach ($p in $plans) {
        $v = @(Hex-Values (powercfg /qh $p.Guid $Sub $Set | Out-String))
        if ($v.Count -lt 2 -or $v[-2] -ne $p.Ac -or $v[-1] -ne $p.Dc) { $ok = $false; Say "plan $($p.Guid) is NOT back: AC $($v[-2]), DC $($v[-1]), expected AC $($p.Ac), DC $($p.Dc)" }
    }
    if ($ok) { Say 'Every plan is back to what it was.'; Remove-Item $restoreFile -ErrorAction SilentlyContinue }
    else { Say "To put them back by hand, run: powershell -ExecutionPolicy Bypass -File `"$restoreFile`"" }
}

# What the trace holds.
function Fields($e) { ((($e.Properties | ForEach-Object { $_.Value }) -join ' | ') -replace '\s+', ' ') }
if (Test-Path $Etl) {
    Say ''
    Say 'Reading the trace (this can take a minute)...'
    $events = @(Get-WinEvent -Path $Etl -Oldest -ErrorAction SilentlyContinue)
    Say "$($events.Count) events"
    Say ''
    Say '-- ACPI driver (24: button notification, 25: button request completed; mask 1 power, 2 sleep, 4 lid)'
    $acpi = @($events | Where-Object { $_.ProviderName -match 'Kernel-Acpi' })
    foreach ($e in ($acpi | Where-Object { $_.Id -eq 24 -or $_.Id -eq 25 })) { Say "$($e.TimeCreated.ToUniversalTime().ToString('HH:mm:ss.fff')) ACPI $($e.Id) :: $(Fields $e)" }
    Say "other ACPI events: $((($acpi | Where-Object { $_.Id -ne 24 -and $_.Id -ne 25 } | Group-Object Id | ForEach-Object { $_.Name + 'x' + $_.Count }) -join ' '))"
    Say ''
    Say '-- Power manager, events seen 12 times or fewer (555: the power action it ran)'
    $kp = @($events | Where-Object { $_.ProviderName -match 'Kernel-Power' })
    $groups = $kp | Group-Object Id
    $rare = @($groups | Where-Object { $_.Count -le 12 } | ForEach-Object { [int]$_.Name })
    foreach ($e in ($kp | Where-Object { $rare -contains $_.Id })) { Say "$($e.TimeCreated.ToUniversalTime().ToString('HH:mm:ss.fff')) KP $($e.Id) :: $(Fields $e)" }
    Say ''
    Say "power manager counts: $((($groups | Sort-Object Count | ForEach-Object { $_.Name + 'x' + $_.Count }) -join ' '))"
}
else { Say 'No trace file was written.' }

Say ''
Say '-- System log, Kernel-Power, during the test'
Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Microsoft-Windows-Kernel-Power'; StartTime = $started } -ErrorAction SilentlyContinue |
    Sort-Object TimeCreated | ForEach-Object { Say "$($_.TimeCreated.ToUniversalTime().ToString('HH:mm:ss.fff')) id $($_.Id) :: $(($_.Message -replace '\s+', ' '))" }

Set-Content -Path $Report -Value $lines -Encoding utf8
Write-Host ''
Write-Host "Done. Send this file: $Report"
