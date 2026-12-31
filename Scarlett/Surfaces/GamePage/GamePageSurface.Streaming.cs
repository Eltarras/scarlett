using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.HostApi;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Services.Streaming;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The game page's streaming (Experimental): the one-press Stream button when a route is detected, and Play on…, which
    /// lists playing here and every streaming route, detected or worth trying. The main button stays this device's; it
    /// streams only when the title has no copy for it, or is on the player's Xbox alone (GamePageViewModel). With streaming off none of it is built. A stream
    /// starts through the loading screen like a game (LaunchSurface.Stream).
    /// </summary>
    internal sealed partial class GamePageSurface
    {
        /// <summary>The two buttons; null until the first page shown with streaming on.</summary>
        private Border? _streamButton, _playOnButton;
        private TextBlock _streamText = null!;
        private FontIcon _streamIcon = null!;

        /// <summary>Builds the two buttons into the row (Stream before the store picker, Play on… after it) and registers them.</summary>
        private void BuildStreamButtons()
        {
            _streamButton = StreamingButton("\uE7FC", out _streamIcon, out _streamText);
            _playOnButton = StreamingButton("\uE8AB", out _, out var playOn);
            playOn.Text = L10n.Get("PlayOn");
            _streamButton.Tapped += (_, _) => StreamQuick();
            _playOnButton.Tapped += (_, _) => OpenPlayOn();
            var row = ((StackPanel)GpStore.Parent).Children;
            row.Insert(row.IndexOf(GpStore), _streamButton);
            row.Insert(row.IndexOf(GpStore) + 1, _playOnButton);
            GamePageViewModel.AddStreamButtons(_registry, ShellContributions.GamePageActions,
                new GamePageAction<Border>(_streamButton, StreamQuick), new GamePageAction<Border>(_playOnButton, OpenPlayOn));
            _host.Lifetime.On(() => StreamRoutes.Changed += StreamsChanged, () => StreamRoutes.Changed -= StreamsChanged, "StreamRoutes.Changed");
        }

        /// <summary>A button like Update's (GpUpdate in ShellPage.xaml): an icon and a label.</summary>
        private static Border StreamingButton(string glyph, out FontIcon icon, out TextBlock label)
        {
            icon = new FontIcon { Glyph = glyph, FontSize = TypeRamp.Subtitle };
            label = new TextBlock { FontWeight = TypeRamp.SemiBold, FontSize = TypeRamp.Subtitle, VerticalAlignment = VerticalAlignment.Center };
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(icon);
            content.Children.Add(label);
            return new Border
            {
                Height = 54, Padding = new Thickness(18, 0, 18, 0), CornerRadius = Shape.CornerLarge,
                Background = Palette.PaintAlpha(Palette.OverlayLight, 36), BorderThickness = Shape.FocusRingThicknessLarge,
                BorderBrush = NoRing, Child = content, Visibility = Visibility.Collapsed,
            };
        }

        /// <summary>A game's page opened: what it can be streamed from is looked up, when that wasn't done lately.</summary>
        private void LookForStreams()
        {
            if (StreamRoutes.On && StreamTitles.From(_model.Entry, _model.Product) is { IsGame: true }) StreamRoutes.RefreshSoon();
        }

        /// <summary>Something new was found (another thread): the open page offers what it has now.</summary>
        private void StreamsChanged() => DispatcherQueue.TryEnqueue(() =>
        {
            if (_model.IsOpen && !_host.Launching) Refresh();
        });

        /// <summary>The title's routes as last found, given to the model, and the two buttons as it then lists them. Part of <see cref="Refresh"/>.</summary>
        private void ShowStreams()
        {
            bool on = StreamRoutes.On;
            if (_streamButton == null || _playOnButton == null)
            {
                if (!on) return;
                BuildStreamButtons();
            }
            var title = on ? StreamTitles.From(_model.Entry, _model.Product) : null;
            _model.ShowStreams(StreamRoutes.For(title), title == null ? null : StreamRoutes.LastUsed(title));
            var state = _model.State;
            _streamButton!.Visibility = GamePageViewModel.ShowsStreamNow(state) ? Visibility.Visible : Visibility.Collapsed;
            _playOnButton!.Visibility = GamePageViewModel.ShowsPlayOn(state) ? Visibility.Visible : Visibility.Collapsed;
            if (_model.MainRoute is not { } quick) return;
            _streamText.Text = StreamLabel();
            _streamIcon.Glyph = RouteGlyph(quick.Kind);
        }

        /// <summary>"Stream · Living room": a console or a PC may have a long name, which is cut so the row keeps its place.</summary>
        private string StreamLabel()
        {
            string name = _model.MainRoute is { } quick ? StreamRoutes.Describe(quick) : "";
            return L10n.Format("Stream0", name.Length > 24 ? name[..23].TrimEnd() + "…" : name);
        }

        /// <summary>Stream (or the main button, with nothing for this device): the route detected, the one used last first.</summary>
        private void StreamQuick()
        {
            if (_model.MainRoute is { } quick) StartStream(quick);
        }

        /// <summary>The page shows the copy on the player's Xbox: there is nothing on this device for ≡ Options.</summary>
        public bool ShowsConsoleCopy => _model.IsOpen && CurrentCopy?.State == CopyState.OnConsole;

        // ── Remote play without a game ──────────────────────────────────

        /// <summary>The page is only the loading screen of a stream that has no game: it closes when that ends, whatever came of it.</summary>
        private bool _onlyLoading;

        /// <summary>
        /// Opens the page as the loading screen of <paramref name="title"/>, with no game behind it (the Library's Xbox remote
        /// play): only its name, until <see cref="LaunchSurface.Stream"/> fills it in. Closed at once when that starts nothing.
        /// </summary>
        public void OpenLoadingOnly(string title, Action start)
        {
            _onlyLoading = true;
            _pageKey = UnifiedStore.Key(title);
            _artStore = null;
            _artTitle = title;
            _model.Open(null, null, null);
            _host.OpenOverlay(this);
            _host.RefreshPresentation();
            GpTitle.Text = title;
            GpTitle.Visibility = Visibility.Visible;
            GpLogo.Visibility = Visibility.Collapsed;
            GpLogo.Source = null;
            GpArt.Source = null;
            _bannerSwap++;
            BeQuiet(false);
            FitArt();
            GpBackText.Text = _host.BackLabel;
            BuildMedia(opening: true);
            GamePageOverlay.IsHitTestVisible = true;
            GamePageOverlay.Opacity = 1;
            start();
            if (_model.IsOpen && !_host.Launching) Close();
        }

        /// <summary>Play on…: this device first (what the main button does), then every route; A starts the one picked.</summary>
        private void OpenPlayOn()
        {
            if (_model.Streams is not { } streams) return;
            var rows = new List<PadRow>();
            if (CurrentCopy is { State: not CopyState.OnConsole })
                rows.Add(new PadRow
                {
                    Label = L10n.Get("ThisDevice"), Glyph = "\uE7F8", Detail = GpPrimaryText.Text,
                    Invoke = () => { _host.ClosePanel(); PagePrimary(); },
                });
            rows.AddRange(streams.Routes.Select(route => new PadRow
            {
                Label = StreamRoutes.Describe(route), Glyph = RouteGlyph(route.Kind), Detail = StreamRoutes.Detail(route),
                Value = () => L10n.Get(route.Detected ? "Ready" : "TryAnyway"),
                Invoke = () => { _host.ClosePanel(); StartStream(route); },
            }));
            var panel = new PadPanel(PanelSide.Right, L10n.Get("PlayOn"), GpTitle.Text, 460);
            panel.List.SetRows(rows, 0);
            panel.SetHints(("A", L10n.Get("Select")), ("B", L10n.Get("Back")));
            _host.OpenPanel(panel);
        }

        private void StartStream(StreamRoute route)
        {
            if (StreamTitles.From(_model.Entry, _model.Product) is { } title) _host.Stream(route, title);
        }

        private static string RouteGlyph(PlayRoute kind) => kind switch { PlayRoute.XboxCloud => "\uE753", PlayRoute.PcHost => "\uE977", _ => "\uE7FC" };
    }
}
