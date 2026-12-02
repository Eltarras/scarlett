# Runs on the Ally inside the desktop session (see ally.sh). Copies the build output to a fresh
# layout folder and registers it with a new revision number, so Windows never sees a "same version,
# changed manifest" package and the build folder is never locked by the registered app.
$ErrorActionPreference = 'Stop'
try {
    $src  = 'C:\dev\scarlett-launcher\Scarlett\bin\x64\Debug\net9.0-windows10.0.26100.0\win-x64'
    $root = 'C:\dev\scarlett-layout'
    New-Item -ItemType Directory -Force $root | Out-Null
    $n = 1 + [int](Get-Content "$root\counter" -ErrorAction SilentlyContinue)
    $dst = Join-Path $root $n
    robocopy $src $dst /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed ($LASTEXITCODE)" }

    $manifest = Join-Path $dst 'AppxManifest.xml'
    [xml]$m = Get-Content $manifest
    $v = [version]$m.Package.Identity.Version
    $m.Package.Identity.Version = '{0}.{1}.{2}.{3}' -f $v.Major, $v.Minor, $v.Build, $n
    $m.Save($manifest)

    Add-AppxPackage -Register $manifest -ForceUpdateFromAnyVersion -ForceApplicationShutdown
    Set-Content "$root\counter" $n
    $p = Get-AppxPackage Scarlett
    "installed: $($p.PackageFamilyName) v$($p.Version) from $dst"

    # Drop older layouts (ignore any that Windows still has open).
    Get-ChildItem $root -Directory | Where-Object { $_.Name -ne "$n" } | ForEach-Object {
        Remove-Item $_.FullName -Recurse -Force -ErrorAction SilentlyContinue
    }
} catch {
    'DEPLOY FAILED: ' + $_.Exception.Message
}
