using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.HostApi;
using Scarlett.Services;
using Scarlett.Services.Streaming;
using Scarlett.Surfaces.Themes;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The game page's streaming (Experimental): the one-press Stream button after the main one when a route is detected,
    /// and Play on…, which lists playing here and every streaming route, detected or worth trying. The main button stays
    /// local; it streams only when the title has no copy for this device (GamePageViewModel). Starting a stream goes through
    /// the loading screen like a game: the page's model holds the stream's game (StreamGames) until it is up or given up.
    /// </summary>
    internal sealed partial class GamePageSurface
    {
        private Border _streamButton = null!, _playOnButton = null!;
        private TextBlock _streamText = null!;

        /// <summary>Builds the two buttons into the row (Stream after the main one, Play on… after the store picker) and registers them.</summary>
        private void BuildStreamButtons(ContributionRegistry registry)
        {
            _streamText = new TextBlock { FontWeight = TypeRamp.SemiBold, FontSize = TypeRamp.Subtitle, VerticalAlignment = VerticalAlignment.Center };
            _streamButton = ActionButton("\uE7FC", _streamText);
            _playOnButton = ActionButton("\uE8AB", new TextBlock
            {
                Text = L10n.Get("PlayOn"), FontWeight = TypeRamp.SemiBold, FontSize = TypeRamp.Subtitle, VerticalAlignment = VerticalAlignment.Center,
            });
            int primary = GpActions.Children.IndexOf(GpPrimary);
            GpActions.Children.Insert(primary + 1, _streamButton);
            int store = GpActions.Children.IndexOf(GpStore);
            GpActions.Children.Insert(store + 1, _playOnButton);
            GamePageViewModel.AddStreamButtons(registry, ShellContributions.GamePageActions,
                new GamePageAction<Border>(_streamButton, StreamQuick), new GamePageAction<Border>(_playOnButton, OpenPlayOn));
            _host.Lifetime.On(() => StreamRoutes.Changed += StreamsChanged, () => StreamRoutes.Changed -= StreamsChanged, "StreamRoutes.Changed");
        }

        /// <summary>A button like the store picker: an icon and a label, the page's focus ring when the cursor is on it.</summary>
        private static Border ActionButton(string glyph, TextBlock label)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(new FontIcon { Glyph = glyph, FontSize = TypeRamp.Subtitle });
            content.Children.Add(label);
            return new Border
            {
                Height = 54, Padding = new Thickness(18, 0, 18, 0), CornerRadius = Shape.CornerLarge,
                Background = Palette.PaintAlpha(Palette.OverlayLight, 36), BorderThickness = Shape.FocusRingThicknessLarge,
                BorderBrush = NoRing, Child = content, Visibility = Visibility.Collapsed,
            };
        }

        /// <summary>The providers found something new (another thread): the open page offers what it has now.</summary>
        private void StreamsChanged() => DispatcherQueue.TryEnqueue(() =>
        {
            if (!_model.IsOpen || _host.Launching) return;
            ShowStreams();
            // The main button may stream now (or no longer): its label and colours are Refresh's.
            Refresh();
            UpdatePageFocus();
        });

        /// <summary>The title's routes as the providers last found them, given to the model; the buttons follow.</summary>
        private void ShowStreams()
        {
            if (!_model.IsOpen) return;
            _model.ShowStreams(StreamRoutes.For(_model.Entry, _model.Product), StreamRoutes.LastUsed(_model.Entry, _model.Product));
            RefreshStreamButtons();
        }

        /// <summary>The two buttons shown as the model lists them; Stream names where it streams from.</summary>
        private void RefreshStreamButtons()
        {
            var actions = _model.Actions;
            _streamButton.Visibility = actions.Contains(GamePageViewModel.StreamNow) ? Visibility.Visible : Visibility.Collapsed;
            _playOnButton.Visibility = actions.Contains(GamePageViewModel.PlayOn) ? Visibility.Visible : Visibility.Collapsed;
            if (_model.Streams?.Quick is { } quick) _streamText.Text = L10n.Format("Stream0", StreamRoutes.Describe(quick));
        }

        /// <summary>Stream (or the main button, with nothing for this device): the route detected, used last first.</summary>
        private void StreamQuick()
        {
            if (_model.Streams?.Quick is { } quick) StartStream(quick);
        }

        /// <summary>Play on…: this device first (what the main button does), then every route; A starts the one picked.</summary>
        private void OpenPlayOn()
        {
            if (_model.Streams is not { } streams) return;
            var rows = new List<PadRow>();
            if (CurrentCopy != null && _model.MainButton != GamePageButton.Stream)
                rows.Add(new PadRow
                {
                    Label = L10n.Get("ThisDevice"), Glyph = "\uE7F8", Detail = GpPrimaryText.Text,
                    Invoke = () => { _host.ClosePanel(); PagePrimary(); },
                });
            foreach (var route in streams.Routes)
                rows.Add(new PadRow
                {
                    Label = StreamRoutes.Describe(route), Glyph = RouteGlyph(route.Kind), Detail = RouteKind(route.Kind),
                    Value = () => route.Detected ? L10n.Get("StreamReady") : L10n.Get("TryAnyway"),
                    Invoke = () => { _host.ClosePanel(); StartStream(route); },
                });
            var panel = new PadPanel(PanelSide.Right, L10n.Get("PlayOn"), GpTitle.Text, 460);
            panel.List.SetRows(rows, 0);
            panel.SetHints(("A", L10n.Get("Play")), ("B", L10n.Get("Back")));
            _host.OpenPanel(panel);
        }

        /// <summary>Starts a route through the loading screen, as Play starts a game.</summary>
        private void StartStream(StreamRoute route)
        {
            if (ThemePreview.Holds(PreviewGate.Launch) || _host.Launching) return;
            if (StreamTitles.From(_model.Entry, _model.Product) is not { } title) return;
            _model.BeginStream(StreamGames.For(title, route, L10n.Format("0On1", _model.Title, StreamRoutes.Describe(route))));
            _host.Launch();
        }

        private static string RouteGlyph(PlayRoute kind) => kind switch
        {
            PlayRoute.XboxCloud => "\uE753",
            PlayRoute.PcHost => "\uE7F4",
            _ => "\uE7FC",
        };

        private static string RouteKind(PlayRoute kind) => kind switch
        {
            PlayRoute.XboxCloud => L10n.Get("CloudStreaming"),
            PlayRoute.XboxConsole => L10n.Get("XboxRemotePlay"),
            PlayRoute.PlayStation => L10n.Get("PlayStationRemotePlay"),
            PlayRoute.PcHost => L10n.Get("PcStreaming"),
            _ => "",
        };
    }
}
