using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Layout;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    internal sealed partial class HomeSurface
    {
        private readonly HomeMediaStripState<GamePageMedia> _homeMedia = new();
        private readonly List<(Border Frame, Grid Area, Image Picture)> _homeMediaFrames = new();
        private int _homeMediaRequest;
        private string? _homeMediaGameKey;
        private int? _homeMediaLimit;
        private bool _homeMediaShowLabel = true;
        private bool _homeMediaPartInLayout;

        private void InitializeHomeMedia()
        {
            HomeMediaPart.Visibility = Visibility.Collapsed;
            HomeMediaScroll.SizeChanged += (_, _) => ResizeHomeMediaFrames();
        }

        private void UpdateHomeMedia(bool force = false)
        {
            bool present = _regions.Media != null;
            Game? game = _model.Selected;
            int? limit = MediaLimit(_drawn?.Plan);
            bool showLabel = MediaShowLabel(_drawn?.Plan);
            string? key = game?.Key;
            HomeMediaLabel.Visibility = showLabel ? Visibility.Visible : Visibility.Collapsed;
            if (!_homePresenting)
            {
                ClearHomeMedia();
                _homeMediaGameKey = null;
                _homeMediaShowLabel = showLabel;
                _homeMediaPartInLayout = present;
                return;
            }
            if (!present)
            {
                if (_homeMediaPartInLayout || _homeMedia.IsVisible)
                {
                    ++_homeMediaRequest;
                    ClearHomeMedia();
                }
                _homeMediaGameKey = key;
                _homeMediaLimit = limit;
                _homeMediaShowLabel = showLabel;
                _homeMediaPartInLayout = false;
                return;
            }
            if (!force && key == _homeMediaGameKey && limit == _homeMediaLimit && showLabel == _homeMediaShowLabel && present == _homeMediaPartInLayout) return;

            _homeMediaGameKey = key;
            _homeMediaLimit = limit;
            _homeMediaShowLabel = showLabel;
            _homeMediaPartInLayout = present;
            int request = ++_homeMediaRequest;
            ClearHomeMedia();
            if (!present || game == null) return;
            _ = LoadHomeMediaAsync(game, key!, limit, request);
        }

        private async Task LoadHomeMediaAsync(Game game, string gameKey, int? limit, int request)
        {
            try
            {
                await Task.Delay(90);
                if (!IsCurrentHomeMediaRequest(gameKey, request)) return;
                var media = await _gamePage.MediaForHomeAsync(game);
                if (!IsCurrentHomeMediaRequest(gameKey, request)) return;

                _homeMedia.SetItems(media, limit);
                if (!_homeMedia.IsVisible) return;

                foreach (var item in _homeMedia.Items)
                    AddHomeMediaThumbnail(item, gameKey, request);
                HomeMediaPart.Visibility = Visibility.Visible;
                ResizeHomeMediaFrames();
                RefreshHomeMediaFocus();
            }
            catch (Exception ex)
            {
                if (request == _homeMediaRequest)
                {
                    ClearHomeMedia();
                    DebugLogger.Log($"[Home] media load failed for {gameKey}: {ex.Message}");
                }
            }
        }

        private bool IsCurrentHomeMediaRequest(string gameKey, int request) =>
            request == _homeMediaRequest && _homePresenting && _homeMediaPartInLayout && _model.Selected?.Key == gameKey;

        private void ClearHomeMedia()
        {
            _homeMedia.SetItems(Array.Empty<GamePageMedia>());
            _homeMediaFrames.Clear();
            HomeMediaItems.Children.Clear();
            HomeMediaPart.Visibility = Visibility.Collapsed;
            var (region, _) = _host.Cursor(this);
            if (_homePresenting && _regions.IsMedia(region) && _regions.Main is string main)
                _host.MoveCursor(main);
        }

        private static int? MediaLimit(LayoutPlan? plan)
        {
            var part = plan?.Root.DescendantsAndSelf().FirstOrDefault(node => node.Type == "part" && node.Name == HomeLayout.Media);
            if (part == null || !part.Style.TryGetValue("limit", out var value) || value.Kind != PlanValueKind.Number) return null;
            return (int)value.Number;
        }

        internal static bool MediaShowLabel(LayoutPlan? plan)
        {
            var part = plan?.Root.DescendantsAndSelf().FirstOrDefault(node => node.Type == "part" && node.Name == HomeLayout.Media);
            if (part == null || !part.Style.TryGetValue("showLabel", out var value) || value.Kind != PlanValueKind.Bool) return true;
            return value.Boolean;
        }

        private void AddHomeMediaThumbnail(GamePageMedia media, string gameKey, int request)
        {
            var picture = new Image { Stretch = Stretch.UniformToFill };
            var area = new Grid
            {
                CornerRadius = Shape.CornerLarge,
                Background = new SolidColorBrush(Palette.ArtPlaceholder),
                Children = { picture },
            };
            if (media.Video) area.Children.Add(new FontIcon { Glyph = "", FontSize = TypeRamp.TitleLarge });
            var frame = new Border
            {
                Child = area,
                BorderThickness = Shape.FocusRingThicknessLarge,
                CornerRadius = Shape.CornerLarge,
                BorderBrush = NoRing,
            };
            int index = _homeMediaFrames.Count;
            frame.Tapped += (_, _) =>
            {
                if (_regions.Media is not string region || !_homeMedia.Select(index)) return;
                _host.MoveCursor(region, index);
                OpenHomeMediaAt(index);
            };
            _homeMediaFrames.Add((frame, area, picture));
            HomeMediaItems.Children.Add(frame);
            if (media.Thumb.Length > 0)
                _ = _gamePage.LoadMediaThumbnailAsync(picture, media.Thumb, () => IsCurrentHomeMediaRequest(gameKey, request));
        }

        private void ResizeHomeMediaFrames()
        {
            double viewport = HomeMediaScroll.ActualWidth;
            if (!(viewport > 0)) return;
            double width = Math.Clamp((viewport - 38) / 4, 120, 220);
            foreach (var (_, area, _) in _homeMediaFrames)
            {
                area.Width = width;
                area.Height = width * 9 / 16;
            }
        }

        private void RefreshHomeMediaFocus()
        {
            var (region, place) = _host.Cursor(this);
            bool focused = _regions.IsMedia(region) && _homeMedia.IsVisible;
            if (focused) _homeMedia.Select(place);
            for (int i = 0; i < _homeMediaFrames.Count; i++)
            {
                var frame = _homeMediaFrames[i].Frame;
                frame.BorderBrush = focused && i == _homeMedia.SelectedIndex ? RingBrush : NoRing;
                if (focused && i == _homeMedia.SelectedIndex)
                    frame.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true, HorizontalAlignmentRatio = 0.3 });
            }
        }

        private bool StepHomeMedia(int delta)
        {
            if (_regions.Media is not string region || !_homeMedia.Step(delta)) return false;
            _host.MoveCursor(region, _homeMedia.SelectedIndex);
            return true;
        }

        private bool OpenHomeMediaAt(int index)
        {
            if (_regions.Media is not string || !_homeMedia.Select(index)) return false;
            _gamePage.OpenHomeMedia(_homeMedia.Items, index,
                selected => _homeMedia.Select(selected),
                selected =>
                {
                    if (_homeMedia.Select(selected) && _homeMediaPartInLayout && _regions.Media is string region)
                        _host.MoveCursor(region, selected);
                });
            return true;
        }

        private bool HomeMediaInput(PadButton button)
        {
            var (region, _) = _host.Cursor(this);
            if (!_regions.IsMedia(region)) return false;

            if (button == PadButton.A)
            {
                _model.Run(HomeViewModel.MediaOpen);
                return true;
            }

            string? step = _regions.Inside(region!, button);
            if (step != null && _model.Run(step == RegionSteps.Next ? HomeViewModel.MediaNext : HomeViewModel.MediaPrevious))
            {
                return true;
            }

            if (FocusManager.MoveOf(button) is not null)
            {
                _host.Leave(button);
                return true;
            }

            switch (button)
            {
                case PadButton.X: _model.Run(HomeViewModel.Close); break;
                case PadButton.Y: _model.Run(HomeViewModel.Suspend); break;
                case PadButton.Menu: _host.OpenOptions(); break;
            }
            return true;
        }
    }
}
