# Experiment (VM only): can the frame counter work without signing out? Today its setup adds the account to
# Performance Log Users, which only counts from the next sign-in. This tests whether an entry for the account's own
# identifier in Windows' trace access rules lets an unelevated process start PresentMon's trace at once.
# Phases ("state", "grant", "restore" run elevated; "try" runs as the player, unelevated, with the token it has):
#   state   - show the default trace rule, which of PresentMon's providers have a rule of their own, the group's members
#   try     - start and stop a real-time trace per provider with logman, then run PresentMon for a few seconds
#   grant   - add -Sid to the rule named by -Target ("default", "session", or a provider's name) by writing the
#             registry value, with the rights the group has there (or -Rights); a target without a rule gets a copy
#             of the default rule plus the entry; the rule as it was is saved once under C:\probe
#   grantapi - the same through EventAccessControl (works for a provider without a rule of its own too)
#   trysession - (as the player) start a trace whose session has a fixed identifier ("session" below, which -Target
#             session can be given a rule for), turn on the graphics providers, and count the events read in 4 s
#   restore - put every saved rule back (a rule that did not exist before is removed)
param([Parameter(Mandatory)][string]$Phase, [string]$Sid, [string]$Rights, [string]$Target = 'default')

$Key = 'HKLM:\SYSTEM\CurrentControlSet\Control\WMI\Security'
$Rules = [ordered]@{
    'default'        = '0811c1af-7a07-4a06-82ed-869455cdf713'
    'DXGI'           = 'ca11c036-0102-4a2d-a6ad-f03cfed5d3c9'
    'D3D9'           = '783aca0a-790e-4d7f-8451-aa850511c6b9'
    'DxgKrnl'        = '802ec45a-1e99-4b83-9920-87c98277ba9d'
    'Dwm-Core'       = '9e9bba3c-2e38-40cb-99f4-9e8281425164'
    'Win32k'         = '8c416c79-d49b-4f01-a467-e56d3aa8234c'
    'Kernel-Process' = '22fb2cd6-0e7b-422b-a0c7-2fad1fd0e716'
    'session'        = 'b7c0e3a1-5f0d-4c6e-9a37-2d1f6c4e8a55' # this experiment's own trace session
}
$Dir = 'C:\probe'
$Group = 'S-1-5-32-559'
New-Item $Dir -ItemType Directory -Force | Out-Null

function Rule([string]$guid) { $b = (Get-Item $Key).GetValue($guid); if ($b) { New-Object Security.AccessControl.RawSecurityDescriptor($b, 0) } }
function Sddl([string]$guid) { $sd = Rule $guid; if ($sd) { $sd.GetSddlForm('All') } else { '(no rule of its own)' } }
function Backup([string]$guid) { Join-Path $Dir "fps-sd-$guid.b64" }

switch ($Phase) {
    'state' {
        foreach ($n in $Rules.Keys) { "{0,-15} {1}" -f $n, (Sddl $Rules[$n]) }
        "rules in all: " + (Get-Item $Key).ValueCount
        "group members: " + ((Get-LocalGroupMember -SID $Group -ErrorAction SilentlyContinue | ForEach-Object Name) -join ', ')
        "backups: " + ((Get-ChildItem $Dir -Filter 'fps-sd-*.b64' | ForEach-Object Name) -join ', ')
    }
    'try' {
        "who: " + (whoami)
        "level: " + ((whoami /groups | Select-String 'Label') -replace '\s+', ' ')
        "group in token: " + [bool](whoami /groups | Select-String $Group)
        foreach ($n in $Rules.Keys | Where-Object { $_ -notin 'default', 'session' }) {
            $name = 'ScarlettFpsTest' + ($n -replace '-', '')
            $start = (logman start $name -p "{$($Rules[$n])}" 0 4 -rt -ets 2>&1 | Out-String).Trim() -replace '\s+', ' '
            $stop = (logman stop $name -ets 2>&1 | Out-String).Trim() -replace '\s+', ' '
            "{0,-15} start: {1} | stop: {2}" -f $n, $start, $stop
        }
        $exe = Join-Path $Dir 'PresentMon.exe'
        if (-not (Test-Path $exe)) { "PresentMon: not at $exe"; break }
        $out = Join-Path $Dir 'fps-out.csv'; $err = Join-Path $Dir 'fps-err.txt'
        Remove-Item $out, $err -ErrorAction SilentlyContinue
        $p = Start-Process $exe -ArgumentList '--output_stdout --no_console_stats --session_name ScarlettFpsTest --stop_existing_session --no_track_input --no_track_gpu --timed 6 --terminate_after_timed' `
            -RedirectStandardOutput $out -RedirectStandardError $err -NoNewWindow -PassThru
        if (-not $p.WaitForExit(25000)) { $p.Kill(); "PresentMon: still running after 25 s, killed" }
        "PresentMon exit: " + $p.ExitCode
        "PresentMon errors: " + ((Get-Content $err -ErrorAction SilentlyContinue | Where-Object { $_.Trim() }) -join ' / ')
        $rows = @(Get-Content $out -ErrorAction SilentlyContinue)
        "PresentMon rows: " + [Math]::Max(0, $rows.Count - 1)
        if ($rows.Count -gt 1) {
            $cols = $rows[0].Split(','); $iApp = [Array]::IndexOf($cols, 'Application')
            "PresentMon apps: " + (($rows | Select-Object -Skip 1 | ForEach-Object { $_.Split(',')[$iApp] } | Group-Object | ForEach-Object { "$($_.Name) x$($_.Count)" }) -join ', ')
        }
        & $exe --terminate_existing_session --session_name ScarlettFpsTest 2>&1 | Out-Null
    }
    'grant' {
        if (-not $Sid) { throw 'give -Sid' }
        $guid = $Rules[$Target]; if (-not $guid) { throw "unknown target $Target" }
        $b = (Get-Item $Key).GetValue($guid)
        if (-not (Test-Path (Backup $guid))) { $(if ($b) { [Convert]::ToBase64String($b) } else { 'none' }) | Set-Content (Backup $guid) }
        # No rule of its own: start from a copy of the default rule, as EventAccessControl does.
        if (-not $b) { $b = (Get-Item $Key).GetValue($Rules['default']) }
        $sd = New-Object Security.AccessControl.RawSecurityDescriptor($b, 0)
        $mask = if ($Rights) { [int]$Rights } else {
            ($sd.DiscretionaryAcl | Where-Object { $_.SecurityIdentifier.Value -eq $Group -and $_.AceQualifier -eq 'AccessAllowed' } | Select-Object -First 1).AccessMask }
        if (-not $mask) { throw 'the group has no entry to copy the rights from: give -Rights' }
        $ace = New-Object Security.AccessControl.CommonAce('None', 'AccessAllowed', $mask, (New-Object Security.Principal.SecurityIdentifier($Sid)), $false, $null)
        $sd.DiscretionaryAcl.InsertAce($sd.DiscretionaryAcl.Count, $ace)
        $new = New-Object byte[] $sd.BinaryLength; $sd.GetBinaryForm($new, 0)
        Set-ItemProperty $Key -Name $guid -Value $new -Type Binary
        "added $Sid with 0x{0:x} to {1}: {2}" -f $mask, $Target, (Sddl $guid)
    }
    'trysession' {
        Add-Type -TypeDefinition @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Threading;
public static class ScarlettEtwTest {
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern uint StartTraceW(out ulong handle, string name, IntPtr props);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] static extern uint ControlTraceW(ulong handle, string name, IntPtr props, uint code);
    [DllImport("advapi32.dll", ExactSpelling = true)] static extern uint EnableTraceEx2(ulong handle, ref Guid provider, uint code, byte level, ulong any, ulong all, uint timeout, IntPtr parameters);
    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)] static extern ulong OpenTraceW(IntPtr logfile);
    [DllImport("advapi32.dll", ExactSpelling = true)] static extern uint ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
    [DllImport("advapi32.dll", ExactSpelling = true)] static extern uint CloseTrace(ulong handle);
    delegate void Callback(IntPtr record);
    static readonly Dictionary<Guid, int> Counts = new Dictionary<Guid, int>();
    static void OnEvent(IntPtr record) {
        Guid g = (Guid)Marshal.PtrToStructure(new IntPtr(record.ToInt64() + 24), typeof(Guid)); // EVENT_HEADER.ProviderId
        lock (Counts) { int n; Counts.TryGetValue(g, out n); Counts[g] = n + 1; }
    }
    const int PropsSize = 120, Names = 4096;
    static IntPtr Props(Guid session) {
        IntPtr p = Marshal.AllocHGlobal(PropsSize + Names);
        for (int i = 0; i < PropsSize + Names; i++) Marshal.WriteByte(p, i, 0);
        Marshal.WriteInt32(p, 0, PropsSize + Names);                       // Wnode.BufferSize
        Marshal.StructureToPtr(session, new IntPtr(p.ToInt64() + 24), false); // Wnode.Guid
        Marshal.WriteInt32(p, 40, 1);                                      // Wnode.ClientContext: QPC
        Marshal.WriteInt32(p, 44, 0x00020000);                             // Wnode.Flags: traced GUID
        Marshal.WriteInt32(p, 48, 64);                                     // BufferSize (KB)
        Marshal.WriteInt32(p, 64, 0x100);                                  // LogFileMode: real time
        Marshal.WriteInt32(p, 68, 1);                                      // FlushTimer (s)
        Marshal.WriteInt32(p, 116, PropsSize);                             // LoggerNameOffset
        return p;
    }
    public static string[] Run(string name, string sessionGuid, string[] providerNames, string[] providerGuids, int seconds) {
        var lines = new List<string>();
        Guid session = new Guid(sessionGuid);
        ControlTraceW(0, name, Props(session), 1); // one left over from an earlier run
        ulong handle; uint rc = StartTraceW(out handle, name, Props(session));
        lines.Add("start session: " + rc);
        if (rc != 0) return lines.ToArray();
        try {
            for (int i = 0; i < providerGuids.Length; i++) {
                Guid g = new Guid(providerGuids[i]);
                lines.Add("turn on " + providerNames[i] + ": " + EnableTraceEx2(handle, ref g, 1, 4, 0, 0, 0, IntPtr.Zero));
            }
            IntPtr log = Marshal.AllocHGlobal(448);
            for (int i = 0; i < 448; i++) Marshal.WriteByte(log, i, 0);
            Marshal.WriteIntPtr(log, 8, Marshal.StringToHGlobalUni(name));     // LoggerName
            Marshal.WriteInt32(log, 28, 0x100 | 0x10000000);                   // real time, event records
            Callback cb = OnEvent;
            Marshal.WriteIntPtr(log, 424, Marshal.GetFunctionPointerForDelegate(cb)); // EventRecordCallback
            ulong read = OpenTraceW(log);
            if (read == ulong.MaxValue) { lines.Add("open for reading: failed, " + Marshal.GetLastWin32Error()); return lines.ToArray(); }
            lines.Add("open for reading: 0");
            uint processed = 0xFFFFFFFF;
            var t = new Thread(() => { processed = ProcessTrace(new[] { read }, 1, IntPtr.Zero, IntPtr.Zero); }); t.IsBackground = true; t.Start();
            Thread.Sleep(seconds * 1000);
            ControlTraceW(handle, null, Props(session), 1); handle = 0;
            t.Join(5000); CloseTrace(read); GC.KeepAlive(cb);
            lines.Add("read: " + processed);
            lock (Counts) {
                for (int i = 0; i < providerGuids.Length; i++) { int n; Counts.TryGetValue(new Guid(providerGuids[i]), out n); lines.Add("events from " + providerNames[i] + ": " + n); }
            }
        } finally { if (handle != 0) ControlTraceW(handle, null, Props(session), 1); }
        return lines.ToArray();
    }
}
'@
        "who: " + (whoami) + ", group in token: " + [bool](whoami /groups | Select-String $Group)
        $names = @('DXGI', 'DxgKrnl', 'Dwm-Core', 'Win32k', 'D3D9', 'Kernel-Process')
        [ScarlettEtwTest]::Run('ScarlettFpsOwnSession', $Rules['session'], $names, [string[]]($names | ForEach-Object { $Rules[$_] }), 4)
    }
    'grantapi' {
        # The same entry through Windows' own call (EventAccessControl, "add to the access list"), which goes through the kernel.
        if (-not $Sid) { throw 'give -Sid' }
        $guid = $Rules[$Target]; if (-not $guid) { throw "unknown target $Target" }
        $b = (Get-Item $Key).GetValue($guid)
        if (-not (Test-Path (Backup $guid))) { $(if ($b) { [Convert]::ToBase64String($b) } else { 'none' }) | Set-Content (Backup $guid) }
        $mask = if ($Rights) { [uint32]$Rights } else { [uint32]0xee5 }
        Add-Type -Namespace ScarlettTest -Name Etw -MemberDefinition '[DllImport("advapi32.dll")] public static extern uint EventAccessControl(ref Guid guid, uint operation, byte[] sid, uint rights, [MarshalAs(UnmanagedType.U1)] bool allow);'
        $s = New-Object Security.Principal.SecurityIdentifier($Sid)
        $bytes = New-Object byte[] $s.BinaryLength; $s.GetBinaryForm($bytes, 0)
        $g = [Guid]$guid
        "EventAccessControl: " + [ScarlettTest.Etw]::EventAccessControl([ref]$g, 2, $bytes, $mask, $true)
        "{0}: {1}" -f $Target, (Sddl $guid)
    }
    'restore' {
        foreach ($f in Get-ChildItem $Dir -Filter 'fps-sd-*.b64') {
            $guid = $f.BaseName.Substring(7)
            $saved = (Get-Content $f.FullName -Raw).Trim()
            if ($saved -eq 'none') {
                # There was no rule: take it away through Windows' own call, so nothing of it stays in the kernel either.
                Add-Type -Namespace ScarlettTest -Name EtwRemove -MemberDefinition '[DllImport("advapi32.dll")] public static extern uint EventAccessRemove(ref Guid guid);' -ErrorAction SilentlyContinue
                $g = [Guid]$guid; "EventAccessRemove: " + [ScarlettTest.EtwRemove]::EventAccessRemove([ref]$g)
                Remove-ItemProperty $Key -Name $guid -ErrorAction SilentlyContinue
            }
            else { Set-ItemProperty $Key -Name $guid -Value ([Convert]::FromBase64String($saved)) -Type Binary }
            Remove-Item $f.FullName
            "restored {0}: {1}" -f $guid, (Sddl $guid)
        }
    }
}
