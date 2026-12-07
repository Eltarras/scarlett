using System;
using System.Text.RegularExpressions;

namespace Scarlett.Services
{
    /// <summary>How the frame counter's one-time setup ended (<see cref="FpsService.SetupAsync"/>).</summary>
    public enum FpsSetupResult
    {
        /// <summary>The account is in "Performance Log Users" now; it counts from the next sign-in.</summary>
        NeedsSignOut,
        /// <summary>The admin prompt was turned down (or closed): nothing was changed.</summary>
        Declined,
        /// <summary>The prompt was approved, but the account is still not in the group (or the script could not run).</summary>
        Failed,
    }

    /// <summary>
    /// The pure part of the frame counter's setup: the script run as administrator, what its end means, and the status
    /// the overlay settings show. Kept apart from <see cref="FpsService"/> so it can be checked without Windows.
    /// </summary>
    internal static class FpsSetup
    {
        /// <summary>"Performance Log Users": its members can read the graphics event trace PresentMon needs.</summary>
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
        /// What a setup run means. <paramref name="startError"/>: the Windows error when the elevated script could not
        /// be started (null when it started). <paramref name="exitCode"/>: its exit code when it ran. <paramref name="memberNow"/>:
        /// the app's own unelevated check afterwards, when it could tell (it overrides a script that says it worked).
        /// </summary>
        internal static FpsSetupResult Result(int? startError, int? exitCode, bool? memberNow = null)
        {
            if (startError == PromptDeclined) return FpsSetupResult.Declined;
            // The frame counter only needs the group: a power button permission that failed alongside is not its failure.
            if (startError != null || exitCode is not (MemberExit or GrantFailedExit)) return FpsSetupResult.Failed;
            return memberNow == false ? FpsSetupResult.Failed : FpsSetupResult.NeedsSignOut;
        }

        /// <summary>
        /// ok (this sign-in can read frame times) / signin (the account is in the group; it counts from the next sign-in)
        /// / setup (the one-time step is still needed). <paramref name="member"/>: whether the account is in the group,
        /// when that could be read; otherwise whether a setup worked before (<paramref name="setupDone"/>).
        /// </summary>
        internal static string Status(bool ready, bool? member, bool setupDone) =>
            ready ? "ok" : (member ?? setupDone) ? "signin" : "setup";
    }
}
