using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Scarlett.Controls
{
    /// <summary>
    /// Store shelves: titled horizontal rows of wide game tiles, scrolled vertically.
    /// Controller: up/down between shelves, left/right along a shelf, A opens the game.
    /// </summary>
    public sealed class ShelfView : Grid
    {
        private const double TileW = 300, TileH = 169;

        private sealed class Row
        {
            public required Shelf Shelf;
            public required ScrollViewer Scroll;
            public readonly List<(Border Tile, StoreItem Item, TextBlock Badge)> Tiles = new();
        }

        private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollMode = ScrollMode.Disabled };
        private readonly StackPanel _rows = new() { Spacing = 18, Padding = new Thickness(6, 0, 6, 24) };
        private readonly TextBlock _empty = new() { FontSize = 16, Opacity = 0.75, TextWrapping = TextWrapping.WrapWholeWords, Margin = new Thickness(6, 30, 6, 0), Visibility = Visibility.Collapsed };
        private readonly List<Row> _data = new();
        private int _row, _col;
        private bool _ringVisible = true;

        public event Action<StoreItem>? Activated;
        public StoreItem? Current => _row < _data.Count && _col < _data[_row].Tiles.Count ? _data[_row].Tiles[_col].Item : null;

        public ShelfView()
        {
            _scroll.Content = _rows;
            Children.Add(_scroll);
            Children.Add(_empty);
        }

        public void SetShelves(IEnumerable<Shelf> shelves, string emptyText, Func<StoreItem, string?> badge)
        {
            _rows.Children.Clear();
            _data.Clear();
            foreach (var shelf in shelves)
            {
                if (shelf.Items.Count == 0) continue;
                var tiles = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Padding = new Thickness(0, 4, 0, 4) };
                var hs = new ScrollViewer
                {
                    Content = tiles, HorizontalScrollMode = ScrollMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                    VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                };
                var row = new Row { Shelf = shelf, Scroll = hs };
                int r = _data.Count;
                for (int i = 0; i < shelf.Items.Count; i++)
                {
                    var item = shelf.Items[i];
                    var (tile, badgeText) = MakeTile(item, badge(item));
                    int c = i;
                    tile.Tapped += (_, _) =>
                    {
                        if (_row == r && _col == c) Activated?.Invoke(item);
                        else { _row = r; _col = c; UpdateRing(true); }
                    };
                    tiles.Children.Add(tile);
                    row.Tiles.Add((tile, item, badgeText));
                }
                _rows.Children.Add(new TextBlock { Text = shelf.Title, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 6, 0, 0) });
                _rows.Children.Add(hs);
                _data.Add(row);
            }
            _row = Math.Min(_row, Math.Max(0, _data.Count - 1));
            _col = _data.Count == 0 ? 0 : Math.Min(_col, _data[_row].Tiles.Count - 1);
            _empty.Text = emptyText;
            _empty.Visibility = _data.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateRing(false);
        }

        /// <summary>Refresh price / download badges in place.</summary>
        public void UpdateBadges(Func<StoreItem, string?> badge)
        {
            foreach (var row in _data)
                foreach (var (_, item, text) in row.Tiles)
                {
                    var b = badge(item);
                    text.Text = b ?? "";
                    ((FrameworkElement)text.Parent).Visibility = string.IsNullOrEmpty(b) ? Visibility.Collapsed : Visibility.Visible;
                }
        }

        private (Border, TextBlock) MakeTile(StoreItem item, string? badge)
        {
            var art = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var title = new TextBlock { Text = item.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 0, 10, 8), VerticalAlignment = VerticalAlignment.Bottom };
            var badgeText = new TextBlock { Text = badge ?? "", FontSize = 12, FontWeight = FontWeights.SemiBold };
            var badgeBox = new Border
            {
                Child = badgeText, Background = new SolidColorBrush(ColorHelper.FromArgb(0xD9, 0, 0, 0)), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Visibility = string.IsNullOrEmpty(badge) ? Visibility.Collapsed : Visibility.Visible,
            };
            var shade = new Border
            {
                Height = 56, VerticalAlignment = VerticalAlignment.Bottom,
                Background = new LinearGradientBrush
                {
                    StartPoint = new Windows.Foundation.Point(0, 1), EndPoint = new Windows.Foundation.Point(0, 0),
                    GradientStops = { new GradientStop { Color = ColorHelper.FromArgb(0xE0, 0, 0, 0), Offset = 0 }, new GradientStop { Color = ColorHelper.FromArgb(0, 0, 0, 0), Offset = 1 } },
                },
            };
            var inner = new Grid
            {
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(ColorHelper.FromArgb(255, 0x2A, 0x2E, 0x31)),
                Children = { art, shade, title, badgeBox },
            };
            var tile = new Border
            {
                Width = TileW + 6, Height = TileH + 6, Padding = new Thickness(3), CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(3), BorderBrush = new SolidColorBrush(Colors.Transparent), Child = inner,
            };
            var url = item.WideUrl ?? item.CoverUrl;
            var cacheKey = $"store_{item.Source}_{item.Id}_wide";
            bool fellBack = false;
            void Load(bool skipStore) =>
                _ = ArtworkService.StoreArtAsync(url, item.Title, ArtKind.Landscape, cacheKey, skipStore).ContinueWith(t => DispatcherQueue.TryEnqueue(() =>
                {
                    if (t.Result != null) art.Source = new BitmapImage { UriSource = new Uri(t.Result), DecodePixelWidth = 600 };
                }), TaskScheduler.Default);
            // The store's image downloaded but won't render: use SteamGridDB instead.
            art.ImageFailed += (_, _) => { if (!fellBack) { fellBack = true; Load(skipStore: true); } };
            Load(skipStore: false);
            return (tile, badgeText);
        }

        public void SetRingVisible(bool visible)
        {
            _ringVisible = visible;
            UpdateRing(false);
        }

        private void UpdateRing(bool animate)
        {
            for (int r = 0; r < _data.Count; r++)
                for (int c = 0; c < _data[r].Tiles.Count; c++)
                    _data[r].Tiles[c].Tile.BorderBrush = new SolidColorBrush(_ringVisible && r == _row && c == _col ? Colors.White : Colors.Transparent);
            if (_row < _data.Count && _col < _data[_row].Tiles.Count)
            {
                var tile = _data[_row].Tiles[_col].Tile;
                // Only scroll sideways when the tile is cut off, so landing on a row never shifts it.
                bool fullyVisible = false;
                try
                {
                    var rs = _data[_row].Scroll;
                    double x = tile.TransformToVisual(rs).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
                    fullyVisible = tile.ActualWidth > 0 && x >= 0 && x + tile.ActualWidth <= rs.ActualWidth;
                }
                catch { }
                tile.StartBringIntoView(new BringIntoViewOptions
                {
                    AnimationDesired = animate, VerticalAlignmentRatio = 0.3,
                    HorizontalAlignmentRatio = fullyVisible ? double.NaN : 0.1,
                });
            }
        }

        /// <summary>Returns false when focus should leave the shelves (left edge / top).</summary>
        public bool Handle(PadButton b)
        {
            if (_data.Count == 0) return b is not (PadButton.Left or PadButton.Up);
            // Scrolled away with touch or the mouse? The highlight jumps to what's on screen first.
            if (b is PadButton.Left or PadButton.Right or PadButton.Up or PadButton.Down && !IsOnScreen(_row, _col) && FindOnScreen() is (int vr, int vc))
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
                case PadButton.Up when _row > 0: EnterRow(_row - 1); break;
                case PadButton.Up: return false;
                case PadButton.Down when _row < _data.Count - 1: EnterRow(_row + 1); break;
                case PadButton.A when Current != null: Activated?.Invoke(Current); return true;
                default: return true;
            }
            UiSound.Play(ElementSoundKind.Focus);
            UpdateRing(true);
            return true;
        }

        /// <summary>Moving to another row lands on its leftmost visible tile; the row stays scrolled where it was left.</summary>
        private void EnterRow(int row)
        {
            _row = row;
            _col = 0;
            var r = _data[row];
            for (int c = 0; c < r.Tiles.Count; c++)
            {
                var tile = r.Tiles[c].Tile;
                if (tile.ActualWidth <= 0) break;
                try
                {
                    double x = tile.TransformToVisual(r.Scroll).TransformPoint(new Windows.Foundation.Point(0, 0)).X;
                    if (x >= -tile.ActualWidth / 2) { _col = c; break; }
                }
                catch { break; }
            }
        }

        /// <summary>Whether a tile is (at least half) inside both the page's and its row's visible area.</summary>
        private bool IsOnScreen(int row, int col)
        {
            if (row >= _data.Count || col >= _data[row].Tiles.Count) return false;
            var tile = _data[row].Tiles[col].Tile;
            if (tile.ActualWidth <= 0 || _scroll.ActualHeight <= 0) return true;   // not laid out yet: nothing to correct
            try
            {
                var inRow = tile.TransformToVisual(_data[row].Scroll).TransformPoint(new Windows.Foundation.Point(tile.ActualWidth / 2, 0));
                var inPage = tile.TransformToVisual(_scroll).TransformPoint(new Windows.Foundation.Point(0, tile.ActualHeight / 2));
                return inRow.X >= 0 && inRow.X <= _data[row].Scroll.ActualWidth && inPage.Y >= 0 && inPage.Y <= _scroll.ActualHeight;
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
