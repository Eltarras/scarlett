#requires -Version 7.2
[CmdletBinding()]
param([ValidateRange(1,3)][int]$Count=3,
      [ValidateRange(1,10)][int]$Cycles=1,
      [ValidateRange(5,300)][int]$HoldSeconds=15,
      [ValidateSet('Process','Gameplay')][string]$Mode='Process',
      [switch]$Plan, [switch]$SelfTest)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/Observer.ps1"

# Only tested layouts. Do not infer the primary process from the first EXE or launcher.
$profiles=@{
    'steam:1065310'=@('HighMoon\Binaries\Win64\HighMoon-Win64-Shipping.exe',"$env:LOCALAPPDATA\HighMoon\Saved\SaveGames")
    'steam:1496790'=@('Mercury\Binaries\Win64\GothamKnights.exe',"$env:LOCALAPPDATA\WB Games\Gotham Knights\Steam\Saved\SaveGames")
    'steam:1975580'=@('Wild Woods.exe',"$env:USERPROFILE\AppData\LocalLow\Octofox Games\Wild Woods\SaveData")
}
function Select-Games($library,$limit) {
    $seen=@{}
    foreach ($item in $library) {
        if ($item.IsApp -or !$profiles.ContainsKey($item.Key) -or $seen.ContainsKey($item.Key)) {continue}
        $seen[$item.Key]=$true
        $item
        if ($seen.Count -eq $limit) {break}
    }
}
function Get-SaveList($dir) {
    if (!(Test-Path -LiteralPath $dir -PathType Container)) {throw 'Missing save directory'}
    Get-ChildItem -LiteralPath $dir -File -Recurse -Force | Sort-Object FullName | ForEach-Object {
        [IO.Path]::GetRelativePath($dir,$_.FullName)+' '+(Get-FileHash -LiteralPath $_.FullName).Hash
    }
}
function Get-Changes($before,$after) {
    $old=@{}
    foreach ($row in $before) { $old[$row.Substring(0,$row.Length-65)]=$row }
    foreach ($row in $after) {
        $path=$row.Substring(0,$row.Length-65)
        if ($old[$path] -cne $row) { [IO.Path]::GetFileName($path) }
        $old.Remove($path)
    }
    foreach ($path in $old.Keys) { [IO.Path]::GetFileName($path) }
}
function Test-Card($cards,$key,$id,$ticks) {
    if (@($cards).Count -ne 1 -or $cards[0].Key -ne $key) {return $false}
    $card=$cards[0]
    for ($i=0;$i -lt $card.Pids.Count;$i++) {
        if ($card.Pids[$i] -eq $id -and $card.Starts[$i] -eq $ticks) {return $true}
    }
    return $false
}
function Wait-Until($condition,[int]$seconds,$errorText) {
    $timer=[Diagnostics.Stopwatch]::StartNew()
    do {
        if (& $condition) {return}
        Start-Sleep -Milliseconds 250
    } while ($timer.Elapsed.TotalSeconds -lt $seconds)
    throw $errorText
}
function Send-Command($operation) {
    # The widget directory is shared by publisher. Never dispatch into a second launcher.
    $apps=@(Get-Process Scarlett -ErrorAction Ignore)
    if ($launcher.HasExited -or $apps.Count -ne 1 -or $apps[0].Id -ne $launcher.Id) {throw 'Launcher changed'}
    $path=Join-Path $shared ("cmd-"+[guid]::NewGuid().ToString('N')+'.json')
    $message=if ($operation -eq 'probe') {'{"t":"checkTest"}'} else {@{t='qr';op=$operation}|ConvertTo-Json -Compress}
    [IO.File]::WriteAllText("$path.tmp",$message)
    [IO.File]::Move("$path.tmp",$path)
    try { Wait-Until {![IO.File]::Exists($path)} 6 'Command not consumed' }
    finally {if ([IO.File]::Exists($path)) {[IO.File]::Delete($path)}}
}
function Get-CurrentGame {
    $previous=[IO.File]::GetLastWriteTimeUtc($widget)
    Send-Command probe
    Wait-Until {[IO.File]::GetLastWriteTimeUtc($widget) -gt $previous} 5 'Widget state is stale'
    (Get-Content -LiteralPath $widget -Raw | ConvertFrom-Json).game.key
}
function Get-Cards { (Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json).Suspended }
function Test-OwnedCard { Test-Card @(Get-Cards) $item.Key $p.Id $ticks }
function Get-Hold { Get-ProbeJournal $journal $p.Id $ticks }
function Assert-Identity {
    $p.Refresh()
    if ($p.HasExited -or $p.StartTime.ToUniversalTime().Ticks -ne $ticks -or $p.Path -ne $exe) {throw 'Original game process lost'}
}
function Get-HelperState {
    $cards=@(Get-Cards)
    if (!(Test-Card $cards $item.Key $p.Id $ticks)) {throw 'Card changed during inspection'}
    $card=$cards[0]
    for ($i=0;$i -lt $card.Pids.Count;$i++) {
        $other=$card.Pids[$i]
        if ($other -eq $p.Id) {continue}
        $proc=$null
        try {
            $proc=Get-Process -Id $other -ErrorAction Stop
            if ($proc.StartTime.ToUniversalTime().Ticks -ne $card.Starts[$i]) {throw 'PID reused'}
            $stopped=@($proc.Threads | Where-Object {$_.ThreadState -eq 'Wait' -and $_.WaitReason -eq 'Suspended'}).Count
            [pscustomobject]@{name=$proc.ProcessName;threads=$proc.Threads.Count;stopped=$stopped;verified=($stopped -gt 0 -and $stopped -eq $proc.Threads.Count)}
        } catch { [pscustomobject]@{name='Unavailable';verified=$false} }
        finally { if ($proc) {$proc.Dispose()} }
    }
}
function Invoke-Cycle {
    Assert-Identity
    if (!$p.Responding -or !$p.MainWindowHandle -or @(Get-Cards).Count -or (Get-Hold) -ne 'None') {throw 'Unexpected window or session'}
    $before=$p.WorkingSet64
    if ((Get-CurrentGame) -ne $item.Key) {throw 'Scarlett selected another title'}
    $requested=$false
    try {
        $requested=$true
        Send-Command suspend
        Wait-Until {Assert-Identity; (Test-OwnedCard) -and (Get-Hold) -eq 'Held' -and (Test-AllThreadsStopped $p)} 12 'No verified freeze'
        $held=$p.WorkingSet64
        $helpers=@(Get-HelperState)
        $cpu=$p.TotalProcessorTime
        $clock=[Diagnostics.Stopwatch]::StartNew()
        do {
            Start-Sleep -Milliseconds 1000
            Assert-Identity
            if (!(Test-AllThreadsStopped $p)) {throw 'Threads resumed early'}
        } while ($clock.Elapsed.TotalSeconds -lt $HoldSeconds)
        $cpuMs=($p.TotalProcessorTime-$cpu).TotalMilliseconds
        if ($cpuMs -gt 0 -or (Get-Hold) -ne 'Held') {throw 'Incomplete hold'}
    } finally {
        if ($requested) {
            # Failure or cancellation must still request release of our own card only.
            if (Test-OwnedCard) {
                $resume=[Diagnostics.Stopwatch]::StartNew()
                Send-Command resume
                Wait-Until {Assert-Identity; !(Test-OwnedCard) -and (Get-Hold) -eq 'None' -and
                    $p.MainWindowHandle -and $p.Responding -and !(Test-AllThreadsStopped $p)} 35 'Resume incomplete. Check Scarlett.'
            } else {throw 'No matching card to release. Check Scarlett.'}
        }
    }
    $ms=$resume.ElapsedMilliseconds
    $running=$p.TotalProcessorTime
    Start-Sleep 5
    Assert-Identity
    if (!$p.Responding -or !$p.MainWindowHandle -or $p.TotalProcessorTime -le $running -or
        (Get-CurrentGame) -ne $item.Key) {throw 'Game did not remain active'}
    [ordered]@{helpers=$helpers;holdSeconds=$HoldSeconds;heldCpuMs=$cpuMs;observedResumeMs=$ms
        workingSetMiB=@($before,$held,$p.WorkingSet64 | ForEach-Object {[math]::Round($_/1MB,1)})}
}
if ($SelfTest) {
    $one=@{Key='steam:1496790';Pids=@(10,11);Starts=@(23,24)}
    $two=@{Key='steam:1975580'}
    $app=@{Key='steam:1065310';IsApp=$true}
    $list=@(Select-Games @($app,$one,$one,$two) 3)
    if ($list.Count -ne 2 -or $list[0].Key -ne $one.Key -or
        !(Test-Card @($one) $one.Key 11 24) -or (Test-Card @($one) $one.Key 11 23) -or
        (Test-Card @($one,$two) $one.Key 11 24) -or (Test-Card @($one) $two.Key 11 24) -or
        (Test-Card @() $one.Key 11 24)) {throw 'Identity or selection regression'}
    $a='a.sav '+('1'*64)
    $b='b.sav '+('2'*64)
    if (@(Get-Changes @($a) @($a)).Count -or
        @(Get-Changes @($a) @($b)).Count -ne 2 -or
        (Get-Changes @($a) @('a.sav '+('3'*64))) -ne 'a.sav') {throw 'Save comparison failed'}
    'Selection, PID reuse, save changes and card ownership checks passed'
    return
}
$package=Get-AppxPackage -Name Scarlett.ResumeTest
if (!$package) {throw 'Register the isolated Scarlett.ResumeTest build first'}
$state=Join-Path $env:LOCALAPPDATA "Packages\$($package.PackageFamilyName)\LocalState"
$shared=Join-Path $env:LOCALAPPDATA "Publishers\$($package.PublisherId)\ScarlettShared"
$widget=Join-Path $shared 'state.json'
$settings=Join-Path $state 'scarlett-settings.json'
$library=Get-Content -LiteralPath "$state/library.json" -Raw | ConvertFrom-Json
$games=@(Select-Games $library $Count)
if ($games.Count -ne $Count) {throw "Only $($games.Count) supported titles found"}
if ($Plan) { $games | Select-Object Name,Key; return }
if (!(Get-Process Scarlett -ErrorAction Ignore)) {
    Start-Process explorer.exe "shell:AppsFolder\$($package.PackageFamilyName)!App"
    Wait-Until {Get-Process Scarlett -ErrorAction Ignore} 25 'Launcher missing'
    Start-Sleep 7
}
$launcher=Get-TestLauncher
if ((Split-Path $launcher.Path) -ne $package.InstallLocation) {throw 'Wrong package'}
$journal=Resolve-TestJournal $launcher
$steam=Join-Path (Get-ItemPropertyValue HKCU:\Software\Valve\Steam SteamPath) 'steam.exe'
$root=New-Item -ItemType Directory -Path "$env:LOCALAPPDATA/Scarlett-QR-Tests/Batch-$([guid]::NewGuid().ToString('N'))"
"Results $root"
$report=@()
foreach ($item in $games) {
    $id=$item.Key.Split(':')[1]
    $result=[ordered]@{game=$item.Name;key=$item.Key;mode=$Mode;helperWarning=$false;status='INCOMPLETE';cycles=@();saveFiles=0;saves='Unchecked';exit='Not requested'}
    $report+=$result
    $p=$null
    $original=$null
    $beforeHold=$null
    $result.changesAtLaunch=@()
    $result.changesDuringTest=@()
    $result.changesAtExit=@()
    try {
        $exe=(Resolve-Path -LiteralPath (Join-Path $item.InstallDir $profiles[$item.Key][0])).Path
        $name=[IO.Path]::GetFileNameWithoutExtension($exe)
        if ((Get-Process -Name $name -ErrorAction Ignore) -or @(Get-Cards).Count -or (Get-CurrentGame)) {throw 'An existing session is active'}
        $save=$profiles[$item.Key][1]
        $original=@(Get-SaveList $save)
        $result.saveFiles=$original.Count
        $copy=Join-Path $root $id
        Copy-Item -LiteralPath $save -Destination $copy -Recurse -Force
        if (($original -join '|') -cne ((Get-SaveList $copy) -join '|')) {throw 'Backup mismatch'}
        $since=Get-Date
        "Launching $($item.Name)"
        Start-Process -FilePath $steam -ArgumentList "-applaunch $id"
        $find={Get-Process -Name $name -ErrorAction Ignore | Where-Object {
            $_.Path -eq $exe -and $_.StartTime -ge $since -and $_.MainWindowHandle
        }}
        Wait-Until {@(& $find).Count -eq 1} 120 'No new game window'
        $found=@(& $find)
        if ($found.Count -ne 1) {throw 'Ambiguous process'}
        $p=$found[0]
        $ticks=$p.StartTime.ToUniversalTime().Ticks
        Start-Sleep 35
        Wait-Until {(Get-CurrentGame) -eq $item.Key} 40 'Unknown game in Scarlett'
        $afterLaunch=@(Get-SaveList $save)
        $result.changesAtLaunch=@(Get-Changes $original $afterLaunch)
        if ($Mode -eq 'Gameplay') {
            if ((Read-Host 'Load an offline test slot. Wait for saving to finish. Note position and unsaved state, then type READY') -cne 'READY') {throw 'Gameplay not confirmed'}
        }
        for ($i=0;$i -lt $Cycles;$i++) {
            $beforeHold=@(Get-SaveList $save)
            Start-Sleep 2
            if (@(Get-Changes $beforeHold @(Get-SaveList $save)).Count) {throw 'Save activity before suspension'}
            $sample=Invoke-Cycle
            $sample.changedFiles=@(Get-Changes $beforeHold @(Get-SaveList $save))
            $result.cycles+=$sample
            if (@($sample.helpers | Where-Object {!$_.verified}).Count) {
                $result.helperWarning=$true
            }
            $result.changesDuringTest+=$sample.changedFiles
            if ($sample.changedFiles.Count) {throw 'Save changes during cycle. Inspect before continuing.'}
            if ($Mode -eq 'Gameplay' -and (Read-Host 'Same scene and progress, working movement, image and audio? Type PASS') -cne 'PASS') {throw 'Gameplay not verified'}
        }
        $result.status=if ($Mode -eq 'Gameplay') {'PLAYER_CONFIRMED'} else {'PROCESS_OK'}
    } catch {
        $result.reason=$_.Exception.Message
        $result.status='FAILED'
    } finally {
        if ($null -ne $original) {
            try {
                $atExit=@(Get-SaveList $save)
                $result.saves=if (@(Get-Changes $original $atExit).Count) {'Changed'} elseif (!$original.Count) {'Empty'} else {'Unchanged'}
                if ($Mode -eq 'Process' -and $p -and $result.status -eq 'PROCESS_OK' -and $original.Count -and $beforeHold.Count -and !@(Get-Changes $beforeHold $atExit).Count) {
                    Assert-Identity
                    if ($p.Responding -and !(Test-OwnedCard) -and (Get-Hold) -eq 'None' -and $p.CloseMainWindow() -and $p.WaitForExit(15000)) {
                        $result.exit='Closed'
                        $result.changesAtExit=@(Get-Changes $atExit @(Get-SaveList $save))
                        if ($result.changesAtExit.Count) {$result.saves='Changed on exit'}
                    } else {$result.exit='Pending'}
                }
            } catch { $result.reason=$_.Exception.Message; $result.status='INCOMPLETE' }
        }
        if ($result.saves -ne 'Unchanged') {Write-Warning "Review save differences in $root/results.json"}
        $report | ConvertTo-Json -AsArray -Depth 6 | Set-Content "$root/results.tmp"
        [IO.File]::Move("$root/results.tmp","$root/results.json",$true)
        "$($item.Name) $($result.status) cycles=$($result.cycles.Count) saves=$($result.saves) helperWarning=$($result.helperWarning) exit=$($result.exit) $($result.reason)"
    }
    if ($p -and !$p.HasExited -and $item.Key -ne $games[-1].Key) {
        'Waiting up to 60 seconds for normal exit. Close the game after saving.'
        if (!$p.WaitForExit(60000)) {break}
    }
    if ($p) {$p.Dispose()}
    Start-Sleep 3
}
if ($report.Count -ne $Count -or @($report | Where-Object {$_.status -notin 'PROCESS_OK','PLAYER_CONFIRMED' -or $_.changesDuringTest.Count -or $_.exit -eq 'Pending' -or $_.saves -eq 'Empty'}).Count) {
    throw 'Incomplete run or in-cycle save change. Review results.json. No save files were restored.'
}
