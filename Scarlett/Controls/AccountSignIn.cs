using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;

namespace Scarlett.Controls
{
    internal static class AccountSignIn
    {
        /// <summary>
        /// Starts a browser for Steam where this profile's sign-ins are kept (<see cref="ProfileStore.BrowserFolder"/>): the
        /// first profile's in the browser's usual place, any other's in a folder of its own.
        /// </summary>
        internal static async Task StartSteamAsync(WebView2 web)
        {
            if (ProfileStore.BrowserFolder is not string folder) await web.EnsureCoreWebView2Async();
            else await web.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateWithOptionsAsync(null, folder, null));
        }

        internal static WebView2 SteamBrowser(Action<string?> completed)
        {
            var callback = SteamSignIn.CreateReturnUri();
            var web = new WebView2();
            var lifetime = new CancellationTokenSource();
            var token = lifetime.Token;
            web.Unloaded += (_, _) =>
            {
                lifetime.Cancel();
                web.Close();
                lifetime.Dispose();
            };

            bool verifying = false;
            web.NavigationStarting += async (_, args) =>
            {
                if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var response) ||
                    response.GetLeftPart(UriPartial.Path) != callback.AbsoluteUri) return;
                args.Cancel = true;
                if (verifying) return;
                verifying = true;
                string? steamId = null;
                try { steamId = await SteamSignIn.VerifyAsync(callback, response, token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception ex) { DebugLogger.Log($"[Steam] account link failed: {ex.GetType().Name}"); }
                if (!token.IsCancellationRequested) completed(steamId);
            };
            if (ProfileStore.BrowserFolder == null) web.Source = SteamSignIn.AuthorizeUri(callback);
            else _ = OpenAsync();
            return web;

            async Task OpenAsync()
            {
                try
                {
                    await StartSteamAsync(web);
                    if (!token.IsCancellationRequested) web.Source = SteamSignIn.AuthorizeUri(callback);
                }
                // Never opened in the usual place instead: the sign-in would then be another person's.
                catch (Exception ex)
                {
                    DebugLogger.Log($"[Steam] the sign-in page didn't open: {ex.GetType().Name}");
                    if (!lifetime.IsCancellationRequested) completed(null);
                }
            }
        }

        /// <summary>
        /// Epic's sign-in page inside Scarlett. After you sign in, Epic loads its redirect page, which carries a one-time
        /// authorization code; it's read from that response here, so there is nothing to copy or paste. Gets the code once.
        /// </summary>
        internal static WebView2 EpicBrowser(Action<string> codeReceived)
        {
            var web = new WebView2();
            bool Received() => web.Tag is true;
            web.Unloaded += (_, _) => web.Close();

            void Accept(string? json)
            {
                if (Received() || string.IsNullOrWhiteSpace(json)) return;
                string code;
                try { code = EpicCodeFromJson(json); }
                catch (JsonException) { return; }
                if (code.Length == 0) return; // Epic answers without a code until you're signed in
                web.Tag = true;
                web.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed; // the page shows the code; don't leave it on screen
                codeReceived(code);
            }

            web.CoreWebView2Initialized += (_, _) =>
            {
                var core = web.CoreWebView2;
                if (core == null) return;
                core.WebResourceResponseReceived += async (_, args) =>
                {
                    if (Received() || !args.Request.Uri.StartsWith(Legendary.CodeRedirectUrl, StringComparison.OrdinalIgnoreCase)) return;
                    try
                    {
                        using var content = await args.Response.GetContentAsync();
                        if (content == null) return;
                        using var reader = new System.IO.StreamReader(System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(content));
                        Accept(await reader.ReadToEndAsync());
                    }
                    catch (Exception ex) { DebugLogger.Log($"[Epic] reading the sign-in response failed: {ex.GetType().Name}"); }
                };
                // Backup for a response served without a readable body: read the page itself.
                core.NavigationCompleted += async (_, _) =>
                {
                    if (Received() || !core.Source.StartsWith(Legendary.CodeRedirectUrl, StringComparison.OrdinalIgnoreCase)) return;
                    try
                    {
                        var text = await core.ExecuteScriptAsync("document.body ? document.body.innerText : ''");
                        Accept(JsonSerializer.Deserialize<string>(text));
                    }
                    catch (Exception ex) { DebugLogger.Log($"[Epic] reading the sign-in page failed: {ex.GetType().Name}"); }
                };
            };
            web.Source = Legendary.EmbeddedLoginUri;
            return web;
        }

        /// <summary>Epic didn't accept the code: show Epic's sign-in page again for another try.</summary>
        internal static void RestartEpicBrowser(WebView2 web)
        {
            web.Tag = null;
            web.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
            if (web.CoreWebView2 != null) web.CoreWebView2.Navigate(Legendary.EmbeddedLoginUri.AbsoluteUri);
            else web.Source = Legendary.EmbeddedLoginUri;
        }

        private static string EpicCodeFromJson(string json)
        {
            using var doc = JsonDocument.Parse(json.Trim());
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("authorizationCode", out var value)
                && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";
        }

        internal static async Task<string> ReadEpicCodeAsync(string text)
        {
            var code = text.Trim();
            if (code.Length == 0)
            {
                var clipboard = Clipboard.GetContent();
                if (clipboard.Contains(StandardDataFormats.Text)) code = (await clipboard.GetTextAsync()).Trim();
            }
            if (code.StartsWith('{'))
            {
                using var json = JsonDocument.Parse(code);
                code = json.RootElement.TryGetProperty("authorizationCode", out var value) ? value.GetString() ?? "" : "";
            }
            return code.Trim('"');
        }
    }
}
