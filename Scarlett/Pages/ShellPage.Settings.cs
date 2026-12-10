using Microsoft.UI;
using Microsoft.UI.Dispatching;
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
using Windows.ApplicationModel;

namespace Scarlett.Pages
{
    public sealed partial class ShellPage : ISettingsHost
    {
        /// <summary>Settings' view while Settings is the top panel, otherwise null.</summary>
        private SettingsView? ActiveSettings => _settings.Active;
        /// <summary>The Sleep rows, told when Settings opens (made by <see cref="RegisterSettingsCategories"/>).</summary>
        private SleepSettingsRows? _sleepSettings;
        /// <summary>The Performance rows, told when Settings opens and closes (made by <see cref="RegisterSettingsCategories"/>).</summary>
        private PerformanceSettingsRows? _performanceSettings;
        /// <summary>The Storage rows, set to the games largest first by <see cref="OpenStorageToFreeSpace"/> (made by <see cref="RegisterSettingsCategories"/>).</summary>
        private StorageSettingsRows? _storageSettings;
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

        private void PushSettingsPage(PadPanel panel, string name, string? detail = null, bool wide = false) =>
            _settings.OpenPage(panel, name, detail, wide);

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

        /// <summary>
        /// The holds first-run setup and the update screen offer, where one can work (MainWindow.HasHoldShortcut), left
        /// button first; Settings → Controller has them per map, with the presses (ControllerMap.DeviceButtonList).
        /// The same two buttons have different names on the two generations. The Allys without an Xbox button have
        /// Command Center on the left and Armoury Crate on the right; the Xbox Allys have Armoury Crate on the left
        /// (where Command Center was) and Library on the right. The left one's hold opens Game Bar and the right one's
        /// Task View until changed (HoldShortcuts.Default). The right button's hold code on the older Allys counts
        /// always; the holds the Xbox Allys' chip types as keys only count while Scarlett is in charge: Armoury Crate
        /// acts on those keys otherwise. The older Allys' left button (Command Center) has no hold here at all: held for
        /// about three seconds, the device itself types Ctrl+Alt+Del, which no app can catch (HoldShortcuts.SlotCanHold).
        /// </summary>
        internal static (string Slot, string Label, string Detail)[] HoldShortcutSlots() =>
            HoldShortcutSlots(DeviceProfile.IsLivingRoom, PowerService.ScarlettControl);

        /// <summary>For choices not saved yet: first-run setup asks before it saves the device it was told about.</summary>
        internal static (string Slot, string Label, string Detail)[] HoldShortcutSlots(bool livingRoom, bool scarlettControl)
        {
            if (livingRoom || AllyModel.Current is not { } ally) return [];
            if (ally.HasXboxButton) return scarlettControl ? XboxAllyHoldSlots() : [];
            return [(HoldShortcuts.LibrarySlot, L10n.Get("HoldArmouryCrate"), L10n.Get("HoldArmouryCrateDescription"))];
        }

        /// <summary>The Xbox Allys' two holds: Armoury Crate (their name for the left button) and Library.</summary>
        internal static (string Slot, string Label, string Detail)[] XboxAllyHoldSlots() =>
        [
            (HoldShortcuts.CommandCenterSlot, L10n.Get("HoldArmouryCrate"), L10n.Get("HoldArmouryCrateDescription")),
            (HoldShortcuts.LibrarySlot, L10n.Get("HoldLibrary"), L10n.Get("HoldLibraryDescription")),
        ];

        internal static string HoldActionName(string action) => action switch
        {
            HoldShortcuts.TaskView => L10n.Get("HoldActionTaskView"),
            HoldShortcuts.GameBar => L10n.Get("HoldActionGameBar"),
            HoldShortcuts.Screenshot => L10n.Get("HoldActionScreenshot"),
            HoldShortcuts.Record => L10n.Get("HoldActionRecord"),
            HoldShortcuts.Keyboard => L10n.Get("HoldActionKeyboard"),
            HoldShortcuts.TaskManager => L10n.Get("HoldActionTaskManager"),
            HoldShortcuts.DesktopControls => L10n.Get("HoldActionDesktopControls"),
            _ => L10n.Get("HoldActionNothing"),
        };

        /// <summary>
        /// The built-in Settings categories (settings.category), with their places in the rail and among the hub's tiles, a
        /// hundred apart so a plugin's can go between two, and the groups of rows of each (settings.rows), a hundred apart
        /// within their category: the builders in ShellPage.SettingsRows.cs and the other Settings partials. Sleep is a tile
        /// of its own on the hub (only where the Sleep rows apply) and a group of Quick Resume in the rail. Each is built
        /// again on every build of Settings (<see cref="SettingsView.Rebuild"/>); categories without rows are left out by
        /// SettingsView. Called by the constructor.
        /// </summary>
        private void RegisterSettingsCategories()
        {
            // The categories that have moved out register themselves (Scarlett/Surfaces/Settings/Rows).
            var context = new SettingsRowsContext(this, this, _settings, _contributions);
            new HomeSettingsRows(context).Register();
            new InGameSettingsRows(context).Register();
            new QuickResumeSettingsRows(context).Register();
            _sleepSettings = new SleepSettingsRows(context);
            _sleepSettings.Register();
            _performanceSettings = new PerformanceSettingsRows(context);
            _performanceSettings.Register();
            new OverlaySettingsRows(context).Register();
            new LibrarySettingsRows(context).Register();
            _storageSettings = new StorageSettingsRows(context);
            _storageSettings.Register();
            new AccountsSettingsRows(context).Register();

            // No rows: its page is the picture of the controller.
            AddSettingsCategory(SettingsViewModel.ControllerId, rail: 800, hub: 600,
                () => new(L10n.Get("Controller"), "\uE7FC", ControllerSummary, ControllerCategoryPage));

            AddSettingsCategory(SettingsViewModel.DesktopControlsId, rail: 900, hub: 700,
                () => new(L10n.Get("DesktopControls"), "\uE962", DesktopControlsSummary));
            AddSettingsRows("desktopControls", SettingsViewModel.DesktopControlsId, 0, DesktopControlsSettingsRows);

            AddSettingsCategory(SettingsViewModel.SystemId, rail: 1000, hub: 1100, () => new(L10n.Get("System"), "\uE713", SystemSummary));
            AddSettingsRows("system", SettingsViewModel.SystemId, 0, SystemRows);
            AddSettingsRows("system.stickLighting", SettingsViewModel.SystemId, 100, StickLightingRows);

            AddSettingsCategory(SettingsViewModel.UpdatesId, rail: 1100, hub: 1200,
                () => new(L10n.Get("UpdatesAndAbout"), "\uE895", UpdatesSummary));
            AddSettingsRows("updates", SettingsViewModel.UpdatesId, 0, UpdatesAndAboutRows);
        }

        /// <summary>A Settings category, in the rail and on the hub unless <paramref name="visible"/> says otherwise (for the layout; true: the hub).</summary>
        private void AddSettingsCategory(string id, int rail, int hub, Func<SettingsCategoryHead> head, Func<bool, bool>? visible = null) =>
            _contributions.Add(ShellContributions.SettingsCategories, id,
                new SettingsCategoryContribution<SettingsCategoryHead>(_ => head()) { HubOrder = hub }, rail, visible);

        /// <summary>
        /// A group of rows of a Settings category, at <paramref name="order"/> among the category's groups, in both layouts
        /// unless <paramref name="visible"/> says otherwise (for the layout; true: the hub).
        /// </summary>
        private void AddSettingsRows(string id, string category, int order, Func<IReadOnlyList<PadRow>> rows, Func<bool, bool>? visible = null) =>
            _contributions.Add(ShellContributions.SettingsRows, id, new SettingsRowGroup<PadRow>(category, _ => rows()), order, visible);

        /// <summary>
        /// A setting changed in Settings (setting.changed) is applied here first: this is subscribed before the screens
        /// are made, and handlers run in the order they subscribed. Called by the constructor.
        /// </summary>
        private void ApplyChangedSettings() => HostEvents.Bus.Subscribe<SettingChanged>(_ => ApplySettings());

        /// <summary>
        /// What the shell does for a setting changed in Settings, after the screens have followed it themselves (Home and
        /// the Library subscribe as they are made; this is subscribed after them): the frame's own parts (the tabs, the
        /// name, the update dot), and laying every screen out again where a setting changes what they list. Called by
        /// the constructor.
        /// </summary>
        private void FollowChangedSettings()
        {
            HostEvents.Bus.Subscribe<SettingChanged>(e => OnSettingChanged(e.Setting));
            // Home has let go of the hero's art by now.
            HostEvents.Bus.Subscribe<ArtworkCleared>(_ => Rebuild());
        }

        private void OnSettingChanged(string setting)
        {
            switch (setting)
            {
                case nameof(ScarlettSettingsData.HideGamePass):
                case nameof(ScarlettSettingsData.HideStore):
                case nameof(ScarlettSettingsData.HideFriends):
                    ApplyVisibleTabs();
                    break;
                // What Home and the Library list, or how: laid out again.
                case nameof(ScarlettSettingsData.HomeTileStyle):
                case nameof(ScarlettSettingsData.RecentCount):
                case nameof(ScarlettSettingsData.AchievementPopups):
                case nameof(ScarlettSettingsData.HomeQuickResume):
                case nameof(ScarlettSettingsData.HideEmulatedCartridges):
                    Rebuild();
                    break;
                // Art that wasn't found without a key is looked for again.
                case nameof(ScarlettSettingsData.SteamGridDbApiKey):
                    ArtworkService.ClearMisses();
                    Rebuild();
                    break;
                case nameof(ScarlettSettingsData.ProfileName):
                    ApplyProfileName();
                    break;
                case nameof(ScarlettSettingsData.UpdateNotify):
                    UpdateUpdateDot();
                    break;
                case nameof(ScarlettSettingsData.AutoUpdate):
                    if (SettingsStore.Data.AutoUpdate) _ = AnnounceUpdateAsync();
                    break;
                case nameof(ScarlettSettingsData.DeviceProfile):
                    ScheduleLivingRoomPowerHandBack();
                    break;
            }
        }

        void ISettingsHost.RefreshGameMenuPerformance() => RefreshGameMenuPerformance();

        /// <summary>Fill the in-game menu's Performance tab again, after a setup changed what it offers.</summary>
        private void RefreshGameMenuPerformance() => _gameMenu.RefillTab(MenuTab.Performance);

        void ISettingsHost.SwitchControl(string? target) => SwitchControl(target);

        bool ISettingsHost.ControlSwitchRunning => _controlSwitch.Window != null || _switchingControl;

        void ISettingsHost.RefreshStoreLists() => RefreshStoreLists();

        /// <summary>Settings → Library → Refresh store lists: the Game Pass and Store lists load again, at once on the tab showing.</summary>
        private void RefreshStoreLists()
        {
            _gamePassFeed.Invalidate();
            _storeFeed.Invalidate();
            if (ShowingTab == _gamePassSurface) _gamePassFeed.Load(force: true);
            if (ShowingTab == _storeSurface) _storeFeed.Load(force: true);
        }

        void ISettingsHost.UninstallGame(Game game) => UninstallGame(game);

        bool ISettingsHost.EpicSignedIn => _epicSignedIn;

        void ISettingsHost.EditText(string title, string hint, string? current, Action<string?> save, bool multiline) =>
            EditText(title, hint, current, save, multiline);

        void ISettingsHost.OpenEpicSignIn() => OpenEpicSignIn(null);

        void ISettingsHost.OpenSteamSignIn() => OpenSteamSignIn();

        void ISettingsHost.OpenXboxSignIn() => OpenXboxSignIn();

        void ISettingsHost.OpenStoreSetup() => OpenStoreSetup();

        /// <summary>
        /// Run the frame counter's setup (Settings → Overlay, the in-game menu's overlay card) and say how it went: on,
        /// set up (sign out and back in), the admin prompt declined, or not done. The rows that offered it follow the new status.
        /// </summary>
        private async void RunFpsSetup()
        {
            if (FpsService.SetupRunning) return;
            ShowToast(L10n.Get("ApproveAdminPromptFrameCounter"), spinner: true, ms: 120000);
            FpsSetupResult? result;
            try { result = await FpsService.SetupAsync(); }
            catch (Exception ex) { DebugLogger.Log("[FPS] setup crashed: " + ex.Message); result = FpsSetupResult.Failed; }
            if (result is not FpsSetupResult r) return;
            ShowToast(CommandCenterBridge.FpsSetupMessage(r) ?? L10n.Get("FrameCounterSetUpSignOutOrRestart"), ms: 6000);
            ActiveSettings?.Rebuild();
            RefreshGameMenuPerformance();
        }

        private void OpenSettings() => OpenSettingsAt(null);

        /// <summary>Settings → Free up space from Downloads: Storage, largest games first, on every drive.</summary>
        private void OpenStorageToFreeSpace()
        {
            _storageSettings?.ShowAllLargestFirst();
            OpenSettingsAt(new SettingsView.Position(SettingsViewModel.StorageId, null, InCategory: true, new Dictionary<string, string>()));
        }

        /// <summary>Open Settings at <paramref name="start"/> (a category, possibly entered), or at the top.</summary>
        private async void OpenSettingsAt(SettingsView.Position? start)
        {
            if (ActiveSettings != null) return;
            _sleepSettings?.SettingsOpened();

            var panel = _settings.Create(start);
            // Storage measures game folders only while Settings is open.
            panel.Closed += StorageService.CancelPending;
            // Control apps that start or stop while Settings is open show in the Performance control row.
            _performanceSettings?.SettingsOpened();
            panel.Closed += () => _performanceSettings?.SettingsClosed();
            // The Desktop map is only ever chosen in Settings: leaving Settings goes back to the map underneath.
            panel.Closed += () => ControllerMap.EditingDesktop = false;
            Push(panel);
            Focus(FocusState.Programmatic);

            try
            {
                bool hadStartup = _livingRoomStartup != null;
                _livingRoomStartup = await StartupTask.GetAsync("ScarlettStartup");
                // The living-room Start at sign-in row can only be used once the startup task is known.
                // (ActiveSettings, not the view made above: the layout may have been switched meanwhile.)
                if (!hadStartup && DeviceProfile.IsLivingRoom && _panels.Count > 0 && _panels[^1] == panel) ActiveSettings?.Rebuild();
            }
            catch (Exception ex) { DebugLogger.Log($"[Startup] {ex.Message}"); }
            try
            {
                _epicSignedIn = await Legendary.IsSignedInAsync();
                if (_panels.Count > 0 && _panels[^1] == panel) ActiveSettings?.Refresh();
            }
            catch (Exception ex) { DebugLogger.Log($"[Settings] Epic status check failed: {ex.Message}"); }
        }

        /// <summary>Settings → System → Settings layout: the tiles ("hub") rather than the sidebar ("rail").</summary>
        private static bool SettingsHubLayout => SettingsSurface.HubLayout;

        /// <summary>Save the layout choice and, when Settings is open in the other layout, switch it there.</summary>
        private void SetSettingsLayout(bool hub) => _settings.SetLayout(hub);
    }
}
