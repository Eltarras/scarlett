using System;
using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Windows.Gaming.Input;

namespace Scarlett.Services
{
    /// <summary>
    /// The first minute after Scarlett's own start: makes sure it gets the front (<see cref="StartFront"/>) and the
    /// keyboard focus, and says in the log how the controller came out of it. Ends with the first press that reaches
    /// Scarlett. UI thread.
    /// </summary>
    internal static class AfterStart
    {
        private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(250);
        /// <summary>However long the lock screen was up, or the device slept.</summary>
        private static readonly TimeSpan Longest = TimeSpan.FromMinutes(10);

        private static DispatcherQueueTimer? _timer;

        /// <param name="busy">Why the front is somebody's by right now, null when it isn't (MainWindow.FrontTaken).</param>
        /// <param name="giveFocus">Gives the shell the keyboard focus if nothing in it has it; true when it was missing.</param>
        internal static void Watch(DispatcherQueue ui, Func<string?> busy, Func<bool> giveFocus)
        {
            _timer?.Stop();
            var front = new StartFront(SignInSession.FirstRun);
            long began = Stopwatch.GetTimestamp(), tookFrom = 0, tookTo = 0;
            TimeSpan? input = null, inFrontSince = null;
            int presses = ControllerInput.Presses;
            bool focusLooked = false, focusMissing = false;
            string? leftAlone = null;
            var timer = ui.CreateTimer();
            timer.Interval = Every;
            timer.Tick += (_, _) =>
            {
                try
                {
                    var at = Stopwatch.GetElapsedTime(began);
                    bool pressed = ControllerInput.Presses != presses, inFront = GameSession.IsForeground(App.MainHwnd);

                    UserActivity.LookNow();
                    long last = UserActivity.LastInputTimestamp;
                    // Taking the front taps Alt, which Windows counts as the player's.
                    if (last != 0 && (last < tookFrom || last > tookTo)) input = Stopwatch.GetElapsedTime(began, last);

                    if (!pressed && !front.Over && at < Longest)
                    {
                        var window = LaunchMonitor.Foreground;
                        string lockedBy = "";
                        bool locked = !inFront && MenuFront.Unavailable(window, out lockedBy);
                        string? taken = locked ? lockedBy : inFront ? null : busy();
                        string described = ForegroundMonitor.Describe();
                        var (program, windowClass) = Split(described);
                        var whose = StartFront.Of(program, windowClass, !inFront && window != IntPtr.Zero && DesktopControlsService.FullScreen(window));
                        var hold = locked ? StartHold.Locked : taken != null ? StartHold.Busy : StartHold.None;
                        if (front.Look(at, inFront, whose, described, hold, input))
                        {
                            tookFrom = Stopwatch.GetTimestamp() - Stopwatch.Frequency / 20; // Windows' input times are that coarse
                            bool came = App.TakeForeground(App.MainHwnd, App.KeepOnTop);
                            tookTo = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 20;
                            DebugLogger.Log($"[Start] {at.TotalSeconds:F1} s after Scarlett showed, {described} was in front (it had been in front {(front.FirstInFront == null ? "not once" : "before")}); taken to the front: {came}");
                        }
                        // What it stays behind, once for each: a report then shows whether that was right.
                        string? why = inFront ? null : hold != StartHold.None ? taken
                            : !front.Stays ? null : front.Taken >= StartFront.MostTimes ? "it keeps the front" : "it may be the player's";
                        if (why != null && at > StartFront.Settled && leftAlone != described + why)
                        {
                            leftAlone = described + why;
                            DebugLogger.Log($"[Start] {at.TotalSeconds:F1} s after Scarlett showed: behind {described}, left there for now ({why})");
                        }

                        if (!inFront) inFrontSince = null;
                        else if ((inFrontSince ??= at) + StartFront.Settled < at && !focusLooked)
                        {
                            focusLooked = true;
                            focusMissing = giveFocus();
                        }
                        return;
                    }

                    timer.Stop();
                    int gamepads = Gamepad.Gamepads.Count;
                    DebugLogger.Log($"[Start] {at.TotalSeconds:F0} s after Scarlett showed: "
                        + StartFront.Outcome(inFront, pressed, input > TimeSpan.Zero, ControllerInput.Reading, gamepads)
                        + $" (first in front {(front.FirstInFront is { } first ? $"after {first.TotalSeconds:F1} s" : "never")}, lost {front.Lost}, asked for {front.Taken}; "
                        + $"in front now {ForegroundMonitor.Describe()}; keyboard focus {(!focusLooked ? "not looked at" : focusMissing ? "was on nothing, given" : "there")}; "
                        + $"gamepads {gamepads}; first start since sign-in {(SignInSession.FirstRun ? "yes" : "no")})");
                }
                catch (Exception ex)
                {
                    timer.Stop();
                    DebugLogger.Log($"[Start] watching the front after the start failed: {ex.Message}");
                }
            };
            _timer = timer;
            timer.Start();
        }

        /// <summary>Scarlett is closing.</summary>
        internal static void Stop() => _timer?.Stop();

        /// <summary><see cref="ForegroundMonitor.Describe"/>'s "program [class]", taken apart.</summary>
        private static (string? Program, string? Class) Split(string described)
        {
            if (described == "nothing") return (null, null);
            int at = described.LastIndexOf(" [", StringComparison.Ordinal);
            return at < 0 ? (described, null) : (described[..at], described[(at + 2)..].TrimEnd(']'));
        }
    }
}
