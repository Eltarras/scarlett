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
using Scarlett.Surfaces;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.ApplicationModel;

namespace Scarlett.Pages
{
    public sealed partial class ShellPage
    {
        /// <summary>Settings' view while Settings is the top panel, otherwise null.</summary>
        private SettingsView? ActiveSettings => _settings.Active;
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

        /// <summary>
        /// The holds first-run setup and the update screen offer, where one can work (MainWindow.HasHoldShortcut), left
        /// button first; Settings → Controller has them per map, with the presses (ControllerMap.DeviceButtonList).
        /// The same two buttons have different names on the two generations. The Allys without an Xbox button have
        /// Command Center on the left and Armoury Crate on the right; the Xbox Allys have Armoury Crate on the left
        /// (where Command Center was) and Library on the right. The left one's hold opens the quick menu and the right
        /// one's Task View until changed (HoldShortcuts.Default). The right button's hold code on the older Allys counts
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
            HoldShortcuts.QuickMenu => L10n.Get("HoldActionQuickMenu"),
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
        /// hundred apart so a plugin's can go between two: the row groups in ShellPage.SettingsRows.cs. Sleep is a tile of its
        /// own on the hub (only where the Sleep rows apply) and a section of Quick Resume in the rail. Each is built again on
        /// every build of Settings (<see cref="SettingsView.Rebuild"/>); categories without rows are left out by SettingsView.
        /// Called by the constructor.
        /// </summary>
        private void RegisterSettingsCategories()
        {
            AddSettingsCategory(SettingsViewModel.HomeId, rail: 0, hub: 0,
                (id, _) => new(id, L10n.Get("Home"), "\uE80F", HomeRows(), HomeSummary));
            AddSettingsCategory(SettingsViewModel.PerformanceId, rail: 100, hub: 500,
                (id, _) => new(id, L10n.Get("Performance"), "\uE945", PerformanceRows(), PerformanceSummary));
            AddSettingsCategory(SettingsViewModel.InGameId, rail: 200, hub: 300,
                (id, _) => new(id, L10n.Get("InGame"), "\uE7FC", InGameRows(), InGameSummary));
            AddSettingsCategory(SettingsViewModel.OverlayId, rail: 300, hub: 400,
                (id, _) => new(id, L10n.Get("Overlay"), "\uE9D9", OverlaySettingsRows(), OverlaySummary));
            AddSettingsCategory(SettingsViewModel.QuickResumeId, rail: 400, hub: 100, (id, hub) => hub
                ? new(id, L10n.Get("QuickResume"), "\uE768", QuickResumeRows(), QuickResumeSummary)
                : new(id, L10n.Get("QuickResume"), "\uE768", [.. QuickResumeRows(), .. SleepSettingsRows()], QuickResumeSummary));
            AddSettingsCategory(SettingsViewModel.SleepId, rail: 450, hub: 200,
                (id, _) => new(id, L10n.Get("Sleep"), "\uE708", SleepSettingsRows(header: false), SleepSummary),
                visible: hub => hub);
            AddSettingsCategory(SettingsViewModel.LibraryId, rail: 500, hub: 800,
                (id, _) => new(id, L10n.Get("Library"), "\uE8F1", LibraryRows(), LibrarySummary));
            AddSettingsCategory(SettingsViewModel.StorageId, rail: 600, hub: 900, (_, _) => StorageCategory());
            AddSettingsCategory(SettingsViewModel.AccountsId, rail: 700, hub: 1000,
                (id, _) => new(id, L10n.Get("Accounts"), "\uE77B", AccountsRows(), AccountsSummary));
            AddSettingsCategory(SettingsViewModel.ControllerId, rail: 800, hub: 600,
                (id, _) => new(id, L10n.Get("Controller"), "\uE7FC", Array.Empty<PadRow>(), ControllerSummary, ControllerCategoryPage));
            AddSettingsCategory(SettingsViewModel.DesktopControlsId, rail: 900, hub: 700,
                (id, _) => new(id, L10n.Get("DesktopControls"), "\uE962", DesktopControlsSettingsRows(), DesktopControlsSummary));
            AddSettingsCategory(SettingsViewModel.SystemId, rail: 1000, hub: 1100,
                (id, _) => new(id, L10n.Get("System"), "\uE713", SystemRows(), SystemSummary));
            AddSettingsCategory(SettingsViewModel.UpdatesId, rail: 1100, hub: 1200,
                (id, _) => new(id, L10n.Get("UpdatesAndAbout"), "\uE895", UpdatesAndAboutRows(), UpdatesSummary));
        }

        /// <summary>A Settings category, built by its ID for the layout (true: the hub), in the rail and on the hub unless <paramref name="visible"/> says otherwise.</summary>
        private void AddSettingsCategory(string id, int rail, int hub, Func<string, bool, SettingsView.Category> build,
            Func<bool, bool>? visible = null) =>
            _contributions.Add(ShellContributions.SettingsCategories, id,
                new SettingsCategoryContribution<SettingsView.Category>(layout => build(id, layout)) { HubOrder = hub }, rail, visible);

        private void OpenSettings() => OpenSettingsAt(null);

        /// <summary>Open Settings at <paramref name="start"/> (a category, possibly entered), or at the top.</summary>
        private async void OpenSettingsAt(SettingsView.Position? start)
        {
            if (ActiveSettings != null) return;
            _sleepPreviewDownload = false;

            var panel = _settings.Create(start);
            // Storage measures game folders only while Settings is open.
            panel.Closed += StorageService.CancelPending;
            // Control apps that start or stop while Settings is open show in the Performance control row.
            PowerService.ControlStatusChanged -= OnControlStatusChanged;
            PowerService.ControlStatusChanged += OnControlStatusChanged;
            panel.Closed += () => PowerService.ControlStatusChanged -= OnControlStatusChanged;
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

        private async void OpenXboxApp()
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(new Uri("xbox://")))
                ShowToast(L10n.Get("InstallTheXboxAppToSignIn"));
        }
    }
}
