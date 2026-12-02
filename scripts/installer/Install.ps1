# Installs Scarlett and the Scarlett Command Center widget from this folder.
# Run Install.bat (it asks for administrator rights), or:
#   powershell -ExecutionPolicy Bypass -File Install.ps1
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot

function Pause-Exit([int]$code) { Write-Host ''; Read-Host 'Press Enter to close'; exit $code }

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) {
    Start-Process powershell -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit
}

Write-Host 'Scarlett installer' -ForegroundColor Red
Write-Host ''

try {
    # 1. Windows version
    $build = [Environment]::OSVersion.Version.Build
    if ($build -lt 26100) {
        Write-Host "Scarlett needs Windows 11 24H2 or later (build 26100+). This PC has build $build." -ForegroundColor Yellow
        Pause-Exit 1
    }

    # 2. Developer Mode (Windows only lets sideloaded home apps use Xbox mode with it on)
    $unlock = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock'
    $devMode = (Get-ItemProperty $unlock -ErrorAction SilentlyContinue).AllowDevelopmentWithoutDevLicense -eq 1
    if (-not $devMode) {
        Write-Host 'Scarlett needs Developer Mode (Settings > System > Advanced > Developer Mode).'
        $answer = Read-Host 'Turn Developer Mode on now? [Y/n]'
        if ($answer -and $answer -notmatch '^[Yy]') { Write-Host 'Cancelled.'; Pause-Exit 1 }
        New-Item $unlock -Force | Out-Null
        Set-ItemProperty $unlock -Name AllowDevelopmentWithoutDevLicense -Value 1 -Type DWord
        Write-Host '  Developer Mode is on.'
    }

    # 3. Trust Scarlett's signing certificate (public certificate only; lets Windows verify the packages)
    Write-Host 'Trusting the Scarlett signing certificate...'
    Import-Certificate -FilePath (Join-Path $here 'Scarlett.cer') -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null

    # 4. Framework packages (skipped when the same or a newer version is already installed)
    $deps = Get-ChildItem (Join-Path $here 'Dependencies') -Include *.appx, *.msix -Recurse -ErrorAction SilentlyContinue
    foreach ($dep in $deps) {
        try { Add-AppxPackage -Path $dep.FullName -ErrorAction Stop; Write-Host "  installed $($dep.Name)" }
        catch { Write-Host "  $($dep.Name): already up to date" }
    }

    # 5. Scarlett and the widget
    foreach ($pattern in 'Scarlett_*.msix', 'ScarlettWidget_*.msix') {
        $package = Get-ChildItem $here -Filter $pattern | Select-Object -First 1
        if (-not $package) { throw "Missing $pattern next to this script." }
        Write-Host "Installing $($package.Name)..."
        Add-AppxPackage -Path $package.FullName -DependencyPath $deps.FullName -ForceApplicationShutdown
    }

    Write-Host ''
    Write-Host 'Scarlett is installed.' -ForegroundColor Green
    Write-Host 'Next: Settings > Gaming > Xbox mode > Choose home app > Scarlett, then open Scarlett.'
    Write-Host 'Optional: in Game Bar, pin the "Scarlett Command Center" widget.'
    Pause-Exit 0
}
catch {
    Write-Host ''
    Write-Host "Installation failed: $($_.Exception.Message)" -ForegroundColor Red
    Pause-Exit 1
}
