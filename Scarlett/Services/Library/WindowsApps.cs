using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;

namespace Scarlett.Services.Library
{
    /// <summary>An entry in Windows' installed apps, as its installer wrote it.</summary>
    internal sealed record WindowsApp(string Id, string? Name, string? Folder, string? Uninstall);

    /// <summary>What programs told Windows about themselves as they were installed. Only read.</summary>
    internal static class WindowsApps
    {
        /// <summary>Every entry in Windows' installed apps: for everyone (both registry views), then for this user.</summary>
        internal static List<WindowsApp> Read()
        {
            var apps = new List<WindowsApp>();
            foreach (var (hive, view) in new[]
                     {
                         (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.LocalMachine, RegistryView.Registry64),
                         (RegistryHive.CurrentUser, RegistryView.Default),
                     })
            {
                try
                {
                    using var root = RegistryKey.OpenBaseKey(hive, view);
                    using var list = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                    foreach (var id in list?.GetSubKeyNames() ?? Array.Empty<string>())
                    {
                        try
                        {
                            using var key = list!.OpenSubKey(id);
                            string? S(string name) => key?.GetValue(name) as string;
                            apps.Add(new WindowsApp(id, S("DisplayName"), S("InstallLocation"), S("UninstallString")));
                        }
                        catch { /* one that can't be read is another program's, or stays without its name */ }
                    }
                }
                catch (Exception ex) { DebugLogger.Log($"[Library] Windows' installed apps ({hive}, {view}) unreadable: {ex.Message}"); }
            }
            return apps;
        }

        /// <summary>
        /// A launcher's program from the kind of link it opens ("battlenet://"), which each registers as it installs, wherever
        /// that is. <paramref name="name"/>: the launcher itself, where a helper beside it opens the links. Null when nothing
        /// does, or its program is gone.
        /// </summary>
        internal static string? LinkProgram(string link, string? name = null)
        {
            try
            {
                using var key = Registry.ClassesRoot.OpenSubKey($@"{link}\shell\open\command");
                if (key?.GetValue(null) is not string command || StartUpEntry.Program(command) is not string program) return null;
                var exe = name == null ? program : Path.Combine(Path.GetDirectoryName(program) ?? "", name);
                return File.Exists(exe) ? exe : null;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Library] looking for what opens {link} links: {ex.Message}");
                return null;
            }
        }
    }
}
