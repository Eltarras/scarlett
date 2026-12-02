using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Library;
using System;
using System.Threading;

namespace Scarlett.Pages
{
    public sealed partial class ShellPage
    {
        private void OpenSteamSignIn()
        {
            if (ActiveSettings is not { } settings) return;
            var callback = SteamSignIn.CreateReturnUri();
            var web = new WebView2();
            var panel = new PadPanel(PanelSide.Full, "Steam", "Link Steam account") { Extra = web };
            panel.List.Visibility = Visibility.Collapsed;
            var cancellation = new CancellationTokenSource();
            panel.Closed += () => cancellation.Cancel();
            bool verifying = false;
            web.NavigationStarting += async (sender, args) =>
            {
                if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var response) ||
                    response.GetLeftPart(UriPartial.Path) != callback.AbsoluteUri) return;
                args.Cancel = true;
                if (verifying) return;
                verifying = true;
                try
                {
                    var steamId = await SteamSignIn.VerifyAsync(callback, response, cancellation.Token);
                    if (ActiveSettings != settings || settings.ActivePage != panel) return;
                    panel.Back?.Invoke();
                    if (steamId == null)
                    {
                        ShowToast("Steam account wasn’t linked. Try signing in again.");
                        return;
                    }

                    SettingsStore.Data.LinkedSteamId = steamId;
                    SettingsStore.Save();
                    settings.Refresh();
                    _nextFriendsRefresh = DateTimeOffset.MinValue;
                    _ = RefreshFriendsAsync();
                    ShowToast("Steam account linked");
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    DebugLogger.Log($"[Steam] account link failed: {ex.GetType().Name}");
                    if (ActiveSettings == settings && settings.ActivePage == panel)
                    {
                        panel.Back?.Invoke();
                        ShowToast("Couldn’t verify your Steam sign-in. Try again.");
                    }
                }
            };
            PushSettingsPage(panel, "Link Steam account", wide: true);
            web.Source = SteamSignIn.AuthorizeUri(callback);
        }
    }
}
