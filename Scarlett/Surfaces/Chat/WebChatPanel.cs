using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.Services;
using System;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Steam's own chat page with one friend, inside Scarlett, with the sign-in Scarlett's browser already has: where a
    /// message to a Steam friend is written, as Steam takes messages only from its own chat. A puts the cursor in the
    /// page's message box and brings up the keyboard, the player writes and sends on the page itself, and B goes back to
    /// the friends. Scarlett reads nothing from the page and sends nothing through it.
    /// </summary>
    internal static class WebChatPanel
    {
        /// <summary>
        /// The page while it is open. The shell closes it when Scarlett leaves the front: it keeps a connection to Steam,
        /// which mustn't run behind a game.
        /// </summary>
        public static PadPanel? Showing { get; private set; }

        public static void Open(IShellHost host, string? url, Person friend)
        {
            if (url == null || Themes.ThemePreview.Holds(Themes.PreviewGate.SignIn)) return;
            var web = new WebView2();
            var page = new Grid();
            page.Children.Add(web);
            web.CoreWebView2Initialized += (_, _) =>
            {
                if (web.CoreWebView2 is not { } core) return;
                // Only Steam's pages open here, and links in messages open nothing.
                core.NavigationStarting += (_, args) => { if (!IsSteam(args.Uri)) args.Cancel = true; };
                core.NewWindowRequested += (_, args) => args.Handled = true;
                core.NavigationCompleted += (_, args) => DebugLogger.Log($"[Chat] Steam's chat page {(args.IsSuccess ? "loaded" : "didn't load: " + args.WebErrorStatus)}");
            };
            // Closed on a later turn of the UI thread: never from inside one of the browser's own callbacks.
            // A lambda, not web.Close itself: a delegate straight onto a Windows object can't be handed to the queue
            // (InvalidCastException), and the page then stayed open behind Scarlett.
            bool closed = false;
            web.Unloaded += (_, _) => page.DispatcherQueue.TryEnqueue(() =>
            {
                if (closed || web.IsLoaded) return; // back on screen meanwhile: still in use
                closed = true;
                web.Close();
                DebugLogger.Log("[Chat] Steam's chat page closed");
            });

            var panel = new PadPanel(PanelSide.Full, "Steam", friend.Name);
            panel.SetBody(page);
            panel.SetHints(("A", L10n.Get("ChatType")), ("B", L10n.Get("ChatBack")));
            panel.Closed += () =>
            {
                if (Showing == panel) Showing = null;
                OnScreenKeyboard.Hide();
            };
            panel.ExtraInput = button =>
            {
                switch (button)
                {
                    // Typing: the keyboard takes A too. Asking again would move the page with every letter.
                    case PadButton.A when page.Margin.Bottom > 0 && OnScreenKeyboard.Up(out _):
                        return true;
                    case PadButton.A:
                        web.Focus(FocusState.Programmatic);
                        if (web.CoreWebView2 is { } core) _ = core.ExecuteScriptAsync("(document.querySelector('textarea') || document.body).focus()");
                        OnScreenKeyboard.Show();
                        // The page's box is at its foot, where the keyboard comes up.
                        if (page.Margin.Bottom == 0) page.Margin = new Thickness(0, 0, 0, page.ActualHeight * 0.45);
                        return true;
                    case PadButton.B when page.Margin.Bottom > 0:
                        // The first B closes the keyboard, the next one the page.
                        OnScreenKeyboard.Hide();
                        page.Margin = new Thickness(0);
                        host.FocusShell();
                        return true;
                    default:
                        return false;
                }
            };
            web.Source = new Uri(url);
            Showing = panel;
            host.OpenPanel(panel);
        }

        private static bool IsSteam(string? address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            && (uri.Host is "steamcommunity.com" or "steampowered.com" || uri.Host.EndsWith(".steamcommunity.com", StringComparison.Ordinal)
                || uri.Host.EndsWith(".steampowered.com", StringComparison.Ordinal));
    }
}
