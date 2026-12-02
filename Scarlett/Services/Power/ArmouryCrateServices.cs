using System;
using System.Diagnostics;
using System.Linq;
using System.ServiceProcess;
using System.Threading.Tasks;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// Turns Armoury Crate's background services off (Scarlett power control) or back on (Armoury Crate control).
    /// Changing services needs admin rights, so this runs one elevated PowerShell command (one admin prompt).
    /// </summary>
    public static class ArmouryCrateServices
    {
        // The services that apply Armoury Crate's operating modes and power limits.
        private static readonly string[] Services = { "ArmouryCrateSEService", "ArmouryCrateControlInterface" };
        private static readonly string[] Processes = { "ArmouryCrateSE", "ArmouryCrateSE.Service", "ArmouryCrateSE.UserSessionHelper" };

        /// <summary>True when Armoury Crate's mode service is running.</summary>
        public static bool Running
        {
            get
            {
                try
                {
                    using var sc = new ServiceController(Services[0]);
                    return sc.Status == ServiceControllerStatus.Running;
                }
                catch { return false; }
            }
        }

        /// <summary>Scarlett's Game Bar widget package (same publisher as Scarlett).</summary>
        public static string WidgetFamily
        {
            get
            {
                try { return "ScarlettWidget_" + Windows.ApplicationModel.Package.Current.Id.PublisherId; }
                catch { return "ScarlettWidget_33vtajdqryaqa"; }
            }
        }

        /// <summary>Game Bar link that opens Scarlett's Command Center widget.</summary>
        public static string WidgetUri => $"ms-gamebar:activate/{WidgetFamily}_App_CommandCenter";

        private const string ArmouryCrateWidget = "B9ECED6F.ASUSCommandCenter_qmba6cd70vzyy";
        private const string GamingKey = @"HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\GamingConfiguration";
        private const string SaveKey = @"HKLM:\SOFTWARE\Scarlett";

        /// <summary>
        /// The device widget slot left of Home in Game Bar is the OEMGameBarWidget setting. Scarlett control puts
        /// Scarlett's widget there (remembering what was there); turning it off puts that back.
        /// </summary>
        private static string SlotScript(bool scarlett) => scarlett
            ? $"if (Get-AppxPackage ScarlettWidget) {{ $cur = (Get-ItemProperty '{GamingKey}').OEMGameBarWidget; " +
              $"if ($cur -and $cur -ne '{WidgetFamily}') {{ New-Item '{SaveKey}' -Force | Out-Null; Set-ItemProperty '{SaveKey}' SavedOEMGameBarWidget $cur }}; " +
              $"Set-ItemProperty '{GamingKey}' OEMGameBarWidget '{WidgetFamily}'; Get-Process GameBar -ErrorAction SilentlyContinue | Stop-Process -Force }}"
            : $"$saved = (Get-ItemProperty '{SaveKey}' -ErrorAction SilentlyContinue).SavedOEMGameBarWidget; if (-not $saved) {{ $saved = '{ArmouryCrateWidget}' }}; " +
              $"Set-ItemProperty '{GamingKey}' OEMGameBarWidget $saved; Get-Process GameBar -ErrorAction SilentlyContinue | Stop-Process -Force";

        public static async Task<bool> SetEnabledAsync(bool enabled)
        {
            var list = string.Join(",", Services.Select(s => $"'{s}'"));
            var script = enabled
                ? $"foreach ($s in @({list})) {{ Set-Service $s -StartupType Automatic -ErrorAction SilentlyContinue; Start-Service $s -ErrorAction SilentlyContinue }}; " + SlotScript(false)
                : $"foreach ($s in @({list})) {{ Stop-Service $s -Force -ErrorAction SilentlyContinue; Set-Service $s -StartupType Disabled -ErrorAction SilentlyContinue }}; " +
                  $"Get-Process {string.Join(",", Processes.Select(p => $"'{p}'"))} -ErrorAction SilentlyContinue | Stop-Process -Force; " + SlotScript(true);
            DebugLogger.Log($"[Power] {(enabled ? "re-enabling" : "stopping")} Armoury Crate services");
            try
            {
                using var p = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -WindowStyle Hidden -Command \"{script}\"")
                {
                    UseShellExecute = true,
                    Verb = "runas", // admin prompt
                    WindowStyle = ProcessWindowStyle.Hidden,
                });
                if (p == null) return false;
                await p.WaitForExitAsync();
                return p.ExitCode == 0;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                DebugLogger.Log("[Power] admin prompt declined");
                return false;
            }
        }
    }
}
