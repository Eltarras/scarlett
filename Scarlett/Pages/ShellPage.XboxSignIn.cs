using Microsoft.UI.Text;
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
        /// <summary>Xbox sign-in with a code entered on another device, so it works with a controller.</summary>
        private async void OpenXboxSignIn()
        {
            if (ActiveSettings is not { } settings) return;
            if (XboxFriends.SignedIn)
            {
                Confirm(PanelSide.Right, "Sign out of Xbox? Your Xbox friends leave the Friends page.", "Sign out", () =>
                {
                    XboxFriends.SignOut();
                    settings.Refresh();
                    _nextFriendsRefresh = DateTimeOffset.MinValue;
                    _ = RefreshFriendsAsync();
                });
                return;
            }

            var panel = new PadPanel(PanelSide.Full, "Xbox", "Sign in to Xbox");
            panel.List.Visibility = Visibility.Collapsed;
            var body = new StackPanel { Spacing = 18, MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var step = new TextBlock { Text = "Getting a sign-in code…", FontSize = 18, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            var code = new TextBlock { FontSize = 48, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, IsTextSelectionEnabled = true, CharacterSpacing = 200 };
            var note = new TextBlock
            {
                Text = "Scarlett uses your Xbox sign-in only to show your Xbox friends and what they play. This sign-in isn't approved by Microsoft, so it may stop working.",
                FontSize = 13, Foreground = (Microsoft.UI.Xaml.Media.Brush)Resources["Muted"], TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
            };
            body.Children.Add(step);
            body.Children.Add(code);
            body.Children.Add(note);
            panel.Extra = body;
            var cts = new CancellationTokenSource();
            panel.Closed += () => cts.Cancel();
            PushSettingsPage(panel, "Sign in to Xbox", wide: true);

            try
            {
                var device = await XboxFriends.StartSignInAsync();
                step.Text = $"On your phone or another device, go to {device.VerificationUri.Replace("https://", "")} and enter this code:";
                code.Text = device.UserCode;
                bool ok = await XboxFriends.FinishSignInAsync(device, cts.Token);
                if (ActiveSettings != settings || settings.ActivePage != panel) return;
                panel.Back?.Invoke();
                settings.Refresh();
                if (!ok) { ShowToast("Xbox sign-in didn’t finish. Try again."); return; }
                ShowToast(XboxFriends.Gamertag is string tag ? $"Signed in to Xbox as {tag}" : "Signed in to Xbox");
                _nextFriendsRefresh = DateTimeOffset.MinValue;
                _ = RefreshFriendsAsync();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Xbox] sign-in failed: {ex.GetType().Name} {ex.Message}");
                step.Text = "Couldn’t reach Microsoft’s sign-in. Check the connection and try again.";
                code.Text = "";
            }
        }
    }
}
