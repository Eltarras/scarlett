using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Ubisoft Connect's installed games: it keeps a registry key for each, HKLM\SOFTWARE\Ubisoft\Launcher\Installs\&lt;id&gt;
    /// (32-bit view), with the game's folder and no name. The name is the one in Windows' installed apps, under
    /// "Uplay Install &lt;id&gt;", else the folder's. Games start and are uninstalled by links Ubisoft Connect answers. None
    /// of this is documented by Ubisoft.
    /// </summary>
    internal static class UbisoftInstalls
    {
        private const string InstallsKey = @"SOFTWARE\Ubisoft\Launcher\Installs", UninstallPrefix = "Uplay Install ";

        /// <summary>One game's records, as Ubisoft Connect wrote them.</summary>
        internal sealed record Entry(string Id, string? InstallDir, string? DisplayName = null, string? InstallLocation = null);

        internal sealed record Install(string Id, string Name, string Folder);

        internal static List<Install> Scan(IReadOnlyCollection<WindowsApp> apps, Func<string, bool> folderExists)
        {
            var found = new List<Install>();
            foreach (var entry in Read(apps))
            {
                if (Resolve(entry, folderExists, out string? skipped) is { } install) found.Add(install);
                else LauncherGames.LogOnce("Ubisoft Connect", entry.Id, skipped ?? "unknown");
            }
            return found;
        }

        private static List<Entry> Read(IReadOnlyCollection<WindowsApp> apps)
        {
            var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
            foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                try
                {
                    using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                    using var installs = root.OpenSubKey(InstallsKey);
                    foreach (var id in installs?.GetSubKeyNames() ?? Array.Empty<string>())
                    {
                        if (entries.ContainsKey(id)) continue;
                        try
                        {
                            using var key = installs!.OpenSubKey(id);
                            entries[id] = Describe(id, key?.GetValue("InstallDir") as string, apps);
                        }
                        catch (Exception ex) { LauncherGames.LogOnce("Ubisoft Connect", id, $"unreadable ({ex.Message})"); }
                    }
                }
                catch (Exception ex) { DebugLogger.Log($"[Library] Ubisoft Connect's registry ({view}) unreadable: {ex.Message}"); }
            }
            return Order(entries.Values);
        }

        /// <summary>A game's record with what Windows' installed apps say about it.</summary>
        internal static Entry Describe(string id, string? installDir, IEnumerable<WindowsApp> apps)
        {
            var app = apps.FirstOrDefault(app => app.Id.Equals(UninstallPrefix + id, StringComparison.OrdinalIgnoreCase));
            return new Entry(id, installDir, app?.Name, app?.Folder);
        }

        /// <summary>
        /// Named ones first, then by number: where several records name one folder (an add-on, a second edition), the game
        /// itself is the likelier one to be in Windows' installed apps, and only the first of them is listed.
        /// </summary>
        internal static List<Entry> Order(IEnumerable<Entry> entries) =>
            entries.OrderBy(entry => string.IsNullOrWhiteSpace(entry.DisplayName)).ThenBy(entry => entry.Id.Length).ThenBy(entry => entry.Id, StringComparer.Ordinal).ToList();

        internal static Install? Resolve(Entry entry, Func<string, bool> folderExists, out string? skipped)
        {
            skipped = null;
            if (!IsId(entry.Id)) skipped = "not a game's number";
            else if ((LauncherGames.Folder(entry.InstallDir) ?? LauncherGames.Folder(entry.InstallLocation)) is not { } folder) skipped = "no folder";
            else if (!folderExists(folder)) skipped = "its folder is gone";
            else return new Install(entry.Id, string.IsNullOrWhiteSpace(entry.DisplayName) ? LauncherGames.FolderName(folder) : entry.DisplayName.Trim(), folder);
            return null;
        }

        /// <summary>Ubisoft's games have plain numbers; nothing else goes into a link.</summary>
        private static bool IsId(string id) => id.Length is > 0 and <= 10 && id.All(char.IsAsciiDigit);

        internal static string LaunchLink(string id) => $"uplay://launch/{id}/0";

        internal static string UninstallLink(string id) => $"uplay://uninstall/{id}";

        /// <summary>The game a launch link starts, or null for any other link.</summary>
        internal static string? IdFromLink(string link)
        {
            const string prefix = "uplay://launch/";
            if (!link.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
            string id = new(link[prefix.Length..].TakeWhile(char.IsAsciiDigit).ToArray());
            return IsId(id) ? id : null;
        }
    }
}
