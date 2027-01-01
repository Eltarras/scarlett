# Build only. No package registration or changes to the installed copy of Scarlett.
[CmdletBinding()]
param([switch]$SkipLauncher)
$ErrorActionPreference='Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$probePath=Join-Path $PSScriptRoot 'bin/Release/net9.0-windows/ScarlettResumeProbe.exe'
if (Get-Process ScarlettResumeProbe -ErrorAction Ignore | Where-Object Path -eq $probePath) {
    throw 'Close the running test probe before rebuilding.'
}
if (!$SkipLauncher) {
    dotnet msbuild "$root/Scarlett/Scarlett.csproj" /restore /m /v:minimal /nologo /p:Configuration=Release /p:Platform=x64 /p:RuntimeIdentifier=win-x64
    if ($LASTEXITCODE) { throw 'Launcher build failed' }
}
dotnet build "$PSScriptRoot/ScarlettResumeProbe.csproj" -c Release --nologo
if ($LASTEXITCODE) { throw 'Probe build failed' }
(Resolve-Path "$PSScriptRoot/bin/Release/net9.0-windows/ScarlettResumeProbe.exe").Path
