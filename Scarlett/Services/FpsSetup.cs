using System;
using System.Text.RegularExpressions;

namespace Scarlett.Services
{
    /// <summary>How the frame counter's one-time setup ended (<see cref="FpsService.SetupAsync"/>).</summary>
    public enum FpsSetupResult
    {
        /// <summary>The frame counter works now: the trace could be started right after the setup.</summary>
        Ready,
        /// <summary>The trace is still refused, but the account is in "Performance Log Users": it counts from the next sign-in.</summary>
        NeedsSignOut,
        /// <summary>The admin prompt was turned down (or closed): nothing was changed.</summary>
        Declined,
        /// <summary>The prompt was approved, but the trace is still refused and the account is not in the group (or the script could not run).</summary>
        Failed,
    }

    /// <summary>
    /// The pure part of the frame counter's setup: the script run as administrator, what its end means, and the status
    /// the overlay settings show. Kept apart from <see cref="FpsService"/> so it can be checked without Windows.
    /// </summary>
    internal static class FpsSetup
    {
        /// <summary>
        /// "Performance Log Users": its members may trace under Windows' default rule, from their next sign-in. Enhanced
        /// sleep needs it; for the frame counter it is the fallback when the trace's own rules couldn't be written.
        /// </summary>
        internal const string PerfLogUsers = "S-1-5-32-559";

        /// <summary>The setup script's exit code when everything it was asked to do is done (the account is in the group).</summary>
        internal const int MemberExit = 0;
        /// <summary>The setup script's exit code when the account is still not in the group at the end.</summary>
        internal const int NotMemberExit = 3;
        /// <summary>
        /// The setup script's exit code when the account is in the group but Enhanced sleep's permission to follow the
        /// power button (PowerButtonAccess, asked for on some ROG Allys) could not be given. The frame counter is set up.
        /// </summary>
        internal const int GrantFailedExit = 4;
        /// <summary>The setup script's exit code when neither the group nor the power button permission worked.</summary>
        internal const int NeitherExit = 5;

        /// <summary>Windows' ERROR_CANCELLED: the admin prompt was answered No (or closed).</summary>
        internal const int PromptDeclined = 1223;

        private static readonly Regex SidPattern = new(@"^S-1-\d+(-\d+)+$", RegexOptions.CultureInvariant);

        /// <summary>Whether this is a security identifier as Windows writes one (nothing else ever goes into the script).</summary>
        internal static bool IsSid(string? sid) => sid != null && SidPattern.IsMatch(sid);

        /// <summary>
        /// Adds the player's account, by its security identifier, to "Performance Log Users", then checks that it is
        /// there, leaving <c>$memberOk</c> true or false. A fragment, part of a larger elevated script: it never exits
        /// and never throws (any error leaves <c>$memberOk</c> false), so what follows it still runs. The identifier
        /// comes from the app, unelevated: the elevated session may be another account (a standard user approving the
        /// prompt with an administrator's password), and it is the player who needs to be in the group. An account
        /// already there is left as it is. Membership is read through the WinNT provider by identifier, which neither
        /// depends on the group's name in the Windows language nor fails on members Get-LocalGroupMember can't resolve
        /// (Microsoft Entra accounts); Add-LocalGroupMember is tried first and the WinNT provider after it.
        /// The whole script is PowerButtonAccess.SetupScript; the device-control handoff carries it too.
        /// </summary>
        internal static string MemberFragment(string playerSid)
        {
            if (!IsSid(playerSid)) throw new ArgumentException("Not a security identifier: " + playerSid, nameof(playerSid));
            return $$"""
                $memberOk = $false
                try {
                    $player = '{{playerSid}}'
                    $groupSid = New-Object System.Security.Principal.SecurityIdentifier('{{PerfLogUsers}}')
                    $groupName = $groupSid.Translate([System.Security.Principal.NTAccount]).Value.Split('\')[-1]
                    function Test-Member {
                        try {
                            $group = [ADSI]"WinNT://$env:COMPUTERNAME/$groupName,group"
                            foreach ($member in @($group.Invoke('Members'))) {
                                $bytes = $member.GetType().InvokeMember('objectSid', 'GetProperty', $null, $member, $null)
                                if ((New-Object System.Security.Principal.SecurityIdentifier($bytes, 0)).Value -eq $player) { return $true }
                            }
                        } catch { }
                        return $false
                    }
                    if (-not (Test-Member)) {
                        try { Add-LocalGroupMember -SID '{{PerfLogUsers}}' -Member $player }
                        catch {
                            try { ([ADSI]"WinNT://$env:COMPUTERNAME/$groupName,group").Add("WinNT://$player") } catch { }
                        }
                    }
                    $memberOk = [bool](Test-Member)
                } catch { $memberOk = $false }
                """;
        }

        /// <summary>
        /// Lets the player's account run the frame counter's trace at once (<see cref="FrameEvents"/>), leaving
        /// <c>$traceOk</c> true only when all four rules allow it at the end. Windows keeps a trace access rule per
        /// identifier, as a binary security descriptor under HKLM\SYSTEM\CurrentControlSet\Control\WMI\Security, and
        /// applies a change to one at once; a change to the default rule only counts after a restart, so the default
        /// rule is never touched. For the session's identifier (<see cref="FrameEvents.SessionRights"/>) and each
        /// provider's (<see cref="FrameEvents.ProviderRights"/>): the rule it has, or else a copy of the default rule
        /// (which is what applies to it now, and keeps everyone the default allows), gets one allow entry for the player
        /// with exactly those rights. An existing rule that already allows the player is left as it is. The new rule is
        /// built in full and checked (it reads back as a rule and allows the player) before it is written in one go,
        /// then read again; one that doesn't read back right is put back as it was (or removed, when there was none).
        /// A fragment, part of a larger elevated script: it never exits and never throws, and one rule failing doesn't
        /// stop the others. Registry only: nothing compiled, nothing downloaded. The identifier comes from the app,
        /// unelevated, as for <see cref="MemberFragment"/>.
        /// </summary>
        internal static string TraceFragment(string playerSid)
        {
            if (!IsSid(playerSid)) throw new ArgumentException("Not a security identifier: " + playerSid, nameof(playerSid));
            return $$"""
                $traceOk = $false
                try {
                    $ftKey = 'HKLM:\SYSTEM\CurrentControlSet\Control\WMI\Security'
                    $ftPlayer = '{{playerSid}}'
                    $ftDefault = '{{FrameEvents.DefaultRuleGuid}}'
                    function Test-ScarlettFrameRule([byte[]]$bytes, [int]$rights) {
                        $sd = [System.Security.AccessControl.RawSecurityDescriptor]::new($bytes, 0)
                        if ($null -eq $sd.DiscretionaryAcl) { return $true }
                        foreach ($ace in $sd.DiscretionaryAcl) {
                            if ($ace -isnot [System.Security.AccessControl.CommonAce]) { continue }
                            if ($ace.AceQualifier -ne [System.Security.AccessControl.AceQualifier]::AccessAllowed) { continue }
                            if ($ace.SecurityIdentifier.Value -ne $ftPlayer) { continue }
                            if (($ace.AccessMask -band $rights) -eq $rights) { return $true }
                        }
                        return $false
                    }
                    $ftRules = [ordered]@{
                        '{{FrameEvents.SessionGuid}}' = {{FrameEvents.SessionRights}}
                        '{{FrameEvents.DxgiGuid}}' = {{FrameEvents.ProviderRights}}
                        '{{FrameEvents.D3D9Guid}}' = {{FrameEvents.ProviderRights}}
                        '{{FrameEvents.DxgKrnlGuid}}' = {{FrameEvents.ProviderRights}}
                    }
                    $ftAllowed = 0
                    foreach ($ftRule in $ftRules.GetEnumerator()) {
                        $ftName = [string]$ftRule.Key
                        $ftRights = [int]$ftRule.Value
                        $ftOld = $null
                        $ftWrote = $false
                        try {
                            $ftItem = Get-Item -LiteralPath $ftKey
                            $ftOld = $ftItem.GetValue($ftName)
                            if ($null -ne $ftOld) {
                                if ($ftItem.GetValueKind($ftName) -ne [Microsoft.Win32.RegistryValueKind]::Binary) { throw 'the rule is not binary' }
                                $ftOld = [byte[]]$ftOld
                                $ftBase = $ftOld
                            } else {
                                # No rule of its own: the default applies, and a change to the default only counts after a restart.
                                $ftDef = $ftItem.GetValue($ftDefault)
                                if ($null -eq $ftDef -or $ftItem.GetValueKind($ftDefault) -ne [Microsoft.Win32.RegistryValueKind]::Binary) { throw 'the default rule is missing' }
                                $ftBase = [byte[]]$ftDef
                            }
                            if ($null -eq $ftOld -or -not (Test-ScarlettFrameRule $ftBase $ftRights)) {
                                $ftSd = [System.Security.AccessControl.RawSecurityDescriptor]::new($ftBase, 0)
                                if ($null -ne $ftSd.DiscretionaryAcl -and -not (Test-ScarlettFrameRule $ftBase $ftRights)) {
                                    $ftSid = [System.Security.Principal.SecurityIdentifier]::new($ftPlayer)
                                    $ftAce = [System.Security.AccessControl.CommonAce]::new([System.Security.AccessControl.AceFlags]::None, [System.Security.AccessControl.AceQualifier]::AccessAllowed, $ftRights, $ftSid, $false, $null)
                                    $ftSd.DiscretionaryAcl.InsertAce($ftSd.DiscretionaryAcl.Count, $ftAce)
                                }
                                $ftNew = New-Object byte[] $ftSd.BinaryLength
                                $ftSd.GetBinaryForm($ftNew, 0)
                                if ($ftNew.Length -lt 20 -or -not (Test-ScarlettFrameRule $ftNew $ftRights)) { throw 'the new rule did not come out right' }
                                $ftWrote = $true
                                Set-ItemProperty -LiteralPath $ftKey -Name $ftName -Value $ftNew -Type Binary
                            }
                            $ftNow = [byte[]](Get-Item -LiteralPath $ftKey).GetValue($ftName)
                            if ($null -eq $ftNow -or -not (Test-ScarlettFrameRule $ftNow $ftRights)) { throw 'the rule does not allow the player' }
                            $ftAllowed++
                        } catch {
                            if ($ftWrote) {
                                try {
                                    if ($null -eq $ftOld) { Remove-ItemProperty -LiteralPath $ftKey -Name $ftName }
                                    else { Set-ItemProperty -LiteralPath $ftKey -Name $ftName -Value $ftOld -Type Binary }
                                } catch { }
                            }
                        }
                    }
                    $traceOk = $ftAllowed -eq $ftRules.Count
                } catch { $traceOk = $false }
                """;
        }

        /// <summary>
        /// What a setup run means. <paramref name="startError"/>: the Windows error when the elevated script could not
        /// be started (null when it started). <paramref name="exitCode"/>: its exit code when it ran. <paramref name="mayTrace"/>:
        /// the app's probe of the trace afterwards, which decides whatever the script says. <paramref name="memberNow"/>:
        /// the app's own unelevated reading of the group, when it could tell; otherwise the script's word for it.
        /// </summary>
        internal static FpsSetupResult Result(int? startError, int? exitCode, bool mayTrace, bool? memberNow = null)
        {
            if (startError == PromptDeclined) return FpsSetupResult.Declined;
            if (mayTrace) return FpsSetupResult.Ready;
            // The group only needs a sign-out; a power button permission that failed alongside is not the frame counter's failure.
            bool memberByScript = startError == null && exitCode is MemberExit or GrantFailedExit;
            return (memberNow ?? memberByScript) ? FpsSetupResult.NeedsSignOut : FpsSetupResult.Failed;
        }

        /// <summary>
        /// ok (this account may trace now: the reader runs, or a probe passed) / signin (it may not yet, but the account
        /// is in the group: it counts from the next sign-in, and one more approval turns it on now) / setup (the one-time
        /// step is needed). <paramref name="member"/>: whether the account is in the group, when that could be read;
        /// otherwise whether a setup worked before (<paramref name="setupDone"/>).
        /// </summary>
        internal static string Status(bool mayTrace, bool? member, bool setupDone) =>
            mayTrace ? "ok" : (member ?? setupDone) ? "signin" : "setup";
    }
}
