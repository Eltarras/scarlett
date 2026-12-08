using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// Switches only the built-in gamepad off, on, or off-and-on in Windows, the way Device Manager would, while the
    /// controller chip (and the mapping and lights written to it) is left alone. Switching the chip instead
    /// (<see cref="AllyController.SetEnabled"/>) makes it set itself up again, and the controller dropped once more
    /// about 2 s after every switch-on (Steam's log, 2026-12-08): two connects where this gives one.
    /// Device changes need an administrator, so they are set up once (one admin prompt) as scheduled tasks that run
    /// elevated, which Scarlett starts without a prompt. The tasks act on the gamepad's USB interface (the parent of its
    /// HID collection), found when they are set up. The switch-on task also runs at every sign-in: a gamepad left
    /// switched off in Windows (Scarlett ended while it was off) would otherwise stay off, even after a restart.
    /// </summary>
    internal static class GamepadRestart
    {
        private const string RestartTask = "ScarlettRestartController", OffTask = "ScarlettControllerOff", OnTask = "ScarlettControllerOn";
        private static readonly TimeSpan TaskLimit = TimeSpan.FromSeconds(5);
        private static Task<bool>? _installed;
        private static volatile bool _available;

        /// <summary>At startup (any thread): whether the tasks exist, checked in the background on an Ally.</summary>
        public static void Init()
        {
            if (_installed != null) return;
            _installed = Task.Run(() =>
            {
                if (!AllyController.Present) return false;
                _available = true;
                bool found = Exists(RestartTask) && Exists(OffTask) && Exists(OnTask);
                DebugLogger.Log(found ? "[Controller] gamepad tasks found: Scarlett switches only the gamepad"
                                      : "[Controller] no gamepad tasks: Scarlett switches the whole controller off and on");
                return found;
            });
        }

        private static bool Exists(string task) => Schtasks.Run(out _, TaskLimit, "/query", "/tn", task) == 0;

        /// <summary>This device has the Ally's controller, so the tasks can be set up (false while that is still being checked).</summary>
        public static bool Available => _available;

        /// <summary>The tasks are set up (false while that is still being checked).</summary>
        public static bool Installed => _installed is { IsCompletedSuccessfully: true, Result: true };

        public enum SetupResult { Done, Declined, NoGamepad, Failed }

        /// <summary>One admin prompt: find the built-in gamepad and register the tasks that switch it.</summary>
        public static async Task<SetupResult> SetUpAsync()
        {
            string user = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
            DebugLogger.Log($"[Controller] setting up the gamepad tasks for {user}");
            string? last = null;
            bool ok = await Power.ArmouryCrateServices.RunElevatedAsync(SetupScript(user), step =>
            {
                last = step;
                DebugLogger.Log($"[Controller] gamepad task setup: {step}");
            });
            if (ok) { _installed = Task.FromResult(true); return SetupResult.Done; }
            return last switch { null => SetupResult.Declined, "no-gamepad" => SetupResult.NoGamepad, _ => SetupResult.Failed };
        }

        /// <summary>
        /// One admin prompt: switch the gamepad on (in case it was left off) and remove the tasks. Scarlett goes back to
        /// switching the whole controller.
        /// </summary>
        public static async Task<bool> RemoveAsync()
        {
            bool ok = await Power.ArmouryCrateServices.RunElevatedAsync($$"""
                Start-ScheduledTask -TaskName '{{OnTask}}' -ErrorAction SilentlyContinue
                Start-Sleep -Seconds 2
                foreach ($t in '{{RestartTask}}', '{{OffTask}}', '{{OnTask}}') { Unregister-ScheduledTask -TaskName $t -Confirm:$false -ErrorAction SilentlyContinue }
                exit 0
                """);
            if (ok) _installed = Task.FromResult(false);
            DebugLogger.Log(ok ? "[Controller] gamepad tasks removed" : "[Controller] gamepad tasks not removed");
            return ok;
        }

        /// <summary>
        /// Start the restart task: returns once Windows has started it (the gamepad then goes and comes back within about
        /// a second). False when it isn't set up or didn't start. Blocks for up to a few seconds.
        /// </summary>
        public static bool Start() => Installed && Run(RestartTask);

        /// <summary>
        /// Switch the gamepad off in Windows and wait until it is gone (up to 3 s). False when the tasks aren't set up,
        /// the task didn't start, or the gamepad is still there; then it may still go a moment later, so the caller
        /// switches it on again. Blocks.
        /// </summary>
        public static bool SwitchOff()
        {
            if (!Installed || !Run(OffTask)) return false;
            if (WaitFor(present: false, TimeSpan.FromSeconds(3))) return true;
            DebugLogger.Log("[Controller] the gamepad was still there 3 s after the switch-off task started");
            return false;
        }

        /// <summary>
        /// Switch the gamepad on in Windows and wait until it is back (up to 5 s). Works without <see cref="Installed"/>
        /// being known yet (at startup, after a crash): it just tries the task. True when the gamepad is there. Blocks.
        /// </summary>
        public static bool SwitchOn()
        {
            if (!Run(OnTask)) return false;
            if (WaitFor(present: true, TimeSpan.FromSeconds(5))) return true;
            DebugLogger.Log("[Controller] the gamepad wasn't back 5 s after the switch-on task started");
            return false;
        }

        private static bool Run(string task)
        {
            int code = Schtasks.Run(out string output, TaskLimit, "/run", "/tn", task);
            if (code != 0) DebugLogger.Log($"[Controller] task {task} didn't start: exit {code}{(output.Length > 0 ? " (" + output + ")" : "")}");
            return code == 0;
        }

        private static bool WaitFor(bool present, TimeSpan limit)
        {
            var sw = Stopwatch.StartNew();
            while (true)
            {
                if (AllyController.GamepadPresent() == present) return true;
                if (sw.Elapsed >= limit) return false;
                Thread.Sleep(100);
            }
        }

        /// <summary>
        /// Finds the gamepad's HID collection (IG_ in its id: the XInput gamepad) on the Ally's controller, takes its
        /// parent USB interface, and registers three tasks that restart, disable and enable that interface with pnputil,
        /// elevated, for this user; the enable task also at each sign-in.
        /// conhost --headless: no console window flashes over the game when they run.
        /// </summary>
        private static string SetupScript(string user)
        {
            string quotedUser = user.Replace("'", "''");
            return $$"""
                $ErrorActionPreference = 'Stop'
                Step 'find'
                $pad = Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -match '^HID\\VID_0B05&PID_(1B4C|1ABE)&MI_[0-9A-F]{2}&IG_' } | Select-Object -First 1
                if (-not $pad) { Step 'no-gamepad'; exit 2 }
                $parent = (Get-PnpDeviceProperty -InstanceId $pad.InstanceId -KeyName 'DEVPKEY_Device_Parent').Data
                if (-not $parent -or $parent -notmatch '^USB\\VID_0B05&PID_(1B4C|1ABE)&MI_') { Step 'no-gamepad'; exit 2 }
                Step "found $parent"
                $principal = New-ScheduledTaskPrincipal -UserId '{{quotedUser}}' -LogonType Interactive -RunLevel Highest
                $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 1)
                function Pnp($verb) { New-ScheduledTaskAction -Execute 'conhost.exe' -Argument "--headless pnputil.exe /$verb `"$parent`"" }
                Register-ScheduledTask -TaskName '{{RestartTask}}' -Action (Pnp 'restart-device') -Principal $principal -Settings $settings -Force | Out-Null
                Register-ScheduledTask -TaskName '{{OffTask}}' -Action (Pnp 'disable-device') -Principal $principal -Settings $settings -Force | Out-Null
                $logon = New-ScheduledTaskTrigger -AtLogOn -User '{{quotedUser}}'
                Register-ScheduledTask -TaskName '{{OnTask}}' -Action (Pnp 'enable-device') -Trigger $logon -Principal $principal -Settings $settings -Force | Out-Null
                exit 0
                """;
        }
    }
}
