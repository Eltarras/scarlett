using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Scarlett.HostApi;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using VirtualKey = Windows.System.VirtualKey;

namespace Scarlett.Pages
{
    /// <summary>A line of the window's friends: a friend, or the heading over a group of them.</summary>
    public sealed class WindowFriend : INotifyPropertyChanged
    {
        /// <summary>A friend's key, or "#" and the group's name for a heading.</summary>
        public required string Key { get; init; }
        /// <summary>What the line is drawn from once and for all; another one, another line.</summary>
        internal string Id { get; init; } = "";
        public string Name { get; private set; } = "";
        /// <summary>The new message, or what they are doing.</summary>
        public string Line { get; private set; } = "";
        /// <summary>When the new message came, or the service they are on.</summary>
        public string End { get; private set; } = "";
        public bool New { get; private set; }
        internal Person? Person { get; private set; }

        public bool IsHeading => Person == null;
        public Visibility HeadingShown => IsHeading ? Visibility.Visible : Visibility.Collapsed;
        public Visibility LineShown => IsHeading ? Visibility.Collapsed : Visibility.Visible;
        public Visibility NewShown => New ? Visibility.Visible : Visibility.Collapsed;
        public event PropertyChangedEventHandler? PropertyChanged;

        internal static WindowFriend Heading(string key, string name) => new() { Key = "#" + key, Id = "#" + key, Name = name };

        internal static WindowFriend Of(Person p, ChatPeek? peek) => new()
        {
            Key = p.Key, Id = $"{p.Key}|{p.Name}|{p.Avatar}|{p.Online}", Name = p.Name, Person = p, New = peek is { Unread: true },
            Line = FriendsWords.Row(p, peek), End = peek is { Unread: true } ? ChatView.When(peek.At) : p.ServiceName,
        };

        internal void Take(WindowFriend now)
        {
            Person = now.Person;
            if (Name == now.Name && Line == now.Line && End == now.End && New == now.New) return;
            (Name, Line, End, New) = (now.Name, now.Line, now.End, now.New);
            PropertyChanged?.Invoke(this, new(null));
        }

        /// <summary>What a screen reader calls the line.</summary>
        public override string ToString() => IsHeading ? Name : $"{Name}, {Line}, {End}";
    }

    // The window's Friends, in place of the games: everyone from every service on the left, and the picked friend with the
    // messages between you on the right. The same friends, groups, messages and rules as full screen's page, on the same
    // feeds. Messages are read only while this window is in front, and a new one is told in the window alone.
    public sealed partial class WindowPage
    {
        private const double WideFriend = 520;
        private static readonly TimeSpan FriendRests = TimeSpan.FromMilliseconds(150);

        /// <summary>What was typed and not sent, by account and friend: in memory only, there again when the window is.</summary>
        private static readonly Dictionary<string, string> _drafts = new(StringComparer.Ordinal);

        private readonly ObservableCollection<WindowFriend> _friends = new();
        /// <summary>Conversations put aside with something in them that would be lost.</summary>
        private readonly Dictionary<string, WindowChat> _keptChats = new(StringComparer.Ordinal);
        private FriendsViewModel? _friendsModel;
        private WindowChat? _chat;
        private string? _friendKey, _friendFace, _chatShown, _chatFirst, _offerShown;
        private bool _friendsShown, _fillingFriends, _olderAsked, _writeNext;
        /// <summary>Where the messages go once laid out: to the end, or as far from it as before.</summary>
        private (bool ToEnd, double FromBottom)? _chatScroll;
        private DispatcherQueueTimer? _friendSoon, _friendsClock;
        private IDisposable? _friendSettings;

        private FriendsFeed FriendsFeed => _session.FriendsFeed;
        private ChatFeed ChatFeed => _session.ChatFeed;
        private bool OnFriends => _section == WindowSections.Friends;

        private void StartFriends()
        {
            FriendsFeed.Changed += FriendsChanged;
            ChatFeed.Changed += FriendsChanged;
            ChatFeed.Read += OnInboxRead;
            ChatFeed.Arrived += OnChatArrived;
            ChatFeed.NewMessage += OnFriendMessage;
            // What is open over full screen's page doesn't cover this one.
            ChatFeed.SetCovered(false);
            // Queued: full screen's page tells the feed first, and the feed drops what it knew.
            _friendSettings = HostEvents.Bus.Subscribe<SettingChanged>(changed =>
            {
                if (changed.Setting is nameof(ScarlettSettingsData.HideFriends)) LibraryChanged();
                else if (changed.Setting is nameof(ScarlettSettingsData.SteamChatAccount) or nameof(ScarlettSettingsData.EpicChatAccount)
                    or nameof(ScarlettSettingsData.XboxChatOff) or nameof(ScarlettSettingsData.UpdateChannel)) DispatcherQueue.TryEnqueue(ChatTurned);
            });
            _friendSoon = DispatcherQueue.CreateTimer();
            _friendSoon.Interval = FriendRests;
            _friendSoon.IsRepeating = false;
            _friendSoon.Tick += OnFriendRests;
            _friendsClock = DispatcherQueue.CreateTimer();
            _friendsClock.Interval = TimeSpan.FromSeconds(30);
            _friendsClock.Tick += OnFriendsClock;
            ChatLines.SizeChanged += OnChatLaidOut;
            ChatScroll.SizeChanged += OnChatRoom;
            ChatScroll.AddHandler(PointerWheelChangedEvent, new PointerEventHandler(OnChatWheel), true);
            FriendsList.ItemsSource = _friends;
            FriendProfile.Content = L10n.Get("Profile");
            FriendsMore.Content = L10n.Get("FriendsMore");
            ChatSendButton.Content = L10n.Get("ChatSend");
            ChatAgain.Content = L10n.Get("TryAgain");
            ChatTurnOn.Content = L10n.Get("TurnOn");
            ChatOlder.Content = L10n.Get("WindowOlderMessages");
        }

        private void StopFriends()
        {
            FriendsFeed.Changed -= FriendsChanged;
            ChatFeed.Changed -= FriendsChanged;
            ChatFeed.Read -= OnInboxRead;
            ChatFeed.Arrived -= OnChatArrived;
            ChatFeed.NewMessage -= OnFriendMessage;
            _friendSettings?.Dispose();
            if (_friendSoon != null) { _friendSoon.Stop(); _friendSoon.Tick -= OnFriendRests; _friendSoon = null; }
            if (_friendsClock != null) { _friendsClock.Stop(); _friendsClock.Tick -= OnFriendsClock; _friendsClock = null; }
            PutChatAside();
            foreach (var chat in _keptChats.Values)
            {
                chat.End();
                KeepDraft(chat);
            }
            _keptChats.Clear();
            FriendsList.ItemsSource = null;
            ChatFeed.SetShowing(false);
            ChatFeed.SetInFront(false);
        }

        /// <summary>The window came to the front or left it: only while it is there are friends and their messages asked for.</summary>
        internal void SetInFront(bool inFront)
        {
            if (_closed) return;
            ChatFeed.SetInFront(inFront);
            if (inFront)
            {
                OnFriendsClock(null, null);
                _friendsClock?.Start();
            }
            else _friendsClock?.Stop();
        }

        /// <summary>The feed keeps its own pace (every two minutes at most); the times on the page go on in between.</summary>
        private void OnFriendsClock(DispatcherQueueTimer? timer, object? args)
        {
            if (_closed || SettingsStore.Data.HideFriends) return;
            _ = FriendsFeed.RefreshAsync();
            if (_friendsShown) FillFriends();
        }

        // ── Showing it ──────────────────────────────────────────────────

        /// <summary>The number beside Friends: how many have sent something new; none, no number.</summary>
        private string NewMessages() => ChatFeed.UnreadCount is > 0 and var unread ? unread.ToString() : "";

        /// <summary>Friends or messages changed, on this page's thread.</summary>
        private void FriendsChanged()
        {
            if (_closed) return;
            if (_sections.FirstOrDefault(s => s.Id == WindowSections.Friends) is { } section) section.Count = NewMessages();
            if (!_friendsShown || _fillingFriends) return;
            _chat?.ShowStop();
            FillFriends();
        }

        /// <summary>Shows the friends when their section is picked, and the games again when another is. True for the friends.</summary>
        private bool ShowFriends()
        {
            if (!OnFriends)
            {
                if (!_friendsShown) return false;
                _friendsShown = false;
                SearchFor(null);
                FriendsPage.Visibility = FriendFilters.Visibility = FriendsNobodyPage.Visibility = Visibility.Collapsed;
                NoticePlace.VerticalAlignment = VerticalAlignment.Bottom;
                HeadingInfo.Text = "";
                PickFriend(null);
                if (_friendsModel != null) _friendsModel.Held = null;
                ChatFeed.SetShowing(false);
                ListButton.Visibility = CoversButton.Visibility = Visibility.Visible;
                ShowCovers(SettingsStore.Data.WindowCovers);
                return false;
            }
            _lastSection = _section;
            if (!_friendsShown)
            {
                _friendsShown = true;
                GamesList.Visibility = GamesCovers.Visibility = Columns.Visibility = Stores.Visibility =
                    ListButton.Visibility = CoversButton.Visibility = Visibility.Collapsed;
                // Not over the box a message is written in.
                NoticePlace.VerticalAlignment = VerticalAlignment.Top;
                Heading.Text = L10n.Get("Friends");
                SearchFor(_section);
                ShowDetails();
                if (!FriendsFeed.Loaded) FriendsFeed.RefreshSoon();
                _ = FriendsFeed.RefreshAsync();
                ChatFeed.SetShowing(true);
                ChatFeed.Nudge();
                ShowFriend();
            }
            FillFriends();
            return true;
        }

        private void FillFriends()
        {
            var model = _friendsModel ??= new FriendsViewModel(() => FriendsFeed.People, _ => { }, _ => { }, ChatFeed.Peek, signedOut: () => FriendsFeed.CanSignIn);
            model.Refresh();
            string search = SearchBox.Text.Trim();
            bool Found(Person p) => search.Length == 0 || p.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                || p.ShownGame?.Contains(search, StringComparison.CurrentCultureIgnoreCase) == true;

            var lines = new List<WindowFriend>();
            foreach (var (section, everyone) in model.Sections)
            {
                var people = everyone.Where(Found).ToList();
                if (people.Count == 0) continue;
                lines.Add(WindowFriend.Heading(section.ToString(), $"{FriendsWords.Title(section)} · {people.Count}"));
                lines.AddRange(people.Select(p => WindowFriend.Of(p, model.Peek(p))));
            }
            if (lines.Count > 0 && model.Filter == null && search.Length == 0)
                foreach (var service in FriendsStatus.With(FriendsFeed.States, FriendServiceState.Empty))
                    lines.Add(WindowFriend.Heading("none:" + service, L10n.Format("FriendsNoneOn", service)));

            _fillingFriends = true;
            try
            {
                ListSync.Match(_friends, lines, line => line.Id, (shown, now) => shown.Take(now));
                FriendsList.SelectedItem = _friends.FirstOrDefault(f => f.Key == _friendKey);
            }
            finally { _fillingFriends = false; }

            ShowFriendFilters(model);
            HeadingInfo.Text = FriendsWords.Counts(model.Playing.Count, model.Online.Count);
            bool nobody = model.List.Count == 0;
            FriendsPage.Visibility = nobody ? Visibility.Collapsed : Visibility.Visible;
            FriendsNobodyPage.Visibility = nobody ? Visibility.Visible : Visibility.Collapsed;
            Nothing.Visibility = Visibility.Collapsed;
            FriendsNone.Text = lines.Count == 0 && !nobody ? L10n.Format("NothingFoundFor0", search) : "";
            // Empty it would still lie over the list and take the clicks.
            FriendsNone.Visibility = FriendsNone.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (nobody) ShowNobody(FriendsWords.Nobody(FriendsFeed, model.SignInTo));

            var notice = FriendsWords.Notice(FriendsFeed.States);
            FriendsNotice.Visibility = notice.Title.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            FriendsNoticeText.Text = notice.Title;
            FriendsNoticeButton.Content = notice.Button;
            FriendsMore.Visibility = FriendsFeed.SignedOut.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ToolTipService.SetToolTip(FriendsMore, L10n.Format("FriendsNotSignedIn", string.Join(", ", FriendsFeed.SignedOut)));

            // Gone from the list (removed, signed out, or the services were just asked again): nobody is picked any more.
            if (_friendKey != null && FriendsFeed.Loaded && PickedFriend() == null) PickFriend(null);
            else ShowFriend();
        }

        private void ShowNobody(FriendsNobody said)
        {
            FriendsNobodyTitle.Text = said.Title ?? "";
            FriendsNobodyTitle.Visibility = said.Title != null ? Visibility.Visible : Visibility.Collapsed;
            FriendsNobodyText.Text = said.Text;
            FriendsNobodyButton.Content = said.Button;
            FriendsNobodyButton.Visibility = said.Button != null ? Visibility.Visible : Visibility.Collapsed;
            FriendsNobodyButton.Tag = said.Accounts;
        }

        /// <summary>"All", and each service with friends, or to sign in to.</summary>
        private void ShowFriendFilters(FriendsViewModel model)
        {
            var options = model.FilterOptions();
            string names = string.Join('\n', options.Select(o => $"{o.Filter}\t{o.Count}"));
            FriendFilters.Visibility = options.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (names != FriendFilters.Tag as string)
            {
                FriendFilters.Tag = names;
                FriendFilters.Children.Clear();
                foreach (var (filter, count) in options)
                {
                    bool signIn = filter != null && count == 0;
                    var button = new ToggleButton
                    {
                        Content = signIn ? L10n.Format("FriendsSignInChip", filter!) : filter is FriendService service ? $"{service} {count}" : L10n.Format("All0", count),
                        Tag = (Service: filter, SignIn: signIn), FontSize = TypeRamp.Caption, Padding = new Thickness(12, 4, 12, 5),
                    };
                    button.Click += OnFriendFilter;
                    FriendFilters.Children.Add(button);
                }
            }
            foreach (var button in FriendFilters.Children.OfType<ToggleButton>())
                button.IsChecked = button.Tag is ValueTuple<FriendService?, bool> of && of.Item1 == model.Filter;
        }

        private void OnFriendFilter(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is not ValueTuple<FriendService?, bool> picked || _friendsModel is not { } model) return;
            if (picked.Item2) OpenAccounts(picked.Item1);
            else model.Run(FriendsViewModel.FilterSet, picked.Item1);
            FillFriends();
            if (_friends.Count > 0 && !picked.Item2) FriendsList.ScrollIntoView(_friends[0]);
        }

        private static void OpenAccounts(FriendService? service) => WindowMode.OpenSettings?.Invoke(ShellPage.AccountsPlace(service));

        private void AskFriendsAgain()
        {
            FriendsFeed.RefreshSoon();
            _ = FriendsFeed.RefreshAsync();
        }

        private void OnFriendsNobody(object sender, RoutedEventArgs e)
        {
            if (FriendsNobodyButton.Tag is not true) AskFriendsAgain();
            else OpenAccounts(_friendsModel?.SignInTo ?? OneToSignIn());
        }

        private void OnFriendsNotice(object sender, RoutedEventArgs e)
        {
            if (FriendsStatus.Notice(FriendsFeed.States) is (FriendServiceState.SignInLost, var services)) OpenAccounts(services[0]);
            else AskFriendsAgain();
        }

        private void OnFriendsMore(object sender, RoutedEventArgs e) => OpenAccounts(OneToSignIn());

        private FriendService? OneToSignIn() => FriendsFeed.CanSignIn is [var only] ? only : null;

        // ── The list ────────────────────────────────────────────────────

        /// <summary>Their picture, and headings that can't be picked. Lines are used again for others, so everything both ways.</summary>
        private void OnFriendRow(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            var face = (args.ItemContainer.ContentTemplateRoot as FrameworkElement)?.FindName("Face") as Border;
            if (args.InRecycleQueue) { if (face != null) face.Child = null; return; }
            if (args.Item is not WindowFriend friend) return;
            args.ItemContainer.IsEnabled = !friend.IsHeading;
            if (face != null) face.Child = friend.Person is { } p ? FriendsSurface.Avatar(p, 34) : null;
        }

        private void OnFriend(object sender, SelectionChangedEventArgs e)
        {
            if (_fillingFriends || FriendsList.SelectedItem is not WindowFriend { Person: { } person }) return;
            PickFriend(person.Key);
        }

        private Person? PickedFriend() => _friendKey == null ? null : FriendsFeed.People.FirstOrDefault(p => p.Key == _friendKey);

        private void PickFriend(string? key)
        {
            if (key == _friendKey) return;
            _friendKey = key; // first: letting go of the conversation fills the list again
            PutChatAside();
            ShowFriend();
            // The messages once the pick rests: going down the list with the arrow keys neither reads nor marks them all.
            _friendSoon?.Stop();
            if (key != null) _friendSoon?.Start();
        }

        /// <summary>To a friend from elsewhere in the window (the note about their message).</summary>
        private void GoToFriend(string key)
        {
            if (_closed || _sections.FirstOrDefault(s => s.Id == WindowSections.Friends) is not { } section) return;
            Sections.SelectedItem = section;
            if (_friendsModel is { } model && model.Filter != null && model.Run(FriendsViewModel.FilterSet, null)) FillFriends();
            if (_friends.FirstOrDefault(f => f.Key == key) is not { } line) return;
            FriendsList.SelectedItem = line;
            FriendsList.ScrollIntoView(line);
        }

        /// <summary>The first of those listed, for the keys that go from the search box to the list.</summary>
        private WindowFriend? FirstFriend() => _friends.FirstOrDefault(f => !f.IsHeading);

        /// <summary>Enter on a friend: to the box their message is written in.</summary>
        private void OnFriendKey(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter || e.KeyStatus.WasKeyDown || e.KeyStatus.IsMenuKeyDown || _friendKey == null) return;
            e.Handled = true;
            OpenChat();
            if (ChatWrite.Visibility == Visibility.Visible) ChatBox.Focus(FocusState.Keyboard);
        }

        private void OnFriendContext(UIElement sender, ContextRequestedEventArgs e)
        {
            var line = (e.OriginalSource as FrameworkElement)?.DataContext as WindowFriend
                ?? (e.OriginalSource as ContentControl)?.Content as WindowFriend ?? FriendsList.SelectedItem as WindowFriend;
            if (line?.Person is not { } person) return;
            e.Handled = true;
            FriendsList.SelectedItem = line;
            var menu = new MenuFlyout { XamlRoot = XamlRoot };
            void Add(string text, Action run)
            {
                var item = new MenuFlyoutItem { Text = text };
                item.Click += (_, _) => run();
                menu.Items.Add(item);
            }
            if (GameLabel(person) is { } label) Add($"{label}: {person.ShownGame}", () => OpenGameOf(person));
            Add(L10n.Get("Profile"), () => OpenProfile(person));
            if (e.TryGetPosition(sender, out var at)) menu.ShowAt(sender, new FlyoutShowOptions { Position = at });
            else menu.ShowAt(FriendsList.ContainerFromItem(line) as FrameworkElement ?? FriendsList);
        }

        // ── The picked friend ───────────────────────────────────────────

        private void ShowFriend()
        {
            var person = PickedFriend();
            FriendHead.Visibility = person != null ? Visibility.Visible : Visibility.Collapsed;
            if (person == null)
            {
                _friendFace = null;
                FriendFace.Child = null;
                ShowMessages();
                return;
            }
            string face = $"{person.Key}|{person.Name}|{person.Avatar}|{person.Online}";
            if (face != _friendFace)
            {
                _friendFace = face;
                FriendFace.Child = FriendsSurface.Avatar(person, 44);
                FriendName.Text = person.Name;
            }
            FriendDoing.Text = FriendsWords.Doing(person) + " · " + person.ServiceName;
            FriendDoing.Foreground = Palette.Paint(person.Online ? Palette.Accent : Palette.TextSecondary);
            string? game = GameLabel(person);
            FriendGame.Content = game;
            FriendGame.Visibility = game != null ? Visibility.Visible : Visibility.Collapsed;
            if (game != null) ToolTipService.SetToolTip(FriendGame, person.ShownGame);
            ShowMessages();
        }

        /// <summary>"Play" (or Resume, or Return to game) for their game where it is installed here; its page otherwise. Null without a game.</summary>
        private string? GameLabel(Person person) => person.ShownGame is not string game ? null
            : _session.LibraryFeed.EntryForTitle(game) is { Installed: true, Primary: { } mine } ? L10n.Get(HomeFeed.RunState(mine) switch
            {
                GameRunState.Running => "ReturnToGame", GameRunState.Suspended => "Resume", _ => mine.IsApp ? "Open" : "Play",
            }) : L10n.Get("GamePage");

        private void OpenGameOf(Person person)
        {
            if (person.ShownGame is not string game) return;
            if (_session.LibraryFeed.EntryForTitle(game) is { Installed: true, Primary: { } mine }) _launch?.Play(mine);
            else _openThere(shell => ((IShellHost)shell).OpenTitle(game));
        }

        private async void OpenProfile(Person person)
        {
            try { await Windows.System.Launcher.LaunchUriAsync(new Uri(person.ProfileUrl)); }
            catch (Exception ex) { DebugLogger.Log($"[Window] a friend's profile didn't open: {ex.GetType().Name}"); }
        }

        private void OnFriendGame(object sender, RoutedEventArgs e) { if (PickedFriend() is { } person) OpenGameOf(person); }
        private void OnFriendProfile(object sender, RoutedEventArgs e) { if (PickedFriend() is { } person) OpenProfile(person); }

        /// <summary>The friend's buttons beside their name where there is room, under it where there isn't.</summary>
        private void OnFriendRoom(object sender, SizeChangedEventArgs e)
        {
            bool wide = e.NewSize.Width >= WideFriend;
            Grid.SetRow(FriendButtons, wide ? 0 : 1);
            Grid.SetColumn(FriendButtons, wide ? 2 : 0);
            Grid.SetColumnSpan(FriendButtons, wide ? 1 : 3);
            FriendButtons.Margin = new Thickness(0, wide ? 0 : 10, 0, 0);
        }

        // ── The messages ────────────────────────────────────────────────

        private void OnFriendRests(DispatcherQueueTimer timer, object args) => OpenChat();

        /// <summary>The picked friend's conversation, as it was left if it was put aside. Nothing where their service has none here.</summary>
        private void OpenChat()
        {
            _friendSoon?.Stop();
            if (_closed || !_friendsShown || _chat != null || PickedFriend() is not { } person) return;
            if (ChatFeed.For(person.Service) is not { Can.Read: true } service) { ShowMessages(); return; }
            // Read now, so no longer new: they stay where the list has them until the page is left.
            if (ChatFeed.Peek(person)?.Unread == true && _friendsModel is { } model) model.Held = person.Key;
            if (!_keptChats.Remove(person.Key, out var chat) || chat.Account != service.Me)
            {
                chat?.End();
                chat = new WindowChat(ChatFeed, person, service, DispatcherQueue, SayAboutMessage);
                chat.Model.Changed += ShowMessages;
                if (_drafts.Remove(DraftOf(chat), out var typed)) chat.Model.Run(ChatViewModel.SetDraft, typed);
            }
            _chat = chat;
            ChatBox.MaxLength = service.Can.MaxLength;
            ChatBox.PlaceholderText = L10n.Format("ChatMessage0", person.Name);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ChatBox, ChatBox.PlaceholderText);
            chat.Show();
            ShowMessages();
        }

        /// <summary>Another friend, or another page: the conversation is let go, unless something in it would be lost.</summary>
        private void PutChatAside()
        {
            if (_chat is not { } chat) return;
            _chat = null;
            if (chat.Model.HasUnsent)
            {
                chat.Leave();
                _keptChats[chat.Friend.Key] = chat;
            }
            else chat.End();
        }

        private static string DraftOf(WindowChat chat) => chat.Account + "|" + chat.Friend.Key;

        private static void KeepDraft(WindowChat chat)
        {
            if (chat.Model.Draft.Length > 0) _drafts[DraftOf(chat)] = chat.Model.Draft;
        }

        /// <summary>A message that didn't go must not go unnoticed: in full screen's own notice, once that has the screen again.</summary>
        private void SayAboutMessage(string text)
        {
            if (_closed) _session.ShowToast?.Invoke(text, NoticeKind.Error);
            else Say(text, NoticeKind.Error);
        }

        /// <summary>A service's chat was turned on or off, here or in Settings: its conversations are read, or go.</summary>
        private void ChatTurned()
        {
            if (_closed) return;
            PutChatAside();
            _offerShown = null;
            FriendsChanged();
            if (_friendsShown) OpenChat();
        }

        private void OnInboxRead(FriendService service)
        {
            if (_closed) return;
            if (_chat is { } chat && chat.Friend.Service == service) chat.InboxRead();
            foreach (var kept in _keptChats.Values.Where(k => k.Friend.Service == service && k.Model.HasUnconfirmed).ToList()) kept.InboxRead();
        }

        private void OnChatArrived(string key, ChatEvent e)
        {
            if (_closed) return;
            if (_chat?.Friend.Key == key) _chat.Arrived(e);
            else if (_keptChats.TryGetValue(key, out var kept)) kept.Arrived(e);
        }

        /// <summary>"Marlowe: Want to play?" in the window, on any page but this one, where the friend moves to New messages in view.</summary>
        private void OnFriendMessage(ChatConversation conversation)
        {
            if (_closed || _friendsShown || !MessagePopupRule.Announces(SettingsStore.Data.MessagePopups, scarlettInFront: true, conversationOpen: false)) return;
            string key = conversation.Key, text = conversation.Last?.Text is { Length: > 0 } said ? ChatText.Preview(said) : L10n.Get("ChatNewMessage");
            Say(L10n.Format("ChatToast", FriendsFeed.NameOf(key) ?? conversation.Service.ToString(), text), NoticeKind.Info, L10n.Get("Chat"), () => GoToFriend(key));
        }

        /// <summary>The place under the friend: their messages, or what stands there when there are none to show.</summary>
        private void ShowMessages()
        {
            if (_closed || !_friendsShown) return;
            var person = PickedFriend();
            var service = person == null ? null : ChatFeed.For(person.Service);
            bool readable = service?.Can.Read == true, offered = !readable && service?.CanTurnOn == true;
            var model = readable ? _chat?.Model : null;
            bool stopped = model != null && model.Stopped != ChatStop.None;
            ChatScroll.Visibility = model != null ? Visibility.Visible : Visibility.Collapsed;
            ChatWrite.Visibility = model != null && !stopped ? Visibility.Visible : Visibility.Collapsed;
            if (_writeNext && ChatWrite.Visibility == Visibility.Visible)
            {
                // The button pressed is gone: on to writing, once the box is laid out.
                _writeNext = false;
                DispatcherQueue.TryEnqueue(() => { if (!_closed) ChatBox.Focus(FocusState.Programmatic); });
            }
            ChatStopped.Visibility = stopped ? Visibility.Visible : Visibility.Collapsed;
            ChatOfferPage.Visibility = offered ? Visibility.Visible : Visibility.Collapsed;
            if (offered) ShowChatOffer(person!);
            if (model == null)
            {
                ChatLines.Children.Clear();
                _chatShown = null;
                ChatNote.Text = person == null ? L10n.Get("WindowPickFriend") : offered || readable ? ""
                    : person.Service == FriendService.Xbox && ChatSwitches.Xbox ? L10n.Get("XboxChatIsOff") : L10n.Format("ChatNotHere", person.ServiceName);
                return;
            }
            if (stopped) (ChatStoppedTitle.Text, ChatStoppedBody.Text) = ChatView.StopWords(model.Stopped, person!.ServiceName);
            if (ChatBox.Text != model.Draft)
            {
                ChatBox.Text = model.Draft;
                ChatBox.SelectionStart = ChatBox.Text.Length;
            }
            ShowSend();
            ShowLines(model, person!);
        }

        private void ShowLines(ChatViewModel model, Person person)
        {
            if (_olderAsked && model.CanLoadOlder || !model.HasOlder) _olderAsked = false;
            var lines = model.Lines;
            string key = $"{person.Key}|{model.Status}|{model.HasOlder}|{_olderAsked}|{model.Stopped}|{model.FriendTyping}|"
                + string.Join(",", lines.Select(l => $"{l.Id}:{l.State}:{l.Text?.GetHashCode() ?? 0}"));
            if (key == _chatShown) return;
            bool first = _chatShown == null || !_chatShown.StartsWith(person.Key + "|", StringComparison.Ordinal) || ChatLines.Children.Count == 0;
            _chatShown = key;
            ChatNote.Text = lines.Count > 0 || model.Stopped != ChatStop.None ? "" : model.Status switch
            {
                ChatStatus.Loading => L10n.Get("ChatLoading"),
                ChatStatus.Failed => L10n.Get("ChatCouldntLoad"),
                _ => L10n.Format("ChatEmpty", person.Name),
            };
            // At the end, or opening: stay there. Older ones added above: what was in view stays where it was.
            string? firstId = lines.FirstOrDefault()?.Id;
            bool atEnd = first || ChatScroll.ScrollableHeight - ChatScroll.VerticalOffset < 40;
            _chatScroll = atEnd ? (true, 0) : firstId != _chatFirst ? (false, ChatScroll.ExtentHeight - ChatScroll.VerticalOffset) : _chatScroll;
            _chatFirst = firstId;

            ChatLines.Children.Clear();
            ChatOlder.Visibility = model.HasOlder && lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ChatOlder.IsEnabled = !_olderAsked;
            for (int i = 0; i < lines.Count; i++) ChatLines.Children.Add(ChatView.Bubble(lines, i, person.ServiceName, selectable: true));
            if (model.FriendTyping)
                ChatLines.Children.Add(new TextBlock
                {
                    Text = L10n.Format("ChatTyping0", person.Name), FontSize = TypeRamp.Caption, FontStyle = Windows.UI.Text.FontStyle.Italic,
                    Foreground = Palette.Paint(Palette.TextTertiary), Margin = new Thickness(4, 4, 4, 0), TextTrimming = TextTrimming.CharacterEllipsis,
                });
            // Also once laid out, for when the lines' size didn't change.
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, ScrollChat);
        }

        private void OnChatLaidOut(object sender, SizeChangedEventArgs e) => ScrollChat();

        /// <summary>Less room: the newest message stays in view.</summary>
        private void OnChatRoom(object sender, SizeChangedEventArgs e)
        {
            if (ChatScroll.ScrollableHeight - ChatScroll.VerticalOffset > Math.Max(40, e.PreviousSize.Height - e.NewSize.Height + 40)) return;
            _chatScroll = (true, 0);
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, ScrollChat);
        }

        private void ScrollChat()
        {
            if (_closed || _chatScroll is not { } to || ChatScroll.ViewportHeight <= 0) return;
            _chatScroll = null;
            ChatScroll.ChangeView(null, Math.Clamp(to.ToEnd ? ChatScroll.ScrollableHeight : ChatScroll.ExtentHeight - to.FromBottom, 0, ChatScroll.ScrollableHeight), null, true);
        }

        /// <summary>The wheel at the top brings the older messages in, as the button there does.</summary>
        private void OnChatWheel(object sender, PointerRoutedEventArgs e)
        {
            if (e.GetCurrentPoint(ChatScroll).Properties.MouseWheelDelta > 0 && ChatScroll.VerticalOffset <= 1) LoadOlder();
        }

        private void OnChatOlder(object sender, RoutedEventArgs e) => LoadOlder();

        private void LoadOlder()
        {
            if (_chat?.Model is not { CanLoadOlder: true } model || !model.Run(ChatViewModel.Older)) return;
            _olderAsked = true;
            ShowMessages();
        }

        // ── Writing one ─────────────────────────────────────────────────

        private void ShowSend() => ChatSendButton.IsEnabled = _chat?.Model is { Sending: false, Stopped: ChatStop.None } model && model.Draft.Trim().Length > 0;

        private void OnChatText(object sender, TextChangedEventArgs e)
        {
            _chat?.Model.Run(ChatViewModel.SetDraft, ChatBox.Text);
            ShowSend();
        }

        /// <summary>Enter sends, once a press; Esc goes back to the friends.</summary>
        private void OnChatKey(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter && !e.KeyStatus.IsMenuKeyDown)
            {
                e.Handled = true;
                if (!e.KeyStatus.WasKeyDown) SendMessage();
            }
            else if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                (FriendsList.ContainerFromItem(FriendsList.SelectedItem) as Control ?? FriendsList).Focus(FocusState.Keyboard);
            }
        }

        private void OnChatSend(object sender, RoutedEventArgs e)
        {
            SendMessage();
            ChatBox.Focus(FocusState.Programmatic);
        }

        private void SendMessage()
        {
            if (_chat?.Model.Run(ChatViewModel.Send) == true) _chatScroll = (true, 0);
        }

        private void OnChatAgain(object sender, RoutedEventArgs e) { if (_chat is { } chat) ChatFeed.TryAgain(chat.Friend.Service); }

        // ── A chat that is off until it is turned on (Steam, Epic) ───────

        private void ShowChatOffer(Person person)
        {
            string shown = person.Service.ToString();
            if (_offerShown == shown) return;
            _offerShown = shown;
            ChatOfferTitle.Text = ChatOffer.Title(person.Service);
            ChatOfferPoints.Children.Clear();
            foreach (var (glyph, title, body) in ChatOffer.Points(person.Service))
            {
                var line = new Grid { ColumnSpacing = 12 };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                line.ColumnDefinitions.Add(new ColumnDefinition());
                line.Children.Add(new FontIcon { Glyph = glyph, FontSize = TypeRamp.Body, Foreground = Palette.Paint(Palette.TextSecondary), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) });
                var words = new StackPanel();
                words.Children.Add(new TextBlock { Text = title, FontSize = TypeRamp.BodySmall, FontWeight = TypeRamp.SemiBold, TextWrapping = TextWrapping.Wrap });
                if (body != null) words.Children.Add(new TextBlock { Text = body, FontSize = TypeRamp.Caption, Foreground = Palette.Paint(Palette.TextSecondary), TextWrapping = TextWrapping.Wrap });
                Grid.SetColumn(words, 1);
                line.Children.Add(words);
                ChatOfferPoints.Children.Add(line);
            }
        }

        private void OnChatTurnOn(object sender, RoutedEventArgs e)
        {
            // The setting's own event brings the conversation up (ChatTurned).
            _writeNext = PickedFriend() is { } person && ChatOffer.TurnOn(person.Service, Say);
        }
    }
}
