using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>How a line of the conversation stands: on the service, on its way there, or refused.</summary>
    internal enum ChatLineState { Sent, Sending, Failed }

    /// <summary>A line of the conversation as the screen shows it, oldest first.</summary>
    /// <param name="Mine">The player wrote it: shown on the right.</param>
    internal sealed record ChatLine(string Id, bool Mine, string? Text, bool HasOther, DateTimeOffset At, ChatLineState State);

    internal enum ChatRowKind { Reply, Type, Send, Open }

    /// <summary>A place on the reply row: a quick reply, the message box, or Send (only while the box has text). On a service Scarlett can't send on, the one place opens the service's own chat.</summary>
    internal sealed record ChatRowItem(ChatRowKind Kind, string Text);

    internal enum ChatStatus { Loading, Ready, Failed }

    /// <summary>
    /// A conversation with one friend: its messages, newest at the bottom, and a row of quick replies, the message box
    /// and Send. A message is only ever sent by an explicit press (a quick reply, Send, or Enter in the box); while it
    /// goes it shows as sending, and a refused one stays marked "Couldn't send", with its text back in the box for the
    /// player to send again. Nothing is retried by itself. Messages live in memory only. No XAML here.
    /// </summary>
    internal sealed class ChatViewModel : SurfaceModel
    {
        // Data feeds
        public const string FriendFeed = "chat.friend", LinesFeed = "chat.lines", RowFeed = "chat.row", FocusFeed = "chat.focus",
            DraftFeed = "chat.draft", StatusFeed = "chat.status", SendingFeed = "chat.sending", MoreFeed = "chat.more";

        // Actions
        public const string FocusPrevious = "chat.focus.previous", FocusNext = "chat.focus.next", FocusAt = "chat.focus.set",
            Press = "chat.press", Send = "chat.send", Type = "chat.type", SetDraft = "chat.draft.set", Older = "chat.older",
            Reload = "chat.reload", Close = "chat.close";

        /// <summary>A message sent from here stays shown this long while the service's answers don't list it yet.</summary>
        private static readonly TimeSpan LocalGrace = TimeSpan.FromMinutes(2);

        /// <summary>
        /// After the service says it took a message, the conversation is read again after these waits: the message only
        /// counts as sent once it's listed there. Xbox Live has answered 200 to sends it then never delivered.
        /// </summary>
        private static readonly TimeSpan[] ConfirmWaits = { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5) };

        /// <summary>How the confirming reads wait. The tests make it instant.</summary>
        internal static Func<TimeSpan, Task> Wait = Task.Delay;

        private readonly string _me;
        private readonly IReadOnlyList<string> _quickReplies;
        private readonly Func<string?, Task<ChatPage?>> _read;
        private readonly Func<string, Task<bool>> _send;
        private readonly Action _close, _beginTyping;
        private readonly Action? _openService;
        private readonly Func<DateTimeOffset> _now;

        /// <summary>From the service, oldest first, plus messages sent from here it doesn't list yet (ids "local:…").</summary>
        private List<ChatMessage> _received = new();
        private readonly List<(int Number, string Text, ChatLineState State)> _outgoing = new();
        private int _sent;
        private string? _continuation;
        private bool _loadingOlder;

        /// <param name="me">The player's id on the service: their messages go on the right.</param>
        /// <param name="quickReplies">"Want to play?", "Give me 5 min", … in the player's language.</param>
        /// <param name="read">A page of the conversation: the newest (null) or the one before a continuation. Null when it couldn't be read.</param>
        /// <param name="send">Sends a text message. True when the service took it.</param>
        /// <param name="close">Back to Friends.</param>
        /// <param name="beginTyping">Focuses the message box and brings up the keyboard.</param>
        /// <param name="openService">For a service Scarlett can only read: opens its own chat, to reply there. Nothing is sent from here then.</param>
        public ChatViewModel(Person friend, string me, IReadOnlyList<string> quickReplies, Func<string?, Task<ChatPage?>> read,
            Func<string, Task<bool>> send, Action close, Action beginTyping, Func<DateTimeOffset>? now = null, Action? openService = null)
        {
            Friend = friend;
            _me = me;
            _quickReplies = quickReplies;
            _read = read;
            _send = send;
            _close = close;
            _beginTyping = beginTyping;
            _now = now ?? (() => DateTimeOffset.UtcNow);
            _openService = openService;

            AddFeed(FriendFeed, () => Friend);
            AddFeed(LinesFeed, () => Lines);
            AddFeed(RowFeed, () => Row);
            AddFeed(FocusFeed, () => Focus);
            AddFeed(DraftFeed, () => Draft);
            AddFeed(StatusFeed, () => Status);
            AddFeed(SendingFeed, () => Sending);
            AddFeed(MoreFeed, () => HasOlder);

            AddAction(FocusPrevious, _ => Focus > 0 && SetFocus(Focus - 1));
            AddAction(FocusNext, _ => Focus < Row.Count - 1 && SetFocus(Focus + 1));
            AddAction(FocusAt, arg => arg is int i && SetFocus(i));
            AddAction(Press, _ => PressFocused());
            AddAction(Send, _ => SendText(Draft, fromDraft: true));
            AddAction(Type, _ => { if (_openService != null) return OpenService(); _beginTyping(); return true; });
            AddAction(SetDraft, arg => SetDraftText(arg as string));
            AddAction(Older, _ => { if (!CanLoadOlder) return false; LastOlder = LoadOlderAsync(); return true; });
            AddAction(Reload, _ => { LastRead = RefreshAsync(); return true; });
            AddAction(Close, _ => { _close(); return true; });
        }

        public Person Friend { get; }

        /// <summary>Called after anything the screen shows has changed (also after an answer arrives).</summary>
        public event Action? Changed;

        public ChatStatus Status { get; private set; } = ChatStatus.Loading;

        /// <summary>What's in the message box.</summary>
        public string Draft { get; private set; } = "";

        /// <summary>A message is on its way: the next waits for it, so they arrive in order.</summary>
        public bool Sending => _outgoing.Any(o => o.State == ChatLineState.Sending);

        /// <summary>The service has older messages before the first one shown.</summary>
        public bool HasOlder => _continuation != null;

        public bool CanLoadOlder => _continuation != null && !_loadingOlder && Status == ChatStatus.Ready;

        /// <summary>The place on <see cref="Row"/> the cursor is on.</summary>
        public int Focus { get; private set; }

        /// <summary>The last read, send and older page started (for the tests, which wait for them).</summary>
        public Task LastRead { get; private set; } = Task.CompletedTask;
        public Task LastSend { get; private set; } = Task.CompletedTask;

        /// <summary>The service said it took a message, but the conversation never listed it (for the log).</summary>
        public event Action? NotDelivered;
        public Task LastOlder { get; private set; } = Task.CompletedTask;

        public IReadOnlyList<ChatRowItem> Row
        {
            get
            {
                if (_openService != null) return new[] { new ChatRowItem(ChatRowKind.Open, "") };
                var row = _quickReplies.Select(r => new ChatRowItem(ChatRowKind.Reply, r)).ToList();
                row.Add(new ChatRowItem(ChatRowKind.Type, Draft));
                if (Draft.Length > 0) row.Add(new ChatRowItem(ChatRowKind.Send, Draft));
                return row;
            }
        }

        public int TypeIndex => _openService != null ? 0 : _quickReplies.Count;

        public IReadOnlyList<ChatLine> Lines
        {
            get
            {
                var lines = _received.Select(m => new ChatLine(m.Id, m.SenderId == _me, m.Text, m.HasOther, m.At, ChatLineState.Sent)).ToList();
                foreach (var o in _outgoing)
                    lines.Add(new ChatLine("out:" + o.Number, true, o.Text, false, _now(), o.State));
                return lines;
            }
        }

        /// <summary>The newest message from the service (not one only sent from here): what the conversation ends on.</summary>
        public ChatMessage? Newest => _received.LastOrDefault(m => !IsLocal(m));

        /// <summary>Shows a page read earlier while <see cref="LoadAsync"/> asks again.</summary>
        public void Show(ChatPage page)
        {
            if (Status == ChatStatus.Ready) return;
            Merge(page.Messages, newest: true);
            _continuation = page.Continuation;
            Status = ChatStatus.Ready;
            Changed?.Invoke();
        }

        /// <summary>The first read: the newest page.</summary>
        public Task LoadAsync() => LastRead = RefreshAsync();

        /// <summary>
        /// Reads the newest page again (the conversation is open while the inbox is polled). Older pages already shown
        /// stay; within the newest page's time the service's answer wins, so a message deleted meanwhile goes.
        /// </summary>
        public async Task RefreshAsync()
        {
            ChatPage? page;
            try { page = await _read(null); }
            catch { page = null; }
            if (page == null)
            {
                if (Status == ChatStatus.Loading) Status = ChatStatus.Failed;
                Changed?.Invoke();
                return;
            }
            bool first = Status != ChatStatus.Ready;
            Merge(page.Messages, newest: true);
            if (first) _continuation = page.Continuation;
            Status = ChatStatus.Ready;
            Changed?.Invoke();
        }

        private async Task LoadOlderAsync()
        {
            _loadingOlder = true;
            string? asked = _continuation;
            ChatPage? page;
            try { page = await _read(asked); }
            catch { page = null; }
            _loadingOlder = false;
            if (page != null)
            {
                Merge(page.Messages, newest: false);
                // The same token again would ask for the same page forever.
                _continuation = page.Continuation != asked ? page.Continuation : null;
            }
            Changed?.Invoke();
        }

        private void Merge(IReadOnlyList<ChatMessage> page, bool newest)
        {
            var now = _now();
            var ids = new HashSet<string>(page.Select(m => m.Id), StringComparer.Ordinal);
            var kept = new List<ChatMessage>();
            DateTimeOffset? from = newest && page.Count > 0 ? page.Min(m => m.At) : null;
            foreach (var m in _received)
            {
                if (ids.Contains(m.Id)) continue;
                if (IsLocal(m))
                {
                    // Sent from here: gone once the service lists it (the player's, the same text), or after a while.
                    bool listed = page.Any(p => p.SenderId == _me && p.Text == m.Text && p.At >= m.At - LocalGrace);
                    if (!listed && now - m.At < LocalGrace) kept.Add(m);
                    continue;
                }
                // The newest page covers its own time: what it no longer lists there was deleted.
                if (from is DateTimeOffset start && m.At >= start) continue;
                kept.Add(m);
            }
            var added = new HashSet<string>(StringComparer.Ordinal);
            kept.AddRange(page.Where(m => added.Add(m.Id)));
            _received = kept.OrderBy(m => m.At).ToList();
        }

        private static bool IsLocal(ChatMessage m) => m.Id.StartsWith("local:", StringComparison.Ordinal);

        private bool PressFocused()
        {
            var row = Row;
            if (Focus >= row.Count) return false;
            var item = row[Focus];
            switch (item.Kind)
            {
                case ChatRowKind.Reply: return SendText(item.Text, fromDraft: false);
                case ChatRowKind.Send: return SendText(Draft, fromDraft: true);
                case ChatRowKind.Open: return OpenService();
                default: _beginTyping(); return true;
            }
        }

        private bool OpenService()
        {
            _openService!();
            return true;
        }

        /// <summary>Sends now, on the player's press. Empty text, or another message still on its way: nothing happens.</summary>
        private bool SendText(string? raw, bool fromDraft)
        {
            string text = ChatText.Clean(raw);
            if (text.Length == 0 || Sending || _openService != null) return false;
            // Sending a refused message again: the new attempt replaces it.
            int failed = _outgoing.FindIndex(o => o.State == ChatLineState.Failed && o.Text == text);
            if (failed >= 0) _outgoing.RemoveAt(failed);
            int number = ++_sent;
            _outgoing.Add((number, text, ChatLineState.Sending));
            if (fromDraft) Draft = "";
            ClampFocus();
            Changed?.Invoke();
            LastSend = SendAsync(number, text);
            return true;
        }

        private async Task SendAsync(int number, string text)
        {
            bool ok;
            try { ok = await _send(text); }
            catch { ok = false; }
            int index = _outgoing.FindIndex(o => o.Number == number);
            if (index < 0) return;
            if (ok)
            {
                // Still shown as sending until the conversation lists it: only then has it really gone.
                var sentAt = _now();
                foreach (var wait in ConfirmWaits)
                {
                    await Wait(wait);
                    await (LastRead = RefreshAsync());
                    if (_received.Any(m => !IsLocal(m) && m.SenderId == _me && m.Text == text && m.At >= sentAt - LocalGrace))
                    {
                        _outgoing.RemoveAll(o => o.Number == number);
                        Changed?.Invoke();
                        return;
                    }
                }
                NotDelivered?.Invoke();
                index = _outgoing.FindIndex(o => o.Number == number);
                if (index < 0) return;
            }
            _outgoing[index] = (number, text, ChatLineState.Failed);
            // Back in the box, with the cursor on Send: one press tries again.
            if (Draft.Length == 0) Draft = text;
            if (Draft == text) Focus = Row.Count - 1;
            Changed?.Invoke();
        }

        private bool SetDraftText(string? text)
        {
            text ??= "";
            if (text.Length > ChatText.MaxLength) text = text[..ChatText.MaxLength];
            if (text == Draft) return false;
            Draft = text;
            ClampFocus();
            return true;
        }

        private bool SetFocus(int index)
        {
            if (index < 0 || index >= Row.Count || index == Focus) return false;
            Focus = index;
            return true;
        }

        private void ClampFocus() => Focus = Math.Clamp(Focus, 0, Row.Count - 1);
    }
}
