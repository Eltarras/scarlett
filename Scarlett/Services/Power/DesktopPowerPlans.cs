using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Storage;

namespace Scarlett.Services.Power
{
    /// <summary>Temporarily uses a Windows power plan while its assigned game has focus.</summary>
    internal static class DesktopPowerPlans
    {
        private const string RecoveryKey = "DesktopPowerPlanRestore";
        private static (string Game, Guid Plan)? _target;
        private static (Guid Previous, Guid Applied)? _active;

        internal static bool Available => DeviceProfile.IsLivingRoom && !PowerService.Supported;

        internal static Guid? For(Game game) =>
            SettingsStore.Data.DesktopGamePowerPlans.TryGetValue(game.Key, out var plan) ? plan : null;

        internal static void Set(Game game, Guid? plan)
        {
            var plans = SettingsStore.Data.DesktopGamePowerPlans;
            if (plan is Guid id) plans[game.Key] = id;
            else plans.Remove(game.Key);
            SettingsStore.Save();
        }

        internal static void Update()
        {
            (string Game, Guid Plan)? target = null;
            if (Available && SettingsStore.Data.DesktopGamePowerPlans.Count > 0
                && PowerService.GameForForegroundProcess(GameSession.ForegroundProcessId) is { } game
                && For(game) is Guid plan)
                target = (game.Key, plan);

            if (target == _target && (target != null || _active == null)) return;
            if (!Restore()) return;
            _target = target;
            if (target is not { } next || PowerService.ActivePlan() is not Guid previous || previous == next.Plan) return;
            try
            {
                // Record the restoration data before changing a setting that outlives the process.
                ApplicationData.Current.LocalSettings.Values[RecoveryKey] = $"{previous:D}/{next.Plan:D}";
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Power] could not save the previous Windows power plan: {ex.Message}");
                return;
            }
            _active = (previous, next.Plan);
            if (!TrySet(next.Plan)) Restore();
        }

        internal static void Recover()
        {
            try
            {
                if (!ApplicationData.Current.LocalSettings.Values.TryGetValue(RecoveryKey, out var saved)
                    || saved is not string text) return;
                var ids = text.Split('/');
                if (ids.Length == 2 && Guid.TryParse(ids[0], out var previous) && Guid.TryParse(ids[1], out var applied))
                {
                    _active = (previous, applied);
                    Restore();
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[Power] could not recover the previous Windows power plan: {ex.Message}"); }
        }

        internal static bool Restore()
        {
            if (_active is { } lease)
            {
                var current = PowerService.ActivePlan();
                if (current == null || (current == lease.Applied && !TrySet(lease.Previous))) return false;
                _active = null;
                try { ApplicationData.Current.LocalSettings.Values.Remove(RecoveryKey); }
                catch (Exception ex) { DebugLogger.Log($"[Power] could not clear Windows power plan recovery data: {ex.Message}"); }
            }
            _target = null;
            return true;
        }

        private static bool TrySet(Guid plan)
        {
            uint result = PowerService.SetActivePlan(plan);
            if (result != 0) DebugLogger.Log($"[Power] Windows power plan {plan} could not be activated ({result})");
            return result == 0;
        }

        internal static string Name(Guid? id)
        {
            if (id is not Guid plan) return L10n.Get("KeepCurrentWindowsPowerPlan");
            uint size = 0;
            PowerReadFriendlyName(IntPtr.Zero, ref plan, IntPtr.Zero, IntPtr.Zero, null, ref size);
            if (size > 0)
            {
                var name = new byte[size];
                if (PowerReadFriendlyName(IntPtr.Zero, ref plan, IntPtr.Zero, IntPtr.Zero, name, ref size) == 0)
                    return Encoding.Unicode.GetString(name, 0, (int)size).TrimEnd('\0');
            }
            return L10n.Get("UnavailableWindowsPowerPlan");
        }

        internal static List<(Guid? Id, string Name)> Options()
        {
            var options = new List<(Guid?, string)> { (null, Name(null)) };
            byte[] buffer = new byte[16];
            for (uint index = 0; ; index++)
            {
                uint size = (uint)buffer.Length;
                if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16 /* ACCESS_SCHEME */, index, buffer, ref size) != 0) break;
                var plan = new Guid(buffer);
                options.Add((plan, Name(plan)));
            }
            return options;
        }

        [DllImport("powrprof.dll")]
        private static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr subgroup, uint access, uint index,
            [Out] byte[] buffer, ref uint size);

        [DllImport("powrprof.dll")]
        private static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr subgroup, IntPtr setting,
            [Out] byte[]? buffer, ref uint size);
    }
}
