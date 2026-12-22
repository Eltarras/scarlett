using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Steam messages with friends, read with the sign-in in SteamCommunity.cs. Reading only: Steam takes messages over
    /// the connection its own chat uses, not over the Web API, so the page offers Steam's chat to answer. Written from
    /// public descriptions of the service and not yet tried with a real account: whether Steam takes this sign-in's token
    /// here is unknown.
    /// </summary>
    internal sealed class SteamChat : IChatService
    {
        internal const string Base = "https://api.steampowered.com/IFriendMessagesService/";
        /// <summary>The conversations, newest first: the inbox.</summary>
        internal const string SessionsQuery = "GetActiveMessageSessions/v1/?lastmessage_since=0&only_sessions_with_messages=true";
        private const int PageSize = 30;

        public FriendService Service => FriendService.Steam;
        /// <summary>
        /// Off until the one read-only check (ChatCheck) has shown on a real account that Steam answers it. While off, no
        /// message is asked for and the page goes straight to Steam's own chat page.
        /// </summary>
        private const bool ReadingChecked = false;

        public ChatAbilities Can { get; } = new(Read: ReadingChecked, Send: false, History: true, Unread: true, MaxLength: 0);
        public string? Me => SettingsStore.Data.LinkedSteamId;
        public bool SignedIn => Me is string me && SteamCommunity.HasUsableToken(me);

        public string? WebChat(string friendId) => SteamChatData.Account(friendId) == null ? null : "https://steamcommunity.com/chat/friend/" + friendId;

        public async Task<IReadOnlyList<ChatConversation>?> InboxAsync()
        {
            // Without a usable token at hand the call would renew the sign-in by loading pages: not for a background read.
            if (Me is not string me || !SteamCommunity.HasUsableToken(me)) return null;
            var body = await GetAsync(me, SessionsQuery, "sessions");
            return body == null ? null : SteamChatData.ParseSessions(body, me) ?? throw new InvalidDataException("Steam's message sessions couldn't be read");
        }

        public async Task<ChatPage?> ConversationAsync(string friendId, string? continuation)
        {
            if (Me is not string me || SteamChatData.Account(friendId) == null) return null;
            string query = $"GetRecentMessages/v1/?steamid1={me}&steamid2={friendId}&count={PageSize}&most_recent_conversation=false&bbcode_format=false";
            if (SteamChatData.Continuation(continuation) is var (time, ordinal)) query += FormattableString.Invariant($"&time_last={time}&ordinal_last={ordinal}");
            var body = await GetAsync(me, query, "messages");
            return body == null ? null : SteamChatData.ParseMessages(body) ?? throw new InvalidDataException("Steam's messages couldn't be read");
        }

        public Task<ChatSend> SendAsync(string friendId, string text) => Task.FromResult(ChatSend.Failed);

        /// <summary>Null while signed out. The token goes in the address, as for the other Web API calls, so the address is never logged.</summary>
        private static async Task<string?> GetAsync(string me, string query, string what)
        {
            var result = await SteamCommunity.WebApiAsync(me, token => new HttpRequestMessage(HttpMethod.Get, Base + query + "&access_token=" + Uri.EscapeDataString(token)));
            return result.Status switch
            {
                SteamCommunity.WebApiStatus.Ok => result.Body,
                SteamCommunity.WebApiStatus.NotSignedIn => null,
                _ => throw new HttpRequestException($"Steam {what}: {result.Detail}"),
            };
        }
    }
}
