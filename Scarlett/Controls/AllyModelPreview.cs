using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace Scarlett.Controls
{
    internal static class AllyModelPreview
    {
        private const string AssetRoot = "ms-appx:///Assets/ControllerMapping/";
        private static readonly Lazy<(JsonElement Views, JsonElement Highlights)?> Assets = new(LoadAssets);
        private static string? _settledPose;

        private static (JsonElement Views, JsonElement Highlights)? LoadAssets()
        {
            var assembly = typeof(AllyModelPreview).Assembly;
            using var views = assembly.GetManifestResourceStream("Scarlett.AllyViews.json");
            using var highlights = assembly.GetManifestResourceStream("Scarlett.AllyHighlights.json");
            if (views is null || highlights is null) return null;
            using var viewData = JsonDocument.Parse(views);
            using var highlightData = JsonDocument.Parse(highlights);
            return (viewData.RootElement.Clone(), highlightData.RootElement.Clone());
        }

        private static string Pose(GamepadInputId? selected) => selected switch
        {
            GamepadInputId.LT or GamepadInputId.LB => "top-left",
            GamepadInputId.RT or GamepadInputId.RB => "top-right",
            GamepadInputId.BackLeft => "back-left",
            GamepadInputId.BackRight => "back-right",
            GamepadInputId.LS or GamepadInputId.DPadUp or GamepadInputId.DPadDown
                or GamepadInputId.DPadLeft or GamepadInputId.DPadRight => "front-left",
            _ => "front-right",
        };

        public static FrameworkElement Create(GamepadInputId? selected, ISet<GamepadInputId> mapped,
            string buttonName, string? key, Func<FrameworkElement> fallback)
        {
            if (Assets.Value is not { } assets) return fallback();

            var views = assets.Views;
            int width = views.GetProperty("frameWidth").GetInt32();
            int height = views.GetProperty("frameHeight").GetInt32();
            int columns = views.GetProperty("atlasColumns").GetInt32();
            int frames = views.GetProperty("framesPerTransition").GetInt32();
            int fps = views.GetProperty("fps").GetInt32();
            var pose = Pose(selected);
            var poses = views.GetProperty("poses");
            var root = new Grid { IsHitTestVisible = false };
            var canvas = new Canvas
            {
                Width = width,
                Height = height,
                Clip = new RectangleGeometry { Rect = new Rect(0, 0, width, height) }
            };
            root.Children.Add(canvas);

            var still = new Image { Width = width, Height = height };
            var offset = new TranslateTransform();
            var sprite = new Image
            {
                Width = width * columns,
                Height = height * ((frames + columns - 1) / columns),
                Stretch = Stretch.Fill,
                RenderTransform = offset,
                Visibility = Visibility.Collapsed
            };
            canvas.Children.Add(still);
            canvas.Children.Add(sprite);

            var overlay = new Canvas { Width = width, Height = height, Visibility = Visibility.Collapsed };
            var highlights = assets.Highlights.GetProperty(pose);
            foreach (var id in mapped)
                if (id != selected) AddHighlight(overlay, highlights, id, false);
            if (selected is { } input) AddHighlight(overlay, highlights, input, true);
            AddBinding(overlay, width, height, pose.StartsWith("front-", StringComparison.Ordinal), buttonName, key);
            canvas.Children.Add(overlay);

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000d / fps) };
            var clock = new Stopwatch();
            bool reverse = false;
            bool transitioning = false;

            void SetFrame(int number)
            {
                int frame = reverse ? frames - 1 - number : number;
                offset.X = -(frame % columns) * width;
                offset.Y = -(frame / columns) * height;
            }

            void ShowDestination()
            {
                timer.Stop();
                clock.Stop();
                transitioning = false;
                // The last atlas frame is the destination still. Keep it up until
                // the individual PNG is ready so playback never flashes blank.
                var destination = new BitmapImage();
                destination.ImageOpened += (_, _) =>
                {
                    if (!root.IsLoaded || still.Source != destination) return;
                    _settledPose = pose;
                    still.Opacity = 1;
                    sprite.Visibility = Visibility.Collapsed;
                    sprite.Source = null;
                    overlay.Visibility = Visibility.Visible;
                };
                destination.ImageFailed += (_, _) =>
                {
                    if (!root.IsLoaded || still.Source != destination) return;
                    root.Children.Clear();
                    root.Children.Add(fallback());
                };
                still.Source = destination;
                destination.UriSource = new Uri(AssetRoot + poses.GetProperty(pose).GetString());
            }

            sprite.ImageOpened += (_, _) =>
            {
                if (!root.IsLoaded || !transitioning) return;
                SetFrame(0);
                still.Opacity = 0;
                sprite.Visibility = Visibility.Visible;
                clock.Restart();
                timer.Start();
            };
            sprite.ImageFailed += (_, _) =>
            {
                if (root.IsLoaded && transitioning) ShowDestination();
            };
            timer.Tick += (_, _) =>
            {
                int index = Math.Min(frames - 1, (int)(clock.Elapsed.TotalSeconds * fps));
                SetFrame(index);
                if (index == frames - 1) ShowDestination();
            };
            root.Loaded += (_, _) =>
            {
                if (!root.Children.Contains(canvas)) return;
                overlay.Visibility = Visibility.Collapsed;
                still.Opacity = 1;
                var from = _settledPose;
                if (from is null || from == pose || !new UISettings().AnimationsEnabled)
                {
                    ShowDestination();
                    return;
                }

                var route = views.GetProperty("transitions").GetProperty(from).GetProperty(pose);
                reverse = route.GetProperty("reverse").GetBoolean();
                transitioning = true;
                still.Source = new BitmapImage(new Uri(AssetRoot + poses.GetProperty(from).GetString()));
                sprite.Visibility = Visibility.Visible;
                SetFrame(0);
                sprite.Source = new BitmapImage(new Uri(AssetRoot + route.GetProperty("atlas").GetString()));
            };
            root.Unloaded += (_, _) =>
            {
                timer.Stop();
                clock.Stop();
                transitioning = false;
                sprite.Visibility = Visibility.Collapsed;
                sprite.Source = null;
                still.Source = null;
            };

            return root;
        }

        private static void AddHighlight(Canvas overlay, JsonElement highlights, GamepadInputId id, bool selected)
        {
            if (!highlights.TryGetProperty(id.ToString(), out var outline)) return;
            var points = new PointCollection();
            foreach (var point in outline.EnumerateArray())
                points.Add(new Point(point[0].GetDouble(), point[1].GetDouble()));

            if (selected)
            {
                var halo = new Polygon
                {
                    Stroke = new SolidColorBrush(ColorHelper.FromArgb(110, 132, 224, 140)),
                    StrokeThickness = 6,
                    Stretch = Stretch.None,
                    StrokeLineJoin = PenLineJoin.Round
                };
                foreach (var point in points) halo.Points.Add(point);
                overlay.Children.Add(halo);
            }
            overlay.Children.Add(new Polygon
            {
                Points = points,
                Fill = new SolidColorBrush(ColorHelper.FromArgb(selected ? (byte)112 : (byte)25, 132, 224, 140)),
                Stroke = new SolidColorBrush(ColorHelper.FromArgb(selected ? (byte)255 : (byte)91, 132, 224, 140)),
                StrokeThickness = selected ? 2 : 1,
                Stretch = Stretch.None,
                StrokeLineJoin = PenLineJoin.Round
            });
        }

        private static void AddBinding(Canvas overlay, int width, int height, bool front, string name, string? key)
        {
            var caption = new StackPanel
            {
                Width = width * .50,
                Spacing = front ? 6 : 3
            };
            caption.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = front ? 16 : 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(ColorHelper.FromArgb(220, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            caption.Children.Add(ControllerMapPreview.KeyCap(key, front ? 30 : 18, front ? 70 : 56, front ? 50 : 29));
            Canvas.SetLeft(caption, width * .25);
            Canvas.SetTop(caption, front ? height * .42 : height - 58);
            overlay.Children.Add(caption);
        }
    }
}
