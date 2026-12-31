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
    /// <param name="Apps">
    /// The programs listed, by full path, without HidHide's own (<see cref="OwnApps"/>). Empty text for one on a drive that
    /// isn't there: the tool prints no path for it, but the entry counts all the same.
    /// </param>
    internal sealed record HidHideState(bool? Cloak, bool? Inverse, IReadOnlyList<string> Devices, IReadOnlyList<string> Apps)
    {
        /// <summary>
        /// HidHide's own two programs in the list. While inverse mode is off, each adds itself whenever it runs, also just to
        /// read the settings, and takes itself out again when it runs with inverse mode on (FilterDriverProxy's constructor in
        /// HidHide's source). So on every device in normal mode reading the settings puts the tool in them: nobody's entry.
        /// </summary>
        public IReadOnlyList<string> OwnApps { get; init; } = Array.Empty<string>();

        /// <summary>
        /// Where HidHide's own programs can be, from where its tool is: beside it, and in the folder with or without the
        /// processor's name, which an update of HidHide changes. The same file name anywhere else is another app's copy.
        /// </summary>
        internal static IReadOnlyList<string> OwnPrograms(string? tool)
        {
            int slash = tool?.LastIndexOf('\\') ?? -1;
            if (slash <= 0) return Array.Empty<string>();
            string root = tool![..slash];
            foreach (var folder in ProcessorFolders)
                if (root.EndsWith(folder, StringComparison.OrdinalIgnoreCase)) { root = root[..^folder.Length]; break; }
            return ProcessorFolders.Prepend("").SelectMany(folder => new[] { root + folder + @"\HidHideCLI.exe", root + folder + @"\HidHideClient.exe" }).ToArray();
        }

        private static readonly string[] ProcessorFolders = { @"\x64", @"\ARM64" };

        /// <summary>The tool's output read into its settings. Lines it doesn't know are skipped.</summary>
        /// <param name="tool">The tool it came from, which tells HidHide's own programs from other apps'.</param>
        internal static HidHideState Parse(string? output, string? tool = null)
        {
            bool? cloak = null, inverse = null;
            var ownPrograms = OwnPrograms(tool);
            var own = new List<string>();
            var devices = new List<string>();
            var apps = new List<string>();
            foreach (var raw in (output ?? "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Equals("--cloak-on", StringComparison.OrdinalIgnoreCase)) cloak = true;
                else if (line.Equals("--cloak-off", StringComparison.OrdinalIgnoreCase)) cloak = false;
                else if (line.Equals("--inv-on", StringComparison.OrdinalIgnoreCase)) inverse = true;
                else if (line.Equals("--inv-off", StringComparison.OrdinalIgnoreCase)) inverse = false;
                else if (Argument(line, "--dev-hide") is { Length: > 0 } device) devices.Add(device);
                else if (Argument(line, "--app-reg") is { } app) (ownPrograms.Contains(app, StringComparer.OrdinalIgnoreCase) ? own : apps).Add(app);
            }
            return new HidHideState(cloak, inverse, devices, apps) { OwnApps = own };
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

        /// <summary>The value after an argument: "--dev-hide "HID\…"" → HID\…; empty for an empty one (""), null for another argument or none.</summary>
        private static string? Argument(string line, string name)
        {
            if (!line.StartsWith(name, StringComparison.OrdinalIgnoreCase) || line.Length == name.Length || !char.IsWhiteSpace(line[name.Length])) return null;
            return line[name.Length..].Trim().Trim('"').Trim();
        }
    }
}
