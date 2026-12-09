using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>How a copy of a game is had, in the order the page lists them.</summary>
    internal enum CopyState { Installed, Owned, GamePass, NotOwned }

    /// <summary>One way to have the game: installed, owned (not installed), Game Pass, or for sale on a store.</summary>
    internal sealed record GameCopy(GameSource Source, CopyState State, Game? Game, StoreItem? Item, StoreOffer? Offer);

    /// <summary>What the page's main button does for the copy picked (its label follows).</summary>
    internal enum GamePageButton { NotAvailable, Play, Open, Resume, Install, InstallWithGamePass, Buy, GetForFree }

    /// <summary>The page's rows, top to bottom: the buttons, the screenshots and trailers, the description.</summary>
    internal enum GamePageZone { Actions, Media, About }

    /// <summary>A screenshot or trailer on the page: its thumbnail, and what the viewer shows.</summary>
    internal sealed record GamePageMedia(bool Video, string Thumb, string Url);

    /// <summary>
    /// The game page's model: the title it shows, every way to have it (installed and owned copies when you own it anywhere,
    /// otherwise each store that sells it, cheapest first, and Game Pass) with the copy picked kept across a rebuild, the
    /// main button for that copy, the buttons in their order (Pause and Cancel instead while it downloads), the cursor on
    /// the page, and the screenshots and trailers with the one picked (which the media viewer shares). The art, the
    /// chips, the status line and the loading screen are the view's (GamePageSurface) and the shell's.
    /// </summary>
    internal sealed class GamePageViewModel : SurfaceModel
    {
        // Data feeds
        public const string TitleFeed = "gamepage.title", CopiesFeed = "gamepage.copies", CopyFeed = "gamepage.copy",
            MainButtonFeed = "gamepage.main-button", ActionsFeed = "gamepage.actions", ZoneFeed = "gamepage.zone",
            ActionFeed = "gamepage.action", MediaFeed = "gamepage.media", MediaSelectedFeed = "gamepage.media.selected";

        // The buttons, as ActionsFeed lists them: each is also an action.
        public const string Primary = "gamepage.primary", ChooseStore = "gamepage.store", Options = "gamepage.options",
            PauseDownload = "gamepage.download.pause", CancelDownload = "gamepage.download.cancel";

        // Actions
        public const string Activate = "gamepage.activate", Previous = "gamepage.previous", Next = "gamepage.next",
            Up = "gamepage.up", Down = "gamepage.down", SelectCopy = "gamepage.copy.select", SelectMedia = "gamepage.media.select",
            PreviousMedia = "gamepage.media.previous", NextMedia = "gamepage.media.next";

        /// <summary>The description's focus ID; a screenshot's or trailer's is <see cref="MediaFocusPrefix"/> and its place.</summary>
        public const string AboutFocusId = "gamepage.about", MediaFocusPrefix = "gamepage.media:";

        private static readonly string[] DownloadButtons = { PauseDownload, CancelDownload };
        private static readonly string[] CopyButtons = { Primary, ChooseStore, Options };
        private static readonly string[] NoCopyButtons = { Primary, Options };

        private readonly Func<IEnumerable<LibraryEntry>> _entries;
        private readonly Func<Game, bool> _suspended;
        private readonly Func<StoreItem, bool> _downloading;
        private readonly Func<bool> _launching;
        private readonly Action<string> _press;

        private List<GameCopy> _copies = new();
        private IReadOnlyList<GamePageMedia> _media = Array.Empty<GamePageMedia>();

        /// <param name="entries">The library's titles, to find the page's title again when the library changes.</param>
        /// <param name="suspended">The game is in Quick Resume.</param>
        /// <param name="downloading">The store copy is downloading or installing in Scarlett.</param>
        /// <param name="launching">The page is the loading screen (Play was pressed).</param>
        /// <param name="press">Does what one of the buttons does, by its ID.</param>
        public GamePageViewModel(Func<IEnumerable<LibraryEntry>> entries, Func<Game, bool> suspended, Func<StoreItem, bool> downloading,
            Func<bool> launching, Action<string> press)
        {
            _entries = entries;
            _suspended = suspended;
            _downloading = downloading;
            _launching = launching;
            _press = press;

            AddFeed(TitleFeed, () => Title);
            AddFeed(CopiesFeed, () => Copies);
            AddFeed(CopyFeed, () => CopyIndex);
            AddFeed(MainButtonFeed, () => MainButton);
            AddFeed(ActionsFeed, () => Actions);
            AddFeed(ZoneFeed, () => Zone);
            AddFeed(ActionFeed, () => Column);
            AddFeed(MediaFeed, () => Media);
            AddFeed(MediaSelectedFeed, () => MediaIndex);

            foreach (var button in new[] { Primary, ChooseStore, Options, PauseDownload, CancelDownload })
                AddAction(button, _ => Press(button));
            AddAction(Activate, _ => Column < Actions.Count && Press(Actions[Column]));
            AddAction(Previous, _ => Zone switch
            {
                GamePageZone.Actions when Column > 0 => Set(() => Column--),
                GamePageZone.Media => StepMedia(-1),
                _ => false,
            });
            AddAction(Next, _ => Zone switch
            {
                GamePageZone.Actions when Column < Actions.Count - 1 => Set(() => Column++),
                GamePageZone.Media => StepMedia(+1),
                _ => false,
            });
            AddAction(Up, _ => Zone switch
            {
                GamePageZone.Media => Set(() => Zone = GamePageZone.Actions),
                GamePageZone.About => Set(() => Zone = _media.Count > 0 ? GamePageZone.Media : GamePageZone.Actions),
                _ => false,
            });
            AddAction(Down, _ => Zone switch
            {
                GamePageZone.Actions => Set(() => Zone = _media.Count > 0 ? GamePageZone.Media : GamePageZone.About),
                GamePageZone.Media => Set(() => Zone = GamePageZone.About),
                _ => false,
            });
            AddAction(SelectCopy, arg =>
            {
                if (arg is not int index || index < 0 || index >= _copies.Count) return false;
                CopyIndex = index;
                return true;
            });
            AddAction(SelectMedia, arg =>
            {
                if (arg is not int index || index < 0 || index >= _media.Count) return false;
                MediaIndex = index;
                return true;
            });
            AddAction(PreviousMedia, _ => StepMedia(-1));
            AddAction(NextMedia, _ => StepMedia(+1));
        }

        /// <summary>The page is open (closing it forgets its title and store data, not its copies).</summary>
        public bool IsOpen { get; private set; }

        /// <summary>The title in the library, when it's there.</summary>
        public LibraryEntry? Entry { get; private set; }

        /// <summary>The Store's data for it: offers, description, media.</summary>
        public StoreGame? Product { get; private set; }

        public string Title => Entry?.Name ?? Product?.Title ?? "";

        /// <summary>Installed, then owned, then Game Pass, then for sale (cheapest first).</summary>
        public IReadOnlyList<GameCopy> Copies => _copies;

        public int CopyIndex { get; private set; }

        public GameCopy? Current => CopyIndex < _copies.Count ? _copies[CopyIndex] : null;

        /// <summary>The installed copy that Play starts (null when the copy picked isn't installed, or the page is closed).</summary>
        public Game? LaunchGame => IsOpen ? Current?.Game : null;

        /// <summary>The store copy picked, for ≡ Options (null when the page is closed).</summary>
        public StoreItem? VersionItem => IsOpen ? Current?.Item : null;

        public GamePageButton MainButton => Current switch
        {
            { State: CopyState.Installed, Game: Game g } when _suspended(g) => GamePageButton.Resume,
            { State: CopyState.Installed, Game: Game g } => g.IsApp ? GamePageButton.Open : GamePageButton.Play,
            { State: CopyState.Owned } => GamePageButton.Install,
            { State: CopyState.GamePass } => GamePageButton.InstallWithGamePass,
            { State: CopyState.NotOwned } c => c.Offer?.Price == 0 ? GamePageButton.GetForFree : GamePageButton.Buy,
            _ => GamePageButton.NotAvailable,
        };

        /// <summary>The copy picked is downloading or installing in Scarlett (and the page isn't the loading screen).</summary>
        public bool Downloading => Current?.Item is StoreItem item && _downloading(item) && !_launching();

        /// <summary>The buttons, left to right: Pause and Cancel while the copy picked downloads, otherwise the main button, the store picker (when there's a copy) and ≡ Options.</summary>
        public IReadOnlyList<string> Actions => Downloading ? DownloadButtons : Current != null ? CopyButtons : NoCopyButtons;

        public GamePageZone Zone { get; private set; }

        /// <summary>The button picked, from the left.</summary>
        public int Column { get; private set; }

        public IReadOnlyList<GamePageMedia> Media => _media;

        /// <summary>The screenshot or trailer picked; it stays where it was (in range) when another game's page opens.</summary>
        public int MediaIndex { get; private set; }

        /// <summary>What has the cursor: a button's ID, a screenshot's or trailer's, or the description's. Null when closed.</summary>
        public string? FocusId => !IsOpen ? null : Zone switch
        {
            GamePageZone.Actions => Column < Actions.Count ? Actions[Column] : null,
            GamePageZone.Media => MediaFocusPrefix + MediaIndex,
            _ => AboutFocusId,
        };

        /// <summary>
        /// Opens the page on a title (from the library, the Store or both): the cursor on the main button, and the copy picked
        /// <paramref name="preferred"/> when it's one of them.
        /// </summary>
        public void Open(LibraryEntry? entry, StoreGame? product, Game? preferred)
        {
            _copies = new List<GameCopy>();
            IsOpen = true;
            Entry = entry;
            Product = product;
            Zone = GamePageZone.Actions;
            Column = 0;
            Rebuild(preferred);
        }

        public void Close()
        {
            IsOpen = false;
            Entry = null;
            Product = null;
        }

        /// <summary>
        /// The ways you can have this game, again. If you own it anywhere, only owned copies are offered (play / install from
        /// each store). If you don't, every store that sells it, cheapest first, plus Game Pass. The copy picked stays:
        /// <paramref name="preferred"/>, else the game Play would start, else the same store and state.
        /// </summary>
        public void Rebuild(Game? preferred)
        {
            var previousCopy = IsOpen ? Current : null;
            var launchGame = LaunchGame;
            var copies = new List<GameCopy>();
            var e = Entry != null ? _entries().FirstOrDefault(x => x.Key == Entry.Key) ?? Entry : null;
            Entry = e;
            if (e != null)
            {
                foreach (var g in e.Games.OrderByDescending(g => g.LastPlayed)) copies.Add(new GameCopy(g.Source, CopyState.Installed, g, null, null));
                foreach (var o in e.Owned) copies.Add(new GameCopy(o.Source, CopyState.Owned, null, o, null));
            }
            if (Product != null)
            {
                bool ownsAny = copies.Count > 0;
                foreach (var o in Product.Offers)
                {
                    if (copies.Any(c => c.Source == o.Source)) continue;
                    if (o.GamePass && o.Item != null)
                    {
                        if (!ownsAny || copies.All(c => c.State != CopyState.Installed)) copies.Add(new GameCopy(o.Source, CopyState.GamePass, null, o.Item, o));
                        if (!ownsAny && o.Price != null && o.CheckoutUri != null) copies.Add(new GameCopy(o.Source, CopyState.NotOwned, null, null, o));
                    }
                    else if (!ownsAny) copies.Add(new GameCopy(o.Source, CopyState.NotOwned, null, null, o));
                }
            }
            // Installed, then owned, then Game Pass, then for sale (cheapest first).
            _copies = copies.OrderBy(c => c.State).ThenBy(c => c.Offer?.Price ?? decimal.MaxValue).ToList();

            int keep = -1;
            if (preferred != null) keep = _copies.FindIndex(c => c.Game == preferred);
            if (keep < 0 && launchGame != null) keep = _copies.FindIndex(c => c.Game == launchGame);
            if (keep < 0 && previousCopy != null)
                keep = _copies.FindIndex(c => c.Source == previousCopy.Source && c.State == previousCopy.State);
            CopyIndex = Math.Max(0, keep);
        }

        /// <summary>The library changed (an install finished): when the title's entry was replaced, the copies are rebuilt from it.</summary>
        public void RefreshEntry()
        {
            if (Entry != null && _entries().FirstOrDefault(x => x.Key == Entry.Key) is LibraryEntry fresh && fresh != Entry)
            {
                Entry = fresh;
                Rebuild(LaunchGame);
            }
        }

        /// <summary>The title was renamed: the page goes on with its entry under the new name.</summary>
        public void Renamed(LibraryEntry entry) => Entry = entry;

        /// <summary>The screenshots and trailers from the Store's data, trailers first; the one picked stays in range.</summary>
        /// <param name="empty">Show no media: the product's are about to be loaded again (the cursor leaves the media row).</param>
        public void BuildMedia(bool empty = false)
        {
            var media = new List<GamePageMedia>();
            if (Product is StoreGame p && !empty)
            {
                // Copies: a details load running on another thread may be refilling the lists.
                foreach (var video in p.Videos.ToArray()) media.Add(new GamePageMedia(true, video.Thumb, video.Url));
                foreach (var shot in p.Screenshots.ToArray()) media.Add(new GamePageMedia(false, shot.Thumb, shot.Url));
            }
            _media = media;
            MediaIndex = Math.Min(MediaIndex, Math.Max(0, media.Count - 1));
            if (empty && Zone == GamePageZone.Media) Zone = GamePageZone.Actions;
        }

        /// <summary>The buttons changed (a download started or ended): the one picked stays in range.</summary>
        public void KeepColumnInRange() => Column = Math.Clamp(Column, 0, Math.Max(0, Actions.Count - 1));

        private bool Press(string button)
        {
            if (!Actions.Contains(button)) return false;
            _press(button);
            return true;
        }

        private bool StepMedia(int delta)
        {
            int index = MediaIndex + delta;
            if (index < 0 || index >= _media.Count) return false;
            MediaIndex = index;
            return true;
        }

        private static bool Set(Action change)
        {
            change();
            return true;
        }
    }
}
