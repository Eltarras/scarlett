# Experiment (VM only): can an unelevated Performance Log Users member turn on Microsoft-Windows-Kernel-Power
# events once that group is added to the provider's access rule? Phases, run elevated except "try":
#   state   - show the provider's access rule and the group's members
#   join    - add -User to Performance Log Users
#   try     - (as the player, unelevated, fresh token) start and stop a real-time trace of Kernel-Power and Kernel-Acpi
#   runtry  - run "try" as -User through a temporary scheduled task with a fresh unelevated token; prints its output
#   grantreg / grantapi - add the group to the rule by writing the registry value / by EventAccessControl
#   restore - put the saved rule back; leave - remove -User from the group
param([Parameter(Mandatory)][string]$Phase, [string]$User, [string]$Rights = '0x80', [string]$Sid = 'S-1-5-32-559')

$Provider = '331c3b3a-2005-44c2-ac5e-77220c37d6b4'
$Acpi = 'c514638f-7723-485b-bcfc-96565d735d4a'
$Key = 'HKLM:\SYSTEM\CurrentControlSet\Control\WMI\Security'
$Dir = 'C:\probe'
$Backup = Join-Path $Dir 'kernel-power-sd.b64'
$Group = 'S-1-5-32-559'
New-Item $Dir -ItemType Directory -Force | Out-Null

function Sddl { $b = (Get-Item $Key).GetValue($Provider); if ($b) { (New-Object Security.AccessControl.RawSecurityDescriptor($b, 0)).GetSddlForm('All') } else { '(no entry)' } }

switch ($Phase) {
    'state' {
        "rule: " + (Sddl)
        "members: " + ((Get-LocalGroupMember -SID $Group -ErrorAction SilentlyContinue | ForEach-Object Name) -join ', ')
        "backup: " + (Test-Path $Backup)
    }
    'join' { Add-LocalGroupMember -SID $Group -Member $User; "joined" }
    'leave' { Remove-LocalGroupMember -SID $Group -Member $User; "left" }
    'try' {
        $out = Join-Path $Dir 'try.txt'
        $lines = @("who: " + (whoami), "level: " + ((whoami /groups | Select-String 'Label') -replace '\s+', ' '),
            "in group: " + [bool](whoami /groups | Select-String 'S-1-5-32-559'))
        foreach ($p in @(@('Power', "{$Provider}"), @('Acpi', "{$Acpi}"))) {
            $name = 'ScarlettAccessTest' + $p[0]
            $r = (logman start $name -p $p[1] 0x4 4 -rt -ets 2>&1 | Out-String).Trim() -replace '\s+', ' '
            $lines += "$($p[0]) start: $r"
            $r = (logman stop $name -ets 2>&1 | Out-String).Trim() -replace '\s+', ' '
            $lines += "$($p[0]) stop: $r"
        }
        $lines | Set-Content $out
    }
    'runtry' {
        $out = Join-Path $Dir 'try.txt'; Remove-Item $out -ErrorAction SilentlyContinue
        Copy-Item $PSCommandPath (Join-Path $Dir 'access-test.ps1') -Force
        $task = 'ScarlettAccessTest'
        $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -File $Dir\access-test.ps1 -Phase try"
        $principal = if ($User -match 'SERVICE') { New-ScheduledTaskPrincipal -UserId $User -LogonType ServiceAccount } else { New-ScheduledTaskPrincipal -UserId $User -LogonType S4U -RunLevel Limited }
        Register-ScheduledTask -TaskName $task -Action $action -Principal $principal -Force | Out-Null
        Start-ScheduledTask -TaskName $task
        for ($i = 0; $i -lt 40 -and -not (Test-Path $out); $i++) { Start-Sleep -Milliseconds 500 }
        Start-Sleep -Milliseconds 500
        Unregister-ScheduledTask -TaskName $task -Confirm:$false
        if (Test-Path $out) { Get-Content $out } else { "no output (task result: " + (Get-ScheduledTaskInfo $task -ErrorAction SilentlyContinue).LastTaskResult + ")" }
    }
    'grantreg' {
        $b = (Get-Item $Key).GetValue($Provider)
        if (-not (Test-Path $Backup)) { [Convert]::ToBase64String($b) | Set-Content $Backup }
        $sd = New-Object Security.AccessControl.RawSecurityDescriptor($b, 0)
        $sid = New-Object Security.Principal.SecurityIdentifier($Sid)
        $ace = New-Object Security.AccessControl.CommonAce('None', 'AccessAllowed', [int]$Rights, $sid, $false, $null)
        $sd.DiscretionaryAcl.InsertAce($sd.DiscretionaryAcl.Count, $ace)
        $new = New-Object byte[] $sd.BinaryLength; $sd.GetBinaryForm($new, 0)
        Set-ItemProperty $Key -Name $Provider -Value $new -Type Binary
        "rule: " + (Sddl)
    }
    'grantapi' {
        $b = (Get-Item $Key).GetValue($Provider)
        if (-not (Test-Path $Backup)) { [Convert]::ToBase64String($b) | Set-Content $Backup }
        Add-Type -Namespace ScarlettTest -Name Etw -MemberDefinition '[DllImport("advapi32.dll")] public static extern uint EventAccessControl(ref Guid guid, uint operation, byte[] sid, uint rights, [MarshalAs(UnmanagedType.U1)] bool allow);'
        $sid = New-Object Security.Principal.SecurityIdentifier($Sid)
        $bytes = New-Object byte[] $sid.BinaryLength; $sid.GetBinaryForm($bytes, 0)
        $guid = [Guid]$Provider
        "EventAccessControl: " + [ScarlettTest.Etw]::EventAccessControl([ref]$guid, 2, $bytes, [uint32]$Rights, $true)
        "rule: " + (Sddl)
    }
    'restore' {
        if (-not (Test-Path $Backup)) { "no backup"; break }
        Set-ItemProperty $Key -Name $Provider -Value ([Convert]::FromBase64String((Get-Content $Backup -Raw).Trim())) -Type Binary
        "rule: " + (Sddl)
    }
}
