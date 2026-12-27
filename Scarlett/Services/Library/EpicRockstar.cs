using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Epic games that start through Rockstar's launcher. That launcher looks at which program started it: when that isn't
    /// the Epic Games Launcher it closes and asks Epic to start the game, and Epic only starts what is in its own list of
    /// installs. So Scarlett's downloader can install them, but not start them. Epic's catalog has no field for this
    /// (GTA V's and GTA V Enhanced's were read on 2026-12-27), so the maker's name decides, and the IDs of the games known
    /// to need it for when the catalog's entry isn't on this device. No WinUI here, so it can be tested.
    /// </summary>
    internal static class EpicRockstar
    {
        /// <summary>Epic's app names of the games known to need it.</summary>
        private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
        {
            "9d2d0eb64d5c44529cece33fe2a46482", // Grand Theft Auto V (Legacy)
            "8769e24080ea413b8ebca3f1b8c50951", // Grand Theft Auto V Enhanced
            "Heather",                          // Red Dead Redemption 2
            "c180bd9859624278aa20f1333918498a", // Red Dead Redemption
            "0828ecd4297c4f89bfcc45420e695b67", // Grand Theft Auto: San Andreas, The Definitive Edition
        };

        /// <param name="developer">Who made it, by Epic's catalog; null when that isn't known.</param>
        public static bool Is(string appName, string? developer) =>
            Known.Contains(appName) || developer?.Contains("Rockstar", StringComparison.OrdinalIgnoreCase) == true;

        /// <summary>What the downloader keeps of Epic's catalog for a game (its metadata file): who made it, and the two IDs Epic's links and records use.</summary>
        internal readonly record struct Entry(string? Developer, string? Namespace, string? ItemId, string? FolderName);

        /// <summary>Reads a metadata file; an entry of nulls when it can't be read.</summary>
        public static Entry Read(string? metadataJson)
        {
            if (string.IsNullOrWhiteSpace(metadataJson)) return default;
            try
            {
                using var doc = JsonDocument.Parse(metadataJson);
                if (doc.RootElement.ValueKind != JsonValueKind.Object
                    || !doc.RootElement.TryGetProperty("metadata", out var m) || m.ValueKind != JsonValueKind.Object) return default;
                string? folder = m.TryGetProperty("customAttributes", out var attributes) && attributes.ValueKind == JsonValueKind.Object
                    && attributes.TryGetProperty("FolderName", out var name) ? Text(name, "value") : null;
                return new Entry(Text(m, "developer"), Text(m, "namespace"), Text(m, "id"), folder);
            }
            catch (JsonException) { return default; }
        }

        /// <summary>
        /// The address that has Epic's launcher do something with a game ("install", "uninstall"): it shows its own window
        /// for it and asks there. By app name alone when the catalog's IDs aren't known, which it takes too.
        /// </summary>
        public static string Link(string? catalogNamespace, string? itemId, string appName, string action) =>
            string.IsNullOrEmpty(catalogNamespace) || string.IsNullOrEmpty(itemId)
                ? $"com.epicgames.launcher://apps/{Uri.EscapeDataString(appName)}?action={action}"
                : $"com.epicgames.launcher://apps/{Uri.EscapeDataString(catalogNamespace)}%3A{Uri.EscapeDataString(itemId)}%3A{Uri.EscapeDataString(appName)}?action={action}";

        /// <summary>The same game's address for another action, from the one that starts it (<see cref="EpicManifest.LaunchTarget"/>).</summary>
        public static string Link(string launchTarget, string action)
        {
            int query = launchTarget.IndexOf('?');
            return (query < 0 ? launchTarget : launchTarget[..query]) + "?action=" + action;
        }

        /// <summary>An app name that can be a file's name, as the downloader uses it for one.</summary>
        internal static bool IsPlain(string appName) =>
            appName.Length > 0 && appName.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-') && !appName.Contains("..");

        private static string? Text(JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
    }
}
