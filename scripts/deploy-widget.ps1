# Unpacks the widget's built .msix into a fresh layout folder and registers it (developer mode).
$ErrorActionPreference = 'Stop'
try {
    # Newest widget package from Visual Studio (AppPackages) or scripts\package.ps1 (dist).
    $repo = Resolve-Path (Join-Path $PSScriptRoot '..')
    $msix = Get-ChildItem (Join-Path $repo 'ScarlettWidget\AppPackages'), (Join-Path $repo 'dist') -Recurse -Filter 'ScarlettWidget_*_x64.msix' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime | Select-Object -Last 1
    if (-not $msix) { throw 'No widget package found. Build one with scripts\package.ps1 or Visual Studio first.' }
    $root = 'C:\dev\scarlett-widget-layout'
    New-Item -ItemType Directory -Force $root | Out-Null
    $n = 1 + [int](Get-Content "$root\counter" -ErrorAction SilentlyContinue)
    $dst = Join-Path $root $n
    Copy-Item $msix.FullName "$root\w.zip" -Force
    Expand-Archive "$root\w.zip" $dst -Force
    foreach ($f in "$root\w.zip", "$dst\AppxSignature.p7x", "$dst\AppxBlockMap.xml", "$dst\[Content_Types].xml") {
        Remove-Item -LiteralPath $f -Force -ErrorAction SilentlyContinue
    }
    [xml]$m = Get-Content "$dst\AppxManifest.xml"
    $v = [version]$m.Package.Identity.Version
    $m.Package.Identity.Version = '{0}.{1}.{2}.{3}' -f $v.Major, $v.Minor, $v.Build, $n
    $m.Save("$dst\AppxManifest.xml")
    Add-AppxPackage -Register "$dst\AppxManifest.xml" -ForceUpdateFromAnyVersion -ForceApplicationShutdown
    Set-Content "$root\counter" $n
    $p = Get-AppxPackage ScarlettWidget
    "installed: $($p.PackageFamilyName) v$($p.Version)"
    Get-ChildItem $root -Directory | Where-Object { $_.Name -ne "$n" } | ForEach-Object { Remove-Item $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }
} catch { 'DEPLOY FAILED: ' + $_.Exception.Message }
