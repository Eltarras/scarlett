using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Xbox messages through xblmessaging.xboxlive.com, with the sign-in in XboxFriends.cs (not approved by Microsoft;
    /// see there). Reading was checked against the real service on 2026-12-08. Sending is what public clients do, and
    /// real sends got 200 while no conversation changed: what the answer says is logged, without the message, to find out
    /// why. It only ever happens when the player presses send. Nothing is ever marked read on Xbox Live. Message text is
    /// never logged or written to disk.
    /// </summary>
    internal sealed class XboxChat : IChatService
    {
        public FriendService Service => FriendService.Xbox;
        public ChatAbilities Can => TurnedOn ? On : Off;
        public bool SignedIn => TurnedOn && XboxFriends.SignedIn;
        public string? Me => XboxFriends.Xuid;
        public bool HasLive => true;

        private static readonly ChatAbilities On = new(Read: true, Send: true, History: true, Unread: true, ChatText.MaxLength),
            Off = new(Read: false, Send: false, History: false, Unread: false, MaxLength: 0);

        /// <summary>On unless the player turned it off in Settings → Accounts; the friends list doesn't depend on it.</summary>
        internal static bool TurnedOn => ChatSwitches.Xbox && !SettingsStore.Data.XboxChatOff;

        /// <summary>Signed in to Xbox, which the switch is for.</summary>
        internal static bool HasAccount
        {
            get
            {
#if DEBUG
                if (DevPreview.FriendsFile != null) return true;
#endif
                return XboxFriends.SignedIn;
            }
        }

        /// <summary>What every question to Xbox's messages needs; null while signed out or turned off, also if that was only just now.</summary>
        private static async Task<string?> AuthorizationAsync() =>
            TurnedOn && XboxFriends.SignedIn && await XboxFriends.AuthorizationAsync() is string auth && TurnedOn ? auth : null;

        private const string Base = "https://xblmessaging.xboxlive.com/network/Xbox/users/me";
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

        /// <summary>Answers in a row that didn't take the sign-in: the first may be a token grown old, which the next call renews.</summary>
        private int _unauthorized;
        /// <summary>When the last of those came: one asked before it, with the same token, says nothing more.</summary>
        private long _unauthorizedAt;
        private bool _liveUnauthorized;

        public async Task LiveAsync(Action<ChatEvent> said, CancellationToken ct)
        {
            if (await AuthorizationAsync() is not string auth || XboxFriends.Xuid is not string me)
                throw new InvalidDataException("no Xbox Live token");
            try
            {
                await new XboxLiveMessages(Http).RunAsync(me, auth, e => { _liveUnauthorized = false; said(e); }, ct);
            }
            catch (ChatRefusedException ex) when (ex is { LiveOnly: true, Why: ChatStop.SignInEnded } && !_liveUnauthorized)
            {
                // A token grown old, as with the other calls: the next try, once, has a new one.
                _liveUnauthorized = true;
                XboxFriends.ForgetToken();
                throw new HttpRequestException(ex.Message, null, HttpStatusCode.Unauthorized);
            }
        }

        private static string Language => CultureInfo.CurrentUICulture.Name is { Length: > 0 } l ? l : "en-US";

        /// <summary>
        /// The Primary inbox's newest conversations (Secondary holds requests from non-friends and isn't read). Null
        /// while signed out or without the player's XUID (own messages couldn't be told apart). Throws when Xbox Live
        /// can't be reached or refuses.
        /// </summary>
        public async Task<IReadOnlyList<ChatConversation>?> InboxAsync()
        {
            if (await AuthorizationAsync() is not string auth) return null;
            if (XboxFriends.Xuid is not string me) return null;
            using var request = Request(HttpMethod.Get, $"{Base}/inbox/primary?maxItems=20", auth);
            var body = await SendAsync(request, "inbox");
            return XboxMessageData.ParseInbox(body, me) ?? throw new InvalidDataException("Xbox's inbox couldn't be read");
        }

        /// <summary>
        /// A conversation with one friend, newest page first; <paramref name="continuation"/> asks for the page before it.
        /// Null while signed out. Throws when Xbox Live can't be reached or refuses.
        /// </summary>
        public async Task<ChatPage?> ConversationAsync(string xuid, string? continuation)
        {
            if (!XboxMessageData.IsXuid(xuid)) return null;
            if (await AuthorizationAsync() is not string auth) return null;
            if (XboxFriends.Xuid == null) return null; // own messages couldn't be told apart
            string url = $"{Base}/conversations/users/xuid({xuid})?maxItems=20"
                + (continuation != null ? "&continuationToken=" + Uri.EscapeDataString(continuation) : "");
            using var request = Request(HttpMethod.Get, url, auth);
            var body = await SendAsync(request, "conversation");
            if (!TurnedOn) return null; // turned off meanwhile: not kept
            if (continuation == null) CheckSent(xuid, body);
            return XboxMessageData.ParseConversation(body) ?? throw new InvalidDataException("Xbox's conversation couldn't be read");
        }

        /// <summary>
        /// Sends a text message. Accepted only when the answer gives it an id: a 200 alone has meant nothing. Never
        /// retried here: a failure goes back to the player, who decides.
        /// </summary>
        public async Task<ChatSend> SendAsync(string xuid, string text)
        {
            if (!XboxMessageData.IsXuid(xuid) || text.Length == 0) return ChatSend.Failed;
            bool asked = false;
            try
            {
                if (await AuthorizationAsync() is not string auth)
                {
                    DebugLogger.Log("[Chat] Xbox send: not signed in, or turned off");
                    return ChatSend.Failed;
                }
                if (XboxFriends.Xuid == null)
                {
                    // Whether it arrived couldn't be checked: the conversation wouldn't say which messages are the player's.
                    DebugLogger.Log("[Chat] Xbox send: no player id, not sent");
                    return ChatSend.Failed;
                }
                using var request = Request(HttpMethod.Post, $"{Base}/conversations/users/xuid({xuid})", auth);
                string sending = XboxMessageData.SendBody(text);
                request.Content = new StringContent(sending, Encoding.UTF8, "application/json");
                asked = true;
                using var response = await Http.SendAsync(request);
                var body = await response.Content.ReadAsStringAsync();
                if (response.StatusCode == HttpStatusCode.Unauthorized) XboxFriends.ForgetToken();
                string? id = response.IsSuccessStatusCode ? XboxMessageData.SentId(body) : null;
                bool accepted = id != null;
                if (id != null) lock (_sent) _sent[xuid] = new(id, XboxMessageData.SentConversation(body), Environment.TickCount64);
                // Which fields the answer has, never their values: they could echo the message or name people.
                DebugLogger.Log($"[Chat] Xbox send: {(int)response.StatusCode}, {(accepted ? "message id given" : "no message id")}, answer {XboxMessageData.Shape(body)}; "
                    + $"asked with {XboxMessageData.Shape(sending)}, headers {string.Join(", ", request.Headers.Concat(request.Content.Headers).Select(h => h.Key))}");
                return accepted ? ChatSend.Accepted : response.IsSuccessStatusCode ? ChatSend.Unanswered : response.StatusCode switch
                {
                    HttpStatusCode.Forbidden => ChatSend.NotAllowed,
                    HttpStatusCode.TooManyRequests => ChatSend.TooFast,
                    // Something between here and there gave up waiting: it may have gone through.
                    HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout => ChatSend.Unanswered,
                    _ => ChatSend.Failed,
                };
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Chat] Xbox send failed: {ex.GetType().Name}");
                // It may have reached Xbox before the connection dropped: not called unsent until the conversation says so.
                return asked ? ChatSend.Unanswered : ChatSend.Failed;
            }
        }

        /// <summary>The last message Xbox Live took for a friend, to find it again in the conversation. In memory only.</summary>
        private sealed record Sent(string Id, string? Conversation, long Tick)
        {
            /// <summary>Lines logged about it: enough for its first minutes, not one for every read after that.</summary>
            public int Said;
            /// <summary>Whether it was listed at the last look, and how often it was looked for by the conversation's own id.</summary>
            public bool Listed;
            public int ByConversation;
        }

        /// <summary>When a conversation was last asked for by its own id: whatever is sent, seldom. After a refusal, never again.</summary>
        private long _askedByConversation;

        private readonly Dictionary<string, Sent> _sent = new(StringComparer.Ordinal);

        public string? LastSentId(string friendId) { lock (_sent) return _sent.GetValueOrDefault(friendId)?.Id; }

        /// <summary>Logs whether the conversation has the message Xbox Live took, and if not, what could hide it. No ids, names or texts.</summary>
        private void CheckSent(string xuid, string body)
        {
            Sent? sent;
            long age;
            bool ask = false;
            string found;
            lock (_sent)
            {
                if (!_sent.TryGetValue(xuid, out sent) || (age = Environment.TickCount64 - sent.Tick) > 10 * 60_000) return;
                found = XboxMessageData.SentCheck(body, sent.Id, sent.Conversation, XboxFriends.Xuid, DateTimeOffset.UtcNow, out bool listed);
                if (sent.Said >= 8 && listed == sent.Listed) return;
                sent.Said++;
                sent.Listed = listed;
                // Asked for the other way too, once soon and once after most of a minute.
                if (!listed && sent.Conversation != null && age >= (sent.ByConversation == 0 ? 5_000 : 50_000) && sent.ByConversation < 2
                    && (_askedByConversation == 0 || Environment.TickCount64 - _askedByConversation >= 40_000))
                {
                    _askedByConversation = Environment.TickCount64;
                    sent.ByConversation++;
                    ask = true;
                }
            }
            DebugLogger.Log($"[Chat] Xbox conversation {age / 1000} s after the send: {found}");
            if (ask) _ = CheckByConversationAsync(sent);
        }

        /// <summary>
        /// Reads the conversation Xbox Live says it put the message in, by that id instead of the friend's (contract 2, as
        /// public clients ask for it), only to log whether the message is there. After a refusal it isn't asked again.
        /// </summary>
        private async Task CheckByConversationAsync(Sent sent)
        {
            try
            {
                if (await AuthorizationAsync() is not string auth) return;
                using var request = Request(HttpMethod.Get, $"{Base}/conversations/OneToOne/{Uri.EscapeDataString(sent.Conversation!)}?maxItems=20", auth, contract: "2");
                using var response = await Http.SendAsync(request);
                var body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode) lock (_sent) _askedByConversation = long.MaxValue / 2;
                DebugLogger.Log($"[Chat] Xbox conversation by its own id, {(Environment.TickCount64 - sent.Tick) / 1000} s after the send: "
                    + (response.IsSuccessStatusCode ? XboxMessageData.SentCheck(body, sent.Id, sent.Conversation, XboxFriends.Xuid, DateTimeOffset.UtcNow, out _)
                        : $"{(int)response.StatusCode}, answer {XboxMessageData.Shape(body)}"));
            }
            catch (Exception ex) { DebugLogger.Log($"[Chat] Xbox conversation by its own id: {ex.GetType().Name}"); }
        }

        private static HttpRequestMessage Request(HttpMethod method, string url, string auth, string contract = "1")
        {
            var request = new HttpRequestMessage(method, url);
            request.Headers.TryAddWithoutValidation("Authorization", auth);
            request.Headers.Add("x-xbl-contract-version", contract);
            request.Headers.TryAddWithoutValidation("Accept-Language", Language);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            return request;
        }

        private async Task<string> SendAsync(HttpRequestMessage request, string what)
        {
            long asked = Environment.TickCount64;
            using var response = await Http.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            // A token Xbox Live no longer takes: the next call renews it.
            if (response.StatusCode == HttpStatusCode.Unauthorized) XboxFriends.ForgetToken();
            if (response.StatusCode != HttpStatusCode.Unauthorized) _unauthorized = 0;
            else if (_unauthorized == 0 || asked > _unauthorizedAt)
            {
                _unauthorized++;
                _unauthorizedAt = Environment.TickCount64;
            }
            int refused = _unauthorized;
            if (!response.IsSuccessStatusCode)
            {
                string answer = $"{what}: {(int)response.StatusCode}, answer {XboxMessageData.Shape(body)}";
                throw response.StatusCode switch
                {
                    HttpStatusCode.Forbidden => new ChatRefusedException(ChatStop.Refused, answer),
                    HttpStatusCode.TooManyRequests => new ChatRefusedException(ChatStop.TooMuch, answer),
                    HttpStatusCode.Unauthorized when refused > 1 => new ChatRefusedException(ChatStop.SignInEnded, answer),
                    _ => new HttpRequestException(answer, null, response.StatusCode),
                };
            }
            return body;
        }
    }
}
