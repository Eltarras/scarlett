using Microsoft.Win32;
using System;
using System.Collections.Generic;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// The task that gives the device back to the maker's software once Scarlett is uninstalled
    /// (<see cref="MakerReturnScripts"/>): what a handoff runs for it, and whether it is there.
    /// </summary>
    internal static class MakerReturn
    {
        /// <summary>The part of a handoff that registers the task, or takes it away (<see cref="MakerReturnScripts.Handoff"/>).</summary>
        internal static string HandoffScript(bool toScarlett, IReadOnlyList<ControlAppState> apps, ControlAppState owner) =>
            MakerReturnScripts.Handoff(toScarlett, apps, owner, AddScript);

        private static string AddScript(ControlAppState maker)
        {
            bool legion = maker.Id == ControlSoftware.LegionSpace;
            string add = MakerReturnScripts.AddScript(legion ? LegionScripts.Services : ArmouryCrateScripts.Services, PackageName,
                ArmouryCrateServices.WidgetFamily, legion ? null : ArmouryCrateScripts.ArmouryCrateWidget);
            if (add.Length == 0) DebugLogger.Log("[Power] the package name isn't known: uninstalling Scarlett won't give the device back by itself");
            return add;
        }

        /// <summary>Scarlett has the device from the maker's software, but an older version took it, without the task.</summary>
        internal static bool TaskMissing =>
            PowerService.Supported && MakerReturnScripts.Missing(PowerService.ScarlettControl, PowerService.ControlStatus.Owner, Registered);

        /// <summary>
        /// A script that is about to ask for admin rights for something else (a driver), carrying the task when it is missing
        /// (<see cref="MakerReturnScripts.RideAlong"/>). Not on the UI thread.
        /// </summary>
        internal static string RideAlong(string script)
        {
            try
            {
                if (!TaskMissing) return script;
                var maker = PowerService.ControlStatus.Owner;
                DebugLogger.Log($"[Power] an older version took the device from {maker.Name}: this admin prompt also registers its return after an uninstall");
                return MakerReturnScripts.RideAlong(AddScript(maker), script);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Power] the return after an uninstall can't ride along: {ex.Message}");
                return script;
            }
        }

        /// <summary>The task is registered (or that can't be told). Read without admin rights, as LegionSpace.HelperInstalled.</summary>
        private static bool Registered
        {
            get
            {
                try
                {
                    using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tree\" + MakerReturnScripts.ReturnTask);
                    return key != null;
                }
                catch { return true; }
            }
        }

        private static string? PackageName
        {
            get
            {
                try { return Windows.ApplicationModel.Package.Current.Id.Name; }
                catch { return null; }
            }
        }
    }
}
