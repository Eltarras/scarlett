using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Steam's friend messages (IFriendMessagesService, the Web API Steam's own chat page belongs to; not documented by
    /// Valve) read into Scarlett's chat records. A field missing or of another type skips that entry. Steam gives a
    /// message no id: its second and its place in that second (ordinal) stand in. No WinRT here, so the tests can run it.
    /// </summary>
    internal static class SteamChatData
    {
        /// <summary>A SteamID64 is this plus the 32-bit account id, for a person's account.</summary>
        private const ulong PersonBase = 76561197960265728;

        public static string SteamId(uint account) => (PersonBase + account).ToString(CultureInfo.InvariantCulture);

        public static uint? Account(string? steamId) =>
            ulong.TryParse(steamId, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) && id > PersonBase && id - PersonBase <= uint.MaxValue
                ? (uint)(id - PersonBase) : null;

        /// <summary>
        /// GetActiveMessageSessions: <c>{ response: { message_sessions: [{ accountid_friend, last_message, last_view, unread_message_count }] } }</c>.
        /// It carries no text and doesn't say who wrote last: unread messages mean the friend did, otherwise it counts as
        /// the player's, so it is never announced. Null when the answer can't be read.
        /// </summary>
        public static List<ChatConversation>? ParseSessions(string? json, string me)
        {
            using var doc = TryParse(json);
            if (Response(doc) is not { } response) return null;
            var list = new List<ChatConversation>();
            foreach (var s in Array(response, "message_sessions"))
            {
                if (Number(s, "accountid_friend") is not long account || account is <= 0 or > uint.MaxValue) continue;
                if (Number(s, "last_message") is not long last || Time(last) is not DateTimeOffset at) continue;
                string friend = SteamId((uint)account);
                bool unread = Number(s, "unread_message_count") is > 0;
                list.Add(new ChatConversation(FriendService.Steam, friend, friend, ServiceRead: !unread, Muted: false,
                    new ChatMessage("session:" + last.ToString(CultureInfo.InvariantCulture), unread ? friend : me, at, null, HasOther: false)));
            }
            return list;
        }

        /// <summary>
        /// GetRecentMessages: <c>{ response: { messages: [{ accountid, timestamp, message, ordinal }], more_available } }</c>,
        /// put oldest first. The continuation is the oldest message's time and ordinal ("1765200000:0"). An empty
        /// conversation is answered with an empty response. Null when the answer can't be read.
        /// </summary>
        public static ChatPage? ParseMessages(string? json)
        {
            using var doc = TryParse(json);
            if (Response(doc) is not { } response) return null;
            var messages = new List<(long Time, long Ordinal, ChatMessage Message)>();
            foreach (var m in Array(response, "messages"))
            {
                if (Number(m, "accountid") is not long account || account is <= 0 or > uint.MaxValue) continue;
                if (Number(m, "timestamp") is not long time || Time(time) is not DateTimeOffset at) continue;
                if (!m.TryGetProperty("message", out var t) || t.ValueKind != JsonValueKind.String || t.GetString() is not { Length: > 0 } text) continue;
                long ordinal = Number(m, "ordinal") ?? 0;
                messages.Add((time, ordinal, new ChatMessage(FormattableString.Invariant($"{time}:{ordinal}:{account}"), SteamId((uint)account), at, text, false)));
            }
            var sorted = messages.OrderBy(m => m.Time).ThenBy(m => m.Ordinal).ToList();
            bool more = response.TryGetProperty("more_available", out var a) && a.ValueKind == JsonValueKind.True;
            return new ChatPage(sorted.Select(m => m.Message).ToList(),
                more && sorted.Count > 0 ? FormattableString.Invariant($"{sorted[0].Time}:{sorted[0].Ordinal}") : null);
        }

        /// <summary>A continuation as the request takes it: time_last and ordinal_last. Null when it isn't one.</summary>
        public static (long Time, long Ordinal)? Continuation(string? text) =>
            text?.Split(':') is [var time, var ordinal]
            && long.TryParse(time, NumberStyles.None, CultureInfo.InvariantCulture, out long t)
            && long.TryParse(ordinal, NumberStyles.None, CultureInfo.InvariantCulture, out long o) ? (t, o) : null;

        private static JsonDocument? TryParse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JsonDocument.Parse(json); }
            catch (JsonException) { return null; }
        }

        private static JsonElement? Response(JsonDocument? doc) =>
            doc?.RootElement is { ValueKind: JsonValueKind.Object } root && root.TryGetProperty("response", out var r) && r.ValueKind == JsonValueKind.Object ? r : null;

        private static IEnumerable<JsonElement> Array(JsonElement e, string name) =>
            e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object) : Enumerable.Empty<JsonElement>();

        /// <summary>A number, which Steam writes as a string when it is 64-bit.</summary>
        private static long? Number(JsonElement e, string name) => !e.TryGetProperty(name, out var v) ? null : v.ValueKind switch
        {
            JsonValueKind.Number when v.TryGetInt64(out long n) => n,
            JsonValueKind.String when long.TryParse(v.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out long s) => s,
            _ => null,
        };

        /// <summary>A Unix time in seconds; null for none (0) or one no calendar has.</summary>
        private static DateTimeOffset? Time(long seconds) => seconds is > 0 and < 253402300800 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
    }
}
