using Microsoft.Win32;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Surfaces.Themes;
using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.System;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// "View on {store}": opens a game's own page in its store (X on the game page, ≡ Options, X in the store picker). The
    /// links are tried in order (<see cref="StorePage.Links"/>): the store's app when it is installed, else its web page.
    /// Scarlett stays open behind it, as it does for Buy.
    /// </summary>
    internal static class StorePageOpener
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };

        /// <summary>The words for the action: "View on Steam".</summary>
        public static string Label(StorePageInfo info) => L10n.Format("ViewOn0", UnifiedStore.StoreName(info.Source));

        /// <summary>Opens the page: a notice first, then the first link that opens; an error notice when none does.</summary>
        public static void Open(IShellHost host, StorePageInfo info) => Open((text, kind) => host.ShowToast(text, kind), info);

        /// <summary>The same, with its notices said by <paramref name="say"/>: the window has its own.</summary>
        public static async void Open(Action<string, NoticeKind> say, StorePageInfo info)
        {
            // async void: an error escaping here would end the app. Log it and stay up.
            try
            {
                if (ThemePreview.Holds(PreviewGate.LeaveScarlett)) return;
                string store = UnifiedStore.StoreName(info.Source);
                say(L10n.Format("Opening0On1", info.Title, store), NoticeKind.Info);
                using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                var full = await StorePage.CompleteAsync(info, Http, cancel.Token);
                foreach (var link in StorePage.Links(full))
                {
                    if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || !HasHandler(uri)) continue;
                    bool opened;
                    if (uri.Scheme != "https") PreloadLaunchers.PlayerOpens();
                    try { opened = await Launcher.LaunchUriAsync(uri); }
                    catch (Exception ex) { DebugLogger.Log($"[StorePage] {uri.Scheme} failed: {ex.Message}"); opened = false; }
                    DebugLogger.Log($"[StorePage] {info.Source} {(opened ? "opened" : "didn't open")} {uri.Scheme}:{(uri.Scheme == "https" ? uri.Host : "")}");
                    if (opened) return;
                }
                say(L10n.Format("CouldnTOpen0", store), NoticeKind.Error);
            }
            catch (Exception ex) { DebugLogger.Log($"[CRASH] store page: {ex}"); }
        }

        /// <summary>
        /// Something on this PC opens links of this kind: always for the web; for an app's own links (steam://, msxbox://,
        /// com.epicgames.launcher://), the app registered them. Windows would otherwise offer to look for an app in the
        /// Microsoft Store instead of going on to the web page.
        /// </summary>
        private static bool HasHandler(Uri uri)
        {
            if (uri.Scheme == Uri.UriSchemeHttps) return true;
            try
            {
                using var key = Registry.ClassesRoot.OpenSubKey(uri.Scheme);
                return key != null;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[StorePage] can't read the handler for {uri.Scheme}: {ex.GetType().Name}");
                return true;
            }
        }
    }
}
