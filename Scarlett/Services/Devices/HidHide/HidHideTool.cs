using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// HidHide's command line tool (HidHideCLI.exe), run without elevation: HidHide's control device is open to normal
    /// users, so reading its settings, and the start-up repair, need no admin rights (its registry settings do). Shared
    /// by the button's start-up read and the set-up (<see cref="HidHideSetup"/>).
    /// </summary>
    internal static class HidHideTool
    {
        private const string ToolName = "HidHideCLI.exe";
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);
        private static readonly string[] ReadArguments = { "--cloak-state", "--inv-state", "--dev-list", "--app-list" };

        /// <summary>
        /// HidHide's tool and installed version: the tool in its default folder (with or without the x64 folder, which a
        /// later release drops), else where HidHide's uninstall entry says it was installed; the version from that entry.
        /// (The HidHide service's image path names the driver, which lives in Windows' drivers folder, not the tool.)
        /// </summary>
        internal static (string? Tool, Version? Version) Find()
        {
            string? tool = null;
            Version? version = null;
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string root = Path.Combine(programFiles, "Nefarius Software Solutions", "HidHide");
            foreach (var candidate in new[] { Path.Combine(root, "x64", ToolName), Path.Combine(root, ToolName) })
                if (tool == null && File.Exists(candidate)) tool = candidate;
            try
            {
                using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                {
                    using var uninstall = machine.OpenSubKey(path);
                    if (uninstall == null) continue;
                    foreach (var name in uninstall.GetSubKeyNames())
                    {
                        using var entry = uninstall.OpenSubKey(name);
                        if (entry?.GetValue("DisplayName") is not string display || !display.Contains("HidHide", StringComparison.OrdinalIgnoreCase)) continue;
                        if (version == null && entry.GetValue("DisplayVersion") is string shown && Version.TryParse(shown.Trim(), out var parsed)) version = parsed;
                        if (tool == null && entry.GetValue("InstallLocation") is string folder && folder.Length > 0)
                            foreach (var candidate in new[] { Path.Combine(folder, "x64", ToolName), Path.Combine(folder, ToolName) })
                                if (tool == null && File.Exists(candidate)) tool = candidate;
                    }
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                DebugLogger.Log($"[SystemButton] HidHide's uninstall entry can't be read: {ex.Message}");
            }
            return (tool, version);
        }

        /// <summary>
        /// HidHide's settings through its tool (<see cref="HidHideState.Parse"/>), or null when a run fails, takes too long,
        /// or the output doesn't say whether hiding and inverse mode are on.
        /// </summary>
        internal static HidHideState? Read(string tool)
        {
            var output = new System.Text.StringBuilder();
            foreach (var argument in ReadArguments)
            {
                if (Run(tool, argument) is not { } text) return null;
                output.AppendLine(text);
            }
            var state = HidHideState.Parse(output.ToString(), tool);
            return state.Cloak == null || state.Inverse == null ? null : state;
        }

        /// <summary>One run of the tool, without a window: its output, or null when it fails or takes too long.</summary>
        internal static string? Run(string tool, params string[] arguments)
        {
            try
            {
                var info = new ProcessStartInfo(tool)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                foreach (var argument in arguments) info.ArgumentList.Add(argument);
                using var process = Process.Start(info);
                if (process == null) return null;
                var read = process.StandardOutput.ReadToEndAsync();
                _ = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit((int)Limit.TotalMilliseconds))
                {
                    try { process.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                    DebugLogger.Log($"[SystemButton] HidHideCLI {string.Join(' ', arguments)} took too long");
                    return null;
                }
                if (!read.Wait(Limit)) return null;
                // A failed listing would read as an empty list (another app's entries unseen), a failed change as done.
                if (process.ExitCode != 0)
                {
                    DebugLogger.Log($"[SystemButton] HidHideCLI {string.Join(' ', arguments)} gave code {process.ExitCode}"
                        // What came of the program list would have other apps' full paths in it.
                        + (arguments is ["--app-list"] ? "" : ": " + read.Result.Trim().ReplaceLineEndings(" ")));
                    return null;
                }
                return read.Result;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                DebugLogger.Log($"[SystemButton] HidHideCLI {string.Join(' ', arguments)} didn't run: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Whether HidHide's filter is in the device stack of the controller's HID nodes: DEVPKEY_Device_Stack, read with
        /// CM_Get_DevNode_PropertyW, lists the stack's driver objects ("\Driver\HidHide", …). HidHide filters every HID
        /// device, but only from when Windows builds the device's stack again, so after HidHide's install it can show the
        /// restart happened. False when a node's stack is read and HidHide isn't in it (which the pending rule doesn't
        /// trust alone); null when no node's stack can be read. Each stack read is logged. Needs no admin rights; blocks
        /// briefly.
        /// </summary>
        internal static bool? FilterAttached(IReadOnlyCollection<string> hidPaths)
        {
            bool read = false;
            try
            {
                foreach (var id in hidPaths)
                {
                    if (CM_Locate_DevNodeW(out uint node, id, 0) != 0) continue;
                    var key = DeviceStack;
                    uint size = 0;
                    if (CM_Get_DevNode_PropertyW(node, ref key, out _, null, ref size, 0) != CrBufferSmall || size == 0) continue;
                    var buffer = new byte[size];
                    if (CM_Get_DevNode_PropertyW(node, ref key, out uint type, buffer, ref size, 0) != 0 || type != DevPropTypeStringList) continue;
                    var stack = Encoding.Unicode.GetString(buffer, 0, (int)Math.Min(size, (uint)buffer.Length)).Split('\0', StringSplitOptions.RemoveEmptyEntries);
                    // Logged either way: the trial shows what the stack holds on a real device.
                    bool has = HidHideSetupRules.StackHasFilter(stack);
                    DebugLogger.Log($"[SystemButton] controller stack {id}: [{string.Join(", ", stack)}], HidHide's filter {(has ? "found" : "not found")}");
                    if (!has) return false;
                    read = true;
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                DebugLogger.Log($"[SystemButton] the controller's device stack can't be read: {ex.Message}");
            }
            return read ? true : null;
        }

        /// <summary>DEVPKEY_Device_Stack (devpkey.h): {540b947e-8b40-45bc-a8a2-6a0b894cbda2}, 14, a string list.</summary>
        private static readonly DEVPROPKEY DeviceStack = new() { fmtid = new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), pid = 14 };
        private const uint CrBufferSmall = 0x1A;          // CR_BUFFER_SMALL
        private const uint DevPropTypeStringList = 0x2012; // DEVPROP_TYPE_STRING | DEVPROP_TYPEMOD_LIST

        [StructLayout(LayoutKind.Sequential)]
        private struct DEVPROPKEY { public Guid fmtid; public uint pid; }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_DevNode_PropertyW(uint node, ref DEVPROPKEY key, out uint type, byte[]? buffer, ref uint size, uint flags);

        /// <summary>The tool's runs of <paramref name="calls"/>, one per call, logged; false when one didn't run.</summary>
        internal static bool RunAll(string tool, IEnumerable<HidHideCall> calls)
        {
            bool all = true;
            foreach (var call in calls)
            {
                string? output = call.Value == null ? Run(tool, call.Option) : Run(tool, call.Option, call.Value);
                DebugLogger.Log($"[SystemButton] HidHideCLI {call}: {(output == null ? "didn't run" : output.Trim().Length == 0 ? "ok" : output.Trim().ReplaceLineEndings(" "))}");
                all &= output != null;
            }
            return all;
        }
    }
}
