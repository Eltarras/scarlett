using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Text.Json;
using Windows.UI;

namespace Scarlett.Controls
{
    internal static class AllyPhotoPreview
    {
        private const string AssetRoot = "ms-appx:///Assets/ControllerMapping/";
        private const double Width = 800, Height = 350;
        private static readonly Lazy<JsonElement?> Highlights = new(LoadHighlights);

        private static JsonElement? LoadHighlights()
        {
            using var stream = typeof(AllyPhotoPreview).Assembly.GetManifestResourceStream("Scarlett.AllyPhotoHighlights.json");
            if (stream == null) return null;
            using var document = JsonDocument.Parse(stream);
            return document.RootElement.Clone();
        }

        internal static Uri PhotoUri(string boardPrefix, string view) => new(AssetRoot + $"{boardPrefix}/{view}.png");

        /// <summary>
        /// Device photos aren't part of the public source or releases (no license to redistribute the ones we have), so
        /// a build may not include them. Everything that shows one falls back to a drawing or icon when it's missing.
        /// </summary>
        internal static bool HasPhoto(string boardPrefix, string view)
        {
            try
            {
                return System.IO.File.Exists(System.IO.Path.Combine(Windows.ApplicationModel.Package.Current.InstalledLocation.Path,
                    "Assets", "ControllerMapping", boardPrefix, view + ".png"));
            }
            catch { return false; }
        }

        public static FrameworkElement Create(string boardPrefix, GamepadInputId? selected, ISet<GamepadInputId> mapped,
            string? buttonName, string? key, Func<FrameworkElement> fallback)
        {
            string view = selected switch
            {
                GamepadInputId.LB or GamepadInputId.RB or GamepadInputId.LT or GamepadInputId.RT => "top",
                GamepadInputId.BackLeft or GamepadInputId.BackRight => "back",
                _ => "front",
            };
            if (!HasPhoto(boardPrefix, view) || Highlights.Value is not { } highlights || !highlights.TryGetProperty(boardPrefix, out var model)
                || !model.TryGetProperty(view, out var buttons)) return fallback();

            var root = new Grid { IsHitTestVisible = false };
            var content = new StackPanel { Width = Width, Spacing = 10 };
            var photo = new Grid { Width = Width, Height = Height };
            var image = new Image { Stretch = Stretch.Fill };
            var overlay = new Canvas { Visibility = Visibility.Collapsed };
            photo.Children.Add(image);
            photo.Children.Add(overlay);
            content.Children.Add(photo);
            root.Children.Add(content);

            foreach (var id in mapped)
                if (id != selected) AddHighlight(overlay, buttons, id, selected: false);
            if (selected is { } input)
            {
                AddHighlight(overlay, buttons, input, selected: true);
                content.Children.Add(new TextBlock
                {
                    Text = buttonName ?? input.ToString(),
                    FontSize = 23,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                });
                content.Children.Add(ControllerMapPreview.KeyCap(key, 28, 72, 46));
            }

            image.ImageOpened += (_, _) => overlay.Visibility = Visibility.Visible;
            image.ImageFailed += (_, _) =>
            {
                root.Children.Clear();
                root.Children.Add(fallback());
            };
            image.Source = new BitmapImage(PhotoUri(boardPrefix, view));
            return root;
        }

        private static void AddHighlight(Canvas overlay, JsonElement buttons, GamepadInputId id, bool selected)
        {
            if (!buttons.TryGetProperty(id.ToString(), out var center)) return;
            double radius = center[2].GetDouble();
            var marker = new Grid { Width = radius * 2, Height = radius * 2 };
            if (selected)
                marker.Children.Add(new Ellipse { Stroke = Brush(150, 0, 0, 0), StrokeThickness = 10 });
            marker.Children.Add(new Ellipse
            {
                Stroke = Brush(selected ? (byte)255 : (byte)180, 132, 224, 140),
                Fill = Brush(selected ? (byte)56 : (byte)15, 132, 224, 140),
                StrokeThickness = selected ? 5 : 2,
            });
            Canvas.SetLeft(marker, center[0].GetDouble() - radius);
            Canvas.SetTop(marker, center[1].GetDouble() - radius);
            overlay.Children.Add(marker);
        }

        private static SolidColorBrush Brush(byte a, byte r, byte g, byte b) =>
            new(Color.FromArgb(a, r, g, b));
    }
}
