using Scarlett.HostApi;
using Scarlett.Models;
using Scarlett.Services.Downloads;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Epic messages with friends (<see cref="EpicChatSession"/>), with the sign-in Legendary keeps. Experimental and off
    /// until the player turns it on (beside a friend, or Settings → Accounts → Epic chat), after being told that Epic hasn't approved it and
    /// that the first message sent adds a signing key to their account. The key's private half is kept in Windows'
    /// Credential Locker (<see cref="SecretStore"/>) and deleted when chat is turned off. Epic has no way to take a key
    /// back; without its private half it is of no use to anyone, and it runs out after 60 days.
    /// </summary>
    internal sealed class EpicChat : IChatService
    {
        // No redirects: the sign-in and what is written go to Epic's own address or nowhere.
        private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
        private static readonly ChatAbilities Off = new(Read: false, Send: false, History: false, Unread: false, MaxLength: 0),
            // The longest Epic takes isn't published; others stop at 2048.
            On = new(Read: true, Send: true, History: true, Unread: true, MaxLength: 500);
        private static readonly EpicChatKeys Keys = new(SecretStore.Get, SecretStore.Unreadable, SecretStore.Set, what => DebugLogger.Log("[Chat] Epic: " + what));

        private readonly EpicChatSession.RefusedToken _refused = new();
        private volatile EpicChatSession? _session;

        public FriendService Service => FriendService.Epic;
        public ChatAbilities Can => TurnedOn ? On : Off;
        public string? Me => TurnedOn ? SettingsStore.Data.EpicChatAccount : null;
        public bool SignedIn => TurnedOn;
        public bool HasLive => true;
        public bool NeedsLive => true;

        private (long At, string? Account)? _seen;

        public bool CanTurnOn
        {
            get
            {
                if (!ChatSwitches.Epic || TurnedOn) return false;
                // Asked with every move of the cursor, and the account is in a file.
                if (_seen is not var (at, _) || Environment.TickCount64 - at > 5000) _seen = (Environment.TickCount64, Account);
                return _seen?.Account != null;
            }
        }

        internal static bool TurnedOn => ChatSwitches.Epic && SettingsStore.Data.EpicChatAccount != null;

        /// <summary>The Epic account signed in now, from Legendary's own file; null for none.</summary>
        internal static string? Account
        {
            get
            {
#if DEBUG
                if (DevPreview.FriendsFile != null) return "demo-me";
#endif
                try
                {
                    var file = Path.Combine(Legendary.ConfigDir, "user.json");
                    if (!File.Exists(file)) return null;
                    using var doc = JsonDocument.Parse(File.ReadAllText(file));
                    return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("account_id", out var a) && a.ValueKind == JsonValueKind.String
                        && EpicChatData.IsAccount(a.GetString()) ? a.GetString() : null;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
            }
        }

        /// <summary>
        /// Turned on for the account signed in now, or off, which deletes the signing key's private half from this device.
        /// The caller saves the setting. False when Windows didn't delete it (chat is off all the same).
        /// </summary>
        internal static bool Turn(bool on)
        {
            SettingsStore.Data.EpicChatAccount = on ? Account : null;
            return on || ForgetKey();
        }

        private static bool ForgetKey()
        {
            bool gone = Keys.Forget();
            DebugLogger.Log(gone ? "[Chat] Epic: no signing key on this device any more" : "[Chat] Epic: the signing key couldn't be deleted from this device");
            return gone;
        }

        /// <summary>Legendary's sign-in, renewed when it must be. Not to be had while there is one (no network yet): that is no sign-in ended.</summary>
        private static async Task<(string Token, string Account)?> SignInAsync()
        {
            var session = await EpicFriends.SessionAsync();
            if (session == null && Account != null) throw new IOException("Epic: the sign-in couldn't be renewed");
            return session;
        }

        /// <summary>For a build without Epic chat: a key from before isn't left behind, as nothing in Settings could delete it.</summary>
        internal static void Drop()
        {
            if (SettingsStore.Data.EpicChatAccount == null) return;
            if (Turn(on: false)) SettingsStore.Save();
        }

        public async Task LiveAsync(Action<ChatEvent> said, CancellationToken ct)
        {
            if (Me is not string me) return;
            if (await SignInAsync() is var (_, account) && account != me && !ct.IsCancellationRequested)
            {
                // Another account signed in since: it wasn't asked, and the key isn't its own.
                DebugLogger.Log("[Chat] Epic: another account is signed in, so its chat is off until turned on for that one");
                Turn(on: false);
                SettingsStore.Save();
                HostEvents.SettingChanged(nameof(ScarlettSettingsData.EpicChatAccount));
                return;
            }
            var session = new EpicChatSession(Http, me, SignInAsync, refused: _refused);
            _session = session;
            try { await session.RunAsync(said, ct); }
            finally { if (_session == session) _session = null; }
        }

        public async Task<IReadOnlyList<ChatConversation>?> InboxAsync() => _session is { } session ? await session.InboxAsync() : null;

        public async Task<ChatPage?> ConversationAsync(string friendId, string? continuation)
        {
            if (!EpicChatData.IsAccount(friendId) || _session is not { } session) return null;
            var (page, dropped) = await session.ConversationAsync(friendId, continuation);
            if (dropped > 0) DebugLogger.Log($"[Chat] Epic: {dropped} message{(dropped == 1 ? "" : "s")} not shown, not signed by their sender");
            return page;
        }

        public async Task<ChatSend> SendAsync(string friendId, string text)
        {
            if (!Can.Send || !EpicChatData.IsAccount(friendId) || text.Length == 0 || _session is not { } session || Me is not string me) return ChatSend.Failed;
            var (end, detail) = await session.SendAsync(friendId, text, () => Keys.ForAsync(me, session.RegisterAsync, () => DateTimeOffset.UtcNow), () => Me == me);
            DebugLogger.Log($"[Chat] Epic send: {end}, {detail}");
            return end;
        }
    }
}
