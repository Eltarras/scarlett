using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Theming;
using System;
using System.Linq;
using Windows.Foundation;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// A game that is starting while the player is on Home (<see cref="OngoingStart"/>): its tile says how long already, or
    /// that it needs them, with the way to cancel it on the tile while it is picked.
    /// </summary>
    internal sealed partial class HomeSurface
    {
        private HomeTile? _startTile;
        private Border? _startBadge, _cancelBadge;
        private DispatcherQueueTimer? _startTimer;

        /// <summary>X on the tile: the start is cancelled, or the word that it failed goes.</summary>
        private static string CancelLabel => L10n.Get(OngoingStart.Current is { Failed: true } ? "Dismiss" : "CancelStart");

        private static string StartText() => OngoingStart.Current is { } start ? HomeFeed.StartBadge(start) : L10n.Get("Starting");

        /// <summary>The tile's two badges: how the start stands at the top, "X Cancel start" at the bottom while the tile is picked.</summary>
        private void AddStartBadges(HomeTile tile, Canvas root)
        {
            bool needs = OngoingStart.Current is { NeededBy: not null } or { Failed: true };
            _startTile = tile;
            _startBadge = tile.Badge = StateBadge(needs ? "\uE7BA" : "\uE768", needs ? Palette.Warning : Palette.Text, StartText(), _tileScale);
            root.Children.Add(_startBadge);
            _cancelBadge = new Border
            {
                Margin = new Thickness(8 * _tileScale), CornerRadius = Shape.CornerLarge, Padding = new Thickness(6, 4, 10, 4),
                Background = new SolidColorBrush(Palette.Alpha(Palette.SurfaceSunken, 0xDF)),
                Opacity = 0, OpacityTransition = new ScalarTransition { Duration = Motion.Fast },
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 6,
                    Children =
                    {
                        PadPanel.Glyph("X"),
                        new TextBlock { Text = CancelLabel, FontSize = TypeRamp.BodySmall, FontWeight = TypeRamp.SemiBold,
                            Foreground = new SolidColorBrush(Palette.Text), VerticalAlignment = VerticalAlignment.Center },
                    },
                },
            };
            root.Children.Add(_cancelBadge);
        }

        /// <summary>At the bottom of the tile at its full size, where it shows; the small tile has no room for it.</summary>
        private void PlaceCancel(bool picked)
        {
            if (_cancelBadge is not { } cancel || _startTile is not { } tile) return;
            if (picked)
            {
                cancel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetTop(cancel, tile.Expanded.Height - cancel.DesiredSize.Height);
            }
            double opacity = picked ? 1 : 0;
            if (cancel.Opacity != opacity) cancel.Opacity = opacity;
        }

        /// <summary>A tap or click on "Cancel start" itself. The tiles are matched by where the row drew them, so this is too.</summary>
        private bool OnCancel(int index, Point at)
        {
            if (_cancelBadge is not { Opacity: > 0 } cancel || index != _model.Index || index >= _tiles.Count || _tiles[index] != _startTile) return false;
            var tile = FocusBounds(index, now: true);
            var size = cancel.DesiredSize;
            return new Rect(tile.X - _scroll.Now, tile.Bottom - size.Height, size.Width, size.Height).Contains(at);
        }

        /// <summary>A start goes on without its screen, needs the player, or is over: the row, the hero and the hints follow.</summary>
        private void StartChanged()
        {
            Build();
            if (_homePresenting)
            {
                UpdateHero();
                RefreshQuickResumeUi();
                _host.UpdateFooter();
            }
            else if (OngoingStart.Current == null)
            {
                // Home can be seen beside a launcher's window, while the loading screen makes room for it.
                if (_startBadge != null) _startBadge.Visibility = Visibility.Collapsed;
                if (_cancelBadge != null) _cancelBadge.Visibility = Visibility.Collapsed;
                if (_startTile?.Game is { } game && HeroGame?.Key == game.Key) HeroMeta.Text = "";
            }
            FollowStart();
        }

        /// <summary>The seconds on the tile and in the hero's line: only while Home is what the player looks at.</summary>
        private void FollowStart()
        {
            bool counts = _homePresenting && OngoingStart.Current is { NeededBy: null, Failed: false };
            if (!counts) { _startTimer?.Stop(); return; }
            if (_startTimer == null)
            {
                _startTimer = DispatcherQueue.CreateTimer();
                _startTimer.Interval = TimeSpan.FromSeconds(1);
                _startTimer.Tick += (_, _) => ShowStartTime();
                _host.Lifetime.On(() => { }, () => _startTimer.Stop(), "Home's start timer");
            }
            if (!_startTimer.IsRunning) _startTimer.Start();
            ShowStartTime();
        }

        private void ShowStartTime()
        {
            if (OngoingStart.Current is not { } start) { _startTimer?.Stop(); return; }
            if (_startBadge?.Child is Grid badge && badge.Children.OfType<TextBlock>().FirstOrDefault() is { } text) text.Text = HomeFeed.StartBadge(start);
            if (HeroGame?.Key == start.Game.Key) HeroMeta.Text = HomeFeed.StartLine(start);
        }

        /// <summary>The cursor goes to this game's tile in the row.</summary>
        public void FocusGame(Game game)
        {
            if (!_host.IsShowing(this) || _host.PageOrMenuOpen) return;
            int index = _model.Games.ToList().FindIndex(g => g.Key == game.Key);
            if (index < 0) return;
            _heroKey = null;
            _model.HeroFromQuickResume = false;
            _model.Run(HomeViewModel.Select, index);
            _host.MoveCursor(_regions.Main);
        }
    }
}
