using Microsoft.UI.Dispatching;
using Scarlett.Models;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.Storage;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Messages from friends, on every service that can be read here (<see cref="IChatService"/>). Each inbox is read every
    /// 30 s while Scarlett is in front, and not at all otherwise: behind a game, on the desktop, asleep or with the screen
    /// off nothing is asked (the page tells it with <see cref="SetInFront"/>, and the timer stops). Says when a friend sent
    /// something new and what is unread, for the Friends page and the tab's badge. Messages are kept in memory only; the
    /// one file here holds when each conversation was last opened (friend to time, no text). Shared by the pages the
    /// session builds; lives on the UI thread.
    /// </summary>
    internal sealed class ChatFeed
    {
        private static readonly string OpenedFile = Path.Combine(ApplicationData.Current.LocalFolder.Path, "chat-opened.json");

        /// <summary>Conversations whose newest page is kept to show at once when their friend is picked again.</summary>
        private const int MaxPages = 20;

        /// <summary>One service's inbox and how reading it goes.</summary>
        private sealed class Line
        {
            public required IChatService Service;
            public required ChatInbox Inbox;
            public string? Account;
            public DateTimeOffset LastRead = DateTimeOffset.MinValue;
            public int Failures;
            public bool Reading;
        }

        private readonly List<Line> _lines;
        private readonly DispatcherQueueTimer _timer;
        private readonly Dictionary<string, (ChatPage Page, DateTimeOffset? Newest)> _pages = new(StringComparer.Ordinal);
        /// <summary>By friend: which read the page kept is from (they can overlap, and a slow one mustn't replace a later one's).</summary>
        private readonly Dictionary<string, int> _pageRead = new(StringComparer.Ordinal);
        private int _reads;
        /// <summary>By friend: when the newest message the inbox knew of, as the page kept was asked for, was sent.</summary>
        private readonly Dictionary<string, DateTimeOffset?> _covered = new(StringComparer.Ordinal);
        private readonly object _saving = new();
        private volatile int _saves;
        private string? _open;
        private bool _inFront;

        public ChatFeed(DispatcherQueue dispatcher, IEnumerable<IChatService> services)
        {
            var opened = LoadOpened() ?? new Dictionary<string, long>(StringComparer.Ordinal);
            _lines = services.Select(s => new Line { Service = s, Inbox = new ChatInbox(opened) }).ToList();
            _timer = dispatcher.CreateTimer();
            _timer.Interval = MessagePopupRule.InFrontEvery;
            _timer.IsRepeating = true;
            _timer.Tick += (_, _) => Look(nudged: false);
        }

        /// <summary>What is unread, or a friend's last message, may have changed.</summary>
        public event Action? Changed;

        /// <summary>A friend sent something new since the last read (never for what was there at the start).</summary>
        public event Action<ChatConversation>? NewMessage;

        /// <summary>The inbox of this service was read: the conversation open on it reads itself again.</summary>
        public event Action<FriendService>? Read;

        /// <summary>
        /// The conversation open on the Friends page (a friend's key), or null. It doesn't count as unread while it is open;
        /// what arrived and couldn't be shown there does again once it is closed.
        /// </summary>
        public string? OpenKey
        {
            get => _open;
            set
            {
                if (_open == value) return;
                _open = value;
                Changed?.Invoke();
            }
        }

        /// <summary>Whether this is the key of a friend on the page's list. Messages from anyone else have no place in Scarlett, so they aren't counted or announced.</summary>
        public Func<string, bool> IsFriend { get; set; } = _ => true;

        /// <summary>How many friends' conversations are unread, for the tab's badge.</summary>
        public int UnreadCount
        {
            get
            {
                int count = 0;
                foreach (var line in _lines)
                    foreach (var key in line.Inbox.UnreadKeys)
                        if (key != _open && IsFriend(key)) count++;
                return count;
            }
        }

        public IChatService? For(FriendService service) => LineOf(service)?.Service;

        /// <summary>The last message with a friend, for their row; null when none is known.</summary>
        public ChatPeek? Peek(Person p) => LineOf(p.Service)?.Inbox is { } inbox && inbox.With(p.Key)?.Last is { } last
            ? new ChatPeek(last.Id, last.Text, last.At, p.Key != _open && inbox.IsUnread(p.Key)) : null;

        /// <summary>
        /// Scarlett came to the front or left it. In front the inboxes are read soon, then every 30 s; otherwise the timer
        /// stops, so nothing runs behind a game.
        /// </summary>
        public void SetInFront(bool inFront)
        {
            if (inFront == _inFront) return;
            _inFront = inFront;
            if (inFront)
            {
                _timer.Start();
                Look(nudged: true);
            }
            else _timer.Stop();
        }

        /// <summary>The Friends page opened: the inboxes are read soon rather than in up to 30 s.</summary>
        public void Nudge() => Look(nudged: true);

        /// <summary>Whether there is a sign-in is known now (<see cref="IChatService.SignInUnreadable"/>).</summary>
        public void SignInAnswered()
        {
            if (_inFront) Look(nudged: true);
        }

        /// <summary>The conversation as it was last read, to show at once; null when it hasn't been.</summary>
        public ChatPage? Known(string key) => _pages.TryGetValue(key, out var known) ? known.Page : null;

        /// <summary>The inbox lists a newer message than <see cref="Known"/> ends on, or the conversation was never read.</summary>
        public bool IsStale(Person p) => !_pages.TryGetValue(p.Key, out var known)
            || (Peek(p) is { } peek && peek.At > (known.Newest ?? DateTimeOffset.MinValue) && peek.At > (_covered.GetValueOrDefault(p.Key) ?? DateTimeOffset.MinValue));

        /// <summary>
        /// A page of the conversation with a friend; null when it couldn't be read. Never asked for behind a game either:
        /// a message sent just before one started is checked once Scarlett is back.
        /// </summary>
        public async Task<ChatPage?> ReadAsync(Person p, string? continuation)
        {
            if (!_inFront || LineOf(p.Service)?.Service is not { Can.Read: true } service) return null;
            var listed = Peek(p)?.At;
            int number = ++_reads;
            try
            {
                var page = await service.ConversationAsync(p.Id, continuation);
                if (page != null && continuation == null && number > _pageRead.GetValueOrDefault(p.Key))
                {
                    if (_pages.Count >= MaxPages && !_pages.ContainsKey(p.Key)) _pages.Remove(_pages.Keys.First());
                    _pages[p.Key] = (page, page.Messages.Count > 0 ? page.Messages[^1].At : null);
                    _covered[p.Key] = listed;
                    _pageRead[p.Key] = number;
                }
                return page;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Chat] {p.ServiceName} conversation read failed: {Describe(ex)}");
                return null;
            }
        }

        /// <summary>Sends a text message, on the player's press only. True when the service took it or may have: the conversation says then.</summary>
        public async Task<bool> SendAsync(Person p, string text) =>
            LineOf(p.Service)?.Service is { Can.Send: true } service && await service.SendAsync(p.Id, text) != ChatSend.Failed;

        /// <summary>The conversation open here was read and ends on <paramref name="last"/>: up to there it's seen.</summary>
        public void Saw(Person p, ChatMessage? last)
        {
            if (LineOf(p.Service) is not { } line) return;
            if (!line.Inbox.Saw(p.Key, last, _covered.GetValueOrDefault(p.Key))) return;
            SaveOpened();
            Changed?.Invoke();
        }

        private Line? LineOf(FriendService service)
        {
            foreach (var line in _lines) if (line.Service.Service == service) return line;
            return null;
        }

        private void Look(bool nudged)
        {
            if (SettingsStore.Data.HideFriends) return; // nowhere to read them
            bool asleep = Services.Sleep.SleepCoordinator.Active || OverlayService.ScreenOff;
            var now = DateTimeOffset.UtcNow;
            foreach (var line in _lines)
            {
                if (!line.Service.Can.Read) continue;
                if (line.Service.SignInUnreadable) continue; // what is known of the inbox stays; SignInAnswered looks again
                if (!line.Service.SignedIn)
                {
                    if (line.Inbox.Baselined || line.Account != null) Forget(line, null);
                    continue;
                }
                if (!line.Reading && MessagePopupRule.Due(_inFront, asleep, now - line.LastRead, line.Failures, nudged)) _ = ReadInboxAsync(line);
            }
        }

        /// <summary>Signed out, or another account: what was known of the inbox is the other account's.</summary>
        private void Forget(Line line, string? account)
        {
            line.Inbox.Reset();
            line.Account = account;
            string prefix = line.Service.Service.ToString().ToLowerInvariant() + ":";
            foreach (var key in _pages.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            {
                _pages.Remove(key);
                _covered.Remove(key);
            }
            Changed?.Invoke();
        }

        private async Task ReadInboxAsync(Line line)
        {
            line.Reading = true;
            line.LastRead = DateTimeOffset.UtcNow;
            string service = line.Service.Service.ToString();
            try
            {
                var conversations = await line.Service.InboxAsync();
                if (conversations == null)
                {
                    // Signed in, yet nothing to ask with (the sign-in couldn't be renewed, or no connection): as a failure,
                    // later each time, or it would be renewed over and over.
                    line.Failures++;
                    return;
                }
                if (line.Service.Me != line.Account) Forget(line, line.Service.Me);
                bool baseline = !line.Inbox.Baselined;
                var fresh = line.Inbox.Update(conversations, line.Account);
                if (baseline) DebugLogger.Log($"[Chat] {service} inbox read: {conversations.Count} conversations, {line.Inbox.UnreadCount} unread");
                else if (fresh.Count > 0) DebugLogger.Log($"[Chat] {service}: {fresh.Count} new message{(fresh.Count == 1 ? "" : "s")}");
                if (line.Failures > 0) DebugLogger.Log($"[Chat] {service} inbox readable again");
                line.Failures = 0;
                if (_inFront)
                    foreach (var c in fresh) if (IsFriend(c.Key)) NewMessage?.Invoke(c);
                Changed?.Invoke();
                if (_inFront) Read?.Invoke(line.Service.Service);
            }
            catch (Exception ex)
            {
                line.Failures++;
                if (line.Failures <= 3) DebugLogger.Log($"[Chat] {service} inbox read failed: {Describe(ex)}");
            }
            finally { line.Reading = false; }
        }

        /// <summary>What went wrong, for the log. Only the services' own exceptions say more than their type: those are written here without text or names.</summary>
        private static string Describe(Exception ex) => ex is System.Net.Http.HttpRequestException or InvalidDataException ? $"{ex.GetType().Name} {ex.Message}" : ex.GetType().Name;

        private static Dictionary<string, long>? LoadOpened()
        {
            try
            {
                if (File.Exists(OpenedFile))
                    return JsonSerializer.Deserialize(File.ReadAllText(OpenedFile), ScarlettJsonContext.Default.DictionaryStringInt64);
            }
            catch (Exception ex) { DebugLogger.Log($"[Chat] last-opened times unreadable: {ex.GetType().Name}"); }
            return null;
        }

        /// <summary>Written off the UI thread, the newest times last whichever write gets there first.</summary>
        private void SaveOpened()
        {
            // Every inbox keeps its times in the same dictionary.
            if (_lines.Count == 0) return;
            var times = new Dictionary<string, long>(_lines[0].Inbox.Opened);
            int number = _saves + 1; // only ever counted on the UI thread
            _saves = number;
            _ = Task.Run(() =>
            {
                lock (_saving)
                {
                    if (number != _saves) return; // a newer one is on its way
                    try { File.WriteAllText(OpenedFile, JsonSerializer.Serialize(times, ScarlettJsonContext.Default.DictionaryStringInt64)); }
                    catch (Exception ex) { DebugLogger.Log($"[Chat] last-opened times not saved: {ex.GetType().Name}"); }
                }
            });
        }
    }
}
