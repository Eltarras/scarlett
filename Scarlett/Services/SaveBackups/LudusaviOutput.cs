using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Scarlett.Services.SaveBackups
{
    /// <summary>
    /// A save file or registry key in Ludusavi's answer. <paramref name="Change"/> is against the newest copy (a backup) or
    /// what is on the device (a restore): "New", "Different", "Removed", "Same" or "Unknown".
    /// </summary>
    internal sealed record SaveItem(string Path, long Bytes, string Change, bool Failed);

    /// <summary>What a backup or a restore, or the preview of one, found.</summary>
    /// <param name="Known">False: the name isn't in the list (any more).</param>
    /// <param name="Failed">Something of it couldn't be read or written.</param>
    internal sealed record SaveRun(bool Known, bool Failed, IReadOnlyList<SaveItem> Files, IReadOnlyList<SaveItem> Registry)
    {
        /// <summary>The files there are now: one the newest copy has and the device doesn't is listed as removed.</summary>
        public IEnumerable<SaveItem> Present => Files.Where(f => f.Change != "Removed");

        public bool Nothing => !Present.Any() && Registry.All(r => r.Change == "Removed");

        public bool Same => Files.Concat(Registry).All(i => i.Change == "Same");

        public long Bytes => Present.Sum(f => f.Bytes);
    }

    /// <summary>A copy of a game's saves: its name for Ludusavi, and when it was made.</summary>
    /// <param name="Title">What it was made under: another game of the list, when the player chose again since.</param>
    internal sealed record SaveCopyEntry(string Title, string Id, DateTimeOffset When);

    /// <summary>Reads Ludusavi's --api answers (its docs/schema). No WinUI: linked into the tests.</summary>
    internal static partial class LudusaviOutput
    {
        /// <summary>The answer to backup or restore for one game; null for anything else, such as an error in words.</summary>
        public static SaveRun? ReadRun(string text)
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("games", out var games)) return null;
                bool known = true, failed = false;
                if (doc.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                {
                    known = !(errors.TryGetProperty("unknownGames", out var unknown) && unknown.ValueKind == JsonValueKind.Array && unknown.GetArrayLength() > 0);
                    failed = errors.TryGetProperty("someGamesFailed", out var some) && some.ValueKind == JsonValueKind.True;
                }
                var files = new List<SaveItem>();
                var registry = new List<SaveItem>();
                // One game was asked for. It can come back under another name (a title that is an alias), so all are taken.
                foreach (var game in games.EnumerateObject())
                {
                    failed |= Flag(game.Value, "failed");
                    Items(game.Value, "files", files);
                    Items(game.Value, "registry", registry);
                }
                failed |= files.Concat(registry).Any(i => i.Failed);
                return new SaveRun(known, failed, files, registry);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
        }

        private static void Items(JsonElement game, string name, List<SaveItem> into)
        {
            if (!game.TryGetProperty(name, out var items) || items.ValueKind != JsonValueKind.Object) return;
            foreach (var item in items.EnumerateObject())
            {
                if (Flag(item.Value, "ignored")) continue;
                into.Add(new SaveItem(item.Name,
                    item.Value.TryGetProperty("bytes", out var bytes) && bytes.TryGetInt64(out var size) ? size : 0,
                    item.Value.TryGetProperty("change", out var change) ? change.GetString() ?? "Unknown" : "Unknown",
                    Flag(item.Value, "failed")));
            }
        }

        private static bool Flag(JsonElement item, string name) =>
            item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var flag) && flag.ValueKind == JsonValueKind.True;

        /// <summary>The copies in a folder (the answer to backups), the newest first; null when it can't be read.</summary>
        public static IReadOnlyList<SaveCopyEntry>? ReadCopies(string text)
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("games", out var games)) return null;
                var copies = new List<SaveCopyEntry>();
                foreach (var game in games.EnumerateObject())
                    foreach (var copy in game.Value.GetProperty("backups").EnumerateArray())
                        if (copy.GetProperty("name").GetString() is { Length: > 0 } id && When(copy.GetProperty("when").GetString()) is { } when)
                            copies.Add(new SaveCopyEntry(game.Name, id, when));
                return copies.OrderByDescending(c => c.When).ToList();
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException) { return null; }
        }

        /// <summary>The one name find came back with; null when there is none.</summary>
        public static string? ReadFound(string text)
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("games", out var games)) return null;
                var names = games.EnumerateObject().Select(g => g.Name).Take(2).ToList();
                return names.Count == 1 ? names[0] : null;
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
        }

        /// <summary>A time as Ludusavi writes it, with nine digits to the second where .NET reads seven.</summary>
        internal static DateTimeOffset? When(string? text) =>
            DateTimeOffset.TryParse(LongFraction().Replace(text ?? "", "$1"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when) ? when : null;

        [GeneratedRegex(@"(\.\d{7})\d+")]
        private static partial Regex LongFraction();
    }
}
