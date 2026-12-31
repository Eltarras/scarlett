using Microsoft.Win32.SafeHandles;
using Scarlett.Services.Devices;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Scarlett.Services
{
    // M1 and M2 on the ROG Xbox Ally X20, the only buttons Scarlett writes there (Devices.X20BackButtonWriter): under the
    // same lock as everything else sent to the controller, and found the same way. The X20's USB ids haven't been seen by
    // Scarlett's maintainer, so the log names them, or what ASUS devices there are instead.
    internal static partial class AllyController
    {
        private static readonly X20BackButtonWriter X20Backs = new(OpenX20, AsusDevices, DebugLogger.Log, System.Threading.Thread.Sleep,
            on => X20BackButtonsWritten?.Invoke(on), () => X20BackButtonsChanged?.Invoke());

        /// <summary>The X20's controller took Scarlett's M1 and M2 (true) or its own (false). On the writer's thread, under the lock.</summary>
        internal static event Action<bool>? X20BackButtonsWritten;
        /// <summary><see cref="X20BackButtons"/> changed. On the writer's thread, under the lock.</summary>
        internal static event Action? X20BackButtonsChanged;

        /// <summary>How writing them went last. Any thread.</summary>
        internal static X20BackButtonState X20BackButtons => X20Backs.State;

        /// <summary>
        /// Write M1 and M2. <paramref name="wanted"/> is asked when it is this write's turn, so of several under way the
        /// last mapping stays; null: no longer Scarlett's. Takes a few milliseconds.
        /// </summary>
        internal static void WriteX20BackButtons(Func<(AllyChipWrites.PairMapping Pair, string Text)?> wanted, bool force)
        {
            lock (_lock)
            {
                if (_leftToMaker) return;
                // Taken back from Armoury Crate: whatever is on the controller is its own.
                if (_takenBack) { _takenBack = false; force = true; }
                StartAfresh();
                if (wanted() is { } want) X20Backs.Write(want.Pair, want.Text, force);
            }
        }

        /// <summary>Give M1 and M2 back to the controller, unless <paramref name="stillOff"/> says they are Scarlett's again.</summary>
        internal static bool GiveBackX20BackButtons(Func<bool> stillOff, int tries)
        {
            lock (_lock)
            {
                StartAfresh();
                return !stillOff() || X20Backs.GiveBack(tries, stillOff);
            }
        }

        private static volatile bool _x20Again;

        /// <summary>The player changed the option: a controller that refused is asked again at the next write. Doesn't wait for one under way.</summary>
        internal static void TryX20BackButtonsAgain() => _x20Again = true;

        private static void StartAfresh()
        {
            if (!_x20Again) return;
            _x20Again = false;
            X20Backs.TryAgain();
        }

        private static IX20Chip? OpenX20()
        {
            foreach (var path in DevicePaths())
                if (OpenConfigAt(path) is { } h) return new X20Chip(h, MouseMode.Describe(path));
            return null;
        }

        private sealed class X20Chip(SafeFileHandle handle, string ids) : IX20Chip
        {
            public string Ids => ids;
            public bool Ready() => AllyController.Ready(handle);
            public int? Send(byte[] report) => HidD_SetFeature(handle, report, report.Length) ? null : Marshal.GetLastWin32Error();
            public void Dispose() => handle.Dispose();
        }

        /// <summary>
        /// For the log when the controller isn't found: ASUS's HID collections by USB ids, with their usage and feature
        /// report length ("0B05:1B4C MI_02 FF31/76 64"). Opened without access, which is enough to ask Windows that.
        /// </summary>
        private static string AsusDevices()
        {
            var found = new List<string>();
            foreach (var path in HidPaths().Where(p => p.Contains("vid_0b05", StringComparison.OrdinalIgnoreCase)).Take(24))
            {
                string usage = "";
                using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                    if (!h.IsInvalid && HidD_GetPreparsedData(h, out var pd))
                    {
                        HidP_GetCaps(pd, out var caps);
                        HidD_FreePreparsedData(pd);
                        usage = $" {caps.UsagePage:X}/{caps.Usage:X} {caps.FeatureReportByteLength}";
                    }
                found.Add(MouseMode.Describe(path) + usage);
            }
            return found.Count == 0 ? "none" : string.Join(", ", found.Distinct());
        }
    }
}
