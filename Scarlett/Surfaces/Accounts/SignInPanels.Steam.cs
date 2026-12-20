using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Surfaces.Themes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    internal sealed partial class SignInPanels
    {
        /// <summary>Linking a Steam account, from Settings: Steam's sign-in page in Scarlett's browser.</summary>
        internal void OpenSteamSignIn()
        {
            if (_settings.Active is not { } settings || ThemePreview.Holds(PreviewGate.SignIn)) return;
            var panel = new PadPanel(PanelSide.Full, "Steam", L10n.Get("LinkSteamAccount"));
            panel.List.Visibility = Visibility.Collapsed;
            panel.Extra = AccountSignIn.SteamBrowser(steamId =>
            {
                if (_settings.Active != settings || settings.ActivePage != panel) return;
                panel.Back?.Invoke();
                if (steamId == null)
                {
                    _host.ShowToast(L10n.Get("SteamAccountWasntLinkedTrySigningInAgain"), NoticeKind.Error);
                    return;
                }

                SettingsStore.Data.LinkedSteamId = steamId;
                SettingsStore.Save();
                // Signed in just now, also when this was signing in again after the sign-in expired: read the new
                // sign-in at once (it is otherwise read every six hours), which reads the whole Steam library again.
                SteamCommunity.NoteSignIn(true);
                _ = LoadSteamSessionAsync();
                settings.Refresh();
                _friendsFeed.RefreshSoon();
                _ = _friendsFeed.RefreshAsync();
                _host.ShowToast(L10n.Get("SteamAccountLinked"));
            });
            _settings.OpenPage(panel, L10n.Get("LinkSteamAccount"), wide: true);
        }

        /// <summary>
        /// Reads Steam's sign-in from Scarlett's browser. With renew, first loads steamcommunity.com pages in it, so Steam
        /// renews an expired sign-in (its renewal cookie lives in that browser), and returns /chat/clientjstoken's token.
        /// </summary>
        internal async Task<string?> LoadSteamSessionAsync(bool renew = false)
        {
            string? chatToken = null;
            var web = new WebView2 { Width = 1, Height = 1, Opacity = 0, IsHitTestVisible = false };
            _busy++;
            try
            {
                _root.Children.Add(web);
                await web.EnsureCoreWebView2Async();
                if (renew) chatToken = await RenewSteamSignInAsync(web.CoreWebView2);
                var cookies = await web.CoreWebView2.CookieManager.GetCookiesAsync("https://steamcommunity.com");
                SteamCommunity.UseSession(cookies.Select(c => new System.Net.Cookie(c.Name, c.Value, c.Path, c.Domain) { Secure = c.IsSecure, HttpOnly = c.IsHttpOnly }));
                DebugLogger.Log($"[Friends] Steam session: {cookies.Count} cookies, signed in: {SteamCommunity.HasSession}");
                // A linked account with no sign-in cookie left in the browser: Steam's sign-in is gone.
                if (!SteamCommunity.HasSession) SteamCommunity.NoteSignIn(false);
                _ = _libraryFeed.RefreshSteamOwnedWithSessionAsync();
                if (!renew) Services.Downloads.SteamRemoteProbe.RunIfAsked();
                await LogSteamSignInAsync(web.CoreWebView2, cookies);
            }
            catch (Exception ex) { DebugLogger.Log($"[Friends] Steam session unavailable: {ex.GetType().Name} {ex.Message}"); }
            finally
            {
                _busy--;
                // An awaited browser call continues right where the browser reports its result, so the lines above can
                // be running inside one of the browser's own callbacks. Closing it from in there leaves the browser's
                // code to carry on with what was just destroyed, which ended Scarlett now and then (an access violation
                // in WebView2). So it is closed on a later turn of the UI thread, after that callback has returned.
                // If the queue no longer takes work, Scarlett is closing and the browser goes with it.
                _dispatcher.TryEnqueue(() =>
                {
                    _root.Children.Remove(web);
                    web.Close();
                });
            }
            return chatToken;
        }

        /// <summary>
        /// Writes to the log how the browser holds Steam's sign-in (never a token): how long it can last is Steam's to
        /// say, and whether its cookies outlive this run depends on how it was signed in. For a problem report.
        /// </summary>
        private static async Task LogSteamSignInAsync(Microsoft.Web.WebView2.Core.CoreWebView2 web, IReadOnlyList<Microsoft.Web.WebView2.Core.CoreWebView2Cookie> community)
        {
            static (bool SessionOnly, string? Value)? Held(IReadOnlyList<Microsoft.Web.WebView2.Core.CoreWebView2Cookie> cookies, string name)
            {
                foreach (var cookie in cookies)
                    if (cookie.Name == name) return (cookie.IsSession, cookie.Value);
                return null;
            }
            try
            {
                var login = await web.CookieManager.GetCookiesAsync("https://login.steampowered.com");
                DebugLogger.Log("[Steam] " + SteamWebToken.DescribeSignIn(Held(community, "steamLoginSecure"), Held(login, "steamRefresh_steam"), DateTimeOffset.UtcNow));
            }
            catch (Exception ex) { DebugLogger.Log($"[Steam] the sign-in's cookies couldn't be read: {ex.GetType().Name}"); }
        }

        /// <summary>For SteamCommunity.RenewSession: renew Steam's sign-in in Scarlett's browser, on the UI thread.</summary>
        internal Task<string?> RenewSteamSessionAsync()
        {
            if (SettingsStore.Data.LinkedSteamId == null) return Task.FromResult<string?>(null);
            var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!_dispatcher.TryEnqueue(async () =>
                {
                    try { done.TrySetResult(await LoadSteamSessionAsync(renew: true)); }
                    catch (Exception ex) { done.TrySetException(ex); }
                }))
                done.TrySetResult(null);
            return done.Task;
        }

        /// <summary>The chat token endpoint first (light); if that isn't signed in, a real page (Steam renews there), then again.</summary>
        private static async Task<string?> RenewSteamSignInAsync(Microsoft.Web.WebView2.Core.CoreWebView2 web)
        {
            const string chat = "https://steamcommunity.com/chat/clientjstoken";
            var first = await SteamChatTokenAsync(web, chat);
            if (first.SignedIn == true) SteamCommunity.NoteSignIn(true);
            if (first.Token != null) return first.Token;
            bool loaded = await NavigateQuietlyAsync(web, "https://steamcommunity.com/my/");
            var again = await SteamChatTokenAsync(web, chat);
            // Steam's own page loaded, which is where it renews a sign-in, and Steam still says nobody is signed in: the
            // sign-in is over. A page that didn't load (no network yet) says nothing about it.
            if (again.SignedIn == true) SteamCommunity.NoteSignIn(true);
            else if (loaded && again.SignedIn == false) SteamCommunity.NoteSignIn(false);
            return again.Token;
        }

        /// <summary>What the chat token page says: signed in or not (null when it didn't load or can't be read), and its token when usable.</summary>
        private static async Task<(bool? SignedIn, string? Token)> SteamChatTokenAsync(Microsoft.Web.WebView2.Core.CoreWebView2 web, string url)
        {
            if (!await NavigateQuietlyAsync(web, url)) return (null, null);
            try
            {
                var script = await web.ExecuteScriptAsync("document.body ? document.body.innerText : ''");
                using var doc = JsonDocument.Parse(script);
                string? body = doc.RootElement.ValueKind == JsonValueKind.String ? doc.RootElement.GetString() : null;
                var (loggedIn, _, token) = SteamWebToken.ParseClientJsToken(body);
                DebugLogger.Log($"[Steam] chat token page: signed in {loggedIn}, token {SteamWebToken.Describe(token, DateTimeOffset.UtcNow)}");
                // Only Steam's own answer counts as "not signed in": an error page in its place isn't one.
                bool? signedIn = loggedIn ? true : SteamWebToken.IsClientJsToken(body) ? false : (bool?)null;
                return (signedIn, SteamWebToken.Usable(token, DateTimeOffset.UtcNow) ? token : null);
            }
            catch (Exception ex) { DebugLogger.Log($"[Steam] chat token page unreadable: {ex.GetType().Name}"); return (null, null); }
        }

        /// <summary>Navigate and wait for it to finish, at most 15 s. Logs the address without its query.</summary>
        private static async Task<bool> NavigateQuietlyAsync(Microsoft.Web.WebView2.Core.CoreWebView2 web, string url)
        {
            var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Done(Microsoft.Web.WebView2.Core.CoreWebView2 sender, Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e) => finished.TrySetResult(e.IsSuccess);
            web.NavigationCompleted += Done;
            try
            {
                web.Navigate(url);
                bool inTime = await Task.WhenAny(finished.Task, Task.Delay(TimeSpan.FromSeconds(15))) == finished.Task;
                bool ok = inTime && finished.Task.Result;
                DebugLogger.Log($"[Steam] renewing the sign-in: {new Uri(url).GetLeftPart(UriPartial.Path)} {(inTime ? ok ? "loaded" : "failed" : "timed out")}");
                return ok;
            }
            finally { web.NavigationCompleted -= Done; }
        }
    }
}
