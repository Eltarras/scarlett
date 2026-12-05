using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;

namespace Scarlett.Controls
{
    /// <summary>A small store logo shown in a tile's corner.</summary>
    public sealed class StoreIcon : INotifyPropertyChanged
    {
        private ImageSource? _image;
        public ImageSource? Image
        {
            get => _image;
            set { _image = value; PropertyChanged?.Invoke(this, new(nameof(Image))); }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>A tile in a <see cref="CoverGrid"/>.</summary>
    public sealed class CoverItem : INotifyPropertyChanged
    {
        private ImageSource? _art;
        private CardArtwork? _artwork;
        internal Func<Task<string?>>? Artwork { get; init; }
        internal int DecodeWidth { get; init; } = 300;

        public string Title { get; init; } = "";
        private readonly Stretch _artStretch = Stretch.UniformToFill;
        public Stretch ArtStretch { get => Shaped ? Stretch.Uniform : _artStretch; init => _artStretch = value; }
        /// <summary>
        /// Set for an emulated game shown as its cartridge or case: the art is the tile, an image with its own outline,
        /// shown whole on a clear background, with a focus ring that follows the outline.
        /// </summary>
        internal Scarlett.Services.Library.CartridgeTemplate? Cartridge { get; init; }
        private bool Shaped => Cartridge != null;
        private static readonly Brush TileSurface = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0x2A, 0x2E, 0x31));
        private static readonly Brush NoSurface = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
        /// <summary>The tile's own rectangle, which a shaped tile drops once its art is in.</summary>
        public Brush Surface => Shaped && _art != null ? NoSurface : TileSurface;
        public Visibility TitleVisibility => Shaped && _art != null ? Visibility.Collapsed : Visibility.Visible;
        private string _badge = "";
        public string Badge
        {
            get => _badge;
            set
            {
                if (_badge == value) return;
                _badge = value;
                PropertyChanged?.Invoke(this, new(nameof(Badge)));
                PropertyChanged?.Invoke(this, new(nameof(BadgeVisibility)));
            }
        }
        /// <summary>Segoe Fluent glyph for tiles without art (e.g. "Add game").</summary>
        public string Icon { get; init; } = "";
        public object? Tag { get; init; }
        /// <summary>1 normally; lower for games that aren't installed.</summary>
        public double Opacity { get; init; } = 1;
        public List<StoreIcon> StoreIcons { get; init; } = new();
        public string StoresText { get; init; } = "";
        public Visibility StoresVisibility => StoresText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        internal Action<CoverItem>? Tapped { get; set; }

        public Visibility BadgeVisibility => Badge.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        public Visibility IconVisibility => Icon.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        public HorizontalAlignment TitleAlignment => Icon.Length > 0 ? HorizontalAlignment.Center : HorizontalAlignment.Left;

        public ImageSource? Art
        {
            get => _art;
            set
            {
                bool shown = _art != null;
                _art = value;
                PropertyChanged?.Invoke(this, new(nameof(Art)));
                if (!Shaped || shown == (value != null)) return;
                PropertyChanged?.Invoke(this, new(nameof(Surface)));
                PropertyChanged?.Invoke(this, new(nameof(TitleVisibility)));
            }
        }

        internal void ShowArtwork()
        {
            if (Artwork != null) (_artwork ??= new CardArtwork(Artwork, DecodeWidth, image => Art = image)).Show();
        }

        internal void HideArtwork() => _artwork?.Hide();

        public void OnTapped() => Tapped?.Invoke(this);

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>
    /// A controller-driven cover grid (Library, Game Pass, Store) with a focus ring that glides between covers.
    /// </summary>
    public sealed partial class CoverGrid : UserControl
    {
        private const double RingSpeed = 18;
        private const double CardInsets = 12; // Six pixels on each side inside the focus ring.
        private List<CoverItem> _items = new();
        private readonly Dictionary<UIElement, CoverItem> _realized = new();
        private bool _active = true, _bringPending;
        private readonly Stopwatch _clock = new();
        private bool _animating, _snap = true;
        private Rect _ring;
        private double _artAspectRatio;
        private readonly CartridgeRing _shapeRing = new();

        public int Columns { get; set; } = 6;
        public int Index { get; private set; }
        public IReadOnlyList<CoverItem> Items => _items;
        public CoverItem? Current => Index < _items.Count ? _items[Index] : null;

        /// <summary>A pressed (or a focused tile tapped).</summary>
        public event Action<CoverItem>? Activated;

        public CoverGrid()
        {
            InitializeComponent();
            Repeater.ElementPrepared += (_, e) =>
            {
                if ((uint)e.Index >= (uint)_items.Count) return;
                var item = _items[e.Index];
                _realized[e.Element] = item;
                if (_active && IsLoaded) item.ShowArtwork();
                if (e.Index == Index) Kick();
            };
            Repeater.ElementClearing += (_, e) =>
            {
                if (_realized.Remove(e.Element, out var item)) item.HideArtwork();
                if (item == Current) HideRing();
            };
            Loaded += (_, _) => Resume();
            Unloaded += (_, _) => Suspend();
            Repeater.SizeChanged += (_, _) => Kick();
            Ring.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(200) };
            _shapeRing.Element.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(200) };
            Overlay.Children.Add(_shapeRing.Element);
            SizeChanged += (_, e) =>
            {
                if (_artAspectRatio > 0) SizeAspectColumns(e.NewSize.Width);
                _snap = true;
                Kick();
            };
            Scroll.ViewChanged += (_, _) => Kick();
        }

        private bool _ringVisible = true;

        /// <param name="keepArtwork">
        /// Inactive but likely back soon (another tab while Scarlett is in front): keep the decoded covers, so coming back
        /// doesn't decode them all again in one go. They're released once it's called without this.
        /// </param>
        internal void SetActive(bool active, bool keepArtwork = false)
        {
            if (_active == active)
            {
                if (!active && !keepArtwork) HideRealizedArtwork();
                return;
            }
            _active = active;
            if (active && IsLoaded) Resume();
            else Suspend(keepArtwork);
        }

        private void HideRealizedArtwork()
        {
            foreach (var item in _realized.Values) item.HideArtwork();
        }

        private void Resume()
        {
            if (!_active) return;
            foreach (var item in _realized.Values) item.ShowArtwork();
            if (_bringPending) QueueBringIntoView();
            Kick();
        }

        private void Suspend(bool keepArtwork = false)
        {
            if (!keepArtwork) HideRealizedArtwork();
            StopRendering();
            _snap = true;
        }

        private void QueueBringIntoView() => DispatcherQueue.TryEnqueue(() =>
        {
            if (!_active || !IsLoaded || !_bringPending) return;
            _bringPending = false;
            BringIntoView(false);
        });

        /// <summary>Hide the focus ring while controller focus is elsewhere (rail, header).</summary>
        public void SetRingVisible(bool visible)
        {
            if (_ringVisible == visible) return;
            _ringVisible = visible;
            if (visible) Kick();
            else { HideRing(); StopRendering(); _snap = true; }
        }

        public void SetColumns(int columns, double minWidth, double minHeight)
        {
            Columns = columns;
            _artAspectRatio = 0;
            Layout.MaximumRowsOrColumns = columns;
            Layout.ItemsStretch = UniformGridLayoutItemsStretch.Fill;
            Layout.MinItemWidth = minWidth;
            Layout.MinItemHeight = minHeight;
        }

        public void SetAspectColumns(int columns, double aspectRatio)
        {
            Columns = columns;
            _artAspectRatio = aspectRatio;
            Layout.MaximumRowsOrColumns = columns;
            Layout.ItemsStretch = UniformGridLayoutItemsStretch.None;
            SizeAspectColumns(ActualWidth);
        }

        private void SizeAspectColumns(double width)
        {
            double cellWidth = Math.Floor((width - Layout.MinColumnSpacing * (Columns - 1)) / Columns);
            if (cellWidth <= CardInsets) return;
            Layout.MinItemWidth = cellWidth;
            Layout.MinItemHeight = (cellWidth - CardInsets) / _artAspectRatio + CardInsets;
        }

        public void SetItems(IEnumerable<CoverItem> items, string emptyText, object? focusTag = null)
        {
            foreach (var old in _realized.Values) old.HideArtwork();
            _realized.Clear();
            _items = items.ToList();
            int focus = 0;
            for (int i = 0; i < _items.Count; i++)
            {
                _items[i].Tapped = OnTileTapped;
                if (focusTag != null && Equals(_items[i].Tag, focusTag)) focus = i;
            }
            Index = focus;
            EmptyText.Text = emptyText;
            EmptyText.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            HideRing();
            _snap = true;
            Repeater.ItemsSource = _items;
            _bringPending = true;
            if (_active && IsLoaded) QueueBringIntoView();
        }

        private void OnTileTapped(CoverItem item)
        {
            int i = _items.IndexOf(item);
            if (i == Index) Activated?.Invoke(item);
            else SetIndex(i);
        }

        public bool Handle(PadButton b)
        {
            switch (b)
            {
                case PadButton.Left when Index % Columns > 0: return SetIndex(Index - 1);
                case PadButton.Right when Index % Columns < Columns - 1: return SetIndex(Index + 1);
                case PadButton.Up: return SetIndex(Index - Columns);
                case PadButton.Down: return SetIndex(Math.Min(Index + Columns, _items.Count - 1));
                case PadButton.A when Current != null: Activated?.Invoke(Current); return true;
            }
            return false;
        }

        public bool SetIndex(int i)
        {
            if (i < 0 || i >= _items.Count || i == Index) return false;
            Index = i;
            UiSound.Play(ElementSoundKind.Focus);
            BringIntoView(true);
            return true;
        }

        public void BringIntoView(bool animate)
        {
            if (!_active || !IsLoaded || Index >= _items.Count) return;
            try
            {
                // Prefer the realized tile; creating one can fail while the repeater is mid-refresh.
                var el = Repeater.TryGetElement(Index) ?? Repeater.GetOrCreateElement(Index);
                el.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = animate, VerticalAlignmentRatio = 0.35 });
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Cover] bring into view skipped: {ex.Message}");
            }
            Kick();
        }

        // ── Ring animation (runs only while moving) ─────────────────────

        private void Kick()
        {
            if (_animating || !_active || !IsLoaded || !_ringVisible || _items.Count == 0) return;
            _animating = true;
            _clock.Restart();
            CompositionTarget.Rendering += OnFrame;
        }

        private void OnFrame(object? sender, object e)
        {
            double dt = Math.Min(_clock.Elapsed.TotalSeconds, 0.05);
            _clock.Restart();
            if (!Step(dt)) StopRendering();
        }

        private void StopRendering()
        {
            if (!_animating) return;
            CompositionTarget.Rendering -= OnFrame;
            _animating = false;
        }

        private void HideRing()
        {
            Ring.Opacity = 0;
            _shapeRing.Element.Opacity = 0;
        }

        private static bool Approach(ref double v, double t, double k)
        {
            double d = t - v;
            if (Math.Abs(d) < 0.3) { v = t; return false; }
            v += d * k;
            return true;
        }

        private bool Step(double dt)
        {
            if (Index >= _items.Count) return false;
            if (Repeater.TryGetElement(Index) is not FrameworkElement el || el.ActualWidth == 0)
            {
                HideRing();
                return false;
            }
            Point p;
            try { p = el.TransformToVisual(Overlay).TransformPoint(new Point(0, 0)); }
            catch { return false; } // not in the visual tree yet
            if (_items[Index].Cartridge is { } cartridge)
            {
                // A cartridge or case: the ring follows its outline. It sits where the image is, inside the tile's margin.
                double boxW = el.ActualWidth - CardInsets, boxH = el.ActualHeight - CardInsets;
                double scale = Math.Min(boxW / cartridge.Width, boxH / cartridge.Height);
                double rw = cartridge.Width * scale, rh = cartridge.Height * scale;
                _ring = new Rect(p.X, p.Y, el.ActualWidth, el.ActualHeight);
                _snap = false;
                _shapeRing.Show(cartridge, rw);
                Canvas.SetLeft(_shapeRing.Element, p.X + (el.ActualWidth - rw) / 2);
                Canvas.SetTop(_shapeRing.Element, p.Y + (el.ActualHeight - rh) / 2);
                _shapeRing.Element.Width = rw;
                _shapeRing.Element.Height = rh;
                _shapeRing.Element.Opacity = 1;
                Ring.Opacity = 0;
                return false;
            }
            _shapeRing.Element.Opacity = 0;
            double k = _snap ? 1 : 1 - Math.Exp(-RingSpeed * dt);
            _snap = false;
            double x = _ring.X, y = _ring.Y, w = _ring.Width, h = _ring.Height;
            bool moving = Approach(ref x, p.X, k) | Approach(ref y, p.Y, k) | Approach(ref w, el.ActualWidth, k) | Approach(ref h, el.ActualHeight, k);
            _ring = new Rect(x, y, w, h);
            Canvas.SetLeft(Ring, x);
            Canvas.SetTop(Ring, y);
            Ring.Width = w;
            Ring.Height = h;
            Ring.Opacity = 1;
            return moving;
        }
    }
}
