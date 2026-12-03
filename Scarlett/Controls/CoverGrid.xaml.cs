using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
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

        public string Title { get; init; } = "";
        public Stretch ArtStretch { get; init; } = Stretch.UniformToFill;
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
            set { _art = value; PropertyChanged?.Invoke(this, new(nameof(Art))); }
        }

        /// <summary>Load art from a local file path (or http URL) off the UI thread's critical path.</summary>
        public void SetArt(string? pathOrUrl, int decodeWidth = 300)
        {
            if (string.IsNullOrEmpty(pathOrUrl)) return;
            try { Art = new BitmapImage { UriSource = new Uri(pathOrUrl), DecodePixelWidth = decodeWidth }; }
            catch (Exception ex) { DebugLogger.Log($"[Cover] art failed for {Title}: {ex.Message}"); }
        }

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
        private readonly ObservableCollection<CoverItem> _items = new();
        private readonly Stopwatch _clock = new();
        private bool _animating, _snap = true;
        private Rect _ring;
        private double _artAspectRatio;

        public int Columns { get; set; } = 6;
        public int Index { get; private set; }
        public IReadOnlyList<CoverItem> Items => _items;
        public CoverItem? Current => Index < _items.Count ? _items[Index] : null;

        /// <summary>A pressed (or a focused tile tapped).</summary>
        public event Action<CoverItem>? Activated;

        public CoverGrid()
        {
            InitializeComponent();
            Repeater.ItemsSource = _items;
            Ring.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(200) };
            SizeChanged += (_, e) =>
            {
                if (_artAspectRatio > 0) SizeAspectColumns(e.NewSize.Width);
                _snap = true;
                Kick();
            };
            Scroll.ViewChanged += (_, _) => Kick();
        }

        private bool _ringVisible = true;

        /// <summary>Hide the focus ring while controller focus is elsewhere (rail, header).</summary>
        public void SetRingVisible(bool visible)
        {
            _ringVisible = visible;
            Ring.Opacity = visible && _items.Count > 0 ? 1 : 0;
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
            _items.Clear();
            int focus = 0;
            foreach (var i in items)
            {
                i.Tapped = OnTileTapped;
                if (focusTag != null && Equals(i.Tag, focusTag)) focus = _items.Count;
                _items.Add(i);
            }
            Index = focus;
            EmptyText.Text = emptyText;
            EmptyText.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Ring.Opacity = _items.Count == 0 || !_ringVisible ? 0 : 1;
            _snap = true;
            DispatcherQueue.TryEnqueue(() => BringIntoView(false));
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
            if (Index >= _items.Count) return;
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
            if (_animating) return;
            _animating = true;
            _clock.Restart();
            CompositionTarget.Rendering += OnFrame;
        }

        private void OnFrame(object? sender, object e)
        {
            double dt = Math.Min(_clock.Elapsed.TotalSeconds, 0.05);
            _clock.Restart();
            if (!Step(dt))
            {
                CompositionTarget.Rendering -= OnFrame;
                _animating = false;
            }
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
            if (Repeater.TryGetElement(Index) is not FrameworkElement el || el.ActualWidth == 0) return _snap;
            Point p;
            try { p = el.TransformToVisual(Overlay).TransformPoint(new Point(0, 0)); }
            catch { return _snap; } // not in the visual tree yet
            double k = _snap ? 1 : 1 - Math.Exp(-RingSpeed * dt);
            _snap = false;
            double x = _ring.X, y = _ring.Y, w = _ring.Width, h = _ring.Height;
            bool moving = Approach(ref x, p.X, k) | Approach(ref y, p.Y, k) | Approach(ref w, el.ActualWidth, k) | Approach(ref h, el.ActualHeight, k);
            _ring = new Rect(x, y, w, h);
            Canvas.SetLeft(Ring, x);
            Canvas.SetTop(Ring, y);
            Ring.Width = w;
            Ring.Height = h;
            return moving;
        }
    }
}
