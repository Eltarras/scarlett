using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// <see cref="MouseMode"/> on an Ally: hears which device moves the pointer while Scarlett is in front
    /// (<see cref="RawMouse"/>), and sends the gamepad mode when the controls are stuck as a mouse. That command only: no
    /// lights, and no button mapping but an X20's M1 and M2 where the player has them set by Scarlett. UI thread.
    /// </summary>
    internal static class MouseModeWatch
    {
        private static readonly TimeSpan LookAfter = TimeSpan.FromSeconds(5);
        private static readonly Dictionary<IntPtr, string> Names = new();
        private static readonly long Started = Stopwatch.GetTimestamp();
        private static MouseMode? _mode;
        private static DispatcherQueue? _ui;
        private static DispatcherQueueTimer? _look;

        /// <summary>Start, once. <paramref name="leftAlone"/>: see <see cref="MouseMode"/>.</summary>
        internal static void Start(DispatcherQueue ui, Func<string?> leftAlone)
        {
            if (_mode != null) return;
            _ui = ui;
            _mode = new MouseMode(leftAlone, SetGamepadMode, DebugLogger.Log);
            RawMouse.MovedBy = OnMoved;
        }

        /// <summary>What moved the pointer so far: movements by the controller, and by anything else.</summary>
        internal static (int Controller, int Others) Movements => (_mode?.FromController ?? 0, _mode?.FromOthers ?? 0);
        /// <summary>For the log: the devices heard since Scarlett started, or why there are none.</summary>
        internal static string Heard => !RawMouse.Listening ? "the mouse isn't heard"
            : _mode is { Devices.Count: > 0 } mode ? string.Join(", ", mode.Devices) : "none";

        private static void OnMoved(IntPtr device)
        {
            // Windows may give a handle to another device later (the controller comes back as a new one): asked anew now and then.
            if (Names.Count > 16) Names.Clear();
            if (!Names.TryGetValue(device, out var name)) Names[device] = name = NameOf(device);
            _mode?.Moved(name, Stopwatch.GetElapsedTime(Started), ControllerInput.Presses);
        }

        private static async void SetGamepadMode()
        {
            Names.Clear();
            int presses = ControllerInput.Presses, moves = Movements.Controller;
            bool ok = false;
            try
            {
                ok = await Task.Run(AllyController.SetGamepadMode);
                // A mapping written later (first-run setup finished) sets the mode itself first, as it would have.
                AllyController.ForgetMode();
            }
            catch (Exception ex) { DebugLogger.Log($"[Controls] gamepad mode failed: {ex.Message}"); }
            DebugLogger.Log($"[Controls] gamepad mode {(ok ? "written" : "not written, the controller wasn't found or refused it")}");
            if (_ui is not { } ui) return;
            // The mode change may have reset them (an X20 with M1 and M2 from Scarlett).
            if (ok) ui.TryEnqueue(GameControllerMapping.RewriteX20BackButtons);
            _look?.Stop();
            var look = _look = ui.CreateTimer();
            look.Interval = LookAfter;
            look.IsRepeating = false;
            look.Tick += (_, _) => DebugLogger.Log($"[Controls] {LookAfter.TotalSeconds:F0} s later: controller presses {ControllerInput.Presses - presses}, "
                + $"pointer movements by the controller {Movements.Controller - moves}, the gamepad is {(AllyController.GamepadPresent() ? "" : "not ")}in Windows");
            look.Start();
        }

        private static string NameOf(IntPtr device)
        {
            if (device == IntPtr.Zero) return ""; // a program sent it (SendInput)
            const uint deviceName = 0x20000007;
            uint length = 0;
            GetRawInputDeviceInfo(device, deviceName, IntPtr.Zero, ref length);
            if (length is 0 or > 4096) return "unknown";
            var name = Marshal.AllocHGlobal((int)length * 2);
            try
            {
                return GetRawInputDeviceInfo(device, deviceName, name, ref length) is 0 or uint.MaxValue ? "unknown" : Marshal.PtrToStringUni(name) ?? "unknown";
            }
            finally { Marshal.FreeHGlobal(name); }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);
    }
}
