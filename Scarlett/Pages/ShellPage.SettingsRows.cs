using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.HostApi;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using Scarlett.Surfaces;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel;

namespace Scarlett.Pages
{
    // Settings: each group of rows, built here and registered for its category (settings.rows) by ShellPage.Settings.cs
    // (RegisterSettingsCategories). Every builder is called again by SettingsView.Rebuild, so rows that depend on the
    // device profile or power control follow it. Next to each group, the summary line its category shows.
    public sealed partial class ShellPage
    {
        /// <summary>A setting was changed: saved, and the screens that show it follow (<see cref="SettingsRowsBase.Saved"/>).</summary>
        private static void Saved(string setting) => SettingsRowsBase.Saved(setting);

        // ── Library ─────────────────────────────────────────────────────

        private static readonly string[] LibrarySources = { "Steam", "Xbox", "Epic", "GOG" };

        private PadRow[] LibraryRows()
        {
            var d = SettingsStore.Data;
            PadRow SourceToggle(string name) => new()
            {
                Label = name,
                Glyph = "",
                IsOn = () => !d.DisabledSources.Contains(name),
                Detail = L10n.Format("IncludeGamesFrom0InYourLibrary", name),
                Adjust = dir =>
                {
                    if (!d.DisabledSources.Remove(name)) d.DisabledSources.Add(name);
                    Saved(nameof(d.DisabledSources));
                    _ = LibraryService.ForceRefreshAsync();
                },
            };
            return
            [
                PadRow.Section(L10n.Get("Sources")),
                .. LibrarySources.Select(SourceToggle),
                PadRow.Section(L10n.Get("Add")),
                new() { Label = L10n.Get("AddAGame2"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("AddAGame2Description"), Invoke = () => OpenAddPicker(false) },
                new() { Label = L10n.Get("AddAnApp2"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("AddAnApp2Description"), Invoke = () => OpenAddPicker(true) },
                new() { Label = L10n.Get("AddEmulatedGames2"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("AddEmulatedGames2Description"), Invoke = OpenAddEmulated },
                PadRow.Section(L10n.Get("Display")),
                new() { Label = L10n.Get("EmulatedCartridges"), Glyph = "",
                    Detail = L10n.Get("EmulatedCartridgesDescription"),
                    IsOn = () => !d.HideEmulatedCartridges,
                    Adjust = _ => { d.HideEmulatedCartridges = !d.HideEmulatedCartridges; Saved(nameof(d.HideEmulatedCartridges)); } },
                PadRow.Section(L10n.Get("Maintenance")),
                new() { Label = L10n.Get("RefreshLibraryNow"), Glyph = "", Detail = L10n.Get("ScanYourSourcesForChanges"),
                    Invoke = () => { _ = LibraryService.ForceRefreshAsync(); ShowToast(L10n.Get("RefreshingLibrary")); } },
                new() { Label = L10n.Get("ReDownloadAllArtwork"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("ReDownloadAllArtworkDescription"),
                    Invoke = () => Confirm(PanelSide.Full, L10n.Get("DeleteAllCachedArtworkAndDownloadItAgain"), L10n.Get("ReDownload"), () => { ArtworkService.ClearAll(); HostEvents.ArtworkCleared(); ShowToast(L10n.Get("DownloadingArtwork")); }) },
                new() { Label = L10n.Get("RefreshStoreLists"), Glyph = "", Detail = L10n.Get("ReloadTheStoreAndGamePassListings"),
                    Invoke = () => { _gamePassFeed.Invalidate(); _storeFeed.Invalidate(); if (ShowingTab == _gamePassSurface) _gamePassFeed.Load(force: true); if (ShowingTab == _storeSurface) _storeFeed.Load(force: true); ShowToast(L10n.Get("StoreListsWillRefresh")); } },
                new() { Label = L10n.Get("EpicInstallFolder"), Glyph = "", Fact = true, Value = () => Legendary.InstallBase },
            ];
        }

        /// <summary>"All sources", "No sources", or the ones on ("Steam, Epic").</summary>
        private static string LibrarySummary()
        {
            var on = LibrarySources.Where(source => !SettingsStore.Data.DisabledSources.Contains(source)).ToList();
            return on.Count == LibrarySources.Length ? L10n.Get("AllSources")
                : on.Count == 0 ? L10n.Get("NoSources")
                : string.Join(", ", on);
        }

        // ── Accounts ────────────────────────────────────────────────────

        private PadRow[] AccountsRows()
        {
            var d = SettingsStore.Data;
            return
            [
                new() { Label = L10n.Get("YourName"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("YourNameDescription"),
                    Value = () => d.ProfileName ?? Environment.UserName,
                    Invoke = () => EditText(L10n.Get("YourName"), Environment.UserName, d.ProfileName, v => { d.ProfileName = v; Saved(nameof(d.ProfileName)); }) },
                new() { Label = L10n.Get("EpicGamesAccount"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("EpicGamesAccountDescription"),
                    Value = () => _epicSignedIn ? L10n.Get("SignedIn") : L10n.Get("NotSignedIn"), Invoke = () => OpenEpicSignIn(null) },
                new() { Label = L10n.Get("SteamAccount"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("SteamAccountDescription"),
                    Value = () => d.LinkedSteamId == null ? L10n.Get("NotLinked") : L10n.Get("Linked"), Invoke = OpenSteamSignIn },
                new() { Label = L10n.Get("XboxFriends"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("XboxFriendsDescription"),
                    Value = () => !XboxFriends.Available ? L10n.Get("ComingSoon") : XboxFriends.SignedIn ? XboxFriends.Gamertag ?? L10n.Get("SignedIn") : L10n.Get("NotSignedIn"),
                    Invoke = () => { if (XboxFriends.Available) OpenXboxSignIn(); } },
                new() { Label = L10n.Get("OpenXboxApp"), Glyph = "",
                    Detail = L10n.Get("OpenXboxAppDescription"),
                    Invoke = OpenXboxApp },
                new() { Label = L10n.Get("StoreSetup"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("StoreSetupDescription"), Invoke = OpenStoreSetup },
                PadRow.Section(L10n.Get("APIKeys")),
                new() { Label = L10n.Get("SteamGridDBAPIKey"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("SteamGridDBAPIKeyDescription"),
                    Value = () => KeyState(d.SteamGridDbApiKey),
                    Invoke = () => EditText(L10n.Get("SteamGridDBAPIKey"), "steamgriddb.com → Preferences → API", d.SteamGridDbApiKey, v => { d.SteamGridDbApiKey = v; Saved(nameof(d.SteamGridDbApiKey)); }) },
                new() { Label = L10n.Get("IsThereAnyDealAPIKey"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("LookUpEpicAndGOGPricesInYourCurrency"),
                    Value = () => KeyState(d.IsThereAnyDealKey),
                    Invoke = () => EditText(L10n.Get("IsThereAnyDealAPIKey"), "isthereanydeal.com → Apps → API key", d.IsThereAnyDealKey, v => { d.IsThereAnyDealKey = v; Saved(nameof(d.IsThereAnyDealKey)); }) },
            ];
        }

        /// <summary>"alex · 1 store connected" (Epic, Steam and Xbox count as stores).</summary>
        private string AccountsSummary()
        {
            var d = SettingsStore.Data;
            int stores = (_epicSignedIn ? 1 : 0) + (d.LinkedSteamId != null ? 1 : 0) + (XboxFriends.Available && XboxFriends.SignedIn ? 1 : 0);
            string connected = stores switch
            {
                0 => L10n.Get("NoStoresConnected"),
                1 => L10n.Get("OneStoreConnected"),
                _ => L10n.Format("StoresConnected0", stores),
            };
            return $"{d.ProfileName ?? Environment.UserName} · {connected}";
        }

        // ── Controller ──────────────────────────────────────────────────

        /// <summary>The map being edited: "In games", "Outside games", "Desktop map", or "{game} · {n} changed" (the picture page's header).</summary>
        private static string ControllerSummary() => ControllerMap.EditingTitle;

        // ── System ──────────────────────────────────────────────────────

        private PadRow[] SystemRows()
        {
            var d = SettingsStore.Data;
            var detectedDevice = DeviceProfile.Detected;
            var rows = new List<PadRow>
            {
                // Colors: applied at once everywhere (Appearance), so stepping through them with ←/→ shows each one.
                PadRow.Section(L10n.Get("Colors")),
                new() { Label = L10n.Get("AccentColor"), Glyph = "\uE790", Detail = L10n.Get("AccentColorDescription"),
                    Options = ColorChoices.Accents.Select(ColorChoices.Name).ToArray(),
                    Selected = () => ColorChoices.IndexOf(ColorChoices.Accents, Appearance.Accent),
                    Preview = () => ColorSample.Create(Appearance.Accent, Appearance.Highlight),
                    PreviewOption = i => ColorSample.Create(ColorChoices.Accents[i], Appearance.Highlight),
                    Choose = i => Appearance.Choose(accent: ColorChoices.Accents[i]) },
                new() { Label = L10n.Get("HighlightColor"), Glyph = "\uE7E6", Detail = L10n.Get("HighlightColorDescription"),
                    Options = ColorChoices.Highlights.Select(ColorChoices.Name).ToArray(),
                    Selected = () => ColorChoices.IndexOf(ColorChoices.Highlights, Appearance.Highlight),
                    Preview = () => ColorSample.Create(Appearance.Accent, Appearance.Highlight),
                    PreviewOption = i => ColorSample.Create(Appearance.Accent, ColorChoices.Highlights[i]),
                    Choose = i => Appearance.Choose(highlight: ColorChoices.Highlights[i]) },
                PadRow.Section(L10n.Get("Device")),
                new() { Label = L10n.Get("HardwareDetected"), Glyph = "", Fact = true,
                    Value = () => detectedDevice?.DisplayName ?? AllyModel.Unrecognized?.Name ?? L10n.Get("OtherWindowsPC") },
                new() { Label = L10n.Get("DeviceProfile"), Glyph = "",
                    Detail = L10n.Get("DeviceProfileDescription"),
                    Options = DeviceProfile.All.Select(profile => profile.DisplayName).ToArray(),
                    Selected = () => Array.IndexOf(DeviceProfile.All, DeviceProfile.Get(d.DeviceProfile)),
                    Preview = () => ControllerMapPreview.Create(DeviceProfile.Get(d.DeviceProfile)),
                    PreviewOption = i => ControllerMapPreview.Create(DeviceProfile.All[i]),
                    Choose = i =>
                    {
                        d.DeviceProfile = DeviceProfile.All[i].Id;
                        // The shell hands power back on a living-room PC once the profile stops changing.
                        Saved(nameof(d.DeviceProfile));
                        // Categories and rows follow the profile (living-room rows, power, hold shortcuts, the controller).
                        ActiveSettings?.Rebuild();
                    } },
                new() { Label = L10n.Get("Language"), Glyph = "", OpensPage = true, Detail = L10n.Get("LanguageDescription"),
                    Value = () => AppLanguage.Override is { Length: > 0 } tag ? AppLanguage.Name(tag) : L10n.Get("WindowsDefaultLanguage"),
                    Invoke = OpenLanguagePage },
                new() { Label = L10n.Get("InterfaceSize"), Glyph = "",
                    Detail = DeviceProfile.IsLivingRoom ? L10n.Get("InterfaceSizeLivingRoomDescription") : L10n.Get("InterfaceSizeDescription"),
                    Value = () => $"{d.InterfaceSize}%", Stepper = true,
                    Adjust = dir => { d.InterfaceSize = InterfaceScale.Step(d.InterfaceSize, dir); Saved(nameof(d.InterfaceSize)); } },
                new() { Label = L10n.Get("SettingsLayout"), Glyph = "", Detail = L10n.Get("SettingsLayoutDescription"),
                    Options = new[] { L10n.Get("Sidebar"), L10n.Get("Tiles") },
                    Selected = () => SettingsHubLayout ? 1 : 0,
                    Preview = () => SettingsHub.Schematic(SettingsHubLayout),
                    PreviewOption = i => SettingsHub.Schematic(i == 1),
                    Choose = i => SetSettingsLayout(i == 1) },
                new() { Label = L10n.Get("MenuLayout"), Glyph = "\uE8A9", Detail = L10n.Get("MenuLayoutDescription"),
                    Options = new[] { L10n.Get("TopBar"), L10n.Get("SideRail") },
                    Selected = () => GameMenuSurface.GameMenuRailLayout ? 1 : 0,
                    Preview = () => GameMenuSchematic.Draw(GameMenuSurface.GameMenuRailLayout),
                    PreviewOption = i => GameMenuSchematic.Draw(i == 1),
                    Choose = i => GameMenuSurface.SaveGameMenuLayout(i == 1 ? MenuLayout.SideRail : MenuLayout.TopBar) },
                new() { Label = L10n.Get("NavigationSounds"), Glyph = "", Detail = L10n.Get("NavigationSoundsDescription"),
                    IsOn = () => d.Sounds, Adjust = _ => { d.Sounds = !d.Sounds; Saved(nameof(d.Sounds)); } },
                DeviceProfile.IsLivingRoom
                    ? new() { Label = L10n.Get("StartScarlettAtSignIn"), Glyph = "",
                        Detail = L10n.Get("StartScarlettAtSignInDescription"), Enabled = _livingRoomStartup != null,
                        IsOn = () => _livingRoomStartup?.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy,
                        Adjust = _ => ToggleLivingRoomStartup() }
                    : new() { Label = L10n.Get("StartInXboxModeAtSignIn"), Glyph = "", Detail = L10n.Get("WindowsFullScreenExperienceSetting"),
                        IsOn = () => StartupToXboxMode, Adjust = _ => StartupToXboxMode = !StartupToXboxMode },
                new() { Label = L10n.Get("ScarlettIsTheHomeApp"), Glyph = "", Fact = true, Detail = L10n.Get("ScarlettIsTheHomeAppDescription"),
                    Value = () => XboxMode.IsScarlettHomeApp ? L10n.Get("Yes") : L10n.Get("No") },
                new() { Label = L10n.Get("SwitchToDesktopMode"), Glyph = "", OpensPage = true, Detail = L10n.Get("LeaveXboxModeAndCloseScarlett2"),
                    Invoke = () => Confirm(PanelSide.Full, L10n.Get("SwitchToDesktopMode2"), L10n.Get("SwitchToDesktop"), () => ExitToDesktopRequested?.Invoke(this, EventArgs.Empty)) },
            };
            // The living-room Quick Settings page, opened from here too.
            if (DeviceProfile.IsLivingRoom)
                rows.Add(new() { Label = L10n.Get("LauncherDisplay"), Glyph = "", OpensPage = true,
                    Detail = L10n.Get("ChooseWhichDisplayScarlettOpensOn"),
                    Value = _livingRoom.LauncherDisplayName, Invoke = _livingRoom.OpenLauncherDisplays });
            return rows.ToArray();
        }

        /// <summary>"ROG Ally X · 100%".</summary>
        private static string SystemSummary()
        {
            var d = SettingsStore.Data;
            return $"{DeviceProfile.Get(d.DeviceProfile).DisplayName} · {d.InterfaceSize}%";
        }

        // ── Updates and about ───────────────────────────────────────────

        private PadRow[] UpdatesAndAboutRows()
        {
            var d = SettingsStore.Data;
            return
            [
                new() { Label = L10n.Get("Version"), Glyph = "", Fact = true, Value = () => AppVersion },
                new() { Label = L10n.Get("CheckForUpdates"), Glyph = "", Value = () => UpdateCheck.StatusText,
                    Detail = L10n.Get("CheckForUpdatesDescription"),
                    Invoke = CheckForUpdate },
                new() { Label = L10n.Get("RepairScarlett"), Glyph = "", Invoke = RepairScarlett },
                new() { Label = L10n.Get("UpdateMessages"), Glyph = "",
                    Detail = L10n.Get("UpdateMessagesDescription"),
                    IsOn = () => d.UpdateNotify, Adjust = _ => { d.UpdateNotify = !d.UpdateNotify; Saved(nameof(d.UpdateNotify)); } },
                new() { Label = L10n.Get("InstallUpdatesAutomatically"), Glyph = "",
                    Detail = L10n.Get("InstallUpdatesAutomaticallyDescription"),
                    IsOn = () => d.AutoUpdate, Adjust = dir => { d.AutoUpdate = !d.AutoUpdate; Saved(nameof(d.AutoUpdate)); } },
                new() { Label = L10n.Get("WhatSNew"), Glyph = "", Detail = L10n.Get("OpenTheReleaseNotesOnGitHub"),
                    Invoke = () => _ = OpenUriAsync(UpdateCheck.ReleasesPage) },
                .. DriverUpdateRows(),
                PadRow.Section(L10n.Get("About")),
                new() { Label = L10n.Get("TakeTheTour"), Glyph = "", Detail = L10n.Get("TakeTheTourDescription"),
                    Invoke = RestartWelcomeTour },
                new() { Label = L10n.Get("ScarlettOnDiscord"), Glyph = "", Detail = L10n.Get("ScarlettOnDiscordDescription"),
                    Value = () => UpdateCheck.DiscordInvite.Replace("https://", ""),
                    Invoke = () => _ = OpenUriAsync(UpdateCheck.DiscordInvite),
                    Preview = DiscordPreview },
                new() { Label = L10n.Get("License"), Glyph = "", Fact = true, Value = () => L10n.Get("MIT"), Detail = L10n.Get("LicenseDescription") },
                new() { Label = L10n.Get("ThanksToOmniConsole"), Glyph = "", Fact = true, Detail = L10n.Get("ThanksToOmniConsoleDescription") },
                new() { Label = L10n.Get("RecentLog"), Glyph = "", OpensPage = true, Invoke = OpenDiagnosticLog },
            ];
        }

        /// <summary>
        /// Announced, not built yet: Windows updates and ASUS's drivers and firmware from Scarlett, which today need
        /// Windows Update and Armoury Crate or MyASUS. Only on an Ally: the row names ASUS.
        /// </summary>
        private static PadRow[] DriverUpdateRows() => AllyModel.Current == null ? Array.Empty<PadRow>() : new PadRow[]
        {
            new() { Label = L10n.Get("WindowsAndAsusDriverUpdates"), Glyph = "\uE896", Fact = true,
                Detail = L10n.Get("WindowsAndAsusDriverUpdatesDescription"), Value = () => L10n.Get("ComingSoon") },
        };

        /// <summary>"0.1.10 · Up to date".</summary>
        private static string UpdatesSummary() => $"{AppVersion} · {UpdateCheck.StatusText}";

        /// <summary>A QR code of the Discord invite, to join from a phone.</summary>
        private static UIElement DiscordPreview()
        {
            var code = new Image { Width = 180, Height = 180, HorizontalAlignment = HorizontalAlignment.Left };
            _ = ShowDiscordCodeAsync(code);
            return new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    code,
                    new TextBlock { Text = L10n.Get("ScanWithYourPhone"), FontSize = TypeRamp.Body, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Palette.Text) },
                },
            };

            static async Task ShowDiscordCodeAsync(Image image)
            {
                try { await PhoneCode.ShowAsync(image, new Uri(UpdateCheck.DiscordInvite)); }
                catch (Exception ex) { DebugLogger.Log($"[Settings] QR code: {ex.GetType().Name}"); }
            }
        }
    }
}
