using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// The games a Steam account owns, as Steam's Web API last listed them, kept in a file per account. Steam's sign-in in
    /// Scarlett doesn't always answer (it has expired, or Steam can't be reached at start): the library then lists these
    /// instead of only the games Steam keeps on this PC. No WinUI here.
    /// </summary>
    internal static class SteamOwnedList
    {
        /// <summary>The account's file in this folder, or null when the id isn't a Steam id (it names the file).</summary>
        public static string? FileFor(string folder, string userId) =>
            userId.Length is > 0 and <= 20 && userId.All(char.IsAsciiDigit) ? Path.Combine(folder, $"steam-account-{userId}.json") : null;

        /// <summary>
        /// Keeps the list Steam just gave. An empty one is not kept: it would replace a full list with nothing. Written
        /// beside the file first and moved over it, so a failed write leaves the list kept before.
        /// </summary>
        public static bool Save(string folder, string userId, IReadOnlyCollection<(string AppId, string Name)> games)
        {
            if (games.Count == 0 || FileFor(folder, userId) is not string file) return false;
            try
            {
                var part = file + ".part";
                using (var stream = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var json = new Utf8JsonWriter(stream))
                {
                    json.WriteStartObject();
                    json.WriteStartArray("games");
                    foreach (var (id, name) in games)
                    {
                        json.WriteStartObject();
                        json.WriteString("id", id);
                        json.WriteString("name", name);
                        json.WriteEndObject();
                    }
                    json.WriteEndArray();
                    json.WriteEndObject();
                }
                File.Move(part, file, overwrite: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                DebugLogger.Log($"[Steam] the owned games list wasn't kept: {ex.GetType().Name}");
                return false;
            }
        }

        /// <summary>The list kept for this account, or null when there is none or it can't be read.</summary>
        public static List<(string AppId, string Name)>? Load(string folder, string userId)
        {
            if (FileFor(folder, userId) is not string file || !File.Exists(file)) return null;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("games", out var games)
                    || games.ValueKind != JsonValueKind.Array) return null;
                var list = new List<(string, string)>();
                foreach (var game in games.EnumerateArray())
                    if (game.ValueKind == JsonValueKind.Object
                        && game.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } appId
                        && game.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String && name.GetString() is { Length: > 0 } title)
                        list.Add((appId, title));
                return list.Count > 0 ? list : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                DebugLogger.Log($"[Steam] the kept owned games list is unreadable: {ex.GetType().Name}");
                return null;
            }
        }

        /// <summary>When the kept list was written, for logs.</summary>
        public static DateTime? KeptAt(string folder, string userId) =>
            FileFor(folder, userId) is string file && File.Exists(file) ? File.GetLastWriteTimeUtc(file) : null;
    }
}
