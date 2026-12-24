using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Surfaces.Themes;
using System;
using System.Collections.Generic;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// A chat that is off until the player turns it on (Steam, Epic): what turning it on means, and doing it. The same in
    /// full screen (ChatOfferView) and in Scarlett's window (WindowPage.Friends).
    /// </summary>
    internal static class ChatOffer
    {
        public static string Title(FriendService service) => L10n.Get(service == FriendService.Epic ? "EpicChatTitle" : "SteamChatTitle");

        /// <summary>An icon, a line, and more about it (null for none).</summary>
        public static IReadOnlyList<(string Glyph, string Title, string? Body)> Points(FriendService service) => service == FriendService.Epic ?
        [
            ("\uE7BA", L10n.Get("EpicChatRisk"), L10n.Get("EpicChatRiskBody")),
            ("\uE8D7", L10n.Get("EpicChatKey"), L10n.Get("EpicChatKeyBody")),
            ("\uE72E", L10n.Get("EpicChatStored"), L10n.Get("EpicChatStoredBody")),
            ("\uE7E8", L10n.Get("ChatWhileOpen"), L10n.Get("EpicChatOpenOffer")),
        ] :
        [
            ("\uE7BA", L10n.Get("SteamChatRisk"), L10n.Get("SteamChatRiskBody")),
            ("\uE716", L10n.Get("SteamChatOnline"), L10n.Get("SteamChatOnlineOffer")),
            ("\uE72E", L10n.Get("SteamChatSignIn"), L10n.Get("SteamChatSignInBody")),
            ("\uE823", L10n.Get("ChatWhileOpen"), null),
        ];

        /// <summary>Turns it on, on the player's press only. The setting's own event (setting.changed) tells the pages. False when it couldn't be.</summary>
        public static bool TurnOn(FriendService service, Action<string, NoticeKind> say)
        {
            if (ThemePreview.Holds(PreviewGate.SignIn)) return false;
            string setting;
            if (service == FriendService.Epic)
            {
                _ = EpicChat.TurnAsync(on: true);
                if (!EpicChat.TurnedOn) // signed out meanwhile
                {
                    say(L10n.Get("EpicChatNeedsAccount"), NoticeKind.Error);
                    return false;
                }
                setting = nameof(Models.ScarlettSettingsData.EpicChatAccount);
            }
            else if (service == FriendService.Steam && SteamChat.Account is string account)
            {
                SettingsStore.Data.SteamChatAccount = account;
                setting = nameof(Models.ScarlettSettingsData.SteamChatAccount);
            }
            else return false;
            SettingsRowsBase.Saved(setting);
            return true;
        }
    }
}
