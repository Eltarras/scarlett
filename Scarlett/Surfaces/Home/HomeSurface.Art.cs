using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Theming;
using System;
using System.Numerics;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    // Home's art, behind the hero. It is drawn by composition, a sprite per picture so a new one fades in over the last,
    // in one of two ways (Settings → Home → Game art):
    // - cropped (the default): the art fills the banner, cut to its shape and centred, the banner's fade below it;
    // - whole: the art spans Home's width from the top, its foot fading into a blurred, darkened copy of itself that
    //   fills the rest of Home.
    // Which art it is follows the banner's shape: of the game's hero, 16:9 and square art, the one that loses the least
    // when cut to the banner comes first (HomeArtShapes), so it changes with the display and the layout.
    internal sealed partial class HomeSurface
    {
        /// <summary>The art is shown whole, fading into its own blur, rather than cropped to fill the banner.</summary>
        private bool _wholeArt;
        /// <summary>The art shapes to look for, best fit first, for the banner's shape as last laid out.</summary>
        private ArtShape[]? _artShapes;

        // Behind (whole only): the art decoded small and stretched to fill Home, under in-app acrylic, which blurs and darkens it.
        private Image? _artBlur;
        private Border? _artTint;
        private Grid? _artHost;
        private ContainerVisual? _artSprites;
        private ArtPicture? _artFront;
        private ArtPicture? _artBack;

        /// <summary>One picture: its sprite and the surface it draws, with the picture's own proportions once loaded.</summary>
        private sealed class ArtPicture(SpriteVisual sprite, LoadedImageSurface surface)
        {
            public SpriteVisual Sprite { get; } = sprite;
            public LoadedImageSurface Surface { get; } = surface;
            public double Aspect { get; set; } // height / width; 0 until loaded
        }

        // Shown whole, the art's foot fades out over its lower part, easing: clear most of the way, thinning near the edge.
        private const float FadeFrom = 0.62f;
        // As decoded before: the banner's art at most this wide, which covers the design's 1280 units at 1.5x.
        private const int ArtDecodeWidth = 1920;

        /// <summary>Sets Home's art up in the banner, cropped or whole as the setting says. Once, with the page.</summary>
        private void MakeArt()
        {
            _artBlur = new Image { Stretch = Stretch.UniformToFill, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
                OpacityTransition = new ScalarTransition { Duration = Motion.Slow } };
            _artTint = new Border
            {
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
                Background = new AcrylicBrush
                {
                    TintColor = Palette.Background, TintOpacity = 0.55, TintLuminosityOpacity = 0.65,
                    FallbackColor = Palette.Alpha(Palette.Background, 0xD0),
                },
            };
            _artHost = new Grid { IsHitTestVisible = false };
            // In the place of the XAML's two images, which the sprites replace, so the Quick Resume clip still plays over it.
            int at = HeroHost.Children.IndexOf(HeroA);
            HeroHost.Children.Insert(at, _artHost);
            HeroHost.Children.Insert(at, _artTint);
            HeroHost.Children.Insert(at, _artBlur);
            HeroA.Visibility = HeroB.Visibility = Visibility.Collapsed;
            var visual = ElementCompositionPreview.GetElementVisual(_artHost);
            _artSprites = visual.Compositor.CreateContainerVisual();
            ElementCompositionPreview.SetElementChildVisual(_artHost, _artSprites);
            _artHost.SizeChanged += (_, _) => SizeArt();
            ShowWholeArt(SettingsStore.Data.HomeArtWhole);
        }

        /// <summary>Shows Home's art whole, fading into its blur (<paramref name="whole"/>), or cropped to fill the banner.</summary>
        private void ShowWholeArt(bool whole)
        {
            if (whole == _wholeArt && _artFront != null) return;
            _wholeArt = whole;
            _artBlur!.Visibility = _artTint!.Visibility = whole ? Visibility.Visible : Visibility.Collapsed;
            DebugLogger.Log($"[Home] art: {(whole ? "whole, fading into its blur" : "cropped to fill")}");
            ShowArt(_heroPath);
            FitHero();
        }

        /// <summary>
        /// The banner's shape changed (<paramref name="box"/>, width over height): the art kinds are ranked for it again, and
        /// the focused game's art is looked up again when another kind now fits best.
        /// </summary>
        private void FitArtTo(double box)
        {
            var shapes = HomeArtShapes.Rank(box);
            bool changed = _artShapes != null && _artShapes[0] != shapes[0];
            if (_artShapes == null || changed)
                DebugLogger.Log($"[Home] art shape: {string.Join(", ", shapes)} for a {box:0.00}:1 banner");
            _artShapes = shapes;
            if (!changed) return;
            ForgetHeroArt();
            UpdateHero();
        }

        /// <summary>The game's art that best fits the banner: the first of the ranked shapes it has, else its rectangle tile.</summary>
        private static async Task<string?> BestArtAsync(Game game, ArtShape[] shapes)
        {
            foreach (var shape in shapes)
            {
                var kind = shape switch { ArtShape.Hero => ArtKind.Hero, ArtShape.Wide => ArtKind.Wide, _ => ArtKind.Square };
                if (await ArtworkService.GetAsync(game, kind) is string path) return path;
            }
            return await ArtworkService.GetAsync(game, ArtKind.Landscape);
        }

        /// <summary>Puts <paramref name="path"/> up, fading in over the last picture; null fades the art out.</summary>
        private void ShowArt(string? path)
        {
            if (_artSprites == null) return;
            if (_wholeArt) _artBlur!.Source = path != null ? new BitmapImage { UriSource = new Uri(path), DecodePixelWidth = 96 } : null;
            _artBlur!.Opacity = _wholeArt && path != null ? 1 : 0;

            if (_artBack != null) Drop(_artBack);
            _artBack = _artFront;
            _artFront = null;
            if (_artBack != null) FadeTo(_artBack.Sprite, 0);
            if (path == null) return;

            var compositor = _artSprites.Compositor;
            var surface = LoadedImageSurface.StartLoadFromUri(new Uri(path), new Windows.Foundation.Size(ArtDecodeWidth, ArtDecodeWidth));
            var art = new ArtPicture(compositor.CreateSpriteVisual(), surface);
            var picture = compositor.CreateSurfaceBrush(surface);
            if (_wholeArt)
            {
                picture.Stretch = CompositionStretch.Fill;
                var foot = compositor.CreateLinearGradientBrush();
                foot.StartPoint = new Vector2(0, 0);
                foot.EndPoint = new Vector2(0, 1);
                foot.ColorStops.Add(compositor.CreateColorGradientStop(0, Colors.White));
                foot.ColorStops.Add(compositor.CreateColorGradientStop(FadeFrom, Colors.White));
                foot.ColorStops.Add(compositor.CreateColorGradientStop(FadeFrom + (1 - FadeFrom) * 0.45f, Windows.UI.Color.FromArgb(150, 255, 255, 255)));
                foot.ColorStops.Add(compositor.CreateColorGradientStop(1, Windows.UI.Color.FromArgb(0, 255, 255, 255)));
                var masked = compositor.CreateMaskBrush();
                masked.Source = picture;
                masked.Mask = foot;
                art.Sprite.Brush = masked;
            }
            else
            {
                // Cut to the banner's shape: centred across, from the top down, as the banner's art always was.
                picture.Stretch = CompositionStretch.UniformToFill;
                picture.HorizontalAlignmentRatio = 0.5f;
                picture.VerticalAlignmentRatio = 0f;
                art.Sprite.Brush = picture;
            }
            art.Sprite.Opacity = 0;
            _artSprites.Children.InsertAtTop(art.Sprite);
            _artFront = art;
            SizeArt();
            surface.LoadCompleted += (s, e) =>
            {
                if (e.Status != LoadedImageSourceLoadStatus.Success || s.DecodedSize.Width <= 0) return;
                art.Aspect = s.DecodedSize.Height / s.DecodedSize.Width;
                SizeArt();
                if (art == _artFront) FadeTo(art.Sprite, 1);
            };
        }

        /// <summary>Cropped, each picture fills the banner; whole, it is as wide as Home and as tall as its proportions make it.</summary>
        private void SizeArt()
        {
            if (_artHost == null) return;
            float width = (float)_artHost.ActualWidth, height = (float)_artHost.ActualHeight;
            foreach (var art in new[] { _artFront, _artBack })
            {
                if (art == null) continue;
                if (!_wholeArt) art.Sprite.Size = new Vector2(width, height);
                else if (art.Aspect > 0) art.Sprite.Size = new Vector2(width, (float)(width * art.Aspect));
            }
        }

        private static void FadeTo(Visual visual, float opacity)
        {
            var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(1, opacity);
            fade.Duration = Motion.Slow;
            visual.StartAnimation(nameof(Visual.Opacity), fade);
        }

        private void Drop(ArtPicture art)
        {
            _artSprites?.Children.Remove(art.Sprite);
            art.Sprite.Brush?.Dispose();
            art.Sprite.Dispose();
            art.Surface.Dispose();
        }
    }
}
