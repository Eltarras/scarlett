using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Services;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Controls
{
    /// <summary>Loads artwork while its card is realized and releases the image when it leaves the view.</summary>
    internal sealed class CardArtwork(Func<Task<string?>> lookup, int decodeWidth, Action<ImageSource?> apply)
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
            if (_path != null && Uri.TryCreate(_path, UriKind.Absolute, out var uri))
            {
                try { apply(new BitmapImage { DecodePixelWidth = decodeWidth, UriSource = uri }); }
                catch (Exception ex) { DebugLogger.Log($"[Art] card image failed: {ex.Message}"); }
            }
        }
    }
}
