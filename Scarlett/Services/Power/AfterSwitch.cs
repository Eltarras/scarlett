using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Windows.Gaming.Input;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// The first seconds after a control switch: keeps Scarlett in front (<see cref="SwitchFront"/>), and says in the log
    /// how the controller came out of it. One report then tells the two ways it can seem dead apart: Scarlett out of
    /// front (it reads no controller there), or the controller still a mouse and keyboard (input, a moving pointer, and
    /// not one press). UI thread.
    /// </summary>
    internal static class AfterSwitch
    {
        private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(250);
        /// <summary>The maker's software sets the controls its own way as it starts, a little after the handoff ended.</summary>
        private static readonly TimeSpan MakerStarted = TimeSpan.FromSeconds(5);

        private static DispatcherQueueTimer? _timer;

        /// <summary>A switch ended, whether it went through or not. Replaces the watch of one before it.</summary>
        /// <param name="what">For the log: "switched to Armoury Crate".</param>
        /// <param name="wasInFront">See <see cref="SwitchFront"/>.</param>
        /// <param name="controls">For the log: what was done to the controller's mode.</param>
        /// <param name="controlsAgain">Set the controls once more when the maker's software has started, if Scarlett is in front then.</param>
        internal static void Watch(DispatcherQueue ui, string what, bool wasInFront, string controls, Action? controlsAgain)
        {
            _timer?.Stop();
            var front = new SwitchFront(wasInFront);
            long ended = Stopwatch.GetTimestamp(), tookFrom = 0, tookTo = 0, input = 0;
            int presses = ControllerInput.Presses;
            var moves = MouseModeWatch.Movements;
            GetCursorPos(out var pointer);
            var timer = ui.CreateTimer();
            timer.Interval = Every;
            timer.Tick += (_, _) =>
            {
                try
                {
                    var since = Stopwatch.GetElapsedTime(ended);
                    // Scarlett minimised itself for a moment (MainWindow.FramePace): who is in front says nothing.
                    if (!ForegroundMonitor.Holding)
                    {
                        UserActivity.LookNow();
                        long last = UserActivity.LastInputTimestamp;
                        // Taking the front taps Alt, which Windows counts as the player's.
                        if (last < tookFrom || last > tookTo) input = last;
                        bool inFront = GameSession.IsForeground(App.MainHwnd);
                        string described = ForegroundMonitor.Describe();
                        string? program = described == "nothing" ? null : described.Split(" [")[0];
                        if (front.Look(inFront, program, since, input == 0 ? TimeSpan.MaxValue : Stopwatch.GetElapsedTime(input)))
                        {
                            tookFrom = Stopwatch.GetTimestamp() - Stopwatch.Frequency / 20; // Windows' input times are that coarse
                            bool back = App.TakeForeground(App.MainHwnd, App.KeepOnTop);
                            tookTo = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 20;
                            DebugLogger.Log($"[Power] {since.TotalSeconds:F1} s after it {what}: {described} was in front, Scarlett taken back to the front: {back}");
                        }
                        if (controlsAgain != null && since > MakerStarted)
                        {
                            var again = controlsAgain;
                            controlsAgain = null;
                            if (inFront) again();
                        }
                    }
                    if (since < SwitchFront.Watched) return;
                    timer.Stop();
                    GetCursorPos(out var now);
                    DebugLogger.Log($"[Power] {since.TotalSeconds:F0} s after it {what}: in front {ForegroundMonitor.Describe()} (lost {front.Lost}, taken back {front.TakenBack}); "
                        + $"controller mode {controls}; gamepads {Gamepad.Gamepads.Count}{(AllyModel.Current != null ? $", the built-in one is {(AllyController.GamepadPresent() ? "" : "not ")}in Windows" : "")}; "
                        + $"controller presses {ControllerInput.Presses - presses}, any input {(input > ended ? "yes" : "no")}, "
                        + $"pointer moved {(now.X != pointer.X || now.Y != pointer.Y ? "yes" : "no")}"
                        + (AllyModel.Current == null ? "" : $", by the controller {MouseModeWatch.Movements.Controller - moves.Controller} times, by others {MouseModeWatch.Movements.Others - moves.Others} (heard since the start: {MouseModeWatch.Heard})"));
                }
                catch (Exception ex)
                {
                    timer.Stop();
                    DebugLogger.Log($"[Power] watching what came after the switch failed: {ex.Message}");
                }
            };
            _timer = timer;
            timer.Start();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Point { public int X, Y; }

        [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    }
}
