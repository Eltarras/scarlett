using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// The Legion Go 2's own gyro to right stick, for gyro aiming's "Use gyro as right stick" (commands in
    /// <see cref="LegionGyroReports"/>). On: the right controller's gyro is set to move the right stick, while the hold
    /// button is held (the controller's activation button) or always, at gyro aiming's sensitivity and left-right
    /// inversion; the left controller's in its place where the player chose that (untried). Off: the gyro as it was before
    /// Scarlett's first write, kept in <see cref="LegionControllerSettings.GyroStickOriginal"/> (or its left one) until it
    /// is put back, so a run that ends with it on is undone at the next start. A gyro Scarlett never changed is never written.
    /// <para>Written only while Scarlett controls the device and no other app has the controller (as the touchpad and
    /// lights), off the calling thread, one exchange at a time, and only when the wish changed; sent again when the
    /// controller comes back (a reattach, a wake) or Scarlett takes control again.</para>
    /// </summary>
    internal sealed class LegionGyroStick : IGyroStick
    {
        private readonly object _lock = new();
        private GyroStickWanted? _wanted, _applied;
        private bool _wantedSet, _appliedKnown, _started;
        private long _lastSeen = long.MinValue / 2;
        private const long SeenQuietMs = 5000;

        private static LegionControllerSettings State => SettingsStore.Data.LegionController ??= new LegionControllerSettings();

        public void Start()
        {
            if (_started) return;
            _started = true;
            AllyButtons.LegionControllerSeen += () =>
            {
                long now = Environment.TickCount64;
                if (now - _lastSeen < SeenQuietMs) return;
                _lastSeen = now;
                Queue("the controller reports again", force: true, delayMs: 1000);
            };
            PowerService.ControlChanged += scarlett =>
            {
                if (scarlett) Queue("Scarlett has the controller again", force: true);
            };
            // Nothing is wanted yet: this turns off what a run that ended left on.
            Queue("start", force: true);
        }

        public void Want(GyroStickWanted? wanted, string why)
        {
            lock (_lock)
            {
                if (_wantedSet && Equals(wanted, _wanted)) return;
                _wanted = wanted;
                _wantedSet = true;
            }
            Queue(why, force: false);
        }

        public void OffNow(string why)
        {
            lock (_lock)
            {
                _wanted = null;
                _wantedSet = true;
                ApplyLocked(why, force: false);
            }
        }

        private void Queue(string why, bool force, int delayMs = 0) => _ = Task.Run(async () =>
        {
            try
            {
                if (delayMs > 0) await Task.Delay(delayMs);
                lock (_lock) ApplyLocked(why, force);
            }
            catch (Exception ex) { DebugLogger.Log($"[Legion] gyro on the right stick failed: {ex.Message}"); }
        });

        /// <summary>Brings the controller to the latest wish, under the lock. Left as it is when it isn't Scarlett's to set.</summary>
        private void ApplyLocked(string why, bool force)
        {
            var wanted = _wanted;
            if (!force && _appliedKnown && Equals(wanted, _applied)) return;
            // The controller that shouldn't move the stick, where Scarlett left it on: both when nothing is wanted.
            var off = new List<byte>();
            if (State.GyroStickOriginal != null && wanted is not { LeftController: false }) off.Add(LegionGyroReports.RightController);
            if (State.GyroStickOriginalLeft != null && wanted is not { LeftController: true }) off.Add(LegionGyroReports.LeftController);
            if (wanted == null && off.Count == 0)
            {
                // Scarlett never changed the gyro (or already put it back): it is left as Legion Space set it.
                _applied = null;
                _appliedKnown = true;
                return;
            }
            if (NotOurs() is { } reason)
            {
                DebugLogger.Log($"[Legion] {why}: gyro on the right stick left alone, {reason}");
                return;
            }
            // Halfway (one controller off, the other not on yet) is neither wish, so a failure is tried again with the next one.
            _appliedKnown = false;
            bool ok = true;
            foreach (byte controller in off) ok &= TurnOff(why, controller);
            if (!ok || (wanted != null && !TurnOn(wanted, why))) return;
            _applied = wanted;
            _appliedKnown = true;
        }

        private static bool TurnOn(GyroStickWanted wanted, string why)
        {
            byte controller = wanted.LeftController ? LegionGyroReports.LeftController : LegionGyroReports.RightController;
            string name = LegionGyroReports.Name(controller);
            var read = LegionHid.Send($"{why}, reading the {name} gyro", device => device == LegionProtocol.Go2025
                ? new[] { LegionGyroReports.ReadOutput(controller), LegionGyroReports.ReadActivation(controller), LegionGyroReports.ReadSettings(controller) }
                : Array.Empty<LegionCommand>());
            if (read == null) return false;
            if (read.Device != LegionProtocol.Go2025)
            {
                DebugLogger.Log($"[Legion] {why}: no gyro command is known for this controller ({read.Device}); gyro stays off on the right stick");
                return false;
            }
            if (read.Results is not [{ Reply: [var output, ..] }, { Reply: var activationRead }, { Reply: var settingsRead }]
                || !LegionGyroReports.IsOutput(output) || LegionGyroReports.ActivationOf(activationRead) is not { } activation
                || !LegionGyroReports.LooksLikeSettings(settingsRead))
            {
                DebugLogger.Log($"[Legion] {why}: the {name} gyro didn't read as expected; nothing written");
                return false;
            }
            var settings = LegionGyroReports.SettingsOf(settingsRead!);
            if (OriginalOf(controller) == null)
            {
                // Kept before the first write, so it is put back however this run ends.
                Keep(controller, LegionGyroReports.Original(output, activation, settings));
                DebugLogger.Log($"[Legion] {why}: the {name} gyro before Scarlett: {OriginalOf(controller)}");
            }
            var writes = new List<LegionCommand>
            {
                LegionGyroReports.SetSettings(LegionGyroReports.SettingsFor(settings, wanted), controller),
                LegionGyroReports.SetActivation(LegionGyroReports.ActivationData(wanted.Hold), controller),
                LegionGyroReports.SetOutput(LegionGyroReports.OutputRightStick, controller),
            };
            bool ok = Write(why, writes);
            DebugLogger.Log($"[Legion] {why}: {name} gyro on the right stick ({(wanted.Hold == Models.GamepadInputId.Nothing ? "always" : "while holding " + wanted.Hold)}, "
                + $"{wanted.Sensitivity}% as {LegionGyroReports.SensitivityByte(wanted.Sensitivity)}{(wanted.InvertHorizontal ? ", left and right inverted" : "")}): {(ok ? "taken" : "not taken")}");
            return ok;
        }

        private static bool TurnOff(string why, byte controller)
        {
            string name = LegionGyroReports.Name(controller);
            if (LegionGyroReports.ParseOriginal(OriginalOf(controller)) is not { } original)
            {
                DebugLogger.Log($"[Legion] {why}: the {name} gyro's kept original doesn't read ({OriginalOf(controller)}); its output goes back to nothing");
                original = (LegionGyroReports.OutputNothing, new byte[] { 0x01 }, Array.Empty<byte>());
            }
            var writes = new List<LegionCommand>
            {
                // The stick first, so the gyro stops moving it before anything else changes.
                LegionGyroReports.SetOutput(original.Output, controller),
                LegionGyroReports.SetActivation(original.Activation, controller),
            };
            if (original.Settings.Length == LegionGyroReports.SettingsLength) writes.Add(LegionGyroReports.SetSettings(original.Settings, controller));
            bool ok = Write(why, writes);
            DebugLogger.Log($"[Legion] {why}: {name} gyro off the right stick, back as it was: {(ok ? "taken" : "not taken")}");
            if (!ok) return false;
            Keep(controller, null);
            return true;
        }

        private static string? OriginalOf(byte controller) =>
            controller == LegionGyroReports.LeftController ? State.GyroStickOriginalLeft : State.GyroStickOriginal;

        private static void Keep(byte controller, string? original)
        {
            if (controller == LegionGyroReports.LeftController) State.GyroStickOriginalLeft = original;
            else State.GyroStickOriginal = original;
            SettingsStore.Save();
        }

        /// <summary>Sends sets to a controller with the 2025 commands. True when every one was taken.</summary>
        internal static bool Write(string why, List<LegionCommand> writes)
        {
            var exchange = LegionHid.Send(why, device => device == LegionProtocol.Go2025 ? writes : Array.Empty<LegionCommand>());
            return exchange is { Device: LegionProtocol.Go2025 } && exchange.Results.Length == writes.Count
                && exchange.Results.All(result => result.Sent && LegionControllerReports.Taken(result.Reply));
        }

        /// <summary>Why the controller's gyro isn't Scarlett's to set now, for the log; null when it is.</summary>
        internal static string? NotOurs() =>
            HeldBy() is { } app ? $"{app} has the controller" : PowerService.ScarlettControl ? null : "Scarlett doesn't control the device";

        /// <summary>The app that has the controller's own settings instead of Scarlett, by name, or null (as for the touchpad).</summary>
        private static string? HeldBy() =>
            ControlSoftware.LightingHeldBy(PowerService.ControlStatus, ControlApps.GHelperControllerMode)?.Name;
    }
}
