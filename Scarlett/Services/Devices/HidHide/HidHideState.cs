using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>Why a device's system button isn't free for Scarlett (<see cref="SystemButtonBlock.None"/>: it is).</summary>
    internal enum SystemButtonBlock
    {
        /// <summary>Free: Windows' shell can't hear the button, so Scarlett reads it and runs what it is set to.</summary>
        None,
        /// <summary>Not read yet (the read runs once, off the UI thread, as Scarlett starts).</summary>
        Checking,
        /// <summary>No driver that keeps the button from Windows is installed (or its tool couldn't be run).</summary>
        NoDriver,
        /// <summary>The driver is installed, but not hiding the controller from Windows' shell.</summary>
        NotSetUp,
        /// <summary>The device's own controller wasn't found.</summary>
        NoController,
        /// <summary>
        /// The driver's settings say free, but Scarlett set them up after Windows last started: Windows' shell opened the
        /// controller before that and keeps it until the next restart, so it still hears the button (and would open Game
        /// Bar alongside whatever Scarlett runs). Free after the restart.
        /// </summary>
        RestartNeeded,
    }

    /// <summary>
    /// HidHide's settings as its command line tool prints them (HidHideCLI.exe with --cloak-state, --inv-state, --dev-list
    /// and --app-list): each line in the tool's own argument syntax, "--cloak-on", "--inv-off",
    /// "--dev-hide "HID\VID_…"", "--app-reg "C:\Windows\explorer.exe"". Free of Windows calls so it can be tested.
    /// </summary>
    /// <param name="Cloak">Hiding is on; null when the output didn't say.</param>
    /// <param name="Inverse">Inverse mode: the listed programs are the ones that can't see the hidden devices; null when the output didn't say.</param>
    /// <param name="Devices">The instance paths of the devices hidden.</param>
    /// <param name="Apps">The programs listed, by full path, without HidHide's own tools (<see cref="IsOwnTool"/>).</param>
    internal sealed record HidHideState(bool? Cloak, bool? Inverse, IReadOnlyList<string> Devices, IReadOnlyList<string> Apps)
    {
        /// <summary>The tool's output read into its settings. Lines it doesn't know are skipped.</summary>
        internal static HidHideState Parse(string? output)
        {
            bool? cloak = null, inverse = null;
            var devices = new List<string>();
            var apps = new List<string>();
            foreach (var raw in (output ?? "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Equals("--cloak-on", StringComparison.OrdinalIgnoreCase)) cloak = true;
                else if (line.Equals("--cloak-off", StringComparison.OrdinalIgnoreCase)) cloak = false;
                else if (line.Equals("--inv-on", StringComparison.OrdinalIgnoreCase)) inverse = true;
                else if (line.Equals("--inv-off", StringComparison.OrdinalIgnoreCase)) inverse = false;
                else if (Argument(line, "--dev-hide") is { } device) devices.Add(device);
                else if (Argument(line, "--app-reg") is { } app && !IsOwnTool(app)) apps.Add(app);
            }
            return new HidHideState(cloak, inverse, devices, apps);
        }

        /// <summary>
        /// HidHide's own tool or settings app. Each lists itself whenever it runs in normal mode, and takes itself off when
        /// it runs in inverse mode, so merely reading the list with HidHideCLI.exe puts it there. No app's choice, so it
        /// never counts as another app using HidHide. The elevated scripts leave out the same (HidHideSetupScript's ReadState).
        /// </summary>
        internal static bool IsOwnTool(string program)
        {
            string file = program[(program.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
            return file.Equals("HidHideCLI.exe", StringComparison.OrdinalIgnoreCase) || file.Equals("HidHideClient.exe", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Whether HidHide keeps a controller from every one of <paramref name="programs"/>: hiding on, inverse mode on
        /// (so the list says who can't see it), one of the controller's instance paths (<paramref name="controller"/>) in
        /// the device list and each program in the app list. Paths compare without case. Returns the reason it doesn't.
        /// </summary>
        internal SystemButtonBlock HidesFrom(IReadOnlyCollection<string> controller, IEnumerable<string> programs)
        {
            if (controller.Count == 0) return SystemButtonBlock.NoController;
            if (Cloak != true || Inverse != true) return SystemButtonBlock.NotSetUp;
            if (!Devices.Any(device => controller.Contains(device, StringComparer.OrdinalIgnoreCase))) return SystemButtonBlock.NotSetUp;
            return programs.All(program => Apps.Contains(program, StringComparer.OrdinalIgnoreCase)) ? SystemButtonBlock.None : SystemButtonBlock.NotSetUp;
        }

        /// <summary>The value after an argument: "--dev-hide "HID\…"" → HID\…; null for another argument or none.</summary>
        private static string? Argument(string line, string name)
        {
            if (!line.StartsWith(name, StringComparison.OrdinalIgnoreCase) || line.Length == name.Length || !char.IsWhiteSpace(line[name.Length])) return null;
            string value = line[name.Length..].Trim().Trim('"').Trim();
            return value.Length == 0 ? null : value;
        }
    }
}
