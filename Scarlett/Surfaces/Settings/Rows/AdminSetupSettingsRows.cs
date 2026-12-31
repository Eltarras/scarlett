using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.AdminSetup;
using Scarlett.Services.Devices;
using Scarlett.Services.Power;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Settings → System → Administrator set-up: everything Scarlett changed in Windows with an administrator's approval,
    /// what each change is and what removing it does, and removing one or all of them (<see cref="AdminChanges"/>). The
    /// rows where each is turned on stay where they are; one that isn't set up says where that is.
    /// </summary>
    internal sealed class AdminSetupSettingsRows : SettingsRowsBase
    {
        private readonly ControlSwitchFlow _controlSwitch;
        private PadPanel? _page;

        public AdminSetupSettingsRows(SettingsRowsContext context, ControlSwitchFlow controlSwitch) : base(context) => _controlSwitch = controlSwitch;

        public override void Register() => AddRows("system.adminSetup", SettingsViewModel.SystemId, 550, Rows);

        /// <summary>The row in System, under its Windows heading (system.windows, just before); none on a PC that has nothing of the kind.</summary>
        private PadRow[] Rows()
        {
            var listed = AdminChanges.Listed();
            if (listed.Count == 0) return [];
            return
            [
                new() { Label = L10n.Get("AdminSetup"), Glyph = "\uE83D", Detail = L10n.Get("AdminSetupDescription"), OpensPage = true,
                    Value = () => AdminChanges.Listed().Count(item => AdminItems.Removable(item.State)) is var count and > 0
                        ? L10n.Format("AdminSetupCount0", count) : L10n.Get("PanelOffStateNotSetUp"),
                    Invoke = OpenPage },
            ];
        }

        private void OpenPage()
        {
            var page = new PadPanel(PanelSide.Full, L10n.Get("System"), L10n.Get("AdminSetup"), settingsRows: true);
            _page = page;
            Action changed = () => page.DispatcherQueue.TryEnqueue(() => { if (_page == page) Fill(page, keepFocus: true); });
            AdminChanges.Changed += changed;
            AdminChanges.Watch(true);
            page.Closed += () =>
            {
                AdminChanges.Changed -= changed;
                if (_page != page) return;
                _page = null;
                AdminChanges.Watch(false);
            };
            Fill(page, keepFocus: false);
            Settings.OpenPage(page, L10n.Get("AdminSetup"), L10n.Get("AdminSetupDescription"));
            AdminChanges.Refresh();
        }

        private void Fill(PadPanel page, bool keepFocus)
        {
            var listed = AdminChanges.Listed();
            var rows = listed.Select(item => Row(item.Item, item.State)).ToList();
            if (listed.Any(item => AdminItems.Removable(item.State)))
                rows.Add(new()
                {
                    Label = L10n.Get("AdminSetupRemoveAll"), Glyph = "\uE74D", Detail = L10n.Get("AdminSetupRemoveAllDescription"),
                    Summary = () => L10n.Get("AdminSetupRemoveAllSummary"),
                    Busy = () => AdminChanges.Running, Invoke = AskRemoveAll,
                });
            int index = 0;
            if (keepFocus && page.List.Current is { } focused)
                index = Math.Max(0, rows.FindIndex(row => row.Label == focused.Label));
            page.List.SetRows(rows, index);
        }

        private PadRow Row(AdminItem item, AdminItemState state)
        {
            bool removable = AdminItems.Removable(state);
            return new()
            {
                Label = Name(item), Glyph = Glyph(item), Fact = !removable && state != AdminItemState.RemovedAtRestart,
                Summary = () => Summary(item, state),
                Value = () => L10n.Get(state switch
                {
                    AdminItemState.SetUp => "PanelOffStateSetUp",
                    AdminItemState.SetUpAtRestart => "SystemButtonSetupStatePending",
                    AdminItemState.RemovedAtRestart => "SystemButtonSetupStateRemoved",
                    _ => "PanelOffStateNotSetUp",
                }),
                Detail = state == AdminItemState.NotSetUp ? L10n.Format("AdminSetupTurnOnUnder0", Place(item)) : null,
                Preview = () => Card(item, state),
                Busy = () => AdminChanges.Running,
                Invoke = removable ? () => AskRemove(item)
                    : state == AdminItemState.RemovedAtRestart ? () => AskRestart(RestartText())
                    : null,
            };
        }

        // ── Words ─────────────────────────────────────────────────────────

        internal static string Name(AdminItem item) => item switch
        {
            AdminItem.Control => L10n.Get("AdminItemControl"),
            AdminItem.Access => L10n.Get(AdminChanges.AccessHasPowerButton ? "AdminItemAccess" : "FrameCounter"),
            AdminItem.ScreenOff => L10n.Get("AdminItemScreenOff"),
            AdminItem.GamepadOnly => L10n.Get("AdminItemGamepadOnly"),
            _ => L10n.Format("AdminItemSystemButton0", ButtonName()),
        };

        internal static string Glyph(AdminItem item) => item switch
        {
            AdminItem.Control => "\uE945",
            AdminItem.Access => "\uE7E8",
            AdminItem.ScreenOff => "\uE7F4",
            _ => "\uE7FC",
        };

        private static string Summary(AdminItem item, AdminItemState state) => item switch
        {
            AdminItem.Control => state == AdminItemState.SetUp ? PowerService.Oem(L10n.Get("AdminItemControlSummary"))
                : L10n.Format("App0ControlsPerformance", ControlSwitchFlow.ControlAppName(PowerService.HandBackTarget)),
            AdminItem.Access => L10n.Get(AdminChanges.AccessHasPowerButton ? "AdminItemAccessSummary" : "AdminItemAccessCounterSummary"),
            AdminItem.ScreenOff => L10n.Get("AdminItemScreenOffSummary"),
            AdminItem.GamepadOnly => L10n.Get("AdminItemGamepadOnlySummary"),
            _ => L10n.Get("AdminItemSystemButtonSummary"),
        };

        private static string ButtonName() => L10n.Get(Handheld.Current.DeviceButtons?.SystemButton?.NameKey ?? "DeviceButtonXbox");

        /// <summary>Where it is turned on: "Settings → Sleep".</summary>
        private static string Place(AdminItem item) => SettingsPlaces.Path(L10n.Get("Settings"), L10n.Get(item switch
        {
            AdminItem.Control => "PerformanceSection",
            AdminItem.Access => AdminChanges.AccessHasPowerButton ? "Sleep" : "Overlay",
            AdminItem.SystemButton => "InGame",
            _ => "Sleep",
        }));

        /// <summary>What it changes in Windows, a line each: all of it, as the page promises.</summary>
        internal static IReadOnlyList<string> Changes(AdminItem item) => item switch
        {
            AdminItem.Control => PowerService.OemSoftware == "Legion Space"
                ? [PowerService.Oem(L10n.Get("AdminControlChangeOff")), L10n.Get("AdminControlChangeHelper"), PowerService.Oem(L10n.Get("AdminControlChangeReturn"))]
                : [PowerService.Oem(L10n.Get("AdminControlChangeOff")), PowerService.Oem(L10n.Get("AdminControlChangeReturn"))],
            AdminItem.Access => [L10n.Get("AdminAccessChangeGroup"), L10n.Get(AdminChanges.AccessHasPowerButton ? "AdminAccessChangeEvents" : "AdminAccessChangeGraphicsEvents")],
            AdminItem.ScreenOff => [L10n.Get("AdminScreenOffChangeDriver"), L10n.Get("AdminScreenOffChangeSigner"), L10n.Get("AdminScreenOffChangeTasks")],
            AdminItem.GamepadOnly => [L10n.Get("AdminGamepadOnlyChange")],
            _ when Handheld.Current.DeviceButtons?.SystemButton?.Setup is { State: SystemButtonSetupState.NotInstalled } setup && InGameSettingsRows.SyntheticBus(setup) =>
                [L10n.Format("AdminSystemButtonChange0", ButtonName()), L10n.Get("SystemButtonSetupSyntheticBus")],
            _ => [L10n.Format("AdminSystemButtonChange0", ButtonName())],
        };

        /// <summary>What removing it means for the player.</summary>
        private static IReadOnlyList<string> Removal(AdminItem item)
        {
            switch (item)
            {
                case AdminItem.Control: return [L10n.Format("AdminControlRemoval0", ControlSwitchFlow.ControlAppName(PowerService.HandBackTarget))];
                case AdminItem.Access:
                    var lines = new List<string> { L10n.Get(FpsService.AddedByScarlett ? "AdminAccessRemovalCounter" : "AdminAccessRemovalGroupStays") };
                    if (AdminChanges.AccessHasPowerButton) lines.Add(L10n.Get("AdminAccessRemovalPowerButton"));
                    if (FpsService.AddedByScarlett) lines.Add(L10n.Get("AdminAccessRemovalSignIn"));
                    return lines;
                case AdminItem.ScreenOff: return [L10n.Get("AdminScreenOffRemoval")];
                case AdminItem.GamepadOnly: return [L10n.Get("AdminGamepadOnlyRemoval")];
                default: return [L10n.Format("AdminSystemButtonRemoval0", ButtonName())];
            }
        }

        /// <summary>The card beside the rows: what this changed (or would), and what removing it does.</summary>
        internal static UIElement Card(AdminItem item, AdminItemState state)
        {
            bool there = AdminItems.Removable(state);
            return there ? Parts((L10n.Get("AdminSetupWhatChanged"), Changes(item)), (L10n.Get("AdminSetupIfRemoved"), Removal(item)))
                : Parts((L10n.Get("AdminSetupWhatItChanges"), Changes(item)));
        }

        /// <summary>
        /// The card beside a list that comes before the prompt (setup, the update screen, <see cref="ApprovalList"/>): what the
        /// change does, what stays as it is without it, and where it is undone.
        /// </summary>
        internal static UIElement PlanCard(AdminItem item) => Parts(
            (L10n.Get("AdminSetupWhatItChanges"), Changes(item)),
            (L10n.Get("AdminPlanLeftOut"), LeftOut(item)),
            (L10n.Get("AdminPlanUndo"), [L10n.Format("AdminPlanUndoPlace0", UndoPlace())]));

        /// <summary>Where everything here is undone: "Settings → System → Administrator set-up".</summary>
        internal static string UndoPlace() => SettingsPlaces.Path(L10n.Get("Settings"), L10n.Get("System"), L10n.Get("AdminSetup"));

        /// <summary>A change in one line, for a list where it isn't there yet.</summary>
        internal static string PlanSummary(AdminItem item) => item switch
        {
            AdminItem.Access => L10n.Get(AdminChanges.AccessHasPowerButton ? "AdminItemAccessSummary" : "AdminItemAccessCounterSummary"),
            AdminItem.SystemButton => L10n.Get("AdminItemSystemButtonSummary") + " · " + L10n.Get("AdminPlanNeedsRestart"),
            _ => Changes(item)[0].TrimEnd('.', '。'),
        };

        /// <summary>What it means for the player to go on without it.</summary>
        private static IReadOnlyList<string> LeftOut(AdminItem item) => item switch
        {
            AdminItem.Control => [L10n.Format("AdminControlLeft0", ControlSwitchFlow.ControlAppName(PowerService.HandBackTarget))],
            AdminItem.Access => AdminChanges.AccessHasPowerButton ? [L10n.Get("AdminAccessLeftCounter"), L10n.Get("AdminAccessRemovalPowerButton")] : [L10n.Get("AdminAccessLeftCounter")],
            AdminItem.ScreenOff => [L10n.Get("AdminScreenOffLeft")],
            AdminItem.GamepadOnly => [L10n.Get("AdminGamepadOnlyLeft")],
            _ => [L10n.Format("AdminSystemButtonLeft0", ButtonName())],
        };

        /// <summary>Headings, each with its lines under it.</summary>
        private static UIElement Parts(params (string Heading, IReadOnlyList<string> Lines)[] parts)
        {
            var panel = new StackPanel { Spacing = 10 };
            foreach (var (heading, lines) in parts) Part(heading, lines);
            return panel;

            void Part(string heading, IReadOnlyList<string> lines)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = heading, FontSize = TypeRamp.BodyLarge, FontWeight = TypeRamp.SemiBold, TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(Palette.Text), Margin = new Thickness(0, panel.Children.Count > 0 ? 8 : 0, 0, 0),
                });
                foreach (string line in lines)
                {
                    var row = new Grid { ColumnSpacing = 10, ColumnDefinitions = { new() { Width = GridLength.Auto }, new() } };
                    row.Children.Add(Text("•"));
                    var text = Text(line);
                    Grid.SetColumn(text, 1);
                    row.Children.Add(text);
                    panel.Children.Add(row);
                }
            }

            static TextBlock Text(string text) => new()
            {
                Text = text, FontSize = TypeRamp.BodyLarge, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Palette.Text),
            };
        }

        // ── Removing ──────────────────────────────────────────────────────

        private void AskRemove(AdminItem item)
        {
            if (AdminChanges.Running) return;
            Host.Confirm(PanelSide.Full, L10n.Format("AdminSetupRemoveQuestion0", Name(item)) + "\n\n" + string.Join("\n", Removal(item)), L10n.Get("Remove"), () =>
            {
                // Handing the device back has a window of its own with each step, as everywhere else.
                if (item == AdminItem.Control && DevPreview.AdminSetup == null) _controlSwitch.SwitchControl(PowerService.HandBackTarget);
                else _ = RemoveAsync([item]);
            });
        }

        private void AskRemoveAll()
        {
            if (AdminChanges.Running) return;
            var items = AdminChanges.Listed().Where(item => AdminItems.Removable(item.State)).Select(item => item.Item).ToList();
            if (items.Count == 0) return;
            Host.Confirm(PanelSide.Full, L10n.Get("AdminSetupRemoveAllQuestion") + "\n\n" + string.Join("\n", items.Select(item => "• " + Name(item))),
                L10n.Get("Remove"), () => _ = RemoveAsync(items));
        }

        private async Task RemoveAsync(IReadOnlyCollection<AdminItem> items)
        {
            Host.ShowToast(L10n.Get("WaitingForWindowsApproval"), NoticeKind.Working);
            var outcomes = await AdminChanges.RemoveAsync(items);
            if (outcomes == null) { Host.HideToast(); return; }
            Settings.Rebuild();
            if (items.Contains(AdminItem.Control)) _controlSwitch.RefreshPowerViews();
            var left = outcomes.Where(outcome => outcome.Value != AdminOutcome.Done).ToList();
            bool restart = outcomes.TryGetValue(AdminItem.SystemButton, out var button) && button == AdminOutcome.Done
                && AdminChanges.StateOf(AdminItem.SystemButton) == AdminItemState.RemovedAtRestart;
            if (left.Count > 0)
            {
                bool declined = left.All(outcome => outcome.Value == AdminOutcome.Declined);
                Host.ShowToast(left.Count == outcomes.Count && declined ? L10n.Get("PanelOffRemoveDeclined")
                    : left.Count == outcomes.Count && left.All(outcome => outcome.Value == AdminOutcome.Blocked) ? L10n.Get("NotChangedBlockedBySecurity")
                    : L10n.Format("AdminSetupNotRemoved0", string.Join(", ", left.Select(outcome => Name(outcome.Key)))),
                    declined ? NoticeKind.Info : NoticeKind.Error);
                return;
            }
            if (restart) { Host.HideToast(); AskRestart(RestartText()); return; }
            Host.ShowToast(items.Count == 1 ? L10n.Format("AdminSetupRemoved0", Name(items.First())) : L10n.Get("AdminSetupAllRemoved"));
        }

        private static string RestartText() => L10n.Format("SystemButtonSetupRemoved0", ButtonName());

        private void AskRestart(string question) => InGameSettingsRows.AskSystemButtonRestart(Host, question);
    }
}
