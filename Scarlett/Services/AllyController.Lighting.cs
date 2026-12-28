using Microsoft.Win32.SafeHandles;
using Scarlett.Services.ScreenLights;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Scarlett.Services
{
    // Colours many times a second (Match the screen in games), beside the buttons' mapping and never in its way.
    internal static partial class AllyController
    {
        /// <summary>
        /// The configuration collection kept open while the lights change, where <see cref="Send"/> looks through the HID
        /// devices, opens it and asks whether the chip is ready for every call. The buttons go first:
        /// <list type="bullet">
        /// <item>A change takes the lock the mapping uses, so the two never mix, but only if it is free: otherwise it is left
        /// out. Nothing waits in line to be sent later.</item>
        /// <item>Under the lock nothing waits: a chip that doesn't answer at once is left alone for a second.</item>
        /// <item>The handle isn't held while nothing changes (<see cref="Rest"/>), and Scarlett's own controller switch has it
        /// closed first (<see cref="LetGoOfLights"/>): Windows keeps a device that went away half alive while a handle to it
        /// is open, and the chip, which goes and comes back when it is switched, would not come back as the same device.</item>
        /// </list>
        /// </summary>
        internal sealed class LightingSession
        {
            private const int AgainAfterMs = 1000;

            private SafeFileHandle? _handle;
            private string? _path;
            private long _failedAt = long.MinValue / 2;

            public LightingSession()
            {
                lock (_lock) _lightingSessions.Add(this);
            }

            /// <summary>Send 64-byte reports with id 0x5A, in order. After a refusal the rest aren't sent, and the controller is opened again.</summary>
            public LightWrite Write(IReadOnlyList<byte[]> reports)
            {
                if (reports.Count == 0) return LightWrite.Taken;
                if (!Monitor.TryEnter(_lock)) return LightWrite.Busy;
                try
                {
                    if (!Open()) return LightWrite.Missing;
                    foreach (var report in reports)
                    {
                        if (HidD_SetFeature(_handle!, report, ReportLength)) continue;
                        int error = Marshal.GetLastWin32Error();
                        DebugLogger.Log($"[Ally] screen colours: {StickLightingReports.Describe(report, 7)} refused ({error})");
                        LetGo(forAMoment: true);
                        return LightWrite.Refused;
                    }
                    return LightWrite.Taken;
                }
                finally { Monitor.Exit(_lock); }
            }

            public void Rest()
            {
                lock (_lock) LetGo(forAMoment: false);
            }

            /// <summary>Close the handle, under the lock. <paramref name="forAMoment"/>: and leave the controller alone for a second.</summary>
            internal void LetGo(bool forAMoment)
            {
                _handle?.Dispose();
                _handle = null;
                if (forAMoment) _failedAt = Environment.TickCount64;
            }

            private bool Open()
            {
                if (_handle != null) return true;
                if (Environment.TickCount64 - _failedAt < AgainAfterMs) return false;
                // Where it was the last time first: looking through every HID device takes longer than the change itself.
                IEnumerable<string> paths = _path is { } last ? DevicePaths().Where(path => path != last).Prepend(last) : DevicePaths();
                foreach (string path in paths)
                {
                    if (OpenConfigAt(path) is not { } h) continue;
                    var greeting = StickLightingReports.Greeting();
                    if (HidD_SetFeature(h, greeting, greeting.Length) && Query(h, CmdCheckReady) != null)
                    {
                        _handle = h;
                        _path = path;
                        return true;
                    }
                    h.Dispose();
                    break;
                }
                _path = null;
                _failedAt = Environment.TickCount64;
                return false;
            }
        }

        private static readonly List<LightingSession> _lightingSessions = new();

        /// <summary>The controller is about to be switched off: see <see cref="LightingSession"/>. Under the lock.</summary>
        private static void LetGoOfLights()
        {
            foreach (var session in _lightingSessions) session.LetGo(forAMoment: true);
            ScreenLightsService.ControllerSwitched();
        }
    }
}
