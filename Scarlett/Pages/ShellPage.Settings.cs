using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using System;
using System.Diagnostics;

namespace Scarlett.Pages
{
    public sealed partial class ShellPage
    {
        private SettingsView? ActiveSettings => _panels.Count > 0 ? _panels[^1].Body as SettingsView : null;

        private void PushSettingsPage(PadPanel panel, string name, string? detail = null, bool wide = false)
        {
            if (ActiveSettings is { } settings)
            {
                panel.Back = () =>
                {
                    if (ActiveSettings != settings || settings.ActivePage != panel) return;
                    settings.Back();
                    Focus(FocusState.Programmatic);
                };
                settings.Push(panel, name, detail, wide);
            }
            else Push(panel);
        }

        private async void OpenSettings()
        {
            if (ActiveSettings != null) return;
            var d = SettingsStore.Data;
            void Save() { SettingsStore.Save(); ApplySettings(); }
            string OnOff(bool value) => value ? "On" : "Off";
            PadRow SourceToggle(string name) => new()
            {
                Label = name,
                Glyph = "\uE8F1",
                Value = () => OnOff(!d.DisabledSources.Contains(name)),
                Detail = $"Include games from {name} in your library.",
                Adjust = dir =>
                {
                    if (!d.DisabledSources.Remove(name)) d.DisabledSources.Add(name);
                    Save();
                    _ = LibraryService.ForceRefreshAsync();
                },
            };

            var categories = new SettingsView.Category[]
            {
                new("Home", "\uE80F", new PadRow[]
                {
                    PadRow.Section("Look"),
                    new() { Label = "Theme", Glyph = "\uE790",
                        PreviewDetail = "Wide shows every game in its wide art and grows the selected one. Square shows square tiles that open into the wide art when selected.",
                        Value = () => d.HomeTileStyle == "square" ? "Square" : "Wide",
                        Preview = () => ShellPreview.Home(d.HomeQuickResume, gamePass: !d.HideGamePass, store: !d.HideStore, friends: !d.HideFriends, square: d.HomeTileStyle == "square"),
                        Adjust = _ => { d.HomeTileStyle = d.HomeTileStyle == "square" ? "wide" : "square"; Save(); Rebuild(); } },
                    new() { Label = "Time played and achievements", Glyph = "\uE734",
                        PreviewDetail = "Show how long you've played and your achievement progress under the selected game on Home and on game pages. Time comes from Steam and Epic where they record it; Scarlett times the rest. Achievements come from Steam and Epic.",
                        Value = () => OnOff(!d.HidePlayStats), Adjust = _ => { d.HidePlayStats = !d.HidePlayStats; Save(); _heroKey = null; UpdateHeroMeta(); } },
                    PadRow.Section("Quick Resume"),
                    new() { Label = "Suspend when switching games", Glyph = "\uE769",
                        Detail = "Automatically suspend the current game when starting or resuming another.",
                        Value = () => OnOff(d.AutoSuspendOnSwitch), Adjust = _ => { d.AutoSuspendOnSwitch = !d.AutoSuspendOnSwitch; Save(); } },
                    new() { Label = "Game Pass page", Glyph = "\uE7FC",
                        Value = () => OnOff(!d.HideGamePass), Adjust = _ => { d.HideGamePass = !d.HideGamePass; Save(); ApplyVisibleTabs(); } },
                    new() { Label = "Store page", Glyph = "\uE719",
                        Value = () => OnOff(!d.HideStore), Adjust = _ => { d.HideStore = !d.HideStore; Save(); ApplyVisibleTabs(); } },
                    new() { Label = "Friends page", Glyph = "\uE716",
                        Value = () => OnOff(!d.HideFriends), Adjust = _ => { d.HideFriends = !d.HideFriends; Save(); ApplyVisibleTabs(); } },
                    new() { Label = "Position", Glyph = "\uE768",
                        PreviewDetail = "Where suspended games appear. Row puts them at the start of the shelf. Strip places them above Jump back in. Panel puts them beside the game art.",
                        Value = () => d.HomeQuickResume switch { "strip" => "Strip", "dock" => "Panel", _ => "Row" },
                        Preview = () => ShellPreview.Home(d.HomeQuickResume, gamePass: !d.HideGamePass, store: !d.HideStore, friends: !d.HideFriends, square: d.HomeTileStyle == "square"),
                        Adjust = dir =>
                        {
                            var order = new[] { "row", "strip", "dock" };
                            int i = Math.Max(0, Array.IndexOf(order, d.HomeQuickResume));
                            d.HomeQuickResume = order[(i + (dir < 0 ? order.Length - 1 : 1)) % order.Length];
                            Save(); QrStrip.Tag = null; _qrMembers = null; RefreshQuickResumeUi(); Rebuild();
                        } },
                    new() { Label = "Background", Glyph = "\uEB9F",
                        Detail = "Show a blurred snapshot from the moment you suspended a game, or use its artwork.",
                        Value = () => d.QuickResumeFrameHero ? "Frozen frame" : "Game art",
                        Adjust = _ => { d.QuickResumeFrameHero = !d.QuickResumeFrameHero; Save(); _heroKey = null; UpdateHero(); } },
                    new() { Label = "Gameplay clips", Glyph = "\uE714",
                        Detail = "A suspended game's card plays 3 seconds of where you left it: on Home, in the in-game menu, or both. Off stops the background recording (it costs a little CPU and battery while you play).",
                        Value = () => d.QuickResumeClipsWhere switch { "home" => "Home only", "menu" => "In-game menu only", "off" => "Off", _ => "Home and menu" },
                        Adjust = dir =>
                        {
                            var order = new[] { "both", "home", "menu", "off" };
                            int i = Math.Max(0, Array.IndexOf(order, d.QuickResumeClipsWhere));
                            d.QuickResumeClipsWhere = order[(i + (dir < 0 ? order.Length - 1 : 1)) % order.Length];
                            Save(); QrStrip.Tag = null; _qrMembers = null; RefreshQuickResumeUi();
                        } },
                    new() { Label = "Clip starts", Glyph = "\uE916",
                        Detail = "How long before you left the game the clip ends. Further back skips the moment you paused.",
                        Value = () => d.ClipsRecord ? $"{d.QuickResumeClipOffset} s before" : "—",
                        Adjust = dir =>
                        {
                            var order = new[] { 0, 5, 10, 15, 20, 30 };
                            int i = Math.Max(0, Array.IndexOf(order, d.QuickResumeClipOffset));
                            d.QuickResumeClipOffset = order[Math.Clamp(i + dir, 0, order.Length - 1)];
                            Save();
                        } },
                    PadRow.Section("Jump back in"),
                    new() { Label = "Games shown", Glyph = "\uE80F", Detail = "Choose how many recent games appear on the Home shelf.",
                        Value = () => d.RecentCount.ToString(),
                        Adjust = dir => { d.RecentCount = Math.Clamp(d.RecentCount + dir, 3, 30); Save(); Rebuild(); } },
                    new() { Label = "Clock", Glyph = "\uE823", Detail = "Choose the time format in the launcher header.",
                        Value = () => d.Clock24h ? "24-hour" : "12-hour",
                        Adjust = _ => { d.Clock24h = !d.Clock24h; Save(); } },
                }),
                new("Performance", "\uE945", new PadRow[]
                {
                    new() { Label = "Performance control", Glyph = "\uE945",
                        Detail = "Armoury Crate uses its own performance modes. Scarlett lets you set custom watts per game and turns off Armoury Crate's power control.",
                        Value = () => PowerService.ScarlettControl ? "Scarlett" : "Armoury Crate",
                        Invoke = TogglePowerControl,
                        Adjust = _ => TogglePowerControl() },
                }),
                new("In game", "\uE7FC", new PadRow[]
                {
                    new() { Label = "In-game menu", Glyph = "\uE7FC",
                        Detail = "The Command Center button opens Scarlett's full-screen menu while a game is running. Outside a game it opens the Game Bar widget.",
                        Value = () => OnOff(d.InGameMenu), Adjust = _ => { d.InGameMenu = !d.InGameMenu; Save(); } },
                    new() { Label = "Pause when the menu opens", Glyph = "\uE769",
                        Detail = "Hold the current game frame while the menu is open. Games that cannot be frozen use Esc to pause.",
                        Value = () => OnOff(d.InGameMenuPause), Adjust = _ => { d.InGameMenuPause = !d.InGameMenuPause; Save(); } },
                }),
                new("Overlay", "", OverlaySettingsRows()),
                new("Graphics", "", GraphicsSettingsRows()),
                new("Library", "\uE8F1", new PadRow[]
                {
                    PadRow.Section("Sources"),
                    SourceToggle("Steam"), SourceToggle("Xbox"), SourceToggle("Epic"), SourceToggle("GOG"),
                    PadRow.Section("Manage library"),
                    new() { Label = "Add a game…", Glyph = "\uE710", OpensPage = true,
                        Detail = "Choose an installed program or browse for a game executable.", Invoke = () => OpenAddPicker(false) },
                    new() { Label = "Add an app…", Glyph = "\uE710", OpensPage = true,
                        Detail = "Choose an installed program or browse for an app executable.", Invoke = () => OpenAddPicker(true) },
                    new() { Label = "Refresh library now", Glyph = "\uE72C", Detail = "Scan your sources for changes.",
                        Invoke = () => { _ = LibraryService.ForceRefreshAsync(); ShowToast("Refreshing library…"); } },
                    PadRow.Section("Artwork"),
                    new() { Label = "Re-download all artwork", Glyph = "\uE91B", OpensPage = true,
                        Detail = "Clear cached covers, banners and logos, then download them again.",
                        Invoke = () => Confirm(PanelSide.Full, "Delete all cached artwork and download it again?", "Re-download", () => { ArtworkService.ClearAll(); _heroKey = null; _heroPath = null; Rebuild(); ShowToast("Downloading artwork…"); }) },
                    PadRow.Section("Store"),
                    new() { Label = "Refresh store lists", Glyph = "\uE72C", Detail = "Reload the Store and Game Pass listings.",
                        Invoke = () => { _gpLoaded = false; _storeLoaded = false; if (_tab == Tab.GamePass) EnsureGamePassLoaded(true); if (_tab == Tab.Store) EnsureStoreLoaded(true); ShowToast("Store lists will refresh"); } },
                    new() { Label = "Epic install folder", Glyph = "\uE8B7", Detail = Legendary.InstallBase },
                }),
                new("Accounts", "\uE77B", new PadRow[]
                {
                    new() { Label = "Your name", Glyph = "\uE77B", OpensPage = true,
                        Detail = "The name at the top of Home. Clear it to use your Windows account name.",
                        Value = () => d.ProfileName ?? Environment.UserName,
                        Invoke = () => EditText("Your name", Environment.UserName, d.ProfileName, v => { d.ProfileName = v; Save(); ApplyProfileName(); }) },
                    new() { Label = "Epic Games account", Glyph = "\uE77B", OpensPage = true,
                        Detail = "Sign in to download and launch Epic games through Scarlett.",
                        Value = () => _epicSignedIn ? "Signed in" : "Not signed in", Invoke = () => OpenEpicSignIn(null) },
                    new() { Label = "Steam account", Glyph = "\uE77B", OpensPage = true,
                        Detail = "Link your Steam profile to Scarlett for public friends and activity. Steam still handles game installs and launches.",
                        Value = () => d.LinkedSteamId == null ? "Not linked" : "Linked", Invoke = OpenSteamSignIn },
                    new() { Label = "Xbox friends", Glyph = "\uE77B", OpensPage = true,
                        Detail = "Sign in to Xbox to see your Xbox friends and what they play on the Friends page. This sign-in isn't approved by Microsoft and may stop working. Xbox games still use the Xbox app's account.",
                        Value = () => !XboxFriends.Available ? "Coming soon" : XboxFriends.SignedIn ? XboxFriends.Gamertag ?? "Signed in" : "Not signed in",
                        Invoke = () => { if (XboxFriends.Available) OpenXboxSignIn(); } },
                    new() { Label = "Open Xbox app", Glyph = "\uE77B",
                        Detail = "Manage the Xbox account your Xbox and Game Pass games use.",
                        Invoke = OpenXboxApp },
                    PadRow.Section("API keys"),
                    new() { Label = "SteamGridDB API key", Glyph = "\uE8D7", OpensPage = true,
                        Detail = "Optional. Add community covers, banners and logos to the artwork available from stores.",
                        Value = () => KeyState(d.SteamGridDbApiKey),
                        Invoke = () => EditText("SteamGridDB API key", "steamgriddb.com → Preferences → API", d.SteamGridDbApiKey, v => { d.SteamGridDbApiKey = v; Save(); ArtworkService.ClearMisses(); Rebuild(); }) },
                    new() { Label = "IsThereAnyDeal API key", Glyph = "\uE8D7", OpensPage = true,
                        Detail = "Look up Epic and GOG prices in your currency.",
                        Value = () => KeyState(d.IsThereAnyDealKey),
                        Invoke = () => EditText("IsThereAnyDeal API key", "isthereanydeal.com → Apps → API key", d.IsThereAnyDealKey, v => { d.IsThereAnyDealKey = v; Save(); }) },
                }),
                new("Device", "\uE772", new PadRow[]
                {
                    new() { Label = "Hardware detected", Glyph = "\uE7F4", Value = () => AllyModel.Current?.Name ?? "Other Windows PC" },
                    new() { Label = "Device profile", Glyph = "\uE7FC",
                        Detail = "Sets the device shown in Controller Settings. Power limits follow the detected hardware.",
                        Value = () => DeviceProfile.Get(d.DeviceProfile).Name,
                        Adjust = dir =>
                        {
                            int i = Array.IndexOf(DeviceProfile.All, DeviceProfile.Get(d.DeviceProfile));
                            d.DeviceProfile = DeviceProfile.All[(i + dir + DeviceProfile.All.Length) % DeviceProfile.All.Length].Id;
                            _controllerPreview = PreviewMode.Auto;
                            Save();
                            ActiveSettings?.ReplaceCategoryRows("Controller", ControllerSettingsRows());
                        } },
                }),
                new("Controller", "\uE7FC", ControllerSettingsRows()),
                new("System", "\uE713", new PadRow[]
                {
                    new() { Label = "Navigation sounds", Glyph = "\uE767", Detail = "Play sounds as you move through menus and select items.",
                        Value = () => OnOff(d.Sounds), Adjust = _ => { d.Sounds = !d.Sounds; Save(); } },
                    new() { Label = "Start in Xbox mode at sign-in", Glyph = "\uE7FC", Detail = "Windows full screen experience setting.",
                        Value = () => OnOff(StartupToXboxMode), Adjust = _ => StartupToXboxMode = !StartupToXboxMode },
                    new() { Label = "Scarlett is the home app", Glyph = "\uE80F", Detail = "Shows whether Windows uses Scarlett as its Xbox mode home app.",
                        Value = () => XboxMode.IsScarlettHomeApp ? "Yes" : "No" },
                    new() { Label = "Switch to desktop mode", Glyph = "\uE7F4", OpensPage = true, Detail = "Leave Xbox mode and close Scarlett.",
                        Invoke = () => Confirm(PanelSide.Full, "Switch to desktop mode?", "Switch to desktop", () => ExitToDesktopRequested?.Invoke(this, EventArgs.Empty)) },
                }),
                new("Updates", "\uE895", new PadRow[]
                {
                    new() { Label = "Scarlett", Glyph = "\uE946", Value = () => AppVersion },
                    new() { Label = "Check for updates", Glyph = "\uE895", Value = () => UpdateCheck.StatusText,
                        Detail = "Check GitHub for a new release. When one is out, this downloads and installs it.",
                        Invoke = CheckForUpdate },
                    new() { Label = "Update messages", Glyph = "\uEA8F",
                        Detail = "Tell me when a new version is out, and show a dot on Settings until it's installed.",
                        Value = () => OnOff(d.UpdateNotify), Adjust = _ => { d.UpdateNotify = !d.UpdateNotify; Save(); UpdateUpdateDot(); } },
                    new() { Label = "Install updates automatically", Glyph = "\uE777",
                        Detail = "Install new versions without asking, once you're back on Home with no game running. Scarlett closes for a moment while setup runs, and Windows asks for approval.",
                        Value = () => OnOff(d.AutoUpdate), Adjust = dir => { d.AutoUpdate = !d.AutoUpdate; Save(); if (d.AutoUpdate) _ = AnnounceUpdateAsync(); } },
                    new() { Label = "What's new", Glyph = "\uE8A5", Detail = "Open the release notes on GitHub.",
                        Invoke = () => _ = OpenUriAsync(UpdateCheck.ReleasesPage) },
                }),
                new("About", "\uE946", new PadRow[]
                {
                    new() { Label = "Scarlett", Glyph = "\uE946", Value = () => AppVersion },
                    new() { Label = "Take the tour", Glyph = "\uE7BE", Detail = "A guided walk around Scarlett: where things are and which buttons do what.",
                        Invoke = RestartWelcomeTour },
                    new() { Label = "License", Glyph = "\uE8A1", Value = () => "MIT", Detail = "Free and open source. Third-party components keep their own licenses." },
                    new() { Label = "Thanks to OmniConsole", Glyph = "\uE734", Detail = "Scarlett started as a fork of OmniConsole by 8bit2qubit, and uses their Xbox Full Screen Experience Tool." },
                    new() { Label = "Open log folder", Glyph = "\uE838", Detail = "Open the launcher's local diagnostic files in Explorer.",
                        Invoke = () => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Windows.Storage.ApplicationData.Current.LocalCacheFolder.Path}\"") { UseShellExecute = true }) },
                }),
            };

            var panel = new PadPanel(PanelSide.Full, "", "Settings")
            {
                Background = new SolidColorBrush(ColorHelper.FromArgb(255, 17, 20, 18)),
                Padding = new Thickness(30, 24, 30, 20),
            };
            var settings = new SettingsView(panel, categories);
            panel.SetBody(settings);
            panel.ExtraInput = settings.Handle;
            Push(panel);
            Focus(FocusState.Programmatic);

            try
            {
                _epicSignedIn = await Legendary.IsSignedInAsync();
                if (ActiveSettings == settings) settings.Refresh();
            }
            catch (Exception ex) { DebugLogger.Log($"[Settings] Epic status check failed: {ex.Message}"); }
        }

        private async void OpenXboxApp()
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(new Uri("xbox://")))
                ShowToast("Install the Xbox app to sign in.");
        }
    }
}
