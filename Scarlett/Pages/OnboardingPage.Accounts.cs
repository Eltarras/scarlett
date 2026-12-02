using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Pages
{
    public sealed partial class OnboardingPage
    {
        private enum AccountPage { List, Steam, Epic, EpicWeb, EpicCode }
        private AccountPage _accountPage;
        private bool _epicLinked;
        internal bool EpicLinked => _epicLinked;

        private UIElement RenderAccounts() => _accountPage switch
        {
            AccountPage.Steam => RenderSteamAccount(),
            AccountPage.Epic => RenderEpicAccount(),
            AccountPage.EpicWeb => RenderEpicWeb(),
            AccountPage.EpicCode => RenderEpicCode(),
            _ => RenderAccountList(),
        };

        private UIElement RenderAccountList()
        {
            var page = Heading("Bring in your games", "Sign in to add more games and activity. Installed games appear automatically.");
            bool steamLinked = SettingsStore.Data.LinkedSteamId != null;
            page.Children.Add(DetailRow("Steam", "Link your public Steam profile for friends and activity.", "\uE77B",
                steamLinked ? Text("Linked", 14, Muted) : MakeButton("Sign in to Steam", () => ShowAccount(AccountPage.Steam))));

            var epic = MakeButton("Sign in to Epic", () => ShowAccount(AccountPage.Epic));
            epic.Visibility = _epicLinked ? Visibility.Collapsed : Visibility.Visible;
            var epicStatus = Text("Linked", 14, Muted);
            epicStatus.Visibility = _epicLinked ? Visibility.Visible : Visibility.Collapsed;
            var epicAction = new Grid { Children = { epic, epicStatus } };
            page.Children.Add(DetailRow("Epic Games", "See and install the games you own.", "\uE7FC", epicAction));
            if (!_epicLinked) _ = CheckEpicAccountAsync(epic, epicStatus);

            page.Children.Add(DetailRow("Xbox and Game Pass", "Uses the account signed in to the Xbox app.", "\uE713",
                Text(DetectXboxApp() ? "Xbox app detected" : "Xbox app not detected", 14, Muted)));
            AddAction("Go to Home", Finish, primary: true);
            AddBack();
            return page;
        }

        private static bool DetectXboxApp()
        {
            try
            {
                return new Windows.Management.Deployment.PackageManager().FindPackagesForUser(string.Empty)
                    .Any(package => package.Id.Name == "Microsoft.GamingApp");
            }
            catch { return false; }
        }

        private async Task CheckEpicAccountAsync(Button signIn, TextBlock status)
        {
            try
            {
                if (!await Legendary.IsSignedInAsync()) return;
                _epicLinked = true;
                if (signIn.FocusState != FocusState.Unfocused)
                    DispatcherQueue.TryEnqueue(() => Actions.Children.OfType<Button>().FirstOrDefault()?.Focus(FocusState.Programmatic));
                signIn.Visibility = Visibility.Collapsed;
                status.Visibility = Visibility.Visible;
            }
            catch (Exception ex) { DebugLogger.Log($"[Epic] onboarding status check failed: {ex.GetType().Name}"); }
        }

        private UIElement RenderSteamAccount()
        {
            var page = Heading("Sign in to Steam", "Sign in on Steam’s page below to link your profile to Scarlett.");
            var web = AccountSignIn.SteamBrowser(steamId =>
            {
                if (!IsShowingAccount(AccountPage.Steam)) return;
                if (steamId != null)
                {
                    SettingsStore.Data.LinkedSteamId = steamId;
                    SettingsStore.Save();
                }
                ShowAccount(AccountPage.List);
                Hint.Text = steamId == null ? "Steam sign-in couldn’t be verified. Select Sign in to Steam to try again." : "Steam account linked.";
            });
            web.Height = 435;
            page.Children.Add(web);
            AddAction("Back to accounts", Back);
            Hint.Text = "Use touch, a mouse, or a keyboard to sign in on Steam’s page.";
            return page;
        }

        // Epic: the launcher's sign-in is the easy path (nothing to type); Epic's own page inside Scarlett is the backup,
        // and a browser plus a pasted code is the last resort (for sign-in methods that refuse embedded pages, like Google).
        private UIElement RenderEpicAccount()
        {
            var page = Heading("Sign in to Epic Games", "Choose how to connect your Epic account.");
            bool launcher = Legendary.LauncherSignInFound;
            var options = new StackPanel { Spacing = 10, Margin = new Thickness(0, 10, 0, 0), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };

            var recommended = Choice("Use the Epic Games Launcher",
                launcher
                    ? "Easiest. You’re signed in to the Epic Games Launcher on this device, so there’s nothing to type. Scarlett takes over that sign-in, and the launcher signs out."
                    : "Easiest. Sign in to the Epic Games Launcher on this device first, then come back and select this. Scarlett takes over that sign-in, and the launcher signs out.",
                false,
                () => LinkEpicAsync(Legendary.TryImportLauncherLoginAsync,
                    "No Epic Games Launcher sign-in was found. Sign in to the launcher first, or sign in on Epic’s website."),
                badge: "Recommended");
            options.Children.Add(recommended);
            options.Children.Add(Choice("Sign in on Epic’s website",
                "Sign in with your Epic email and password on Epic’s page, right here in Scarlett.",
                false, () => ShowAccount(AccountPage.EpicWeb)));
            page.Children.Add(options);
            _initialFocus = recommended;

            AddAction("Back to accounts", Back);
            Hint.Text = launcher ? "Epic Games Launcher sign-in found on this device." : "";
            return page;
        }

        private UIElement RenderEpicWeb()
        {
            var page = Heading("Sign in on Epic’s website", "Sign in on Epic’s page below. Scarlett links your account as soon as you’re done.");
            Microsoft.UI.Xaml.Controls.WebView2? web = null;
            web = AccountSignIn.EpicBrowser(code =>
            {
                if (!IsShowingAccount(AccountPage.EpicWeb)) return;
                LinkEpicAsync(() => Legendary.SignInWithCodeAsync(code),
                    "Epic didn’t accept the sign-in. Try again, or use the Epic Games Launcher.", from: AccountPage.EpicWeb,
                    failed: () => AccountSignIn.RestartEpicBrowser(web!));
            });
            web.Height = 435;
            page.Children.Add(web);
            AddAction("Back", Back);
            AddAction("Use a browser instead", () => ShowAccount(AccountPage.EpicCode));
            Hint.Text = "Use touch, a mouse, or a keyboard to sign in on Epic’s page.";
            return page;
        }

        private UIElement RenderEpicCode()
        {
            var page = Heading("Sign in with a browser", "For sign-in methods Epic’s page won’t allow here, like Google or Apple. Sign in in your browser, copy the authorizationCode it shows, and paste it below.");
            var codeBox = new PasswordBox
            {
                Header = "Epic authorization code",
                PlaceholderText = "Paste the code from Epic",
                PasswordRevealMode = PasswordRevealMode.Hidden,
                MaxWidth = 540,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            codeBox.Unloaded += (_, _) => codeBox.Password = "";
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 6, 0, 0) };
            buttons.Children.Add(MakeButton("Open Epic sign-in in browser", async () =>
            {
                try { if (await Windows.System.Launcher.LaunchUriAsync(new Uri(Legendary.LoginUrl))) return; }
                catch { }
                if (IsShowingAccount(AccountPage.EpicCode)) Hint.Text = "Couldn’t open the Epic sign-in page.";
            }));
            page.Children.Add(buttons);
            page.Children.Add(codeBox);
            AddAction("Paste code and sign in", () => LinkEpicAsync(async () =>
            {
                var code = await AccountSignIn.ReadEpicCodeAsync(codeBox.Password);
                codeBox.Password = "";
                return await Legendary.SignInWithCodeAsync(code);
            }, "Epic couldn’t accept the code. Open Epic sign-in to get a new one.", from: AccountPage.EpicCode), primary: true);
            AddAction("Back", Back);
            return page;
        }

        private async void LinkEpicAsync(Func<Task<bool>> signIn, string failure, AccountPage from = AccountPage.Epic, Action? failed = null)
        {
            if (_busy) return;
            _busy = true;
            foreach (var button in _actions.Keys) button.IsEnabled = false;
            Hint.Text = "Connecting to Epic Games…";
            try
            {
                _epicLinked = await signIn();
                if (!_epicLinked)
                {
                    Hint.Text = failure;
                    if (IsShowingAccount(from)) failed?.Invoke();
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Epic] onboarding sign-in failed: {ex.GetType().Name}");
                Hint.Text = "Couldn’t connect to Epic Games. Try again.";
                if (IsShowingAccount(from)) failed?.Invoke();
            }
            finally
            {
                _busy = false;
                foreach (var button in _actions.Keys) button.IsEnabled = true;
            }

            if (_epicLinked && IsShowingAccount(from))
            {
                ShowAccount(AccountPage.List);
                Hint.Text = "Epic Games account linked.";
            }
        }

        private bool IsShowingAccount(AccountPage account) => Visibility == Visibility.Visible
            && _steps[_stage] == Step.Accounts && _accountPage == account;

        private void ShowAccount(AccountPage account)
        {
            _accountPage = account;
            Render();
        }
    }
}
