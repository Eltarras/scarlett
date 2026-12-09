using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Windows.ApplicationModel.DataTransfer;

namespace Scarlett.Pages
{
    // Settings pages that came with the living room (Store setup, Repair Scarlett, Recent log, the Discord invitation),
    // which move with Settings. The living room's own menus are LivingRoomPanels (Scarlett/Surfaces/LivingRoom).
    public sealed partial class ShellPage
    {
        /// <summary>The living-room menu button as hints name it (Settings → In game → Menu button).</summary>
        private static string MenuButtonName => LivingRoomPanels.MenuButtonName;

        private void RepairScarlett() => Confirm(PanelSide.Full,
            L10n.Get("DownloadTheLatestVerifiedScarlettInstall"),
            L10n.Get("DownloadRepairInstaller"), async () =>
            {
                if (_updating) return;
                _updating = true;
                UpdateCheck.Release? release = null;
                try
                {
                    ShowToast(L10n.Get("CheckingForARepairInstaller"), spinner: true, ms: 15000);
                    release = await UpdateCheck.RepairReleaseAsync();
                    if (release == null) ShowToast(L10n.Get("NoVerifiedRepairInstaller"));
                }
                catch (Exception ex) { DebugLogger.Log($"[Update] repair check failed: {ex.Message}"); ShowToast(L10n.Get("CouldnTCheckForARepairInstaller")); }
                finally { _updating = false; }
                if (release != null) InstallUpdate(release);
            });

        private void OpenStoreSetup()
        {
            const string xboxStore = "ms-windows-store://pdp/?productid=9MV0B5HZVK9Z";
            const string gamingServices = "ms-windows-store://pdp/?productid=9MWPM2CQNLHN";
            var panel = new PadPanel(PanelSide.Full, L10n.Get("StoreSetup"), L10n.Format("Press0OrCtrlShiftHToGetBackToScarlett", MenuButtonName), settingsRows: true);
            panel.List.SetRows(new PadRow[]
            {
                new() { Label = L10n.Get("Steam"), Detail = L10n.Get("SignInToTheSteamClient"),
                    Invoke = () => _ = OpenUriAsync(GameSources.SteamAppsFolders().Count > 0
                        ? "steam://open/main" : "https://store.steampowered.com/about/") },
                new() { Label = L10n.Get("EpicGames"), Detail = L10n.Get("LinkAnAccountToSeeAndInstallYourGames"), Invoke = () => OpenEpicSignIn(null) },
                new() { Label = L10n.Get("XboxAndGamePass"), Detail = L10n.Get("SignInToTheXboxAppForGameInstalls"),
                    Invoke = () => _ = OpenUriAsync(IsStorePackageInstalled("Microsoft.GamingApp") ? "xbox://" : xboxStore) },
                new() { Label = L10n.Get("GamingServices"), Detail = L10n.Get("OpenTheMicrosoftStoreEntryForInstallation"),
                    Value = () => L10n.Get(IsStorePackageInstalled("Microsoft.GamingServices") ? "Installed" : "Missing"),
                    Invoke = () => _ = OpenUriAsync(gamingServices) },
                new() { Label = L10n.Get("GOGGalaxy"), Detail = L10n.Get("InstallOrSignInToGOGGalaxy"),
                    Invoke = () => _ = OpenUriAsync("https://www.gog.com/galaxy") },
                new() { Label = L10n.Get("RefreshLibrary"), Invoke = async () => { await LibraryService.ForceRefreshAsync(); ShowToast(L10n.Get("LibraryRefreshed")); } },
            });
            PushSettingsPage(panel, L10n.Get("StoreSetup"));
        }

        private static bool IsStorePackageInstalled(string packageName)
        {
            try
            {
                return new Windows.Management.Deployment.PackageManager().FindPackagesForUser(string.Empty)
                    .Any(package => package.Id.Name == packageName);
            }
            catch { return false; }
        }

        /// <summary>Settings → About → Join the Discord: the invitation as a code for a phone, or opened on this device.</summary>
        private async void OpenDiscordInvite()
        {
            var panel = new PadPanel(PanelSide.Right, L10n.Get("JoinTheDiscord"), DiscordInvite.ShortLink, 440);
            var code = new Image { Width = 210, Height = 210, HorizontalAlignment = HorizontalAlignment.Center };
            panel.Extra = code;
            panel.List.SetRows(new PadRow[]
            {
                new() { Label = L10n.Get("OpenOnThisPC"), Detail = L10n.Format("PressCtrlShiftHOr0ToReturn", MenuButtonName), Invoke = async () =>
                    {
                        if (!await DiscordInvite.OpenAsync()) ShowToast(L10n.Format("DiscordCouldntOpen", DiscordInvite.ShortLink));
                    } },
            });
            PushSettingsPage(panel, L10n.Get("JoinTheDiscord"));
            try { await PhoneCode.ShowAsync(code, new Uri(DiscordInvite.Link)); }
            catch (Exception ex) { DebugLogger.Log($"[Discord] QR code: {ex.GetType().Name}"); ShowToast(L10n.Get("CouldnTCreateAPhoneLink")); }
        }

        private void OpenDiagnosticLog()
        {
            string[] lines;
            try { lines = DebugLogger.RecentLines(); }
            catch (IOException) { ShowToast(L10n.Get("CouldnTReadTheLatestLog")); return; }
            var panel = new PadPanel(PanelSide.Full, L10n.Get("RecentLog"), L10n.Get("LatestEntriesFirst"), settingsRows: true);
            var rows = new List<PadRow>
            {
                new() { Label = L10n.Get("CopyRecentLog"), Enabled = lines.Length > 0, Invoke = () =>
                    {
                        var data = new DataPackage();
                        data.SetText(string.Join(Environment.NewLine, lines));
                        Clipboard.SetContent(data);
                        ShowToast(L10n.Get("LogCopied"));
                    } }
            };
            if (lines.Length == 0) rows.Add(PadRow.Section(L10n.Get("NoLogEntriesYet")));
            rows.AddRange(lines.Reverse().Select(line => new PadRow { Label = line, PreviewDetail = line }));
            panel.List.SetRows(rows);
            PushSettingsPage(panel, L10n.Get("RecentLog"), wide: true);
        }
    }
}