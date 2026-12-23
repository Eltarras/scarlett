using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using System;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Settings → Accounts: your name, the store accounts and Store setup, then the API keys, a group of rows each. The
    /// sign-ins and Store setup are <see cref="SignInPanels"/>; names and keys are typed on <see cref="TextEntry"/>.
    /// </summary>
    internal sealed class AccountsSettingsRows : SettingsRowsBase
    {
        /// <summary>The page your name and the API keys are typed on.</summary>
        private readonly TextEntry _textEntry;

        /// <summary>The store sign-ins and Store setup, and whether an Epic account is signed in.</summary>
        private readonly SignInPanels _signIn;

        public AccountsSettingsRows(SettingsRowsContext context, TextEntry textEntry, SignInPanels signIn) : base(context)
        {
            _textEntry = textEntry;
            _signIn = signIn;
        }

        public override void Register()
        {
            AddCategory(SettingsViewModel.AccountsId, rail: 700, hub: 1000, () => new(L10n.Get("Accounts"), "\uE77B", AccountsSummary));
            AddRows("accounts", SettingsViewModel.AccountsId, 0, AccountRows);
            AddRows("accounts.apiKeys", SettingsViewModel.AccountsId, 100, ApiKeyRows);
        }

        /// <summary>Your name, the store accounts, the Xbox app and Store setup (accounts).</summary>
        private PadRow[] AccountRows()
        {
            var d = SettingsStore.Data;
            return
            [
                new() { Label = L10n.Get("YourName"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("YourNameDescription"),
                    Value = () => d.ProfileName ?? Environment.UserName,
                    Invoke = () => _textEntry.Edit(L10n.Get("YourName"), Environment.UserName, d.ProfileName, v => { d.ProfileName = v; Saved(nameof(d.ProfileName)); }) },
                new() { Label = L10n.Get("EpicGamesAccount"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("EpicGamesAccountDescription"),
                    Value = () => _signIn.EpicSignedIn ? L10n.Get("SignedIn") : L10n.Get("NotSignedIn"), Invoke = () => _signIn.OpenEpicSignIn(null) },
                .. ChatSwitches.Epic ? new[] { EpicChatRow() } : [],
                new() { Label = L10n.Get("SteamAccount"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("SteamAccountDescription"),
                    Value = () => L10n.Get(d.LinkedSteamId == null ? "NotLinked" : SteamExpired ? "SignInExpired" : "Linked"),
                    Note = () => SteamExpired ? L10n.Get("SteamSignInExpiredDetail") : null,
                    ExtraLabel = () => SteamExpired ? L10n.Get("SignInAgain") : null, ExtraAction = _signIn.OpenSteamSignIn,
                    Invoke = _signIn.OpenSteamSignIn },
                .. ChatSwitches.Steam ? new[] { SteamChatRow() } : [],
                new() { Label = L10n.Get("XboxFriends"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("XboxFriendsDescription"),
                    Value = () => XboxFriends.SignedIn ? XboxFriends.Gamertag ?? L10n.Get("SignedIn") : L10n.Get("NotSignedIn"),
                    Invoke = _signIn.OpenXboxSignIn },
                .. ChatSwitches.Xbox ? new[] { XboxChatRow() } : [],
                new() { Label = L10n.Get("OpenXboxApp"), Glyph = "",
                    Detail = L10n.Get("OpenXboxAppDescription"),
                    Invoke = OpenXboxApp },
                new() { Label = L10n.Get("StoreSetup"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("StoreSetupDescription"), Invoke = _signIn.OpenStoreSetup },
            ];
        }

        /// <summary>Steam messages on the Friends page: off until the player has read what that means (accounts).</summary>
        private PadRow SteamChatRow()
        {
            var d = SettingsStore.Data;
            return new()
            {
                Label = L10n.Get("SteamChatExperimental"), Glyph = "\uE8BD", OpensPage = true, Indent = true,
                Detail = L10n.Get("SteamChatDescription"),
                Value = () => L10n.Get(SteamChat.TurnedOn ? "On" : "Off"),
                Blocked = () => SteamChat.Account == null ? L10n.Get("SteamChatNeedsAccount") : null,
                Invoke = () => ChatConsentPanel.Open(Settings, "Steam", L10n.Get("SteamChatTitle"),
                [
                    new("\uE7BA", L10n.Get("SteamChatRisk"), L10n.Get("SteamChatRiskBody")),
                    new("\uE716", L10n.Get("SteamChatOnline"), L10n.Get("SteamChatOnlineBody")),
                    new("\uE72E", L10n.Get("SteamChatSignIn"), L10n.Get("SteamChatSignInBody")),
                    new("\uE7E8", L10n.Get("ChatWhileOpen"), L10n.Get("ChatWhileOpenBody")),
                ], SteamChat.TurnedOn, on =>
                {
                    d.SteamChatAccount = on ? SteamChat.Account : null;
                    Saved(nameof(d.SteamChatAccount));
                }, new PadRow
                {
                    Label = L10n.Get("SteamChatShowOnline"), Glyph = "\uE716",
                    IsOn = () => !d.SteamChatKeepStatus, Adjust = _ => { d.SteamChatKeepStatus = !d.SteamChatKeepStatus; Saved(nameof(d.SteamChatKeepStatus)); },
                }),
            };
        }

        /// <summary>Epic messages on the Friends page: off until the player has read what that means (accounts).</summary>
        private PadRow EpicChatRow()
        {
            // Read from Epic's sign-in file, again only until there is one: signing in on this page counts at once.
            string? account = EpicChat.Account;
            return new()
            {
                Label = L10n.Get("EpicChatExperimental"), Glyph = "\uE8BD", OpensPage = true, Indent = true,
                Detail = L10n.Get("EpicChatDescription"),
                Value = () => L10n.Get(EpicChat.TurnedOn ? "On" : "Off"),
                // On, it can be turned off whatever became of the sign-in.
                Blocked = () => !EpicChat.TurnedOn && (account ??= EpicChat.Account) == null ? L10n.Get("EpicChatNeedsAccount") : null,
                Invoke = () => ChatConsentPanel.Open(Settings, "Epic Games", L10n.Get("EpicChatTitle"),
                [
                    new("\uE7BA", L10n.Get("EpicChatRisk"), L10n.Get("EpicChatRiskBody")),
                    new("\uE8D7", L10n.Get("EpicChatKey"), L10n.Get("EpicChatKeyBody")),
                    new("\uE72E", L10n.Get("EpicChatStored"), L10n.Get("EpicChatStoredBody")),
                    new("\uE7E8", L10n.Get("ChatWhileOpen"), L10n.Get("EpicChatOpenBody")),
                ], EpicChat.TurnedOn, on =>
                {
                    if (!EpicChat.Turn(on)) Host.ShowToast(L10n.Get("EpicChatKeyNotDeleted"), NoticeKind.Error);
                    else if (on && !EpicChat.TurnedOn) Host.ShowToast(L10n.Get("EpicChatNeedsAccount"), NoticeKind.Error); // signed out meanwhile
                    Saved(nameof(ScarlettSettingsData.EpicChatAccount));
                }),
            };
        }

        /// <summary>Xbox messages on the Friends page: on with the Xbox sign-in, until the player turns them off (accounts).</summary>
        private PadRow XboxChatRow()
        {
            var d = SettingsStore.Data;
            return new()
            {
                Label = L10n.Get("XboxChat"), Glyph = "\uE8BD", Indent = true,
                Detail = L10n.Get("XboxChatDescription"),
                Blocked = () => XboxChat.HasAccount ? null : L10n.Get("XboxChatNeedsAccount"),
                IsOn = () => XboxChat.TurnedOn,
                Adjust = _ => { d.XboxChatOff = !d.XboxChatOff; Saved(nameof(d.XboxChatOff)); },
            };
        }

        /// <summary>Keeps an API key in the Credential Locker; false when Windows refused it.</summary>
        private static bool SaveKey(string name, string? key, string setting)
        {
            if (!SecretStore.Set(name, key)) return false;
            Saved(setting);
            return true;
        }

        /// <summary>The keys for artwork and prices (accounts.apiKeys). Library → Game details and art points here for the SteamGridDB key.</summary>
        private PadRow[] ApiKeyRows()
        {
            var d = SettingsStore.Data;
            return
            [
                PadRow.Section(L10n.Get("APIKeys")),
                new() { Label = L10n.Get("SteamGridDBAPIKey"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("SteamGridDBAPIKeyDescription"),
                    Value = () => KeyState(d.SteamGridDbApiKey),
                    Invoke = () => _textEntry.EditKey(L10n.Get("SteamGridDBAPIKey"), "steamgriddb.com → Preferences → API", d.SteamGridDbApiKey, v => SaveKey("SteamGridDB", v, nameof(d.SteamGridDbApiKey))) },
                new() { Label = L10n.Get("IsThereAnyDealAPIKey"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("LookUpEpicAndGOGPricesInYourCurrency"),
                    Value = () => KeyState(d.IsThereAnyDealKey),
                    Invoke = () => _textEntry.EditKey(L10n.Get("IsThereAnyDealAPIKey"), "isthereanydeal.com → Apps → API key", d.IsThereAnyDealKey, v => SaveKey("IsThereAnyDeal", v, nameof(d.IsThereAnyDealKey))) },
            ];
        }

        /// <summary>Steam has said the linked account's web sign-in is over (<see cref="SteamCommunity.SignIn"/>).</summary>
        private static bool SteamExpired =>
            SettingsStore.Data.LinkedSteamId != null && SteamCommunity.SignIn == SteamSignInState.Expired;

        /// <summary>"alex · 1 store connected" (Epic, Steam and Xbox count as stores; not Steam with an expired sign-in).</summary>
        private string AccountsSummary()
        {
            var d = SettingsStore.Data;
            int stores = (_signIn.EpicSignedIn ? 1 : 0) + (d.LinkedSteamId != null && !SteamExpired ? 1 : 0) + (XboxFriends.Available && XboxFriends.SignedIn ? 1 : 0);
            string connected = stores switch
            {
                0 => L10n.Get("NoStoresConnected"),
                1 => L10n.Get("OneStoreConnected"),
                _ => L10n.Format("StoresConnected0", stores),
            };
            return $"{d.ProfileName ?? Environment.UserName} · {connected}";
        }

        private static string KeyState(string? key) => SettingsStore.Clean(key) == null ? L10n.Get("NotSet") : L10n.Get("SetWithCheck");

        private async void OpenXboxApp()
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(new Uri("xbox://")))
                Host.ShowToast(L10n.Get("InstallTheXboxAppToSignIn"));
        }
    }
}
