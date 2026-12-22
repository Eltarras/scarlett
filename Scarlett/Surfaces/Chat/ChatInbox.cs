using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// What Scarlett knows about one service's inbox between polls: which message each conversation ended on, to tell a new
    /// message from one already seen, and when each conversation was last opened in Scarlett, for its unread mark.
    /// Nothing here touches the service: Scarlett never marks anything read there, so the service's own app keeps its
    /// unread marks. XAML-free, so the tests can hold it.
    /// </summary>
    internal sealed class ChatInbox
    {
        /// <summary>Conversations whose "last opened" is kept at most: the oldest go first.</summary>
        public const int MaxOpened = 300;

        private readonly Dictionary<string, (string? Id, DateTimeOffset At)> _last = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ChatConversation> _conversations = new(StringComparer.Ordinal);
        private readonly Dictionary<string, long> _opened;

        /// <param name="opened">When each conversation was last opened in Scarlett (friend key → Unix ms), as saved.</param>
        public ChatInbox(Dictionary<string, long>? opened = null) => _opened = opened ?? new(StringComparer.Ordinal);

        /// <summary>A poll has been taken in since the start (or the last <see cref="Reset"/>).</summary>
        public bool Baselined { get; private set; }

        /// <summary>The signed-in player's id on the service, as the last poll was told.</summary>
        public string? Me { get; private set; }

        public IReadOnlyDictionary<string, long> Opened => _opened;

        public IReadOnlyCollection<ChatConversation> Conversations => _conversations.Values;

        /// <summary>
        /// Takes a poll's answer and gives the conversations with a new message from the friend: their last message
        /// changed since the last poll (or the conversation is new), and it isn't the player's own. The first poll is a
        /// silent baseline: what was there before Scarlett started isn't news. Muted conversations are never news.
        /// </summary>
        public IReadOnlyList<ChatConversation> Update(IEnumerable<ChatConversation> now, string? me)
        {
            bool baseline = !Baselined;
            Me = me;
            var fresh = new List<ChatConversation>();
            foreach (var c in now)
            {
                _conversations[c.Key] = c;
                string? id = c.Last?.Id;
                bool known = _last.TryGetValue(c.Key, out var before);
                _last[c.Key] = (id, c.Last?.At ?? before.At);
                // By time as well as id: Steam's inbox has no ids, so what the open conversation showed goes by another there,
                // and a newest message deleted leaves an older one, which isn't news either.
                if (baseline || id == null || (known && (before.Id == id || c.Last!.At <= before.At))) continue;
                if (me == null || c.Last!.SenderId == me || c.Muted) continue;
                fresh.Add(c);
            }
            Baselined = true;
            return fresh;
        }

        /// <summary>
        /// The open conversation was read and ends on <paramref name="last"/>: the inbox's next answer with that message
        /// isn't news, and it's been seen.
        /// </summary>
        public void Saw(string key, ChatMessage? last, DateTimeOffset now)
        {
            if (last != null)
            {
                _last[key] = (last.Id, last.At);
                if (_conversations.TryGetValue(key, out var c) && (c.Last == null || c.Last.At <= last.At))
                    _conversations[key] = c with { Last = last };
            }
            MarkOpened(key, now);
        }

        /// <summary>
        /// The conversation was opened in Scarlett. Kept as the later of now and its newest message's time, so a clock
        /// that runs a little behind the service's doesn't leave it unread.
        /// </summary>
        public void MarkOpened(string key, DateTimeOffset now)
        {
            long at = now.ToUnixTimeMilliseconds();
            if (_conversations.TryGetValue(key, out var c) && c.Last is { } last) at = Math.Max(at, last.At.ToUnixTimeMilliseconds());
            _opened[key] = at;
            if (_opened.Count > MaxOpened)
                foreach (var old in _opened.OrderBy(o => o.Value).Take(_opened.Count - MaxOpened).Select(o => o.Key).ToList())
                    _opened.Remove(old);
        }

        /// <summary>
        /// Unread in Scarlett: the conversation ends on a message from the friend newer than when it was last opened
        /// here. Never opened here: whatever the service says.
        /// </summary>
        public bool IsUnread(string key)
        {
            if (!_conversations.TryGetValue(key, out var c) || c.Last is not { } last) return false;
            if (Me == null || last.SenderId == Me) return false;
            return _opened.TryGetValue(key, out var opened) ? last.At.ToUnixTimeMilliseconds() > opened : !c.ServiceRead;
        }

        public IReadOnlyCollection<string> UnreadKeys => _conversations.Keys.Where(IsUnread).ToList();

        public int UnreadCount => _conversations.Keys.Count(IsUnread);

        /// <summary>Signed out, or another account: the next poll is a silent baseline again. "Last opened" stays.</summary>
        public void Reset()
        {
            _last.Clear();
            _conversations.Clear();
            Baselined = false;
            Me = null;
        }
    }

    /// <summary>How a new message is announced.</summary>
    internal enum ChatNotice { None, Toast, PopUp }

    /// <summary>Settings → Home → Message pop-ups, and how often the inbox is read for it.</summary>
    internal static class MessagePopupRule
    {
        /// <summary>The setting's values, in the order Settings lists them.</summary>
        public const string Off = "off", OutsideGames = "outside-games", Always = "always";
        public static readonly string[] Modes = { Off, OutsideGames, Always };

        public static readonly TimeSpan InFrontEvery = TimeSpan.FromSeconds(30), InGameEvery = TimeSpan.FromMinutes(2);

        /// <summary>A saved value; anything unknown (or nothing) is the default, Outside games.</summary>
        public static string ModeFor(string? saved) => saved is Off or Always ? saved : OutsideGames;

        /// <summary>
        /// Scarlett's toast while it's in front (except for the conversation open there); with Always, a pop-up over a
        /// running game too. Nothing over anything else (the desktop, another app).
        /// </summary>
        public static ChatNotice For(string? saved, bool scarlettInFront, bool gameRunning, bool conversationOpen)
        {
            var mode = ModeFor(saved);
            if (mode == Off) return ChatNotice.None;
            if (scarlettInFront) return conversationOpen ? ChatNotice.None : ChatNotice.Toast;
            return mode == Always && gameRunning ? ChatNotice.PopUp : ChatNotice.None;
        }

        /// <summary>
        /// How often the inbox is read: every 30 s while Scarlett is in front; every 2 minutes during a game, and then
        /// only when the pop-up would show (Always). Null: not at all (signed out, asleep, or nothing would show it).
        /// </summary>
        public static TimeSpan? PollEvery(string? saved, bool signedIn, bool asleep, bool scarlettInFront, bool gameRunning)
        {
            if (!signedIn || asleep) return null;
            if (scarlettInFront) return InFrontEvery;
            return gameRunning && ModeFor(saved) == Always ? InGameEvery : null;
        }
    }
}
