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

# Turn off QuickEdit for this window: on a touchscreen a tap would start a text selection, which pauses the script.
try {
    Add-Type -Namespace Scarlett -Name Console -MemberDefinition @'
[DllImport("kernel32.dll")] public static extern System.IntPtr GetStdHandle(int handle);
[DllImport("kernel32.dll")] public static extern bool GetConsoleMode(System.IntPtr handle, out uint mode);
[DllImport("kernel32.dll")] public static extern bool SetConsoleMode(System.IntPtr handle, uint mode);
'@
    $stdin = [Scarlett.Console]::GetStdHandle(-10)
    $mode = 0
    if ([Scarlett.Console]::GetConsoleMode($stdin, [ref]$mode)) {
        # clear ENABLE_QUICK_EDIT_MODE (0x40); ENABLE_EXTENDED_FLAGS (0x80) makes the change stick
        [void][Scarlett.Console]::SetConsoleMode($stdin, ($mode -band -bnot 0x40) -bor 0x80)
    }
} catch { }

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

    # 4. Framework packages (skipped when the same or a newer version is already installed).
    #    Installed on their own, so step 5 doesn't list them: Windows refuses a dependency a package doesn't use.
    #    A package that is already installed at the same or a newer version is skipped: re-installing it would need
    #    every app using it (Armoury Crate, Gaming Services…) to close.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    function Get-PackageIdentity([string]$path) {
        $zip = [IO.Compression.ZipFile]::OpenRead($path)
        try {
            $entry = $zip.GetEntry('AppxManifest.xml')
            $reader = New-Object IO.StreamReader($entry.Open())
            try { [xml]$m = $reader.ReadToEnd() } finally { $reader.Dispose() }
            $m.Package.Identity
        } finally { $zip.Dispose() }
    }
    $deps = Get-ChildItem (Join-Path $here 'Dependencies') -Include *.appx, *.msix -Recurse -ErrorAction SilentlyContinue
    foreach ($dep in $deps) {
        $id = Get-PackageIdentity $dep.FullName
        $have = Get-AppxPackage -Name $id.Name | Where-Object { "$($_.Architecture)" -eq $id.ProcessorArchitecture -and [version]$_.Version -ge [version]$id.Version }
        if ($have) { Write-Host "  $($dep.Name): already installed"; continue }
        try { Add-AppxPackage -Path $dep.FullName -ErrorAction Stop; Write-Host "  installed $($dep.Name)" }
        catch {
            $msg = $_.Exception.Message
            if ($msg -match '0x80073D06') { Write-Host "  $($dep.Name): a newer version is installed" }
            elseif ($msg -match '0x80073D02') { Write-Host "  $($dep.Name): in use by another app, keeping the installed one" -ForegroundColor Yellow }
            else { throw "Couldn't install $($dep.Name): $msg" }
        }
    }

    # 5. Scarlett and the widget
    foreach ($pattern in 'Scarlett_*.msix', 'ScarlettWidget_*.msix') {
        $package = Get-ChildItem $here -Filter $pattern | Select-Object -First 1
        if (-not $package) { throw "Missing $pattern next to this script." }
        Write-Host "Installing $($package.Name)..."
        Add-AppxPackage -Path $package.FullName -ForceApplicationShutdown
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
