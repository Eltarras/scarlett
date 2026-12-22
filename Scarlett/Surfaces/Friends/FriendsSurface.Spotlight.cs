using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Controls;
using Scarlett.Layout;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    // The panel beside the list: the picked friend under a banner of their game, the messages between you below it, and what
    // stands in their place when there are none to show; and the page's message while there is nobody to list.
    internal sealed partial class FriendsSurface
    {
        /// <summary>The cursor rests this long on a friend before their art and messages are asked for: running down the list loads neither.</summary>
        private const int SettleMs = 180;

        private Grid? _banner, _body;
        private Image? _bannerArt;
        /// <summary>The friend's line under their name, and what it says.</summary>
        private TextBlock? _status;
        private string? _statusText;
        /// <summary>The friend shown, as drawn (all but their times), so a refresh that changes nothing of them leaves the panel alone.</summary>
        private string? _shownPerson;
        private string? _artFor, _artPath;
        private ChatView? _chat;
        /// <summary>Conversations put aside for another friend with something that would be lost: a message on its way or not sent, or words in the box.</summary>
        private readonly Dictionary<string, ChatView> _kept = new(StringComparer.Ordinal);
        /// <summary>The friend and service answer the place under the banner is filled for.</summary>
        private string? _bodyFor;
        /// <summary>The words on the banner's play button, in full and short, for a panel too narrow for the game's name.</summary>
        private (TextBlock View, string Full, string Short)? _playLabel;
        private DispatcherQueueTimer? _settle;

        private Grid MakeSpotlight()
        {
            var panel = new Grid { CornerRadius = Theming.Shape.CornerXXL, Background = new SolidColorBrush(Palette.LightAt(Theming.Opacity.Subtle)) };
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition());
            _banner = new Grid();
            _body = new Grid();
            Grid.SetRow(_body, 1);
            panel.Children.Add(_banner);
            panel.Children.Add(_body);
            panel.SizeChanged += (_, _) => SizeBanner();
            return panel;
        }

        private bool Chatting => _chat is { Active: true };

        /// <summary>The panel for the friend the cursor is on, or for the offer to sign in to more services.</summary>
        private void ShowSpotlight()
        {
            if (_spotlight == null || _banner == null || _body == null) return;
            if (_onMore || _model.Selected is not Person p)
            {
                PutChatAside();
                _bodyFor = null;
                _shownPerson = null;
                _status = null;
                _banner.Children.Clear();
                _body.Children.Clear();
                _bannerArt = null;
                _artFor = null;
                SizeBanner();
                if (_onMore)
                {
                    var (view, button) = Message("\uE716", L10n.Get("FriendsMore"), L10n.Format("FriendsMoreBody", string.Join(", ", _feed.SignedOut)), L10n.Get("FriendsOpenAccounts"), _host.OpenAccounts);
                    // The cursor is on the row in the list; the button says what A does there.
                    button.BorderBrush = NoRing;
                    _body.Children.Add(view);
                }
                return;
            }

            // A conversation belongs to one friend: another one picked (or this one gone) closes it.
            if (_chat != null && _chat.Friend.Key != p.Key) PutChatAside();
            string shown = $"{p.Key}|{p.Name}|{p.Avatar}|{p.Online}|{p.Game}|{p.LastGame}|{ChatLabel(p)}";
            if (shown != _shownPerson)
            {
                _shownPerson = shown;
                ShowBanner(p);
            }
            ShowBody(p);
            ShowStatus(p);
            _settle ??= MakeSettle();
            _settle.Stop();
            _settle.Start();
        }

        private DispatcherQueueTimer MakeSettle()
        {
            var timer = _view.DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(SettleMs);
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                if (_onMore || _model.Selected is not Person p || !_host.IsShowing(this)) return;
                LoadBannerArt(p);
                if (Chatting) return;
                AttachChat(p);
                _chat?.Preview();
            };
            return timer;
        }

        // ── The banner ──────────────────────────────────────────────────

        private void ShowBanner(Person p)
        {
            var banner = _banner!;
            banner.Children.Clear();
            // Their own colour stands in for a game nobody has art of, and for no game at all.
            var tint = ColourOf(p);
            banner.Background = Gradient(horizontal: true, Palette.Alpha(tint, 0x70), Palette.Alpha(tint, 0x18));
            _bannerArt = new Image { Stretch = Stretch.UniformToFill, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _bannerArt.OpacityTransition = new ScalarTransition { Duration = Motion.Normal };
            banner.Children.Add(_bannerArt);
            // Dark at the left and the foot, for the words over it.
            banner.Children.Add(new Border { Background = Gradient(horizontal: true, Palette.ShadeAt(0xC0), Palette.ShadeAt(0x10)) });
            banner.Children.Add(new Border { Background = Gradient(horizontal: false, Palette.ShadeAt(0), Palette.ShadeAt(0x70)) });
            _artFor = null;

            var row = new Grid { ColumnSpacing = 14, Padding = new Thickness(20, 12, 20, 14), VerticalAlignment = VerticalAlignment.Bottom };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new Viewbox { Child = Avatar(p, 72), Width = 72, Height = 72, VerticalAlignment = VerticalAlignment.Center });
            var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            who.Children.Add(new TextBlock { Text = p.Name, FontSize = TypeRamp.TitleLarge, FontWeight = TypeRamp.Bold, TextTrimming = TextTrimming.CharacterEllipsis });
            _status = new TextBlock { FontSize = TypeRamp.Body, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis };
            _statusText = null;
            who.Children.Add(_status);
            Grid.SetColumn(who, 1);
            row.Children.Add(who);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom };
            _playLabel = null;
            if (p.ShownGame is string game)
            {
                string full = GameLabel(game);
                var play = BannerButton("A", full, primary: true, () => _model.Run(FriendsViewModel.Play));
                if (play.Child is StackPanel { Children: [.., TextBlock words] }) _playLabel = (words, full, GameVerb(game));
                buttons.Children.Add(play);
            }
            if (ChatLabel(p) is string chat) buttons.Children.Add(BannerButton("X", chat, primary: false, () => _model.Run(FriendsViewModel.Chat)));
            Grid.SetColumn(buttons, 2);
            row.Children.Add(buttons);
            banner.Children.Add(row);
            SizeBanner();
        }

        /// <summary>What a button does with this friend picked, on the banner: a label for the pad, and a place to touch.</summary>
        private static Border BannerButton(string glyph, string label, bool primary, Action press)
        {
            var ink = new SolidColorBrush(primary ? Palette.TextOnLight : Palette.Text);
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            var face = PadPanel.Glyph(glyph);
            if (primary && face is Border { Child: TextBlock letter } ring)
            {
                ring.BorderBrush = ink;
                letter.Foreground = ink;
            }
            content.Children.Add(face);
            // A long game name gives way before the friend's own.
            content.Children.Add(new TextBlock
            {
                Text = label, FontSize = TypeRamp.Body, FontWeight = TypeRamp.SemiBold, Foreground = ink, MaxWidth = 170, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            });
            var button = new Border
            {
                Height = 40, Padding = new Thickness(14, 0, 16, 0), CornerRadius = Theming.Shape.CornerMedium, Child = content,
                Background = new SolidColorBrush(primary ? Palette.ButtonPrimary : Palette.ShadeAt(0xA0)),
            };
            button.Tapped += (_, _) => press();
            return button;
        }

        /// <summary>
        /// The banner's height: about two fifths of the panel while friends are browsed, a strip while the conversation has
        /// the controller, and gone while typing, when the touch keyboard takes the lower half of the screen.
        /// </summary>
        private void SizeBanner()
        {
            if (_banner is not { } banner || _body is not { } body || _spotlight is not { ActualHeight: > 0 } panel) return;
            bool typing = _chat?.Typing == true;
            bool person = _model.Selected != null && !_onMore;
            banner.Visibility = person && !typing ? Visibility.Visible : Visibility.Collapsed;
            double height = panel.ActualHeight;
            banner.Height = Math.Floor(Chatting ? Math.Clamp(height * 0.2, 76, 108) : Math.Clamp(height * 0.38, 116, 210));
            // Above the keyboard: this panel ends near the foot of the screen, so what it covers is cut off the panel.
            body.Margin = new Thickness(0, 0, 0, typing ? Math.Max(0, height - 230) : 0);
            if (banner.Children.Count == 0 || banner.Children[^1] is not Grid row) return;
            double face = banner.Height < 150 ? 48 : 72;
            // The friend's name comes before the game's, which is under it as well.
            if (_playLabel is { } label)
            {
                string words = panel.ActualWidth < 640 ? label.Short : label.Full;
                if (label.View.Text != words) label.View.Text = words;
            }
            if (row.Children[0] is Viewbox avatar) avatar.Width = avatar.Height = face;
            row.Children[2].Visibility = Chatting ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>"Playing Hades · Steam", what they do in green while they are online; set in place when only a time changed.</summary>
        private void ShowStatus(Person p)
        {
            if (_status is not { } line) return;
            string doing = p.Game == null && p.LastGame != null && !p.Online
                ? p.LastSeen is DateTimeOffset s ? L10n.Format("LastPlayed0On1", p.LastGame, RelativeTime.AgoLower(s)) : L10n.Format("LastPlayed0", p.LastGame)
                : StatusLine(p);
            string text = doing + " · " + p.ServiceName;
            if (text == _statusText) return;
            _statusText = text;
            line.Inlines.Clear();
            line.Inlines.Add(new Run { Text = doing, FontWeight = p.Online ? TypeRamp.SemiBold : TypeRamp.Regular, Foreground = p.Online ? Palette.AccentBrush : new SolidColorBrush(Palette.TextStrong) });
            line.Inlines.Add(new Run { Text = " · " + p.ServiceName, Foreground = new SolidColorBrush(Palette.TextStrong) });
        }

        /// <summary>The game's art into the banner and the wash behind the page. A game without any leaves the friend's colour.</summary>
        private void LoadBannerArt(Person p)
        {
            if (_bannerArt is not { } image) return;
            if (p.ShownGame is not string game) { Wash(null); return; }
            if (_artFor == game) return;
            _artFor = game;
            _artPath = null; // the friend's before
            var dispatcher = _view.DispatcherQueue;
            _ = Task.Run(async () =>
            {
                string? path = null;
                try { path = await ArtworkService.StoreArtAsync(null, game, ArtKind.Hero, $"store_u_{UnifiedStore.Key(game)}_hero"); }
                catch (Exception ex) { DebugLogger.Log($"[Friends] a game's art didn't load: {ex.GetType().Name}"); }
                dispatcher.TryEnqueue(() =>
                {
                    if (image != _bannerArt || _artFor != game) return;
                    _artPath = path;
                    if (path != null) ShowBannerArt(image, path);
                    Wash(path);
                });
            });
        }

        /// <summary>The art behind the page: the picked friend's game, or none, never the friend's before.</summary>
        private void Wash(string? path)
        {
            if (AmbientArt == path) return;
            AmbientArt = path;
            if (_host.IsShowing(this)) _host.UpdateAmbient();
        }

        private static void ShowBannerArt(Image image, string path)
        {
            image.Source = new BitmapImage { DecodePixelWidth = 1200, UriSource = new Uri(path) };
            image.Opacity = 1;
        }

        private void DropBannerArt()
        {
            if (_bannerArt is { Source: not null } image) image.Source = null;
        }

        private void RestoreBannerArt()
        {
            if (_bannerArt is { Source: null } image && _artFor != null && _artPath is string path && AmbientArt == path) ShowBannerArt(image, path);
        }

        private static LinearGradientBrush Gradient(bool horizontal, Windows.UI.Color from, Windows.UI.Color to) => new()
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = horizontal ? new Windows.Foundation.Point(1, 0) : new Windows.Foundation.Point(0, 1),
            GradientStops = { new GradientStop { Color = from, Offset = 0 }, new GradientStop { Color = to, Offset = horizontal ? 0.75 : 1 } },
        };

        // ── The messages ────────────────────────────────────────────────

        /// <summary>What X does with a friend: "Chat" where Scarlett shows the messages, Steam's own chat where it can't; null where there is neither.</summary>
        private string? ChatLabel(Person p) => _chatFeed.For(p.Service) is not { } service ? null
            : service.Can.Read ? L10n.Get("Chat") : service.WebChat(p.Id) != null ? L10n.Get("ChatSteam") : null;

        /// <summary>
        /// The place under the banner. A conversation isn't built until the cursor rests on the friend (or X is pressed):
        /// running down the list would build one for every friend passed.
        /// </summary>
        private void ShowBody(Person p)
        {
            var body = _body!;
            if (_chat != null) return; // this friend's, as it stands (a message half typed, the place scrolled to)
            bool readable = _chatFeed.For(p.Service)?.Can.Read == true;
            string filled = $"{p.Key}|{readable}|{p.Name}";
            if (_bodyFor == filled) return;
            _bodyFor = filled;
            body.Children.Clear();
            if (readable) return;
            string text = ChatLabel(p) != null ? L10n.Format("ChatSteamOnly", p.Name) : L10n.Format("ChatNotHere", p.ServiceName);
            body.Children.Add(Message("\uE8BD", null, text, null, null).View);
        }

        /// <summary>The conversation with the picked friend under the banner, as it was left if it was put aside.</summary>
        private void AttachChat(Person p)
        {
            if (_chat != null || _body is not { } body || _chatFeed.For(p.Service) is not { Can.Read: true } service) return;
            if (!_kept.Remove(p.Key, out _chat))
            {
                _chat = new ChatView(_host, _chatFeed, p, service, enter: typing => OpenChat(p, typing), closed: EndChat);
                _chat.TypingChanged += SizeForTyping;
            }
            body.Children.Clear();
            body.Children.Add(_chat.View);
        }

        /// <summary>Another friend picked: the conversation is let go, unless something in it would be lost.</summary>
        private void PutChatAside()
        {
            EndChat();
            if (_chat is not { } chat) return;
            _chat = null;
            _bodyFor = null;
            _body?.Children.Clear();
            chat.Compact(false); // typing may have ended with it, too late for SizeForTyping to tell it
            if (chat.HasUnsent) _kept[chat.Friend.Key] = chat;
        }

        /// <summary>The conversation with the picked friend gets the controller (X, or a touch in it).</summary>
        /// <param name="typing">The message box was touched, or typing begins: it has the keyboard's focus, and keeps it.</param>
        private bool OpenChat(Person p, bool typing = false)
        {
            if (_chatFeed.For(p.Service) is not { } service) return false;
            if (!service.Can.Read)
            {
                if (service.WebChat(p.Id) is not string url) return false;
                WebChatPanel.Open(_host, url, p);
                return true;
            }
            if (_model.Selected?.Key == p.Key) AttachChat(p);
            if (_chat is not { } chat || chat.Friend.Key != p.Key) return false;
            if (chat.Active) return true;
            // Read now, so no longer new: the friend stays where the list has them until the page is left.
            if (_model.Peek(p)?.Unread == true) _model.Held = p.Key;
            // A touch while the cursor was on the header. It moves the focus to the page, so the box takes it back.
            if (!typing || !_host.HasFocus(this)) _host.SelectContentWithPointer();
            if (typing) chat.FocusBox();
            chat.Enter();
            SizeBanner();
            RefreshFocus();
            return true;
        }

        /// <summary>B in the conversation, another friend, or the page left: the list has the controller again.</summary>
        private void EndChat()
        {
            if (_chat is not { Active: true } chat) return;
            chat.Leave();
            SizeBanner();
            RefreshFocus();
        }

        private void SizeForTyping()
        {
            if (_chat is not { } chat) return;
            chat.Compact(chat.Typing);
            SizeBanner();
        }

        // ── Typing (ITypingSurface) ─────────────────────────────────────

        public bool Typing => _chat?.Typing == true;

        public void StopTyping(string why) => _chat?.StopTyping(why);

        // ── Nobody to show ──────────────────────────────────────────────

        /// <summary>
        /// While there is nobody to list, what to do about it in the middle of the page: sign in, try again, or that no
        /// friends were found. The list and the panel would both be empty, so they step aside.
        /// </summary>
        private void ShowNobody()
        {
            bool nobody = _model.List.Count == 0;
            _nobody!.Children.Clear();
            _nobodyButton = null;
            _nobody.Visibility = nobody ? Visibility.Visible : Visibility.Collapsed;
            _list!.Visibility = _spotlight!.Visibility = _filters!.Visibility = nobody ? Visibility.Collapsed : Visibility.Visible;
            if (!nobody) return;
            if (!_feed.Loaded)
            {
                _nobody.Children.Add(Message("\uE716", null, L10n.Get("CheckingYourFriends"), null, null).View);
                return;
            }
            var (title, text, label, press) = _feed.AnyLinked
                ? (L10n.Get("NoFriendsToShowYet"), L10n.Get("FriendsNoneBody"), L10n.Get("TryAgain"), (Action)TryAgain)
                : _feed.Unreachable
                    ? (L10n.Get("FriendsUnreachableTitle"), L10n.Get("FriendsUnreachableBody"), L10n.Get("TryAgain"), TryAgain)
                    : (L10n.Get("FriendsSignInTitle"), L10n.Get("FriendsSignInBody"), L10n.Get("FriendsOpenAccounts"), _host.OpenAccounts);
            var (view, button) = Message("\uE716", title, text, label, press);
            _nobody.Children.Add(view);
            _nobodyButton = (button, press);
        }

        private void TryAgain()
        {
            _feed.RefreshSoon();
            _ = _feed.RefreshAsync();
        }

        /// <summary>A message in the middle of its place: an icon, a title, what to do, and a button for it.</summary>
        private static (FrameworkElement View, Border Button) Message(string glyph, string? title, string text, string? button, Action? press)
        {
            var view = new StackPanel { Spacing = 10, MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 16, 24, 16) };
            view.Children.Add(new FontIcon { Glyph = glyph, FontSize = title != null ? TypeRamp.Hero : TypeRamp.Headline, Foreground = new SolidColorBrush(Palette.TextTertiary) });
            if (title != null)
                view.Children.Add(new TextBlock { Text = title, FontSize = TypeRamp.Title, FontWeight = TypeRamp.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
            view.Children.Add(new TextBlock { Text = text, FontSize = TypeRamp.Body, Foreground = new SolidColorBrush(Palette.TextSecondary), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
            var place = new Border
            {
                Visibility = button != null ? Visibility.Visible : Visibility.Collapsed, Height = 44, Padding = new Thickness(18, 0, 18, 0), Margin = new Thickness(0, 8, 0, 0),
                CornerRadius = Theming.Shape.CornerMedium, HorizontalAlignment = HorizontalAlignment.Center, BorderThickness = Theming.Shape.FocusRingThickness, BorderBrush = NoRing,
                Background = new SolidColorBrush(Palette.LightAt(Theming.Opacity.Strong)),
                Child = new TextBlock { Text = button ?? "", FontSize = TypeRamp.Body, FontWeight = TypeRamp.SemiBold, VerticalAlignment = VerticalAlignment.Center },
            };
            if (press != null) place.Tapped += (_, _) => press();
            view.Children.Add(place);
            return (view, place);
        }
    }
}
