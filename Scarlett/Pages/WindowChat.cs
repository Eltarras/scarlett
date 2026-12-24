using Microsoft.UI.Dispatching;
using Scarlett.Services;
using Scarlett.Surfaces;
using System;

namespace Scarlett.Pages
{
    /// <summary>
    /// The conversation with one friend in Scarlett's window: full screen's own model (<see cref="ChatViewModel"/>) on the
    /// same feed, without a view. What ChatView does for a controller, WindowPage.Friends does for a mouse and a keyboard.
    /// </summary>
    internal sealed class WindowChat
    {
        /// <summary>Services say again every few seconds that a friend is typing, and nothing when they stop.</summary>
        private static readonly TimeSpan TypingLasts = TimeSpan.FromSeconds(11);

        private readonly ChatFeed _feed;
        private readonly DispatcherQueue _dispatcher;
        private DispatcherQueueTimer? _typingEnds;

        /// <param name="say">A message that didn't go, or isn't known to have, while another friend or page shows.</param>
        public WindowChat(ChatFeed feed, Person friend, IChatService service, DispatcherQueue dispatcher, Action<string> say)
        {
            _feed = feed;
            _dispatcher = dispatcher;
            Friend = friend;
            Account = service.Me;
            // No quick replies: they are for a controller. The box is all there is to press.
            Model = new ChatViewModel(friend, () => service.Me, [], continuation => feed.ReadAsync(friend, continuation, Account),
                text => feed.SendAsync(friend, text, Account), () => { }, () => { }, retry: () => feed.TryAgain(friend.Service),
                maxLength: service.Can.Send ? service.Can.MaxLength : ChatText.MaxLength, rewrites: service.Can.Rewrites, sentId: () => feed.LastSentId(friend), follow: true);
            Model.NewestRead += () => { if (Open) MarkSeen(); };
            Model.NotSent += () => { if (!Open) say(L10n.Format("ChatNotSentTo0", friend.Name)); };
            Model.NotListed += state =>
            {
                bool taken = state == ChatLineState.Unlisted;
                DebugLogger.Log($"[Chat] {friend.ServiceName}: the conversation doesn't list a message sent from here, shown as {(taken ? "not confirmed" : "not sent")}");
                if (taken && !Open) say(L10n.Format("ChatNotConfirmedTo0", friend.Name));
            };
        }

        public Person Friend { get; }
        /// <summary>The player's account on the service this conversation is with.</summary>
        public string? Account { get; }
        public ChatViewModel Model { get; }
        /// <summary>It is on screen: what comes in it is seen.</summary>
        public bool Open { get; private set; }
        /// <summary>It was asked for at least once.</summary>
        public bool Asked { get; private set; }

        /// <summary>The friend was picked: what was read before shows at once, and it is read again where there may be more.</summary>
        public void Show()
        {
            Open = true;
            _feed.OpenKey = Friend.Key;
            Model.SetStopped(_feed.StopOf(Friend.Service));
            if (_feed.Known(Friend.Key) is { } known) Model.Show(known);
            if (!Asked || _feed.IsStale(Friend) || Model.HasUnconfirmed) Ask();
            else MarkSeen();
        }

        /// <summary>Another friend, or another page. What was typed stays while this is kept.</summary>
        public void Leave()
        {
            Open = false;
            if (_feed.OpenKey == Friend.Key) _feed.OpenKey = null;
        }

        /// <summary>Nothing more is shown or timed for it.</summary>
        public void End()
        {
            Leave();
            if (_typingEnds == null) return;
            _typingEnds.Stop();
            _typingEnds.Tick -= OnTypingOver;
            _typingEnds = null;
        }

        /// <summary>The feed changed: the service may have refused, or be asked again.</summary>
        public void ShowStop()
        {
            var stop = _feed.StopOf(Friend.Service);
            if (stop == Model.Stopped) return;
            Model.SetStopped(stop);
            if (stop == ChatStop.None && Asked) Ask();
        }

        /// <summary>The service's inbox was read: the conversation is read again only for something new, or something sent that is still to be checked.</summary>
        public void InboxRead()
        {
            if (Model.Status == ChatStatus.Loading && Asked) return;
            if (_feed.Peek(Friend) != null && _feed.IsStale(Friend) || Model.HasUnconfirmed || Open && Model.Status == ChatStatus.Failed) Ask();
        }

        public void Arrived(ChatEvent e)
        {
            switch (e.Kind)
            {
                case ChatEventKind.Message when e.Message is { } message: Model.Take(message); break;
                case ChatEventKind.Deleted when e.MessageId is { } id: Model.Remove(id); break;
                case ChatEventKind.Typing:
                    if (_typingEnds == null)
                    {
                        _typingEnds = _dispatcher.CreateTimer();
                        _typingEnds.Interval = TypingLasts;
                        _typingEnds.IsRepeating = false;
                        _typingEnds.Tick += OnTypingOver;
                    }
                    _typingEnds.Stop();
                    _typingEnds.Start();
                    Model.SetTyping(true);
                    break;
            }
        }

        private void OnTypingOver(DispatcherQueueTimer timer, object args) => Model.SetTyping(false);

        private void Ask()
        {
            Asked = true;
            _ = Model.LoadAsync();
        }

        private void MarkSeen()
        {
            if (Model.Status == ChatStatus.Ready && !_feed.Covered) _feed.Saw(Friend, Model.Newest);
        }
    }
}
