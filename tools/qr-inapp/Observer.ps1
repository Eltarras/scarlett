function Get-ProbeJournal($Directory, [int]$ProcessId, [long]$Started) {
    if (!(Test-Path -LiteralPath $Directory)) {return 'None'}
    foreach ($file in Get-ChildItem -LiteralPath $Directory -Filter '*.qr' -File) {
        try {
            # Never keep Scarlett from replacing or retiring a record.
            $stream=[IO.File]::Open($file.FullName,'Open','Read',[IO.FileShare]'ReadWrite,Delete')
            try {
                if ($stream.Length -le 32 -or $stream.Length -gt 1MB) {throw 'Invalid journal length'}
                $bytes=[byte[]]::new($stream.Length)
                $offset=0
                while ($offset -lt $bytes.Length) {
                    $n=$stream.Read($bytes,$offset,$bytes.Length-$offset)
                    if (!$n) {throw 'Truncated journal'}
                    $offset+=$n
                }
            } finally { $stream.Dispose() }
        }
        catch [IO.FileNotFoundException] {continue}
        $data=[byte[]]::new($bytes.Length-32)
        [Array]::Copy($bytes,32,$data,0,$data.Length)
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

function Resolve-TestJournal($Launcher, $Directory) {
    $package=@(Get-AppxPackage -Name 'Scarlett*' | Where-Object {
        $_.InstallLocation -eq (Split-Path $Launcher.Path)
    })
    if ($package.Count -ne 1) {throw 'No matching registered Scarlett package'}
    $base=Join-Path $env:LOCALAPPDATA "Packages\$($package[0].PackageFamilyName)"
    $expected=Join-Path $base 'LocalState\QuickResume'
    if ($Directory -and [IO.Path]::GetFullPath($Directory).TrimEnd('\') -ne $expected) {
        throw 'Journal belongs to a different package'
    }
    $settings=Get-Content -LiteralPath "$base\LocalState\scarlett-settings.json" -Raw | ConvertFrom-Json
    $log="$base\LocalCache\Local\Scarlett\LaunchTrace.log"
    $lines=Get-Content -LiteralPath $log
    $start=($lines | Select-String '\[App\] launched:' | Select-Object -Last 1).LineNumber
    if (!$start) {throw 'No current launcher trace'}
    $recent=$lines[($start-1)..($lines.Length-1)]
    if (!$settings.OnboardingCompleted -or !$settings.WelcomeTourCompleted -or
        ($settings.DeviceProfile -ne 'desktop' -and $recent[0] -notmatch 'xboxMode=True') -or
        !($recent -match '\[Library\] scan done') -or !$Launcher.Responding) {
        throw 'Finish setup and open the Scarlett library. On desktop choose Living-room PC. Wait for the library scan.'
    }
    return $expected
}

function Test-AllThreadsStopped($Process) {
    if (!$Process.Threads.Count) {return $false}
    foreach ($thread in $Process.Threads) {
        if ($thread.ThreadState -ne 'Wait' -or $thread.WaitReason -ne 'Suspended') {return $false}
    }
    return $true
}
