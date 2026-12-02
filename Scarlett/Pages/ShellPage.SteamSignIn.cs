using Microsoft.UI.Xaml;
using Scarlett.Controls;
using Scarlett.Services;
using System;

namespace Scarlett.Pages
{
    public sealed partial class ShellPage
    {
        private void OpenSteamSignIn()
        {
            if (ActiveSettings is not { } settings) return;
            var panel = new PadPanel(PanelSide.Full, "Steam", "Link Steam account");
            panel.List.Visibility = Visibility.Collapsed;
            panel.Extra = AccountSignIn.SteamBrowser(steamId =>
            {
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
            });
            PushSettingsPage(panel, "Link Steam account", wide: true);
        }
    }
}
