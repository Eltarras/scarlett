using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// The Legion Go's and Go 2's controllers as gyro aiming's motion source (commands and places:
    /// <see cref="LegionMotionReports"/>). Their motion data is switched on while a game with gyro as mouse wants it, only
    /// where it reads as off, and off again afterwards; which ones Scarlett switched on is saved before the write
    /// (<see cref="LegionControllerSettings"/>), so a run that ends with it on is undone at the next start.
    /// <para>As for gyro on the right stick (LegionGyroStick): written only while Scarlett controls the device and no
    /// other app has the controller, off the calling thread, and sent again when the controller comes back.</para>
    /// Untried on a device, and not offered before <see cref="LegionMotionFacts"/> is filled in.
    /// </summary>
    internal sealed class LegionMotion : IControllerMotion
    {
        private const long SeenQuietMs = 5000;
        private readonly object _lock = new();
        private volatile bool _wanted;
        private bool _applied, _started;
        private long _lastSeen = long.MinValue / 2;

        private static LegionControllerSettings State => SettingsStore.Data.LegionController ??= new LegionControllerSettings();
        private static LegionMotionReader Reader => LegionMotionReader.Current;

        public bool Offered => LegionMotionFacts.Known && Reader.NewFirmware;
        public bool AttachedToo => LegionMotionFacts.AttachedToo;
        public ControllerMotion Left => Reader.Left;
        public ControllerMotion Right => Reader.Right;
        public (int Left, int Right) TakeCounts() => Reader.TakeCounts();

        public event Action? Arrived
        {
            add => Reader.Arrived += value;
            remove => Reader.Arrived -= value;
        }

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
            Queue("start", force: true);
        }

        public void Want(bool on, string why)
        {
            if (_wanted == on) return;
            _wanted = on;
            Reader.Active = on;
            Queue(why, force: false);
        }

        public void OffNow(string why)
        {
            _wanted = false;
            Reader.Active = false;
            lock (_lock) ApplyLocked(why, force: false);
        }

        private void Queue(string why, bool force, int delayMs = 0) => _ = Task.Run(async () =>
        {
            try
            {
                if (delayMs > 0) await Task.Delay(delayMs);
                lock (_lock) ApplyLocked(why, force);
            }
            catch (Exception ex) { DebugLogger.Log($"[Legion] the controllers' motion data failed: {ex.Message}"); }
        });

        private void ApplyLocked(string why, bool force)
        {
            bool on = _wanted;
            if (on && ((_applied && !force) || !LegionMotionFacts.Known)) return;
            if (!on && !State.LeftMotionSwitchedOn && !State.RightMotionSwitchedOn)
            {
                // Nothing of Scarlett's to put back: left as another app set it.
                _applied = false;
                return;
            }
            if (LegionGyroStick.NotOurs() is { } reason)
            {
                DebugLogger.Log($"[Legion] {why}: the controllers' motion data left alone, {reason}");
                return;
            }
            if (on ? SwitchOn(why) : SwitchOff(why)) _applied = on;
        }

        private static bool SwitchOn(string why)
        {
            var read = LegionHid.Send($"{why}, reading the motion data", device => device == LegionProtocol.Go2025
                ? new[] { LegionMotionReports.Read(LegionMotionReports.LeftController), LegionMotionReports.Read(LegionMotionReports.RightController) }
                : Array.Empty<LegionCommand>());
            if (read is not { Device: LegionProtocol.Go2025, Results: [var left, var right] }) return false;
            bool? leftOn = LegionMotionReports.IsOn(left.Reply), rightOn = LegionMotionReports.IsOn(right.Reply);
            var writes = new List<LegionCommand>();
            // Only a controller that reads as off is written, so it can always be put back as it was.
            if (leftOn == false) writes.Add(LegionMotionReports.Set(LegionMotionReports.LeftController, on: true));
            if (rightOn == false) writes.Add(LegionMotionReports.Set(LegionMotionReports.RightController, on: true));
            if (writes.Count > 0)
            {
                State.LeftMotionSwitchedOn |= leftOn == false;
                State.RightMotionSwitchedOn |= rightOn == false;
                SettingsStore.Save();
            }
            bool ok = (writes.Count == 0 || LegionGyroStick.Write(why, writes)) && leftOn != null && rightOn != null;
            DebugLogger.Log($"[Legion] {why}: motion data on (left was {Text(leftOn)}, right was {Text(rightOn)}): {(ok ? "taken" : "not both")}");
            return ok;
        }

        private static string Text(bool? on) => on switch { true => "on", false => "off", _ => "unknown" };

        private static bool SwitchOff(string why)
        {
            var writes = new List<LegionCommand>();
            if (State.LeftMotionSwitchedOn) writes.Add(LegionMotionReports.Set(LegionMotionReports.LeftController, on: false));
            if (State.RightMotionSwitchedOn) writes.Add(LegionMotionReports.Set(LegionMotionReports.RightController, on: false));
            bool ok = LegionGyroStick.Write(why, writes);
            DebugLogger.Log($"[Legion] {why}: motion data off again: {(ok ? "taken" : "not taken")}");
            if (!ok) return false;
            State.LeftMotionSwitchedOn = State.RightMotionSwitchedOn = false;
            SettingsStore.Save();
            return true;
        }
    }
}
