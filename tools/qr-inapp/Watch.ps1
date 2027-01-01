# Run in PowerShell 7 on the same desktop as Scarlett. Observe only.
[CmdletBinding()]
param([ValidateRange(1,100)][int]$Cycles=3,
      [ValidateRange(10,3600)][int]$TimeoutSeconds=300,
      [string]$JournalDir, [switch]$SelfTest,
      [ValidateSet('Cycles','Exclusion','Restart')][string]$Mode='Cycles')
$ErrorActionPreference='Stop'
function Get-ProbeJournal($Directory, [int]$ProcessId, [long]$Started) {
    if (!(Test-Path -LiteralPath $Directory)) {return 'None'}
    foreach ($file in Get-ChildItem -LiteralPath $Directory -Filter '*.qr' -File) {
        try { $bytes=[IO.File]::ReadAllBytes($file.FullName) }
        catch [IO.FileNotFoundException] {continue}
        if ($bytes.Length -le 32 -or $bytes.Length -gt 1MB) {throw 'Invalid journal length'}
        [byte[]]$data=$bytes[32..($bytes.Length-1)]
        if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($data)) -ne [Convert]::ToHexString([byte[]]$bytes[0..31])) {
            throw 'Invalid journal checksum'
        }
        $record=[Text.Encoding]::UTF8.GetString($data) | ConvertFrom-Json
        foreach ($target in $record.Processes) {
            if ($target.Pid -eq $ProcessId -and $target.Start -eq $Started) {
                if ($record.State -eq 2) {return 'Held'}
                return 'Transition'
            }
        }
    }
    return 'None'
}
function Get-Step($Phase, $Previous, $Counter, $Frozen, $Journal) {
    if ($Counter -lt $Previous) {throw 'Progress rolled back'}
    if ($Phase -eq 'Ready' -and $Frozen -and $Journal -eq 'Held' -and $Counter -eq $Previous) {return 'Held'}
    if ($Phase -eq 'Held' -and !$Frozen -and $Journal -eq 'None' -and $Counter -gt $Previous) {return 'Resumed'}
    return $Phase
}
if ($PSVersionTable.PSVersion.Major -lt 7 -or [Environment]::Version.Major -lt 6) {throw 'Use PowerShell 7.2+'}
if ($SelfTest) {
    $dir=(New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N')))).FullName
    $data=[Text.Encoding]::UTF8.GetBytes('{"Processes":[{"Pid":7,"Start":638999999999999999}],"State":2}')
    $file=Join-Path $dir 'input.qr'
    [IO.File]::WriteAllBytes($file,([Security.Cryptography.SHA256]::HashData($data)+$data))
    if ((Get-ProbeJournal $dir 7 638999999999999999) -ne 'Held' -or
        (Get-ProbeJournal $dir 7 638999999999999998) -ne 'None' -or
        (Get-Step Ready 30 30 $true Held) -ne 'Held' -or
        (Get-Step Ready 30 30 $true None) -ne 'Ready' -or
        (Get-Step Held 30 31 $false Held) -ne 'Held' -or
        (Get-Step Held 30 31 $false None) -ne 'Resumed') {throw 'Probe self-test failed'}
    try { Get-Step Held 30 1 $false None; throw 'Missed rollback' }
    catch {if ($_.Exception.Message -ne 'Progress rolled back') {throw}}
    'Observer self-test passed'
    return
}
function Get-TestLauncher {
    $apps=@(Get-Process Scarlett -ErrorAction Ignore)
    if ($apps.Count -ne 1) {throw 'Start exactly one test build of Scarlett first'}
    $assembly=Join-Path (Split-Path $apps[0].Path) 'Scarlett.dll'
    $local=(Resolve-Path "$PSScriptRoot/../../Scarlett/bin/x64/Release/net9.0-windows10.0.26100.0/win-x64/Scarlett.dll").Path
    if ((Get-FileHash -LiteralPath $assembly).Hash -ne (Get-FileHash -LiteralPath $local).Hash) {
        throw 'Running Scarlett differs from this Release build. No changes were made.'
    }
    return $apps[0]
}
$launcher=Get-TestLauncher
$launchTime=$launcher.StartTime
if ($Mode -eq 'Restart') {$Cycles=1}
if (!$JournalDir) {
    $package=@(Get-AppxPackage -Name Scarlett | Where-Object {
        $_.InstallLocation -eq (Split-Path $launcher.Path)
    })
    if ($package.Count -ne 1) {throw 'Specify -JournalDir for the test package'}
    $JournalDir=Join-Path $env:LOCALAPPDATA "Packages\$($package[0].PackageFamilyName)\LocalState\QuickResume"
}
$exe=(Resolve-Path "$PSScriptRoot/bin/Release/net9.0-windows/ScarlettResumeProbe.exe").Path
$timer=[Diagnostics.Stopwatch]::StartNew()
"Launch ScarlettResumeProbe from Scarlett. Waiting for $Cycles cycle(s)."
do {
    $found=@(Get-Process ScarlettResumeProbe -ErrorAction Ignore | Where-Object Path -eq $exe)
    if ($timer.Elapsed.TotalSeconds -ge $TimeoutSeconds) {throw 'No test process'}
    Start-Sleep -Milliseconds 500
} until ($found.Count -eq 1)
$p=$found[0]
$started=$p.StartTime.ToUniversalTime().Ticks
$map=$null
for ($n=0; $n -lt 20 -and !$map; $n++) {
    try { $map=[IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting("Local\ScarlettProbe-$($p.Id)",[IO.MemoryMappedFiles.MemoryMappedFileRights]::Read) }
    catch [IO.FileNotFoundException] {Start-Sleep -Milliseconds 250}
}
if (!$map) {throw 'Probe did not initialize'}
$view=$map.CreateViewAccessor(0,0,[IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read)
try {
    $nonce=[byte[]]::new(16)
    [void]$view.ReadArray(16,$nonce,0,16)
    $id=([guid]::new($nonce)).ToString('N')
    $root=Join-Path $env:LOCALAPPDATA "Scarlett-QR-Tests\Probe\$($p.Id)\$id"
    $save=Join-Path $root 'checkpoint.bin'
    $hash=(Get-FileHash -LiteralPath $save).Hash
    $token=$view.ReadInt32(8)
    $last=$view.ReadInt64(0)
    $phase='Ready'
    $results=@()
    $before=$p.WorkingSet64
    if ($Mode -eq 'Exclusion') {
        "With Quick Resume disabled for the probe, try suspending it in Scarlett within 30 seconds."
        $watch=[Diagnostics.Stopwatch]::StartNew()
        $advanced=$watch.Elapsed
        while ($watch.Elapsed.TotalSeconds -lt 30) {
            Start-Sleep -Milliseconds 500
            $p.Refresh()
            $now=$view.ReadInt64(0)
            if ($p.HasExited -or $now -lt $last -or $view.ReadInt32(8) -ne $token -or
                (Get-ProbeJournal $JournalDir $p.Id $started) -ne 'None') {throw 'Unexpected suspension or restart'}
            if ($now -gt $last) {$advanced=$watch.Elapsed}
            if (($watch.Elapsed-$advanced).TotalSeconds -gt 3) {throw 'Progress stalled'}
            $last=$now
        }
        if ((Get-FileHash -LiteralPath $save).Hash -ne $hash) {throw 'Checkpoint changed'}
        "No freeze observed for 30 s. Confirm manually that suspension was refused or unavailable."
        return
    }
    "Ready. Use Quick Resume in Scarlett. Hold for at least 3 seconds, then resume."
    while ($results.Count -lt $Cycles) {
        if ($timer.Elapsed.TotalSeconds -ge $TimeoutSeconds) {throw "Timeout in $phase. No process was terminated."}
        Start-Sleep -Milliseconds 750
        $p.Refresh()
        if ($p.HasExited -or $view.ReadInt32(8) -ne $token) {throw 'Original session lost'}
        $journal=Get-ProbeJournal $JournalDir $p.Id $started
        $frozen=$false
        if ($journal -eq 'Held') {
            $frozen=$p.Threads.Count -gt 0
            foreach ($thread in $p.Threads) {
                if ($thread.ThreadState -ne 'Wait' -or $thread.WaitReason -ne 'Suspended') {$frozen=$false; break}
            }
        }
        $now=$view.ReadInt64(0)
        $next=Get-Step $phase $last $now $frozen $journal
        if ($next -ne $phase -and $next -eq 'Held') {
            $held=$p.WorkingSet64
            if ($Mode -eq 'Restart') {
                "Held at $now. Restart only Scarlett, then resume from its restored card."
            } else { "Held at $now. Resume via Scarlett." }
        }
        if ($next -eq 'Resumed') {
            if ($Mode -eq 'Restart' -and (!$launcher.HasExited -or (Get-TestLauncher).StartTime -le $launchTime)) {
                throw 'No new Scarlett instance confirmed'
            }
            if ((Get-FileHash -LiteralPath $save).Hash -ne $hash) {throw 'Checkpoint changed'}
            $results+=[pscustomobject]@{cycle=$results.Count+1;progress=$now;beforeBytes=$before;heldBytes=$held;afterBytes=$p.WorkingSet64;checkpoint='OK'}
            $results | Export-Csv -NoTypeInformation -Path "$root/report.csv"
            "PASS $($results.Count)/$Cycles"
            $next='Ready'
            $before=$p.WorkingSet64
        }
        $phase=$next
        $last=$now
    }
    "Report $root\report.csv"
} finally { $view.Dispose(); $map.Dispose(); $p.Dispose() }
