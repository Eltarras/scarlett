using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using Windows.Foundation;

namespace Scarlett.Controls
{
    /// <summary>A chip above the shelves: a list to open, or a filter to switch.</summary>
    /// <param name="On">A filter that is switched on: the chip is drawn light.</param>
    /// <param name="Accent">A sale: the chip is drawn in the accent colour.</param>
    /// <param name="StartsGroup">The first of a group of chips: a gap sets it apart from the chip before it.</param>
    public sealed record ShelfChip(string Label, bool On = false, bool Accent = false, bool StartsGroup = false);

    /// <summary>What a shelf tile's badge says.</summary>
    /// <param name="Text">Its words: a price or a status. Empty with only a discount to show.</param>
    /// <param name="Sale">A game on sale: the discount ("-60%"), drawn as an accent pill before the words.</param>
    /// <param name="Was">A game on sale: the price before, struck through after the words.</param>
    public sealed record ShelfBadge(string Text, string? Sale = null, string? Was = null)
    {
        /// <summary>A badge of words alone; null for none.</summary>
        public static ShelfBadge? Of(string? text) => string.IsNullOrEmpty(text) ? null : new ShelfBadge(text);

        /// <summary>The badge in one line, where there is only room for words (a grid's cover, a layout's template): "-60% · €19.99".</summary>
        public string Words => string.IsNullOrEmpty(Sale) ? Text : Text.Length == 0 ? Sale : $"{Sale} · {Text}";
    }

    /// <summary>
    /// Store and Game Pass shelves and their optional featured content share a vertical scroller, with an optional row
    /// of chips at the very top that open a list each (SetChips).
    /// Controller: up/down between shelves, left/right along a shelf, A opens the game.
    /// </summary>
    public sealed class ShelfView : Grid
    {
        // Five wide cards and seven ranked covers fit at the reference width, with more games available by scrolling.
        private static double TileW => Metrics.Shelf.TileWidth;
        private static double TileH => Metrics.Shelf.TileHeight;
        private static double CoverW => Metrics.Shelf.CoverWidth;
        private static double CoverH => Metrics.Shelf.CoverHeight;
        private static double TileGap => Metrics.Shelf.TileGap;
        // Card glows spill past the cards, so the scrollers reach past the page margin (Bleed) and above / below the
        // rows (GlowTop / GlowBottom), with the same amount added back inside so the cards rest where they did.
        // RowInset is where a row's first tile starts inside its scroller.
        private static double Bleed => Metrics.Shelf.Bleed;
        private static double GlowTop => Metrics.Shelf.GlowTop;
        private static double GlowBottom => Metrics.Shelf.GlowBottom;
        private static double RowInset => Bleed + 4;

        private sealed class Row
        {
            public required ScrollViewer Scroll;
            public required double Pitch;
            public readonly List<Tile> Tiles = new();
        }

        private sealed class Tile(Border border, StoreItem item, BadgeView badge, CardArtwork artwork, CardGlow glow)
        {
            public Border Border { get; } = border;
            public StoreItem Item { get; } = item;
            public BadgeView Badge { get; } = badge;
            public CardArtwork Artwork { get; } = artwork;
            public CardGlow Glow { get; } = glow;
        }

        /// <summary>
        /// A tile's badge: the discount's pill, then a box with the words and the struck price before. Each piece shows
        /// only while it has something to say.
        /// </summary>
        private sealed class BadgeView(FrameworkElement view, Border saleBox, TextBlock sale, Border box, TextBlock text, TextBlock was)
        {
            public FrameworkElement View { get; } = view;
            // What the badge shows, as last written (UpdateBadges compares with this rather than read the words back
            // from the TextBlocks for every tile on every price refresh).
            private ShelfBadge? _shown;

            public void Update(ShelfBadge? badge)
            {
                if (badge == _shown) return;
                _shown = badge;
                string words = badge?.Text ?? "", pill = badge?.Sale ?? "", before = badge?.Was ?? "";
                sale.Text = pill;
                text.Text = words;
                was.Text = before;
                saleBox.Visibility = pill.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                was.Visibility = before.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                box.Visibility = words.Length == 0 && before.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                View.Visibility = pill.Length == 0 && words.Length == 0 && before.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        private sealed class Chip(Border ring, Border pill, TextBlock label)
        {
            public Border Ring { get; } = ring;
            public Border Pill { get; } = pill;
            public TextBlock Label { get; } = label;
        }

        private readonly ScrollViewer _scroll = new()
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollMode = ScrollMode.Disabled,
            Margin = new Thickness(-Bleed, -GlowTop, -Bleed, 0),
        };
        private readonly StackPanel _content = new() { Padding = new Thickness(0, GlowTop, 0, 0) };
        private readonly StackPanel _rows = new() { Spacing = 8, Padding = new Thickness(0, 0, 0, 24) };
        private readonly TextBlock _empty = new() { FontSize = TypeRamp.Subtitle, Opacity = 0.75, TextWrapping = TextWrapping.WrapWholeWords, Margin = new Thickness(6, 30, 6, 0), Visibility = Visibility.Collapsed };
        private readonly List<Row> _data = new();
        // The chips above the header: a list each to open (SetChips). They scroll sideways in their own scroller, which
        // reaches past the page margin like the rows', and up and down with the page.
        private readonly StackPanel _chipPanel = new() { Orientation = Orientation.Horizontal, Spacing = 2, Padding = new Thickness(Bleed, 0, Bleed, 0) };
        private readonly ScrollViewer _chipScroll = new()
        {
            HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(0, 0, 0, 6), Visibility = Visibility.Collapsed,
        };
        private readonly List<Chip> _chips = new();
        private IReadOnlyList<ShelfChip> _chipsShown = Array.Empty<ShelfChip>();
        private int _chip;
        private bool _inChips;
        private Chip? _ringedChip;
        // The tiles whose art is shown: those in view and those next to the view (ShelfWindow).
        private readonly HashSet<Tile> _visible = new();
        // Tiles next to the view still waiting for their art, nearest first, and whether the header is next to it (the top
        // row is in view): started a few at a time once the UI thread is idle (RealizeAhead), so that a press finds the
        // art it brings into view already decoded. Worked out again by every UpdateArtwork; emptied when the art is released.
        private readonly Queue<Tile> _ahead = new();
        private bool _headerAhead, _aheadQueued;
        // The header has been made active (its art shown) since the shelves last went inactive. It then keeps its art
        // while focus goes down the shelves, until the shelves go inactive (HideArtwork, SetActive) or it goes (ShowHeader):
        // its feature picture is the biggest on the page (1280 wide), and releasing it as it scrolled out made every move
        // back up to the top decode it and its cards again, all landing in the frames right after that press.
        private bool _headerShown;
        // How many tiles' art one idle turn starts: each is a decode and, once that lands, a new picture to upload and draw,
        // and the pictures one turn starts tend to land in the same frame (the frames +2 to +4 after a press, where the
        // walk saw 10-20 ms draws with no layout). Turns are at least a frame apart, so two per turn keeps that frame's
        // uploads small; a row's worth still comes in well within the time between two presses.
        private const int AheadPerTurn = 2;
        private static readonly TimeSpan AheadGap = TimeSpan.FromMilliseconds(16);
        private DispatcherQueueTimer? _aheadTimer;
        private bool _active = true, _artworkQueued;
        private int _row, _col;
        private bool _ringVisible = true, _hasHeader, _inHeader;
        private FrontBlock? _header;
        private Tile? _ringed;
        private object? _artKey;
        private string? _artPath;
        private static readonly SolidColorBrush NoRing = new(Colors.Transparent);
        private static SolidColorBrush RingBrush => Palette.FocusRingBrush;

        // SetShelves builds the rows in view (and down to the focused row) at once, and the others one per idle turn, a
        // frame or more apart: Game Pass's hundred-odd tiles made in one go took one frame 60 ms on the VM. What is still to
        // be built: the rows, how many of them are, and the badges and brushes they are made with. A new SetShelves
        // replaces them; the turn already queued then goes on with the new rows. Rows below the view arrive within a few
        // frames; until then a press down past the last row built stays where it is.
        private List<Shelf> _toBuild = new();
        private int _built;
        private Func<StoreItem, ShelfBadge?> _badge = _ => null;
        private TileBrushes? _brushes;
        private bool _buildQueued;
        private DispatcherQueueTimer? _buildTimer;
        private static readonly TimeSpan BuildGap = TimeSpan.FromMilliseconds(16);
        // One IsOnScreen per walk took 8 ms on the VM, on Game Pass's shelves, which the walk presses along first (the
        // Store's after them stayed under 0.5 ms): likely the first transform into a row's scroller in the run. It is asked
        // once, on an idle turn after shelves are first laid out, rather than on a press (shelf:onscreen:first).
        private static bool _onScreenAsked;

        public event Action<StoreItem>? Activated;
        /// <summary>A chip was chosen (A on it, or a tap): its place among the chips given to <see cref="SetChips"/>.</summary>
        public event Action<int>? ChipActivated;
        internal event Action? SelectedWithPointer;
        internal bool HeaderFocused => _inHeader;
        /// <summary>The game under the cursor; null on a chip.</summary>
        public StoreItem? Current => _inChips ? null : _inHeader ? _header?.Current
            : _row < _data.Count && _col < _data[_row].Tiles.Count ? _data[_row].Tiles[_col].Item : null;
        private Tile? FocusedTile => !_inHeader && !_inChips && _row < _data.Count && _col < _data[_row].Tiles.Count ? _data[_row].Tiles[_col] : null;
        /// <summary>Art file of the focused card (the header's while focus is there); null on "View all" or while the lookup runs.</summary>
        internal string? CurrentArtPath => _inHeader ? _header?.CurrentArtPath
            : FocusedTile is Tile tile && !tile.Item.Id.StartsWith("gpall:", StringComparison.Ordinal) ? tile.Artwork.Path : null;
        /// <summary>Focus moved (header included), or the focused card's art just resolved.</summary>
        internal event Action? CurrentArtChanged;

        public ShelfView()
        {
            _chipScroll.Content = _chipPanel;
            _content.Children.Add(_chipScroll);
            _content.Children.Add(_rows);
            // In a holder, so the clip below goes on the content's own visual, which the scroller moves with its holder.
            _scroll.Content = new Grid { Children = { _content } };
            // Scrolled, nothing is drawn above the shelves' own top: the scroller reaches GlowTop above it, and the cards'
            // names and glows were drawn there, into the search bar. At rest the top row's glow still reaches up.
            ScrollTopClip.Apply(_content, _scroll, GlowTop, GlowTop);
            _scroll.ViewChanged += (_, e) =>
            {
                // Gliding up to the header brings no tile into view (the rows only leave at the bottom), so which tiles show
                // their art is worked out once, where the glide ends, rather than on every frame of it.
                if (_glidingToHeader && _inHeader && e.IsIntermediate) return;
                _glidingToHeader = false;
                QueueArtwork();
            };
            _content.SizeChanged += (_, _) => QueueArtwork();
            SizeChanged += (_, _) => QueueArtwork();
            Loaded += (_, _) => QueueArtwork();
            Unloaded += (_, _) => HideArtwork();
            Children.Add(_scroll);
            Children.Add(_empty);
        }

        internal void SetHeader(FrontBlock header)
        {
            _header = header;
            header.Margin = new Thickness(Bleed, 0, Bleed, FrontNavigation.Gap);
            header.Visibility = Visibility.Collapsed;
            header.Activated += item => Activated?.Invoke(item);
            header.CurrentArtChanged += () => { if (_inHeader) NotifyArt(force: true); };
            header.SelectedWithPointer += () =>
            {
                _inHeader = true;
                _inChips = false;
                SelectWithPointer();
                UpdateRing(false, scroll: false);
            };
            // Under the chips, over the rows.
            _content.Children.Insert(_content.Children.IndexOf(_rows), header);
        }

        /// <summary>
        /// The chips at the very top, above the header: each names a list and opens it, or a filter and switches it
        /// (<see cref="ChipActivated"/> says which was chosen). None hides the row. The same chips again change nothing, and
        /// the same labels with other looks (a filter switched) only repaint them, so the cursor stays on its chip.
        /// </summary>
        public void SetChips(IReadOnlyList<ShelfChip> chips)
        {
            if (System.Linq.Enumerable.SequenceEqual(chips, _chipsShown)) return;
            bool sameRow = chips.Count == _chipsShown.Count;
            for (int i = 0; sameRow && i < chips.Count; i++)
                sameRow = chips[i].Label == _chipsShown[i].Label && chips[i].StartsGroup == _chipsShown[i].StartsGroup;
            _chipsShown = new List<ShelfChip>(chips);
            if (sameRow)
            {
                for (int i = 0; i < chips.Count; i++) Paint(_chips[i], chips[i]);
                return;
            }
            _chipPanel.Children.Clear();
            _chips.Clear();
            _ringedChip = null;
            for (int i = 0; i < chips.Count; i++)
            {
                int index = i;
                var label = new TextBlock { Text = chips[i].Label, FontSize = TypeRamp.BodySmall, FontWeight = TypeRamp.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                var pill = new Border { Child = label, CornerRadius = new CornerRadius(ChipRadius), Padding = new Thickness(14, 6, 14, 6) };
                var ring = new Border
                {
                    Child = pill, Padding = new Thickness(3), CornerRadius = new CornerRadius(Shape.RingAround(ChipRadius)),
                    BorderThickness = Shape.FocusRingThicknessLarge, BorderBrush = NoRing, Background = NoRing,
                    // A gap sets a group of chips (the lists) apart from the one before it (the filters).
                    Margin = new Thickness(chips[i].StartsGroup && i > 0 ? ChipGroupGap : 0, 0, 0, 0),
                };
                // A chip is a button: one tap chooses it, and the cursor goes there too.
                ring.Tapped += (_, e) =>
                {
                    e.Handled = true;
                    _inChips = true;
                    _inHeader = false;
                    _chip = index;
                    SelectWithPointer();
                    UpdateRing(false, scroll: false);
                    ChipActivated?.Invoke(index);
                };
                var chip = new Chip(ring, pill, label);
                Paint(chip, chips[i]);
                _chipPanel.Children.Add(ring);
                _chips.Add(chip);
            }
            _chipScroll.Visibility = _chips.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _chip = Math.Clamp(_chip, 0, Math.Max(0, _chips.Count - 1));
            if (_chips.Count == 0 && _inChips)
            {
                // The chips went from under the cursor: it goes to what is below them.
                _inChips = false;
                _inHeader = _hasHeader;
            }
            UpdateRing(false, scroll: false);
        }

        /// <summary>A chip's look: light when it is switched on, the accent for a sale, and otherwise the quiet fill of a list to open.</summary>
        private static void Paint(Chip chip, ShelfChip look)
        {
            var (fill, text) = look.On ? (Palette.Text, Palette.TextOnLight)
                : look.Accent ? (Palette.Accent, Palette.TextOnAccent)
                : (Palette.LightAt(Theming.Opacity.Subtle), Palette.Text);
            chip.Pill.Background = new SolidColorBrush(fill);
            chip.Label.Foreground = new SolidColorBrush(text);
        }

        private const double ChipGroupGap = 14;
        private const double ChipRadius = 16;

        internal void ShowHeader(bool show)
        {
            if (_header == null) return;
            bool available = show && _header.HasTargets;
            if (available == _hasHeader) return;
            _hasHeader = _inHeader = available;
            // A header that just appeared takes the cursor, as it always has; one that went leaves a chip its cursor.
            if (available) _inChips = false;
            _header.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
            if (available) ScrollToHeader();
            else ActivateHeader(false);
            UpdateRing(false, scroll: false);
            QueueArtwork();
        }

        private void SelectWithPointer()
        {
            // Moving out of search or the page header already plays the content focus sound.
            if (_ringVisible) UiSound.Play(ElementSoundKind.Focus);
            SelectedWithPointer?.Invoke();
        }

        /// <summary>An animated scroll up to the header is under way (see the scroll's ViewChanged).</summary>
        private bool _glidingToHeader;

        /// <param name="animate">Moving up from the shelves glides there like every other move between rows; the header
        /// appearing (a load, or search cleared) puts the page straight back at the top.</param>
        private void ScrollToHeader(bool animate = false) => _scroll.ChangeView(null, 0, null, disableAnimation: !animate);

        public void SetShelves(IEnumerable<Shelf> shelves, string emptyText, Func<StoreItem, ShelfBadge?> badge)
        {
            HideShelfArtwork();
            _rows.Children.Clear();
            _data.Clear();
            _ringed = null;
            _toBuild = new List<Shelf>();
            foreach (var shelf in shelves)
                if (shelf.Items.Count > 0) _toBuild.Add(shelf);
            _built = 0;
            _badge = badge;
            _brushes = new TileBrushes();
            int now = RowsToBuildNow();
            long t = FrameProbe.Stamp();
            while (_built < now) BuildRow();
            FrameProbe.AddWorkSince("shelf:build-now", t);
            // At least down to the focused row is built, so it stays where it was.
            _row = Math.Min(_row, Math.Max(0, _data.Count - 1));
            _col = _data.Count == 0 ? 0 : Math.Min(_col, _data[_row].Tiles.Count - 1);
            _empty.Text = emptyText;
            _empty.Visibility = _toBuild.Count == 0 && !_hasHeader ? Visibility.Visible : Visibility.Collapsed;
            UpdateRing(false);
            QueueArtwork();
            if (_built < _toBuild.Count) QueueBuild(afterGap: false);
        }

        /// <summary>
        /// How many rows SetShelves builds at once: down to the focused row, and while the shelves are showing and laid out,
        /// on past the bottom of the view and one more (whose art is started ahead). Hidden (a tab built before it is first
        /// shown, or behind another), only down to the focused row: the rest come over the next frames.
        /// </summary>
        private int RowsToBuildNow()
        {
            int rows = _toBuild.Count;
            int needed = Math.Min(rows, _row + 1);
            if (!_active || !IsLoaded) return needed;
            // Showing but not laid out yet (the first time the page shows): the window's height stands in for the view's.
            double view = _scroll.ViewportHeight;
            if (view <= 0) view = XamlRoot?.Size.Height ?? 0;
            if (view <= 0) return needed;
            // From the top of the page to the bottom of the view as it is scrolled now...
            double reach = _scroll.VerticalOffset + view;
            double y = _hasHeader ? FrontNavigation.Height + FrontNavigation.Gap : 0;
            int count = 0;
            while (count < rows && y < reach) y += LeastHeight(_toBuild[count++]);
            // ...and a view's worth below the focused row, which the page is about to be scrolled to (UpdateRing).
            int below = _row;
            for (double h = 0; below < rows && h < view; below++) h += LeastHeight(_toBuild[below]);
            return Math.Min(rows, Math.Max(needed, Math.Max(count, below) + 1));
        }

        /// <summary>A row's height at the least (its title, its tiles and the gaps between): reckoning with less builds more rows at once, never fewer than are in view.</summary>
        private static double LeastHeight(Shelf shelf) => (shelf.RankedCovers ? CoverH : TileH) + 6 + 8 + 2 * 8 + 20;

        /// <param name="afterGap">A row has just been built: the next waits <see cref="BuildGap"/> first.</param>
        private void QueueBuild(bool afterGap)
        {
            if (_buildQueued) return;
            if (!afterGap)
            {
                _buildQueued = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, BuildMore);
                return;
            }
            if (_buildTimer == null)
            {
                _buildTimer = DispatcherQueue.CreateTimer();
                _buildTimer.Interval = BuildGap;
                _buildTimer.IsRepeating = false;
                _buildTimer.Tick += (_, _) =>
                {
                    _buildQueued = false;
                    QueueBuild(afterGap: false);
                };
            }
            _buildQueued = true;
            _buildTimer.Start();
        }

        /// <summary>The next row SetShelves left to build, on an idle turn.</summary>
        private void BuildMore()
        {
            _buildQueued = false;
            if (_built >= _toBuild.Count) return;
            long t = FrameProbe.Stamp();
            BuildRow();
            FrameProbe.AddWorkSince("shelf:build-row", t);
            if (_built < _toBuild.Count) QueueBuild(afterGap: true);
        }

        /// <summary>Builds the next row of <see cref="_toBuild"/> and adds it below the others.</summary>
        private void BuildRow()
        {
            var shelf = _toBuild[_built++];
            var brushes = _brushes ??= new TileBrushes();
            var badge = _badge;
            // The row runs edge to edge and reaches above / below its tiles so their glows aren't cut off; the padding
            // puts the tiles back where they were. Glows get their own layer under all tiles so none tints a neighbour.
            var padding = new Thickness(RowInset, 4 + GlowTop, RowInset, 4 + GlowBottom);
            var tiles = new StackPanel { Orientation = Orientation.Horizontal, Spacing = TileGap, Padding = padding };
            var glows = new StackPanel { Orientation = Orientation.Horizontal, Spacing = TileGap, Padding = padding };
            var hs = new ScrollViewer
            {
                Content = new Grid { Children = { glows, tiles } }, Margin = new Thickness(0, -GlowTop, 0, -GlowBottom),
                HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            hs.ViewChanged += (_, _) => QueueArtwork();
            hs.SizeChanged += (_, _) => QueueArtwork();
            bool ranked = shelf.RankedCovers;
            var row = new Row { Scroll = hs, Pitch = (ranked ? CoverW : TileW) + 6 + TileGap };
            int r = _data.Count;
            for (int i = 0; i < shelf.Items.Count; i++)
            {
                var item = shelf.Items[i];
                int? rank = ranked && !item.Id.StartsWith("gpall:", StringComparison.Ordinal) ? i + 1 : null;
                var tile = MakeTile(item, badge(item), ranked, rank, brushes);
                int c = i;
                tile.Artwork.Resolved += () =>
                {
                    tile.Glow.SetArt(tile.Artwork.Path);
                    if (!_inHeader && !_inChips && _row == r && _col == c) NotifyArt();
                };
                tile.Border.Tapped += (_, _) =>
                {
                    if (!_inHeader && !_inChips && ReferenceEquals(_ringed, tile)) Activated?.Invoke(item);
                    else
                    {
                        _inHeader = false;
                        _inChips = false;
                        _row = r; _col = c;
                        SelectWithPointer();
                        UpdateRing(true);
                    }
                };
                glows.Children.Add(tile.Glow.Element);
                tiles.Children.Add(tile.Border);
                row.Tiles.Add(tile);
            }
            // Added after the previous row, so the title draws over that row's glow.
            _rows.Children.Add(new TextBlock { Text = shelf.Title, FontSize = TypeRamp.Subtitle, FontWeight = TypeRamp.SemiBold, Margin = new Thickness(RowInset + 2, 7, RowInset, 0) });
            _rows.Children.Add(hs);
            _data.Add(row);
        }

        /// <param name="keepArtwork">Inactive but likely back soon: keep the decoded art (see CoverGrid.SetActive).</param>
        internal void SetActive(bool active, bool keepArtwork = false)
        {
            if (_active == active)
            {
                if (!active && !keepArtwork) HideArtwork();
                return;
            }
            _active = active;
            if (active)
            {
                // Shown before SetShelves' last rows came: the ones in view are built now, so the page never shows half built.
                long t = FrameProbe.Stamp();
                int now = RowsToBuildNow();
                if (_built < now)
                {
                    while (_built < now) BuildRow();
                    FrameProbe.AddWorkSince("shelf:build-shown", t);
                }
                QueueArtwork();
            }
            else if (!keepArtwork) HideArtwork();
            else
            {
                // Its art stays decoded; it is made active again (art it doesn't have yet started) once it is in or next to the view.
                _header?.SetActive(false, keepArtwork: true);
                _headerShown = false;
            }
        }

        private void HideArtwork()
        {
            ActivateHeader(false);
            HideShelfArtwork();
        }

        /// <summary>Shows or releases the header's art, and notes which (<see cref="_headerShown"/>).</summary>
        private void ActivateHeader(bool active)
        {
            if (_header == null) return;
            long t = FrameProbe.Stamp();
            _header.SetActive(active);
            _headerShown = active;
            FrameProbe.AddWorkSince(active ? "shelf:header-on" : "shelf:header-off", t);
        }

        private void HideShelfArtwork()
        {
            foreach (var tile in _visible) tile.Artwork.Hide();
            _visible.Clear();
            _ahead.Clear();
            _headerAhead = false;
        }

        private void QueueArtwork()
        {
            if (_artworkQueued || !_active || !IsLoaded) return;
            _artworkQueued = DispatcherQueue.TryEnqueue(() =>
            {
                _artworkQueued = false;
                if (_active && IsLoaded) UpdateArtwork();
            });
        }

        /// <summary>
        /// Shows the art of the tiles in view at once, and queues the art of the row above and below them and of the tile
        /// either side along each row (ShelfWindow) for when the UI thread is idle. Art further away is released. Moving
        /// one row or one tile then brings in art that was decoded ahead, instead of decoding a row's worth of pictures
        /// (and drawing them) in the frames right after the press; and stepping back and forth doesn't decode it again.
        /// </summary>
        private void UpdateArtwork()
        {
            double height = _scroll.ViewportHeight;
            if (height <= 0)
            {
                // Counted so a walk shows it: not laid out yet, so no art is shown or released.
                FrameProbe.AddWork("shelf:realize-unsized", 0);
                return;
            }
            long t = FrameProbe.Stamp();
            var spans = new (double Top, double Height)[_data.Count];
            for (int r = 0; r < _data.Count; r++)
            {
                var scroll = _data[r].Scroll;
                if (scroll.ViewportWidth > 0 && scroll.ActualHeight > 0)
                    spans[r] = (scroll.TransformToVisual(_scroll).TransformPoint(new Point()).Y, scroll.ActualHeight);
            }
            var rows = ShelfWindow.RowsInView(spans, height);
            if (_header != null && _hasHeader)
            {
                double top = _header.TransformToVisual(_scroll).TransformPoint(new Point()).Y;
                bool seen = top < height && top + _header.ActualHeight > 0;
                // The header is the row above the top row: next to the view while the top row is in it. Once shown it
                // keeps its art (see _headerShown), so it is only ever started here, never released.
                _headerAhead = !seen && !_headerShown && rows is (0, _);
                if (seen && !_headerShown) ActivateHeader(true);
            }
            else _headerAhead = false;

            var now = new List<Tile>();
            var ahead = new List<Tile>();
            if (rows is (int first, int last))
            {
                for (int r = first; r <= last; r++)
                {
                    if (spans[r].Height <= 0) continue;
                    var row = _data[r];
                    var shown = ShelfWindow.TilesInView(row.Scroll.HorizontalOffset, row.Scroll.ViewportWidth, RowInset, row.Pitch, row.Tiles.Count);
                    var near = ShelfWindow.Widen(shown, 1, row.Tiles.Count);
                    for (int i = near.Start; i < near.End; i++)
                        (i >= shown.Start && i < shown.End ? now : ahead).Add(row.Tiles[i]);
                }
                // Down is the likelier next step, so the row below comes before the row above.
                foreach (int r in new[] { last + 1, first - 1 })
                {
                    if (r < 0 || r >= _data.Count || spans[r].Height <= 0) continue;
                    var row = _data[r];
                    var near = ShelfWindow.Widen(ShelfWindow.TilesInView(row.Scroll.HorizontalOffset, row.Scroll.ViewportWidth, RowInset, row.Pitch, row.Tiles.Count), 1, row.Tiles.Count);
                    for (int i = near.Start; i < near.End; i++) ahead.Add(row.Tiles[i]);
                }
            }

            var keep = new HashSet<Tile>(now);
            keep.UnionWith(ahead);
            _visible.RemoveWhere(tile =>
            {
                if (keep.Contains(tile)) return false;
                tile.Artwork.Hide();
                return true;
            });
            int started = 0;
            foreach (var tile in now)
                if (_visible.Add(tile))
                {
                    ShowArt(tile);
                    started++;
                }
            // How many pictures in view had to be started here rather than ahead (a count, not ms): each lands a frame
            // or two later as a picture to upload.
            if (started > 0) FrameProbe.AddWork("shelf:art-in-view#", started);
            _ahead.Clear();
            foreach (var tile in ahead)
                if (!_visible.Contains(tile)) _ahead.Enqueue(tile);
            if (_ahead.Count > 0 || _headerAhead) QueueAhead();
            if (!_onScreenAsked && _data.Count > 0)
            {
                _onScreenAsked = true;
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                {
                    long first = FrameProbe.Stamp();
                    IsOnScreen(_row, _col);
                    FrameProbe.AddWorkSince("shelf:onscreen:first", first);
                });
            }
            FrameProbe.AddWorkSince("shelf:realize", t);
        }

        private static void ShowArt(Tile tile)
        {
            tile.Artwork.Show();
            tile.Glow.SetArt(tile.Artwork.Path);   // already resolved earlier: Show doesn't look it up again
        }

        /// <param name="afterGap">A turn has just run: the next waits <see cref="AheadGap"/> first.</param>
        private void QueueAhead(bool afterGap = false)
        {
            if (_aheadQueued) return;
            if (!afterGap)
            {
                _aheadQueued = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, RealizeAhead);
                return;
            }
            if (_aheadTimer == null)
            {
                _aheadTimer = DispatcherQueue.CreateTimer();
                _aheadTimer.Interval = AheadGap;
                _aheadTimer.IsRepeating = false;
                _aheadTimer.Tick += (_, _) =>
                {
                    _aheadQueued = false;
                    QueueAhead();
                };
            }
            _aheadQueued = true;
            _aheadTimer.Start();
        }

        /// <summary>Starts the art next to the view (UpdateArtwork), a few tiles per idle turn.</summary>
        private void RealizeAhead()
        {
            _aheadQueued = false;
            // Inactive: the next UpdateArtwork, when the shelves are back, works out again what is next to the view.
            if (!_active || !IsLoaded) return;
            long t = FrameProbe.Stamp();
            if (_headerAhead)
            {
                _headerAhead = false;
                if (_hasHeader && !_headerShown) ActivateHeader(true);
            }
            int started = 0;
            while (started < AheadPerTurn && _ahead.TryDequeue(out var tile))
                if (_visible.Add(tile))
                {
                    ShowArt(tile);
                    started++;
                }
            if (_ahead.Count > 0) QueueAhead(afterGap: true);
            FrameProbe.AddWorkSince("shelf:realize", t);
        }

        /// <summary>Refresh price / download badges in place.</summary>
        public void UpdateBadges(Func<StoreItem, ShelfBadge?> badge)
        {
            // Rows still to be built take their badges as they are now, too.
            _badge = badge;
            foreach (var row in _data)
                foreach (var tile in row.Tiles) tile.Badge.Update(badge(tile.Item));
        }

        /// <summary>
        /// The brushes all the tiles of one SetShelves share: the same colours, made once per build rather than three or
        /// four times per tile (a hundred-odd tiles on Game Pass). Taken from the palette as it is when the shelves are
        /// built, as each tile's own brushes were.
        /// </summary>
        private sealed class TileBrushes
        {
            internal readonly Brush Shade = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 1), EndPoint = new Windows.Foundation.Point(0, 0),
                GradientStops = { new GradientStop { Color = Palette.ShadeAt(0xE0), Offset = 0 }, new GradientStop { Color = Palette.ShadeAt(0), Offset = 1 } },
            };
            internal readonly Brush Placeholder = new SolidColorBrush(Palette.ArtPlaceholder);
            internal readonly Brush Badge = new SolidColorBrush(Palette.ShadeAt(Theming.Opacity.Badge));
            // A discount's pill is the accent, so a sale stands out from the prices and statuses around it.
            internal readonly Brush Sale = new SolidColorBrush(Palette.Accent);
            internal readonly Brush OnSale = new SolidColorBrush(Palette.TextOnAccent);
            internal readonly Brush Was = new SolidColorBrush(Palette.TextSecondary);
        }

        private Tile MakeTile(StoreItem item, ShelfBadge? badge, bool ranked, int? rank, TileBrushes brushes)
        {
            var art = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var title = new TextBlock { Text = item.Title, FontSize = TypeRamp.Body, FontWeight = TypeRamp.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 0, 10, 8), VerticalAlignment = VerticalAlignment.Bottom };
            var badgeView = MakeBadge(ranked ? VerticalAlignment.Bottom : VerticalAlignment.Top, brushes);
            badgeView.Update(badge);
            if (ranked)
            {
                title.HorizontalAlignment = HorizontalAlignment.Right;
                title.Margin = new Thickness(8, 0, 8, 36);
            }
            var shade = new Border { Height = 56, VerticalAlignment = VerticalAlignment.Bottom, Background = brushes.Shade };
            var inner = new Grid
            {
                CornerRadius = Shape.CornerMedium,
                Background = brushes.Placeholder,
                Children = { art, shade, title, badgeView.View },
            };
            if (rank is int number)
                inner.Children.Add(BadgeBox(new TextBlock { Text = number.ToString(), FontSize = TypeRamp.BodyLarge, FontWeight = TypeRamp.Bold }, VerticalAlignment.Top, brushes.Badge));
            double width = ranked ? CoverW : TileW;
            var tile = new Border
            {
                Width = width + 6, Height = (ranked ? CoverH : TileH) + 6, Padding = new Thickness(3), CornerRadius = Shape.CornerFocusRing,
                BorderThickness = Shape.FocusRingThicknessLarge, BorderBrush = NoRing, Child = inner,
            };
            // Same slot as the tile, inset by its 3 border and 3 padding to the visible card.
            var glow = new CardGlow();
            glow.Element.Width = tile.Width - 12;
            glow.Element.Height = tile.Height - 12;
            glow.Element.Margin = new Thickness(6);
            var url = ranked ? item.CoverUrl : item.WideUrl ?? item.CoverUrl;
            string cacheKey = ranked ? $"store_{item.Source}_{item.Id}_cover" : $"store_{item.Source}_{item.Id}_wide";
            bool useFallback = false;
            var artwork = new CardArtwork(
                () => item.OpensList || (ranked && rank == null) ? System.Threading.Tasks.Task.FromResult<string?>(null)
                    : ArtworkService.StoreArtAsync(url, item.Title, ranked ? ArtKind.Cover : ArtKind.Landscape, cacheKey, useFallback),
                (int)width * 2, image => art.Source = image,
                // The art fills the card inside its ring: decoded at the size it is drawn at, not at twice the card's width.
                fill: () => CardArtwork.Slot(inner));
            // Some store files download successfully but WinUI cannot decode them.
            art.ImageFailed += (_, _) =>
            {
                if (useFallback || art.Source == null) return;
                useFallback = true;
                artwork.Reload();
            };
            return new Tile(tile, item, badgeView, artwork, glow);
        }

        /// <summary>A tile's badge, empty and hidden until <see cref="BadgeView.Update"/> gives it something to say.</summary>
        private static BadgeView MakeBadge(VerticalAlignment alignment, TileBrushes brushes)
        {
            var sale = new TextBlock { FontSize = TypeRamp.BodySmall, FontWeight = TypeRamp.Bold, Foreground = brushes.OnSale };
            var saleBox = new Border
            {
                Child = sale, Background = brushes.Sale, CornerRadius = Shape.CornerSmall, Padding = new Thickness(7, 3, 7, 3),
                Visibility = Visibility.Collapsed,
            };
            var text = new TextBlock { FontSize = TypeRamp.BodySmall, FontWeight = TypeRamp.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            var was = new TextBlock
            {
                FontSize = TypeRamp.Label, Foreground = brushes.Was, VerticalAlignment = VerticalAlignment.Center,
                TextDecorations = Windows.UI.Text.TextDecorations.Strikethrough, Visibility = Visibility.Collapsed,
            };
            var box = new Border
            {
                Background = brushes.Badge, CornerRadius = Shape.CornerSmall, Padding = new Thickness(8, 3, 8, 3),
                Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { text, was } },
            };
            var view = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = alignment, Visibility = Visibility.Collapsed, Children = { saleBox, box },
            };
            return new BadgeView(view, saleBox, sale, box, text, was);
        }

        private static Border BadgeBox(TextBlock text, VerticalAlignment alignment, Brush background) => new()
        {
            Child = text, Background = background, CornerRadius = Shape.CornerSmall,
            Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = alignment, Visibility = text.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible,
        };

        public void SetRingVisible(bool visible)
        {
            _ringVisible = visible;
            UpdateRing(false);
        }

        private void UpdateRing(bool animate, bool scroll = true)
        {
            // Laps (frame probe): moving the ring and glow, telling the page the focused art changed (the ambient
            // backdrop), and scrolling the focused tile into view. Each press's shelf:step is mostly these.
            long t = FrameProbe.Stamp();
            _header?.SetRingVisible(_ringVisible && _inHeader);
            var ringedChip = _ringVisible && _inChips && _chip < _chips.Count ? _chips[_chip] : null;
            if (!ReferenceEquals(_ringedChip, ringedChip))
            {
                if (_ringedChip != null) _ringedChip.Ring.BorderBrush = NoRing;
                if (ringedChip != null)
                {
                    ringedChip.Ring.BorderBrush = RingBrush;
                    // Sideways along the chips; the page is at its top while the cursor is on them.
                    if (scroll) ringedChip.Ring.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = animate });
                }
                _ringedChip = ringedChip;
            }
            // Only the tile that had the ring and the one getting it change: re-brushing every tile on every move made
            // the whole page re-render.
            var ringed = _ringVisible ? FocusedTile : null;
            if (!ReferenceEquals(_ringed, ringed))
            {
                if (_ringed != null)
                {
                    _ringed.Border.BorderBrush = NoRing;
                    _ringed.Glow.SetFocused(false);
                }
                if (ringed != null)
                {
                    ringed.Border.BorderBrush = RingBrush;
                    ringed.Glow.SetFocused(true);
                }
                _ringed = ringed;
            }
            FrameProbe.AddWorkSince("shelf:ring", t);
            t = FrameProbe.Stamp();
            NotifyArt();
            FrameProbe.AddWorkSince("shelf:notify", t);
            if (scroll && !_inHeader && !_inChips && _row < _data.Count && _col < _data[_row].Tiles.Count)
            {
                t = FrameProbe.Stamp();
                var tile = _data[_row].Tiles[_col].Border;
                // Only scroll sideways when the tile is cut off, so landing on a row never shifts it.
                // The row reaches past the page margin on both sides; "visible" still means inside the margins.
                bool fullyVisible = false;
                double ratio = 0.1;
                try
                {
                    var rs = _data[_row].Scroll;
                    double x = tile.TransformToVisual(rs).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
                    fullyVisible = tile.ActualWidth > 0 && x >= RowInset && x + tile.ActualWidth <= rs.ActualWidth - RowInset;
                    // Rest where a 0.1 ratio put it before the row went edge to edge: 10% into the space between the margins.
                    double room = rs.ActualWidth - tile.ActualWidth;
                    if (room > 2 * RowInset) ratio = (RowInset + 0.1 * (room - 2 * RowInset)) / room;
                }
                catch { }
                tile.StartBringIntoView(new BringIntoViewOptions
                {
                    AnimationDesired = animate, VerticalAlignmentRatio = 0.3,
                    HorizontalAlignmentRatio = fullyVisible ? double.NaN : ratio,
                });
                FrameProbe.AddWorkSince("shelf:bring", t);
            }
        }

        /// <summary>Raises CurrentArtChanged when the focused card or its art file differs from last time.</summary>
        private void NotifyArt(bool force = false)
        {
            object? key = _inHeader ? _header : FocusedTile;
            var path = CurrentArtPath;
            if (!force && ReferenceEquals(key, _artKey) && path == _artPath) return;
            _artKey = key;
            _artPath = path;
            CurrentArtChanged?.Invoke();
        }

        /// <summary>Returns false when focus should leave the shelves (left edge / top).</summary>
        public bool Handle(PadButton b)
        {
            long t = FrameProbe.Stamp();
            try { return Step(b); }
            finally { FrameProbe.AddWorkSince("shelf:step", t); }
        }

        private bool Step(PadButton b)
        {
            if (_inChips) return StepChips(b);
            if (_inHeader && _header != null)
            {
                long h = FrameProbe.Stamp();
                double? above = b == PadButton.Up ? FocusX() : null;
                var exit = _header.Handle(b);
                FrameProbe.AddWorkSince("shelf:header-step", h);
                if (exit == FrontExit.Search)
                {
                    // Up from the top of the header: the chips when there are any, else out to the search bar.
                    if (_chips.Count == 0) return false;
                    _inHeader = false;
                    EnterChips(above);
                    UiSound.Play(ElementSoundKind.Focus);
                    UpdateRing(true);
                    return true;
                }
                if (exit == FrontExit.Shelves && _data.Count > 0)
                {
                    double? from = FocusX();
                    _inHeader = false;
                    EnterRow(0, from);
                    UiSound.Play(ElementSoundKind.Focus);
                    UpdateRing(true);
                }
                return true;
            }
            if (_data.Count == 0) return b is not (PadButton.Left or PadButton.Up);
            // Scrolled away with touch or the mouse? The highlight jumps to what's on screen first.
            long find = FrameProbe.Stamp();
            bool away = b is PadButton.Left or PadButton.Right or PadButton.Up or PadButton.Down && !IsOnScreen(_row, _col, timed: true);
            var onScreen = away ? FindOnScreen() : null;
            FrameProbe.AddWorkSince(away ? "shelf:find" : "shelf:onscreen", find);
            if (onScreen is (int vr, int vc))
            {
                _row = vr; _col = vc;
                UiSound.Play(ElementSoundKind.Focus);
                UpdateRing(true);
                return true;
            }
            switch (b)
            {
                case PadButton.Left when _col > 0: _col--; break;
                case PadButton.Left: return false;
                case PadButton.Right when _col < _data[_row].Tiles.Count - 1: _col++; break;
                case PadButton.Up when _row > 0: EnterRow(_row - 1, FocusX()); break;
                case PadButton.Up when _hasHeader:
                    // Read the tile's place before the page scrolls back to the top; sideways it stays the same.
                    if (FocusX() is double x) _header?.EnterFromBelow(x, _scroll);
                    _inHeader = true;
                    if (_scroll.VerticalOffset > 0)
                    {
                        // The header is about to slide in: its art shows from the glide's first frame, as it did when each frame checked.
                        _glidingToHeader = true;
                        if (!_headerShown) ActivateHeader(true);
                    }
                    ScrollToHeader(animate: true);
                    break;
                case PadButton.Up when _chips.Count > 0:
                    // No header (search results over the shelves): the chips are what is above the top row.
                    EnterChips(FocusX());
                    ScrollToHeader(animate: true);
                    break;
                case PadButton.Up: return false;
                case PadButton.Down when _row < _data.Count - 1 || _built < _toBuild.Count:
                    // A row the idle turns haven't built yet (Down just after the shelves landed): built now, never a lost press.
                    while (_row >= _data.Count - 1 && _built < _toBuild.Count) BuildRow();
                    if (_row >= _data.Count - 1) return true;
                    EnterRow(_row + 1, FocusX());
                    break;
                case PadButton.A when Current != null: Activated?.Invoke(Current); return true;
                default: return true;
            }
            long sound = FrameProbe.Stamp();
            UiSound.Play(ElementSoundKind.Focus);
            FrameProbe.AddWorkSince("shelf:sound", sound);
            UpdateRing(true);
            return true;
        }

        /// <summary>On the chips: left and right along them, A opens one, down to the header or the top row, up out to the search bar.</summary>
        private bool StepChips(PadButton b)
        {
            switch (b)
            {
                case PadButton.Left when _chip > 0: _chip--; break;
                case PadButton.Left: return false;
                case PadButton.Right when _chip < _chips.Count - 1: _chip++; break;
                case PadButton.Up: return false;
                case PadButton.Down when _hasHeader && _header != null:
                    double? x = FocusX();
                    _inChips = false;
                    _inHeader = true;
                    if (x is double at) _header.EnterFromAbove(at, _scroll);
                    break;
                case PadButton.Down when _data.Count > 0:
                    double? chipX = FocusX();
                    _inChips = false;
                    EnterRow(0, chipX);
                    break;
                case PadButton.A when _chip < _chips.Count: ChipActivated?.Invoke(_chip); return true;
                default: return true;
            }
            UiSound.Play(ElementSoundKind.Focus);
            UpdateRing(true);
            return true;
        }

        /// <summary>Moves the cursor up onto the chips: the one nearest <paramref name="x"/> across the page, or the one it was on last.</summary>
        private void EnterChips(double? x)
        {
            _inChips = true;
            if (x is not double target) return;
            double nearest = double.MaxValue;
            for (int i = 0; i < _chips.Count; i++)
            {
                if (CenterX(_chips[i].Ring) is not double center) break;
                double distance = Math.Abs(center - target);
                // Chips run left to right, so once they start getting further away the nearest has been found.
                if (distance >= nearest) break;
                nearest = distance;
                _chip = i;
            }
        }

        /// <summary>Where the focused card's centre is across the page, so a vertical move can stay in line with it.</summary>
        private double? FocusX()
        {
            if (_inChips) return _chip < _chips.Count ? CenterX(_chips[_chip].Ring) : null;
            if (_inHeader) return _header?.SelectedCenterX(_scroll);
            if (_row >= _data.Count || _col >= _data[_row].Tiles.Count) return null;
            return CenterX(_data[_row].Tiles[_col].Border);
        }

        private double? CenterX(FrameworkElement tile)
        {
            if (tile.ActualWidth <= 0) return null;
            try { return tile.TransformToVisual(_scroll).TransformPoint(new Point(tile.ActualWidth / 2, 0)).X; }
            catch { return null; }
        }

        /// <summary>
        /// Moving to another row lands on the game nearest the one focus came from; the row stays scrolled where it
        /// was left. Without a position to line up with, it lands on the row's leftmost visible tile.
        /// </summary>
        private void EnterRow(int row, double? from)
        {
            _row = row;
            _col = 0;
            var r = _data[row];
            double nearest = double.MaxValue;
            for (int c = 0; c < r.Tiles.Count; c++)
            {
                var tile = r.Tiles[c].Border;
                if (tile.ActualWidth <= 0) break;
                if (from is double target)
                {
                    if (CenterX(tile) is not double center) break;
                    double distance = Math.Abs(center - target);
                    // Tiles run left to right, so once they start getting further away the nearest has been found.
                    if (distance >= nearest) break;
                    nearest = distance;
                    _col = c;
                    continue;
                }
                try
                {
                    double x = tile.TransformToVisual(r.Scroll).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
                    if (x - RowInset >= -tile.ActualWidth / 2) { _col = c; break; }
                }
                catch { break; }
            }
        }

        /// <summary>Whether a tile is (at least half) inside both the page's and its row's visible area.</summary>
        /// <param name="timed">A press's own check (Step): its two halves are timed apart (shelf:onscreen:row / :page).</param>
        private bool IsOnScreen(int row, int col, bool timed = false)
        {
            if (row >= _data.Count || col >= _data[row].Tiles.Count) return false;
            var tile = _data[row].Tiles[col].Border;
            if (tile.ActualWidth <= 0 || _scroll.ActualHeight <= 0) return true;   // not laid out yet: nothing to correct
            try
            {
                long t = timed ? FrameProbe.Stamp() : 0;
                var inRow = tile.TransformToVisual(_data[row].Scroll).TransformPoint(new Windows.Foundation.Point(tile.ActualWidth / 2, 0));
                if (timed)
                {
                    FrameProbe.AddWorkSince("shelf:onscreen:row", t);
                    t = FrameProbe.Stamp();
                }
                var inPage = tile.TransformToVisual(_scroll).TransformPoint(new Windows.Foundation.Point(0, tile.ActualHeight / 2));
                if (timed) FrameProbe.AddWorkSince("shelf:onscreen:page", t);
                // Both scrollers reach past what counts as on screen (see Bleed / GlowTop).
                return inRow.X >= RowInset && inRow.X <= _data[row].Scroll.ActualWidth - RowInset && inPage.Y >= GlowTop && inPage.Y <= _scroll.ActualHeight;
            }
            catch { return true; }
        }

        /// <summary>The first tile on screen: the top visible row, its leftmost visible tile.</summary>
        private (int Row, int Col)? FindOnScreen()
        {
            for (int r = 0; r < _data.Count; r++)
                for (int c = 0; c < _data[r].Tiles.Count; c++)
                    if (IsOnScreen(r, c)) return (r, c);
            return null;
        }
    }
}
