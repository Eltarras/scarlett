using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// A system button kept from Windows' shell by HidHide (the third-party driver by Nefarius): free while HidHide hides
    /// the device's controller from explorer.exe and ShellHost.exe, the two programs that turn the button into Game Bar.
    /// What it reads comes from HidHide's command line tool, which answers without elevation (its registry settings
    /// don't), and is parsed by <see cref="HidHideState"/>. Read once as Scarlett starts, off the UI thread: a change to
    /// HidHide's lists only reaches a program when it next opens the controller, in practice after a restart. Which
    /// controller is the device's is the device's to say (<c>controllerPaths</c>).
    /// </summary>
    internal sealed class HidHideSystemButton : ISystemButton
    {
        private static readonly TimeSpan ToolLimit = TimeSpan.FromSeconds(3);
        private static readonly string[] Arguments = { "--cloak-state", "--inv-state", "--dev-list", "--app-list" };

        private readonly Func<IReadOnlyCollection<string>> _controllerPaths;
        private volatile SystemButtonBlock _block = SystemButtonBlock.Checking;
        private int _started;

        /// <param name="nameKey">The button's name, as a resource key.</param>
        /// <param name="controllerPaths">The instance paths of the device's own controller (HID), as Windows' device manager has them; blocks briefly.</param>
        internal HidHideSystemButton(string nameKey, Func<IReadOnlyCollection<string>> controllerPaths)
        {
            NameKey = nameKey;
            _controllerPaths = controllerPaths;
        }

        public string NameKey { get; }
        public bool Free => _block == SystemButtonBlock.None;
        public SystemButtonBlock Block => _block;
        public event Action? Changed;

        public void Start()
        {
            if (System.Threading.Interlocked.Exchange(ref _started, 1) != 0) return;
            _ = Task.Run(() =>
            {
                var block = Read();
                DebugLogger.Log($"[SystemButton] {(block == SystemButtonBlock.None ? "free: HidHide keeps the controller from Windows' shell" : $"not free: {block}")}");
                if (block == _block) return;
                _block = block;
                Changed?.Invoke();
            });
        }

        private SystemButtonBlock Read()
        {
            try
            {
                if (FindTool() is not { } tool) return SystemButtonBlock.NoDriver;
                var output = new System.Text.StringBuilder();
                foreach (var argument in Arguments)
                {
                    if (Run(tool, argument) is not { } text) return SystemButtonBlock.NoDriver;
                    output.AppendLine(text);
                }
                var state = HidHideState.Parse(output.ToString());
                string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                return state.HidesFrom(_controllerPaths(), new[]
                {
                    Path.Combine(windows, "explorer.exe"),
                    Path.Combine(windows, "System32", "ShellHost.exe"),
                });
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[SystemButton] reading HidHide failed: {ex.Message}");
                return SystemButtonBlock.NoDriver;
            }
        }

        /// <summary>One run of the tool, without a window; null when it fails or takes too long.</summary>
        private static string? Run(string tool, string argument)
        {
            var info = new ProcessStartInfo(tool)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            info.ArgumentList.Add(argument);
            using var process = Process.Start(info);
            if (process == null) return null;
            var read = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit((int)ToolLimit.TotalMilliseconds))
            {
                try { process.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                DebugLogger.Log($"[SystemButton] HidHideCLI {argument} took too long");
                return null;
            }
            // The output decides, not the exit code: the lines it prints are what the parser looks for.
            return read.Wait(ToolLimit) ? read.Result : null;
        }

        /// <summary>
        /// HidHide's command line tool: in its default folder, else where HidHide's uninstall entry says it was installed.
        /// (The HidHide service's image path names the driver, which lives in Windows' drivers folder, not the tool.)
        /// </summary>
        private static string? FindTool()
        {
            const string Tool = "HidHideCLI.exe";
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string standard = Path.Combine(programFiles, "Nefarius Software Solutions", "HidHide", "x64", Tool);
            if (File.Exists(standard)) return standard;
            try
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var uninstall = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall == null) return null;
                foreach (var name in uninstall.GetSubKeyNames())
                {
                    using var entry = uninstall.OpenSubKey(name);
                    if (entry?.GetValue("DisplayName") is not string display || !display.Contains("HidHide", StringComparison.OrdinalIgnoreCase)) continue;
                    if (entry.GetValue("InstallLocation") is not string folder || folder.Length == 0) continue;
                    foreach (var candidate in new[] { Path.Combine(folder, "x64", Tool), Path.Combine(folder, Tool) })
                        if (File.Exists(candidate)) return candidate;
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                DebugLogger.Log($"[SystemButton] HidHide's uninstall entry can't be read: {ex.Message}");
            }
            return null;
        }
    }
}
