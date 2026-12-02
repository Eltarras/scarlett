using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Scarlett.Services
{
    /// <summary>
    /// Pictures of the ROG Ally models for first-run setup and Controller settings. They're ASUS's product images:
    /// Scarlett doesn't include them, it downloads each one from ASUS's own image server the first time it's needed,
    /// crops it to the 800 × 350 frame the button highlights are measured in, and keeps that copy in the local cache.
    /// The images (from the product galleries on rog.asus.com) already have transparent backgrounds.
    /// Which image, crop and button positions go with each model and view: Assets/ControllerMapping/photo-highlights.json.
    /// </summary>
    internal static class DevicePhotos
    {
        public const int Width = 800, Height = 350;
        private const string ImageServer = "https://dlcdnwebimgs.asus.com/gain/{0}/w1000/h732";
        private static readonly string[] Views = { "front", "back", "top" };
        private static readonly HttpClient Http = CreateHttp();
        private static readonly ConcurrentDictionary<string, Task<bool>> Downloads = new();
        private static readonly Lazy<JsonElement?> Data = new(Load);

        private static HttpClient CreateHttp()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Scarlett-Launcher/1.0");
            return http;
        }

        private static JsonElement? Load()
        {
            using var stream = typeof(DevicePhotos).Assembly.GetManifestResourceStream("Scarlett.AllyPhotoHighlights.json");
            if (stream == null) return null;
            using var document = JsonDocument.Parse(stream);
            return document.RootElement.Clone();
        }

        /// <summary>The description of one view (image id, crop, button positions), or null for an unknown model or view.</summary>
        public static JsonElement? Info(string board, string view) =>
            Data.Value is { } data && data.TryGetProperty(board, out var model) && model.TryGetProperty(view, out var info) ? info : null;

        /// <summary>Button positions (x, y, radius in the 800 × 350 frame) for one view.</summary>
        public static JsonElement? Buttons(string board, string view) =>
            Info(board, view) is { } info && info.TryGetProperty("buttons", out var buttons) ? buttons : null;

        private static string Folder => Path.Combine(ApplicationData.Current.LocalCacheFolder.Path, "DevicePhotos");
        private static string FileName(string board, string view) => $"{board}-{view}.png";

        /// <summary>True once the picture has been downloaded on this device.</summary>
        public static bool IsReady(string board, string view) => File.Exists(Path.Combine(Folder, FileName(board, view)));

        // A file path, not ms-appdata:///localcache/: WinUI 3 desktop apps can't load images through ms-appdata.
        public static Uri Uri(string board, string view) => new(Path.Combine(Folder, FileName(board, view)));

        /// <summary>Downloads every view of these models that isn't here yet, in the background.</summary>
        public static void Prefetch(params string?[] boards)
        {
            foreach (var board in boards)
            {
                if (board == null) continue;
                foreach (var view in Views) _ = EnsureAsync(board, view);
            }
        }

        /// <summary>Makes sure the picture is downloaded; true when it's ready. Never throws.</summary>
        public static Task<bool> EnsureAsync(string board, string view)
        {
            if (IsReady(board, view)) return Task.FromResult(true);
            if (Info(board, view) == null) return Task.FromResult(false);
            string key = board + "/" + view;
            var task = Downloads.GetOrAdd(key, _ => DownloadAsync(board, view));
            // A failed download (offline at first run) may be tried again next time it's needed.
            _ = task.ContinueWith(t => { if (!t.Result) Downloads.TryRemove(key, out _); }, TaskScheduler.Default);
            return task;
        }

        private static async Task<bool> DownloadAsync(string board, string view)
        {
            try
            {
                var info = Info(board, view)!.Value;
                string id = info.GetProperty("image").GetString()!;
                var crop = info.GetProperty("crop");
                double cropX = crop[0].GetDouble(), cropY = crop[1].GetDouble(), cropW = crop[2].GetDouble();

                byte[] bytes = await Http.GetByteArrayAsync(string.Format(ImageServer, id)).ConfigureAwait(false);
                using var source = new InMemoryRandomAccessStream();
                await source.WriteAsync(bytes.AsBuffer());
                source.Seek(0);
                var decoder = await BitmapDecoder.CreateAsync(source);

                // Scale so the crop is 800 wide, then cut the 800 × 350 frame out of it.
                double scale = Width / cropW;
                uint scaledW = (uint)Math.Round(decoder.PixelWidth * scale), scaledH = (uint)Math.Round(decoder.PixelHeight * scale);
                uint x = (uint)Math.Clamp(Math.Round(cropX * scale), 0, Math.Max(0, scaledW - Width));
                uint y = (uint)Math.Clamp(Math.Round(cropY * scale), 0, Math.Max(0, scaledH - Height));
                var transform = new BitmapTransform
                {
                    ScaledWidth = scaledW,
                    ScaledHeight = scaledH,
                    InterpolationMode = BitmapInterpolationMode.Fant,
                    Bounds = new BitmapBounds { X = x, Y = y, Width = Math.Min(Width, scaledW - x), Height = Math.Min(Height, scaledH - y) },
                };
                var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, transform,
                    ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);

                Directory.CreateDirectory(Folder);
                string path = Path.Combine(Folder, FileName(board, view));
                string temp = path + ".tmp";
                using (var file = File.Open(temp, FileMode.Create))
                using (var output = file.AsRandomAccessStream())
                {
                    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
                    encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight,
                        transform.Bounds.Width, transform.Bounds.Height, 96, 96, pixels.DetachPixelData());
                    await encoder.FlushAsync();
                }
                File.Move(temp, path, overwrite: true);
                DebugLogger.Log($"[DevicePhotos] {board} {view}: downloaded");
                return true;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[DevicePhotos] {board} {view}: {ex.GetType().Name} {ex.Message}");
                return false;
            }
        }
    }
}
