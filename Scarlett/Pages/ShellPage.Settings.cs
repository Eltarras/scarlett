using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Windows.ApplicationModel;

namespace Scarlett.Pages
{
    public sealed partial class ShellPage
    {
        private SettingsView? ActiveSettings => _panels.Count > 0 ? _panels[^1].Body as SettingsView : null;
        private StartupTask? _livingRoomStartup;
        private DispatcherQueueTimer? _powerHandBack;
        private bool _changingStartup;

        private async void ToggleLivingRoomStartup()
        {
            if (_livingRoomStartup is not { } task || _changingStartup) return;
            _changingStartup = true;
            try
            {
                if (task.State == StartupTaskState.Enabled) task.Disable();
                else if (await task.RequestEnableAsync() != StartupTaskState.Enabled)
                    ShowToast(L10n.Get("EnableScarlettInStartupApps"));
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Startup] {ex.Message}");
                ShowToast(L10n.Get("EnableScarlettInStartupApps"));
            }
            finally
            {
                _changingStartup = false;
                ActiveSettings?.Refresh();
            }
        }

        /// <summary>
        /// Wait until the device profile stops changing before handing power back, so stepping past
        /// Living-room PC in the profile list doesn't raise an admin prompt.
        /// </summary>
        private void ScheduleLivingRoomPowerHandBack()
        {
            if (_powerHandBack == null)
            {
                _powerHandBack = DispatcherQueue.CreateTimer();
                _powerHandBack.Interval = TimeSpan.FromSeconds(1.5);
                _powerHandBack.IsRepeating = false;
                _powerHandBack.Tick += (_, _) => HandPowerBackForLivingRoom();
            }
            _powerHandBack.Stop();
            if (DeviceProfile.IsLivingRoom && PowerService.ScarlettControl) _powerHandBack.Start();
        }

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

        /// <summary>Settings → System → Language: Windows default or one of the languages Scarlett ships.</summary>
        private void OpenLanguagePage()
        {
            var p = new PadPanel(PanelSide.Full, L10n.Get("Language"), L10n.Get("LanguageDescription"), settingsRows: ActiveSettings != null);
            string current = AppLanguage.Override;
            bool IsCurrent(string tag) => string.Equals(tag, current, StringComparison.OrdinalIgnoreCase);
            PadRow Choice(string tag, string label, string? detail = null) => new()
            {
                Label = label, Detail = detail,
                Value = () => IsCurrent(tag) ? "✓" : "",
                Invoke = () => PickLanguage(p, tag),
            };
            var rows = new List<PadRow> { Choice("", L10n.Get("WindowsDefaultLanguage"), L10n.Get("WindowsDefaultLanguageDescription")) };
            var languages = AppLanguage.Available
                .Select(tag => (Tag: tag, Name: AppLanguage.Name(tag)))
                .OrderBy(language => language.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            rows.AddRange(languages.Select(language => Choice(language.Tag, language.Name)));
            int selected = current.Length == 0 ? 0 : Math.Max(0, languages.FindIndex(language => IsCurrent(language.Tag)) + 1);
            p.List.SetRows(rows, selected);
            PushSettingsPage(p, L10n.Get("Language"), L10n.Get("LanguageDescription"));
        }

        private void PickLanguage(PadPanel page, string tag)
        {
            if (!string.Equals(tag, AppLanguage.Override, StringComparison.OrdinalIgnoreCase) && !AppLanguage.Set(tag))
            {
                ShowToast(L10n.Get("LanguageNotChanged"));
                return;
            }
            page.Back?.Invoke();
            ActiveSettings?.Refresh();
            if (!AppLanguage.RestartNeeded) return;

            var p = new PadPanel(PanelSide.Full, L10n.Get("Language"), L10n.Get("RestartToChangeLanguage"), 360, settingsRows: ActiveSettings != null);
            p.List.SetRows(new[]
            {
                new PadRow { Label = L10n.Get("RestartNow"), Glyph = "\uE72C", Invoke = App.RestartApp },
                new PadRow { Label = L10n.Get("Later"), Glyph = "", Invoke = () =>
                    {
                        p.Back?.Invoke();
                        ShowToast(L10n.Get("LanguageChangesOnNextStart"));
                    } },
            });
            PushSettingsPage(p, L10n.Get("Language"), L10n.Get("RestartToChangeLanguage"));
        }

        /// <summary>Home → Quick Resume → Position, in the order Settings lists them.</summary>
        private static readonly string[] QuickResumePositions = { "row", "strip", "dock" };
        /// <summary>Home → Gameplay clips, in the order Settings lists them.</summary>
        private static readonly string[] ClipPlaces = { "both", "home", "menu", "off" };

        /// <summary>The Home mock-up for Theme and Position, with this layout and theme and the tabs as they are set now.</summary>
        private static Viewbox HomePreview(string layout, HomeTheme theme)
        {
            var d = SettingsStore.Data;
            return ShellPreview.Home(layout, theme, gamePass: !d.HideGamePass, store: !d.HideStore, friends: !d.HideFriends);
        }

        private static string HoldActionName(string action) => action switch
        {
            HoldShortcuts.TaskView => L10n.Get("HoldActionTaskView"),
            HoldShortcuts.GameBar => L10n.Get("HoldActionGameBar"),
            HoldShortcuts.Screenshot => L10n.Get("HoldActionScreenshot"),
            HoldShortcuts.Record => L10n.Get("HoldActionRecord"),
            HoldShortcuts.Keyboard => L10n.Get("HoldActionKeyboard"),
            HoldShortcuts.TaskManager => L10n.Get("HoldActionTaskManager"),
            _ => L10n.Get("HoldActionNothing"),
        };

        private async void OpenSettings()
        {
            if (ActiveSettings != null) return;
            var d = SettingsStore.Data;
            var detectedDevice = DeviceProfile.Detected;
            void Save() { SettingsStore.Save(); ApplySettings(); }
            // On a living-room PC the row only stays while Scarlett still holds an Ally's power, so it can be handed back.
            bool ShowDeviceControl() => PowerService.Backend != null && (!DeviceProfile.IsLivingRoom || PowerService.ScarlettControl);
            PadRow[] PerformanceRows() => ShowDeviceControl()
                ? new PadRow[]
                {
                    new() { Label = L10n.Get("PerformanceControl"), Glyph = "\uE945",
                        Detail = DeviceProfile.IsLivingRoom ? PowerService.Oem(L10n.Get("PerformanceControlLivingRoom"))
                            : PowerService.UnavailableReason ?? PowerService.Oem(L10n.Get("PerformanceControlDescription")),
                        // Still switchable back to Armoury Crate on a device where Scarlett can't control power.
                        Enabled = PowerService.Supported || PowerService.ScarlettControl,
                        Options = new[] { "Scarlett", PowerService.OemSoftware },
                        Selected = () => PowerService.ScarlettControl ? 0 : 1,
                        Choose = _ => TogglePowerControl() },
                }
                : Array.Empty<PadRow>();
            PadRow[] InGameRows()
            {
                var rows = new List<PadRow>
                {
                    new() { Label = L10n.Get("InGameMenu"), Glyph = "\uE7FC",
                        Detail = DeviceProfile.IsLivingRoom ? L10n.Format("LivingRoomGameMenuShortcut", MenuButtonName) : L10n.Get("InGameMenuDescription"),
                        IsOn = () => d.InGameMenu, Adjust = _ => { d.InGameMenu = !d.InGameMenu; Save(); } },
                    new() { Label = L10n.Get("PauseWhenTheMenuOpens"), Glyph = "\uE769", Indent = true,
                        Detail = L10n.Get("PauseWhenTheMenuOpensDescription"),
                        Note = () => d.InGameMenu ? null : L10n.Format("UsedWhen0IsOn", L10n.Get("InGameMenu")),
                        IsOn = () => d.InGameMenuPause, Adjust = _ => { d.InGameMenuPause = !d.InGameMenuPause; Save(); } },
                };
                // Hold shortcuts, where one can work (MainWindow.HasHoldShortcut): on the Allys without an Xbox button the
                // Armoury Crate button's hold code (a Command Center hold hasn't been seen there, so no row for it); on the
                // Xbox Allys the keys their chip types for a hold, which only count while Scarlett is in charge (Armoury
                // Crate SE acts on them otherwise).
                PadRow Hold(string slot, string label, string detail) => new()
                {
                    Label = label, Glyph = "\uE7FC", Detail = detail,
                    Options = HoldShortcuts.Actions.Select(HoldActionName).ToArray(),
                    Selected = () => Array.IndexOf(HoldShortcuts.Actions, HoldShortcuts.ActionFor(slot, d.HoldShortcuts)),
                    Choose = i => { d.HoldShortcuts = HoldShortcuts.With(d.HoldShortcuts, slot, HoldShortcuts.Actions[i]); Save(); },
                };
                if (!DeviceProfile.IsLivingRoom && AllyModel.Current is { } ally)
                {
                    if (!ally.HasXboxButton)
                        rows.Add(Hold(HoldShortcuts.LibrarySlot, L10n.Get("HoldArmouryCrate"), L10n.Get("HoldArmouryCrateDescription")));
                    else if (PowerService.ScarlettControl)
                    {
                        rows.Add(Hold(HoldShortcuts.LibrarySlot, L10n.Get("HoldLibrary"), L10n.Get("HoldLibraryDescription")));
                        rows.Add(Hold(HoldShortcuts.CommandCenterSlot, L10n.Get("HoldCommandCenter"), L10n.Get("HoldCommandCenterDescription")));
                    }
                }
                // A living-room PC has one menu button, and Windows' own shortcut on it is off while Scarlett runs
                // (MainWindow.ApplyWindowsShortcuts).
                if (DeviceProfile.IsLivingRoom)
                    rows.Insert(0, new() { Label = L10n.Get("MenuButton"), Glyph = "\uE7FC", Detail = L10n.Get("MenuButtonDescription"),
                        Options = new[] { L10n.Get("MenuButtonViewAndMenu"), L10n.Get("MenuButtonXbox") },
                        Selected = () => d.XboxButtonMenu ? 1 : 0,
                        Choose = i =>
                        {
                            d.XboxButtonMenu = i == 1;
                            Save();
                            ActiveSettings?.ReplaceCategoryRows(L10n.Get("InGame"), InGameRows());
                        } });
                return rows.ToArray();
            }
            PadRow[] SystemRows() => new PadRow[]
            {
                new() { Label = L10n.Get("Language"), Glyph = "\uE774", OpensPage = true, Detail = L10n.Get("LanguageDescription"),
                    Value = () => AppLanguage.Override is { Length: > 0 } tag ? AppLanguage.Name(tag) : L10n.Get("WindowsDefaultLanguage"),
                    Invoke = OpenLanguagePage },
                new() { Label = L10n.Get("InterfaceSize"), Glyph = "\uE8A3",
                    Detail = DeviceProfile.IsLivingRoom ? L10n.Get("InterfaceSizeLivingRoomDescription") : L10n.Get("InterfaceSizeDescription"),
                    Value = () => $"{d.InterfaceSize}%", Stepper = true,
                    Adjust = dir => { d.InterfaceSize = InterfaceScale.Step(d.InterfaceSize, dir); Save(); } },
                new() { Label = L10n.Get("NavigationSounds"), Glyph = "\uE767", Detail = L10n.Get("NavigationSoundsDescription"),
                    IsOn = () => d.Sounds, Adjust = _ => { d.Sounds = !d.Sounds; Save(); } },
                DeviceProfile.IsLivingRoom
                    ? new() { Label = L10n.Get("StartScarlettAtSignIn"), Glyph = "\uE7FC",
                        Detail = L10n.Get("StartScarlettAtSignInDescription"), Enabled = _livingRoomStartup != null,
                        IsOn = () => _livingRoomStartup?.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy,
                        Adjust = _ => ToggleLivingRoomStartup() }
                    : new() { Label = L10n.Get("StartInXboxModeAtSignIn"), Glyph = "\uE7FC", Detail = L10n.Get("WindowsFullScreenExperienceSetting"),
                        IsOn = () => StartupToXboxMode, Adjust = _ => StartupToXboxMode = !StartupToXboxMode },
                new() { Label = L10n.Get("ScarlettIsTheHomeApp"), Glyph = "\uE80F", Fact = true, Detail = L10n.Get("ScarlettIsTheHomeAppDescription"),
                    Value = () => XboxMode.IsScarlettHomeApp ? L10n.Get("Yes") : L10n.Get("No") },
                new() { Label = L10n.Get("SwitchToDesktopMode"), Glyph = "\uE7F4", OpensPage = true, Detail = L10n.Get("LeaveXboxModeAndCloseScarlett2"),
                    Invoke = () => Confirm(PanelSide.Full, L10n.Get("SwitchToDesktopMode2"), L10n.Get("SwitchToDesktop"), () => ExitToDesktopRequested?.Invoke(this, EventArgs.Empty)) },
            };
            PadRow SourceToggle(string name) => new()
            {
                Label = name,
                Glyph = "\uE8F1",
                IsOn = () => !d.DisabledSources.Contains(name),
                Detail = L10n.Format("IncludeGamesFrom0InYourLibrary", name),
                Adjust = dir =>
                {
                    if (!d.DisabledSources.Remove(name)) d.DisabledSources.Add(name);
                    Save();
                    _ = LibraryService.ForceRefreshAsync();
                },
            };

            // Built again by SettingsView.Rebuild, so rows that depend on the device or power control can follow it.
            SettingsView.Category[] Categories() => new SettingsView.Category[]
            {
                new(L10n.Get("Home"), "\uE80F",
                [
                    PadRow.Section(L10n.Get("Look")),
                    new() { Label = L10n.Get("Theme"), Glyph = "\uE790",
                        PreviewDetail = L10n.Get("ThemeDescription"),
                        Options = HomeTheme.All.Select(theme => theme.Title).ToArray(),
                        Selected = () => Array.IndexOf(HomeTheme.All, HomeTheme.FromId(d.HomeTileStyle)),
                        Choose = i => { d.HomeTileStyle = HomeTheme.All[i].Id; Save(); Rebuild(); },
                        Preview = () => HomePreview(d.HomeQuickResume, HomeTheme.FromId(d.HomeTileStyle)),
                        PreviewOption = i => HomePreview(d.HomeQuickResume, HomeTheme.All[i]) },
                    new() { Label = L10n.Get("GameLogos"), Glyph = "\uE8D2",
                        Detail = L10n.Get("GameLogosDescription"),
                        IsOn = () => !d.HideHomeGameLogos,
                        Adjust = _ => { d.HideHomeGameLogos = !d.HideHomeGameLogos; Save(); _heroKey = null; BuildRecentRow(); } },
                    new() { Label = L10n.Get("MinimalUi"), Glyph = "\uE8A9",
                        Detail = L10n.Get("MinimalUiDescription"),
                        IsOn = () => d.MinimalHomeUi,
                        Adjust = _ => { d.MinimalHomeUi = !d.MinimalHomeUi; Save(); UpdateJumpLabel(); UpdateHero(); } },
                    new() { Label = L10n.Get("TimePlayedAndAchievements"), Glyph = "\uE734",
                        PreviewDetail = L10n.Get("TimePlayedAndAchievementsDescription"),
                        IsOn = () => !d.HidePlayStats, Adjust = _ => { d.HidePlayStats = !d.HidePlayStats; Save(); _heroKey = null; UpdateHeroMeta(); } },
                    PadRow.Section(L10n.Get("QuickResume")),
                    new() { Label = L10n.Get("SuspendWhenSwitchingGames"), Glyph = "\uE769",
                        Detail = L10n.Get("SuspendWhenSwitchingGamesDescription"),
                        IsOn = () => d.AutoSuspendOnSwitch, Adjust = _ => { d.AutoSuspendOnSwitch = !d.AutoSuspendOnSwitch; Save(); } },
                    new() { Label = L10n.Get("GamePassPage"), Glyph = "\uE7FC",
                        IsOn = () => !d.HideGamePass, Adjust = _ => { d.HideGamePass = !d.HideGamePass; Save(); ApplyVisibleTabs(); } },
                    new() { Label = L10n.Get("StorePage"), Glyph = "\uE719",
                        IsOn = () => !d.HideStore, Adjust = _ => { d.HideStore = !d.HideStore; Save(); ApplyVisibleTabs(); } },
                    new() { Label = L10n.Get("FriendsPage"), Glyph = "\uE716",
                        IsOn = () => !d.HideFriends, Adjust = _ => { d.HideFriends = !d.HideFriends; Save(); ApplyVisibleTabs(); } },
                    new() { Label = L10n.Get("Position"), Glyph = "\uE768",
                        PreviewDetail = L10n.Get("PositionDescription"),
                        Options = new[] { L10n.Get("Row"), L10n.Get("Strip"), L10n.Get("Panel") },
                        Selected = () => Math.Max(0, Array.IndexOf(QuickResumePositions, d.HomeQuickResume)),
                        Choose = i => { d.HomeQuickResume = QuickResumePositions[i]; Save(); QrStrip.Tag = null; _qrMembers = null; RefreshQuickResumeUi(); Rebuild(); },
                        Preview = () => HomePreview(d.HomeQuickResume, HomeTheme.FromId(d.HomeTileStyle)),
                        PreviewOption = i => HomePreview(QuickResumePositions[i], HomeTheme.FromId(d.HomeTileStyle)) },
                    new() { Label = L10n.Get("Background"), Glyph = "\uEB9F",
                        Detail = L10n.Get("BackgroundDescription"),
                        Options = new[] { L10n.Get("FrozenFrame"), L10n.Get("GameArt") },
                        Selected = () => d.QuickResumeFrameHero ? 0 : 1,
                        Choose = i => { d.QuickResumeFrameHero = i == 0; Save(); _heroKey = null; UpdateHero(); } },
                    new() { Label = L10n.Get("GameplayClips"), Glyph = "\uE714",
                        Detail = L10n.Get("GameplayClipsDescription"),
                        Options = new[] { L10n.Get("HomeAndMenu"), L10n.Get("HomeOnly"), L10n.Get("InGameMenuOnly"), L10n.Get("Off") },
                        Selected = () => Math.Max(0, Array.IndexOf(ClipPlaces, d.QuickResumeClipsWhere)),
                        Choose = i => { d.QuickResumeClipsWhere = ClipPlaces[i]; Save(); QrStrip.Tag = null; _qrMembers = null; RefreshQuickResumeUi(); } },
                    new() { Label = L10n.Get("ClipStarts"), Glyph = "\uE916", Stepper = true, Indent = true,
                        Detail = L10n.Get("ClipStartsDescription"),
                        Note = () => d.ClipsRecord ? null : L10n.Format("UsedWhen0IsOn", L10n.Get("GameplayClips")),
                        Value = () => d.ClipsRecord ? L10n.Format("Text0SBefore", d.QuickResumeClipOffset) : "—",
                        Adjust = dir =>
                        {
                            var order = new[] { 0, 5, 10, 15, 20, 30 };
                            int i = Math.Max(0, Array.IndexOf(order, d.QuickResumeClipOffset));
                            d.QuickResumeClipOffset = order[Math.Clamp(i + dir, 0, order.Length - 1)];
                            Save();
                        } },
                    .. SleepSettingsRows(),
                    PadRow.Section(L10n.Get("JumpBackIn")),
                    new() { Label = L10n.Get("GamesShown"), Glyph = "\uE80F", Detail = L10n.Get("GamesShownDescription"), Stepper = true,
                        Value = () => d.RecentCount.ToString(),
                        Adjust = dir => { d.RecentCount = Math.Clamp(d.RecentCount + dir, 3, 30); Save(); Rebuild(); } },
                    new() { Label = L10n.Get("Clock"), Glyph = "\uE823", Detail = L10n.Get("ChooseTheTimeFormatInTheLauncherHeader"),
                        Options = new[] { L10n.Get("Text12Hour"), L10n.Get("Text24Hour") },
                        Selected = () => d.Clock24h ? 1 : 0,
                        Choose = i => { d.Clock24h = i == 1; Save(); } },
                ]),
                new(L10n.Get("Performance"), "\uE945", PerformanceRows()),
                new(L10n.Get("InGame"), "\uE7FC", InGameRows()),
                new(L10n.Get("Overlay"), "", OverlaySettingsRows()),
                new(L10n.Get("Graphics"), "", GraphicsSettingsRows()),
                new(L10n.Get("Library"), "\uE8F1", new PadRow[]
                {
                    PadRow.Section(L10n.Get("Sources")),
                    SourceToggle("Steam"), SourceToggle("Xbox"), SourceToggle("Epic"), SourceToggle("GOG"),
                    PadRow.Section(L10n.Get("ManageLibrary")),
                    new() { Label = L10n.Get("AddAGame2"), Glyph = "\uE710", OpensPage = true,
                        Detail = L10n.Get("AddAGame2Description"), Invoke = () => OpenAddPicker(false) },
                    new() { Label = L10n.Get("AddAnApp2"), Glyph = "\uE710", OpensPage = true,
                        Detail = L10n.Get("AddAnApp2Description"), Invoke = () => OpenAddPicker(true) },
                    new() { Label = L10n.Get("AddEmulatedGames2"), Glyph = "\uE710", OpensPage = true,
                        Detail = L10n.Get("AddEmulatedGames2Description"), Invoke = OpenAddEmulated },
                    new() { Label = L10n.Get("EmulatedCartridges"), Glyph = "\uE7FC",
                        Detail = L10n.Get("EmulatedCartridgesDescription"),
                        IsOn = () => !d.HideEmulatedCartridges,
                        Adjust = _ => { d.HideEmulatedCartridges = !d.HideEmulatedCartridges; Save(); Rebuild(); } },
                    new() { Label = L10n.Get("RefreshLibraryNow"), Glyph = "\uE72C", Detail = L10n.Get("ScanYourSourcesForChanges"),
                        Invoke = () => { _ = LibraryService.ForceRefreshAsync(); ShowToast(L10n.Get("RefreshingLibrary")); } },
                    PadRow.Section(L10n.Get("Artwork")),
                    new() { Label = L10n.Get("ReDownloadAllArtwork"), Glyph = "\uE91B", OpensPage = true,
                        Detail = L10n.Get("ReDownloadAllArtworkDescription"),
                        Invoke = () => Confirm(PanelSide.Full, L10n.Get("DeleteAllCachedArtworkAndDownloadItAgain"), L10n.Get("ReDownload"), () => { ArtworkService.ClearAll(); _heroKey = null; _heroPath = null; Rebuild(); ShowToast(L10n.Get("DownloadingArtwork")); }) },
                    PadRow.Section(L10n.Get("Store")),
                    new() { Label = L10n.Get("RefreshStoreLists"), Glyph = "\uE72C", Detail = L10n.Get("ReloadTheStoreAndGamePassListings"),
                        Invoke = () => { _gpLoaded = false; _storeLoaded = false; if (_tab == Tab.GamePass) EnsureGamePassLoaded(true); if (_tab == Tab.Store) EnsureStoreLoaded(true); ShowToast(L10n.Get("StoreListsWillRefresh")); } },
                    new() { Label = L10n.Get("EpicInstallFolder"), Glyph = "\uE8B7", Fact = true, Value = () => Legendary.InstallBase },
                }),
                new(L10n.Get("Accounts"), "\uE77B", new PadRow[]
                {
                    new() { Label = L10n.Get("YourName"), Glyph = "\uE77B", OpensPage = true,
                        Detail = L10n.Get("YourNameDescription"),
                        Value = () => d.ProfileName ?? Environment.UserName,
                        Invoke = () => EditText(L10n.Get("YourName"), Environment.UserName, d.ProfileName, v => { d.ProfileName = v; Save(); ApplyProfileName(); }) },
                    new() { Label = L10n.Get("EpicGamesAccount"), Glyph = "\uE77B", OpensPage = true,
                        Detail = L10n.Get("EpicGamesAccountDescription"),
                        Value = () => _epicSignedIn ? L10n.Get("SignedIn") : L10n.Get("NotSignedIn"), Invoke = () => OpenEpicSignIn(null) },
                    new() { Label = L10n.Get("SteamAccount"), Glyph = "\uE77B", OpensPage = true,
                        Detail = L10n.Get("SteamAccountDescription"),
                        Value = () => d.LinkedSteamId == null ? L10n.Get("NotLinked") : L10n.Get("Linked"), Invoke = OpenSteamSignIn },
                    new() { Label = L10n.Get("XboxFriends"), Glyph = "\uE77B", OpensPage = true,
                        Detail = L10n.Get("XboxFriendsDescription"),
                        Value = () => !XboxFriends.Available ? L10n.Get("ComingSoon") : XboxFriends.SignedIn ? XboxFriends.Gamertag ?? L10n.Get("SignedIn") : L10n.Get("NotSignedIn"),
                        Invoke = () => { if (XboxFriends.Available) OpenXboxSignIn(); } },
                    new() { Label = L10n.Get("OpenXboxApp"), Glyph = "\uE77B",
                        Detail = L10n.Get("OpenXboxAppDescription"),
                        Invoke = OpenXboxApp },
                    new() { Label = L10n.Get("StoreSetup"), Glyph = "\uE719", OpensPage = true,
                        Detail = L10n.Get("StoreSetupDescription"), Invoke = OpenStoreSetup },
                    PadRow.Section(L10n.Get("APIKeys")),
                    new() { Label = L10n.Get("SteamGridDBAPIKey"), Glyph = "\uE8D7", OpensPage = true,
                        Detail = L10n.Get("SteamGridDBAPIKeyDescription"),
                        Value = () => KeyState(d.SteamGridDbApiKey),
                        Invoke = () => EditText(L10n.Get("SteamGridDBAPIKey"), "steamgriddb.com → Preferences → API", d.SteamGridDbApiKey, v => { d.SteamGridDbApiKey = v; Save(); ArtworkService.ClearMisses(); Rebuild(); }) },
                    new() { Label = L10n.Get("IsThereAnyDealAPIKey"), Glyph = "\uE8D7", OpensPage = true,
                        Detail = L10n.Get("LookUpEpicAndGOGPricesInYourCurrency"),
                        Value = () => KeyState(d.IsThereAnyDealKey),
                        Invoke = () => EditText(L10n.Get("IsThereAnyDealAPIKey"), "isthereanydeal.com → Apps → API key", d.IsThereAnyDealKey, v => { d.IsThereAnyDealKey = v; Save(); }) },
                }),
                new(L10n.Get("Device"), "\uE772", new PadRow[]
                {
                    new() { Label = L10n.Get("HardwareDetected"), Glyph = "\uE7F4", Fact = true,
                        Value = () => detectedDevice?.DisplayName ?? AllyModel.Unrecognized?.Name ?? L10n.Get("OtherWindowsPC"),
                        Preview = detectedDevice == null ? null : () => ControllerMapPreview.Create(detectedDevice) },
                    new() { Label = L10n.Get("DeviceProfile"), Glyph = "\uE7FC",
                        Detail = L10n.Get("DeviceProfileDescription"),
                        Options = DeviceProfile.All.Select(profile => profile.DisplayName).ToArray(),
                        Selected = () => Array.IndexOf(DeviceProfile.All, DeviceProfile.Get(d.DeviceProfile)),
                        Preview = () => ControllerMapPreview.Create(DeviceProfile.Get(d.DeviceProfile)),
                        PreviewOption = i => ControllerMapPreview.Create(DeviceProfile.All[i]),
                        Choose = i =>
                        {
                            d.DeviceProfile = DeviceProfile.All[i].Id;
                            _controllerPreview = PreviewMode.Auto;
                            Save();
                            ActiveSettings?.ReplaceCategoryRows(L10n.Get("Controller"), ControllerSettingsRows());
                            ActiveSettings?.ReplaceCategoryRows(L10n.Get("System"), SystemRows());
                            ActiveSettings?.ReplaceCategoryRows(L10n.Get("Performance"), PerformanceRows());
                            ActiveSettings?.ReplaceCategoryRows(L10n.Get("InGame"), InGameRows());
                            ScheduleLivingRoomPowerHandBack();
                        } },
                }),
                new(L10n.Get("Controller"), "\uE7FC", ControllerSettingsRows()),
                new(L10n.Get("System"), "\uE713", SystemRows()),
                new(L10n.Get("Updates"), "\uE895", new PadRow[]
                {
                    new() { Label = "Scarlett", Glyph = "\uE946", Fact = true, Value = () => AppVersion },
                    new() { Label = L10n.Get("CheckForUpdates"), Glyph = "\uE895", Value = () => UpdateCheck.StatusText,
                        Detail = L10n.Get("CheckForUpdatesDescription"),
                        Invoke = CheckForUpdate },
                    new() { Label = L10n.Get("RepairScarlett"), Glyph = "\uE90F", Invoke = RepairScarlett },
                    new() { Label = L10n.Get("UpdateMessages"), Glyph = "\uEA8F",
                        Detail = L10n.Get("UpdateMessagesDescription"),
                        IsOn = () => d.UpdateNotify, Adjust = _ => { d.UpdateNotify = !d.UpdateNotify; Save(); UpdateUpdateDot(); } },
                    new() { Label = L10n.Get("InstallUpdatesAutomatically"), Glyph = "\uE777",
                        Detail = L10n.Get("InstallUpdatesAutomaticallyDescription"),
                        IsOn = () => d.AutoUpdate, Adjust = dir => { d.AutoUpdate = !d.AutoUpdate; Save(); if (d.AutoUpdate) _ = AnnounceUpdateAsync(); } },
                    new() { Label = L10n.Get("WhatSNew"), Glyph = "\uE8A5", Detail = L10n.Get("OpenTheReleaseNotesOnGitHub"),
                        Invoke = () => _ = OpenUriAsync(UpdateCheck.ReleasesPage) },
                }),
                new(L10n.Get("About"), "\uE946", new PadRow[]
                {
                    new() { Label = "Scarlett", Glyph = "\uE946", Fact = true, Value = () => AppVersion },
                    new() { Label = L10n.Get("TakeTheTour"), Glyph = "\uE7BE", Detail = L10n.Get("TakeTheTourDescription"),
                        Invoke = RestartWelcomeTour },
                    new() { Label = L10n.Get("License"), Glyph = "\uE8A1", Fact = true, Value = () => L10n.Get("MIT"), Detail = L10n.Get("LicenseDescription") },
                    new() { Label = L10n.Get("ThanksToOmniConsole"), Glyph = "\uE734", Fact = true, Detail = L10n.Get("ThanksToOmniConsoleDescription") },
                    new() { Label = L10n.Get("RecentLog"), Glyph = "\uE838", OpensPage = true, Invoke = OpenDiagnosticLog },
                }),
            };

            var panel = new PadPanel(PanelSide.Full, "", L10n.Get("Settings"))
            {
                Background = new SolidColorBrush(ColorHelper.FromArgb(255, 17, 20, 18)),
                Padding = new Thickness(30, 24, 30, 20),
            };
            var settings = new SettingsView(panel, Categories);
            panel.SetBody(settings);
            panel.ExtraInput = settings.Handle;
            Push(panel);
            Focus(FocusState.Programmatic);

            try
            {
                _livingRoomStartup = await StartupTask.GetAsync("ScarlettStartup");
                if (ActiveSettings == settings) settings.ReplaceCategoryRows(L10n.Get("System"), SystemRows());
            }
            catch (Exception ex) { DebugLogger.Log($"[Startup] {ex.Message}"); }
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
                ShowToast(L10n.Get("InstallTheXboxAppToSignIn"));
        }
    }
}
