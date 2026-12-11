using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Services;
using Scarlett.Services.Library;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Controls
{
    /// <summary>Loads artwork while its card is realized and releases the image when it leaves the view.</summary>
    /// <param name="shareImages">
    /// Take the picture from <see cref="SharedImages"/> (the cover grids): a tile made again for a cover it showed a moment
    /// ago gets the picture already decoded. Off for cards that try another file when theirs can't be decoded.
    /// </param>
    internal sealed class CardArtwork(Func<Task<string?>> lookup, int decodeWidth, Action<ImageSource?> apply, bool shareImages = false)
    {
        private CancellationTokenSource? _request;
        private string? _path;
        private bool _visible, _resolved;

        /// <summary>The local art file once the lookup has finished; null before that or when nothing was found.</summary>
        internal string? Path => _path;
        /// <summary>Raised on the UI thread each time a lookup finishes, found or not.</summary>
        internal event Action? Resolved;
        /// <summary>The lookup has finished, with art or without.</summary>
        internal bool IsResolved => _resolved;

        internal void Show()
        {
            if (_visible) return;
            _visible = true;
            if (_resolved) ApplyImage();
            else _ = LoadAsync();
        }

        internal void Hide()
        {
            if (!_visible) return;
            _visible = false;
            _request?.Cancel();
            _request = null;
            apply(null);
        }

        internal void Reload()
        {
            if (!_visible) return;
            Hide();
            if (shareImages && _path != null) SharedImages.Remove(_path, decodeWidth);
            _resolved = false;
            _path = null;
            Show();
        }

        private async Task LoadAsync()
        {
            using var request = new CancellationTokenSource();
            _request = request;
            try
            {
                // No queue here. Art that is already on disk comes back at once; what has to be searched for or downloaded
                // is limited where that work is done (ArtworkService), and may share a fetch with other cards. A queue
                // here made every cover on screen wait behind the few that were being looked up, which held their
                // places for as long as the network took.
                string? path = await lookup();
                if (request.IsCancellationRequested) return;
                _path = path;
                _resolved = true;
                ApplyImage();
                Resolved?.Invoke();
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception ex) { DebugLogger.Log($"[Art] card artwork failed: {ex.Message}"); }
            finally { if (_request == request) _request = null; }
        }

        private void ApplyImage()
        {
            if (_path == null) return;
            if (shareImages && SharedImages.Get(_path, decodeWidth) is { } kept)
            {
                apply(kept);
                return;
            }
            if (Uri.TryCreate(_path, UriKind.Absolute, out var uri))
            {
                try
                {
                    var image = new BitmapImage { DecodePixelWidth = decodeWidth, UriSource = uri };
                    if (shareImages) SharedImages.Put(_path, decodeWidth, image);
                    apply(image);
                }
                catch (Exception ex) { DebugLogger.Log($"[Art] card image failed: {ex.Message}"); }
            }
        }
    }

    /// <summary>
    /// The cover grids' decoded pictures, by file and decode width, the most recently shown kept (<see cref="Capacity"/>).
    /// A grid makes its tiles for what is in view and drops the rest: scrolling back, or coming back to a tab whose grid
    /// dropped its tiles while it was hidden (ShellPage.TabFar), made every tile decode its file again. A tile now takes
    /// the same picture back, already decoded, and shows it in its first frame.
    /// Invalidation: everything goes when ArtworkService replaces or deletes an art file (<see cref="ArtworkService.FilesChanged"/>,
    /// as a refresh or a new pick writes the same file name again), when a grid lets its covers go (<see cref="Clear"/>:
    /// Scarlett left the front), one file when it couldn't be decoded or its card loads it again.
    /// One cache per UI thread, as pictures belong to the thread that made them.
    /// </summary>
    internal static class SharedImages
    {
        // About a screen and a half of covers past what the grids hold realized, so leaving a tab and coming back finds them.
        private const int Capacity = 96;

        [ThreadStatic] private static RecentCache<(string Path, int Width), BitmapImage>? _cache;
        [ThreadStatic] private static int _filesChanged;

        internal static BitmapImage? Get(string path, int width) => Cache().TryGet((path, width), out var image) ? image : null;

        internal static void Put(string path, int width, BitmapImage image)
        {
            Cache().Put((path, width), image);
            // A file that can't be decoded isn't kept: the next tile tries it again, as it always has.
            image.ImageFailed += (_, _) =>
            {
                if (_cache != null && _cache.TryGet((path, width), out var kept) && ReferenceEquals(kept, image)) _cache.Remove((path, width));
            };
        }

        internal static void Remove(string path, int width) => _cache?.Remove((path, width));

        internal static void Clear() => _cache?.Clear();

        private static RecentCache<(string, int), BitmapImage> Cache()
        {
            var cache = _cache ??= new RecentCache<(string, int), BitmapImage>(Capacity);
            int changed = ArtworkService.FilesChanged;
            if (changed != _filesChanged)
            {
                cache.Clear();
                _filesChanged = changed;
            }
            return cache;
        }
    }
}
