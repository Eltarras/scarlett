using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.AdminSetup;
using Scarlett.Services.Sleep;
using Scarlett.Surfaces;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Pages
{
    // One approval for everything (docs: Settings → System → Administrator set-up undoes it): the page before the one
    // administrator prompt, in first-run setup after the sleep pages and once on the update screen. It lists each change to
    // Windows with a switch; what was chosen (in setup) or is already used (after an update) starts on. "Set up" asks
    // Windows once for what is on (AdminChanges.SetUpAsync), then the page says how each went. "Not now", a No in Windows
    // or everything switched off changes nothing, and the screen goes on. On the update screen it stands in for 0.2.5's
    // screen-off page and 0.2.8's Xbox button page.

    internal sealed partial class FeatureSteps
    {
        /// <summary>The switches the player moved; an item that isn't here starts as <see cref="AdminPlan.StartsOn"/> says.</summary>
        private readonly Dictionary<AdminItem, bool> _adminMoved = new();
        /// <summary>The lines on screen, so a state read in the background only draws the page again when it changes them.</summary>
        private IReadOnlyList<AdminPlanLine> _adminShown = Array.Empty<AdminPlanLine>();
        /// <summary>How the asked-for changes went: the page then shows the result. Null: the list.</summary>
        private Dictionary<AdminItem, AdminOutcome>? _adminOutcomes;
        /// <summary>What was on the list and not asked for, on the result.</summary>
        private IReadOnlyList<AdminItem> _adminLeftOut = Array.Empty<AdminItem>();
        private bool _adminRunning;
        private Action? _adminChanged;
        /// <summary>The Xbox button was set up on this screen: Quick access in place of Game Bar stays on (<see cref="ApplyQuickAccess"/>).</summary>
        private bool _systemButtonSetUp;

        private void LoadAdminSetup()
        {
            _adminMoved.Clear();
            _adminShown = Array.Empty<AdminPlanLine>();
            _adminOutcomes = null;
            _adminLeftOut = Array.Empty<AdminItem>();
            _adminRunning = _systemButtonSetUp = false;
        }

        /// <summary>Any handheld. A living-room PC is asked for nothing here that it wasn't asked for before.</summary>
        internal bool AdminSetupCanRun(bool livingRoom) => !livingRoom;

        /// <summary>
        /// What the list goes by. In setup the answers so far, an unanswered one as the page it comes from suggests, so the
        /// page count doesn't grow. After an update what is already in use; the access isn't asked for again for Enhanced
        /// sleep where this screen has a page of its own for that.
        /// </summary>
        private AdminChoices Choices
        {
            get
            {
                // A dev preview's power button is never Scarlett's, which would leave the update screen without the page.
                bool sleep = (SleepCanRun(_host.LivingRoom) || (DevPreview.AdminSetup != null && PreviewHasSleep)) && (_setup ? WantsSleepAnimation : _enhancedSleep);
                bool download = PanelOffSetupRules.UsesDownloadMode(SettingsStore.Data.DownloadMode);
                if (_setup) return new(_host.ControlChosen, sleep, AdminChanges.AccessHasPowerButton, download);
                bool takenBack = SettingsStore.Data.AccessTakenBack;
                return new(Control: false, sleep, AdminChanges.AccessHasPowerButton && !_asksSleepCompat && !_asksLegionSleep && !takenBack,
                    download, FrameCounter: !takenBack && CounterShownWithoutAccess);
            }
        }

        /// <summary>A frame counter is on show and has nothing to count with.</summary>
        private static bool CounterShownWithoutAccess =>
            SettingsStore.Data.OverlayStyle is { Length: > 0 } style && style != "off"
            && OverlayService.ItemsFor(style).Contains("fps") && FpsService.Status == "setup";

        private IReadOnlyList<AdminPlanLine> AdminLines()
        {
            try
            {
                // The update screen's dev preview on a PC with nothing of the kind: two lines to look at. Nothing is asked.
                if (_preview && DevPreview.AdminSetup == null)
                    return new AdminPlanLine[] { new(AdminItem.Access, true), new(AdminItem.ScreenOff, true) };
                return AdminPlan.Lines(AdminChanges.AllMissing(), Choices);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"{_log} couldn't tell what needs an approval: {ex.Message}");
                return Array.Empty<AdminPlanLine>();
            }
        }

        /// <summary>
        /// The page is only for someone who needs it: something on the list starts on. On the update screen it stays once it has
        /// run, so the page count doesn't shrink behind the player and Back shows how it went.
        /// </summary>
        internal bool WantsAdminSetup => _adminOutcomes != null || AdminPlan.Needed(AdminLines());

        /// <summary>
        /// The update screen may record the page as offered: not while nothing is known yet of where the screen-off's set-up
        /// stands, which can be the only reason for it. It then comes after the next update.
        /// </summary>
        internal static bool AdminSetupSettled => PanelOffSetup.Known;

        /// <summary>
        /// Reads again what the services keep from earlier, and follows them while the screen is up: the pages are counted
        /// again on each change, and the list is drawn again when it has other lines. UI thread; <see cref="StopWatchingSetUps"/>
        /// when the screen goes away.
        /// </summary>
        internal void WatchSetUps()
        {
            StopWatchingSetUps();
            var ui = DispatcherQueue.GetForCurrentThread();
            // Raised on any thread.
            _adminChanged = () => ui?.TryEnqueue(() =>
            {
                if (_adminChanged == null) return;
                _host.PagesChanged();
                if (!_adminRunning && _adminOutcomes == null && _host.IsOnScreen(AdminSetupId) && !AdminLines().SequenceEqual(_adminShown)) _host.Redraw();
            });
            AdminChanges.Changed += _adminChanged;
            AdminChanges.Watch(true);
            AdminChanges.Refresh();
            // The Legion Go's gamepad set-up is also known only a moment after start.
            if (!_setup) WatchControllerReconnect();
        }

        internal void StopWatchingSetUps()
        {
            StopWatchingControllerReconnect();
            if (_adminChanged == null) return;
            AdminChanges.Changed -= _adminChanged;
            _adminChanged = null;
            AdminChanges.Watch(false);
        }

        private UIElement RenderAdminSetup() => _adminOutcomes == null ? RenderAdminList() : RenderAdminResult(_adminOutcomes);

        private UIElement RenderAdminList()
        {
            _adminShown = AdminLines();
            var page = Heading(L10n.Get("AdminPlanTitle"), L10n.Get(_setup ? "AdminPlanDescription" : "AdminPlanUpdateDescription"));
            var card = AdminCard();
            var on = _adminShown.Where(line => _adminMoved.TryGetValue(line.Item, out bool moved) ? moved : line.On).Select(line => line.Item).ToHashSet();
            var rows = new StackPanel { Spacing = 7, Margin = new Thickness(0, 8, 0, 0) };
            var switches = new List<ToggleSwitch>();
            Button? go = null;
            void Count() { if (go != null) go.Content = on.Count == 0 ? L10n.Get("Continue") : L10n.Format("AdminPlanSetUp0", on.Count); }
            foreach (var line in _adminShown)
            {
                var item = line.Item;
                string name = AdminSetupSettingsRows.Name(item);
                var toggle = OnboardingPage.Switch(name, on.Contains(item), value =>
                {
                    _adminMoved[item] = value;
                    if (value) on.Add(item); else on.Remove(item);
                    Count();
                });
                var row = OnboardingPage.DetailRow(name, AdminSetupSettingsRows.PlanSummary(item), AdminSetupSettingsRows.Glyph(item), toggle);
                void Show() => card.Child = AdminSetupSettingsRows.PlanCard(item);
                toggle.GotFocus += (_, _) => Show();
                row.PointerEntered += (_, _) => Show();
                switches.Add(toggle);
                rows.Children.Add(row);
            }
            page.Children.Add(rows);
            if (_adminShown.Count > 0) card.Child = AdminSetupSettingsRows.PlanCard(_adminShown[0].Item);

            go = _host.AddAction("", () =>
            {
                var chosen = _adminShown.Select(line => line.Item).Where(on.Contains).ToList();
                if (chosen.Count == 0) SkipAdminSetup("everything off");
                else _ = SetUpAdminAsync(chosen, switches);
            }, primary: true);
            Count();
            _host.AddAction(L10n.Get("NotNow"), () => SkipAdminSetup("not now"));
            _host.InitialFocus = go;
            _host.AddBack();
            _host.SetHint(L10n.Get(_adminRunning ? "WaitingForWindowsApproval" : "AdminPlanPromptHint"));
            return OnboardingPage.Split(page, card);
        }

        /// <summary>
        /// How each went, what was left out, and for what didn't work Try again (only that). Stopped before anything ran
        /// (declined, or blocked): says so and why. Either way the screen can go on.
        /// </summary>
        private UIElement RenderAdminResult(Dictionary<AdminItem, AdminOutcome> outcomes)
        {
            var (done, asked, again) = AdminPlan.Result(outcomes);
            var stopped = AdminPlan.Stopped(outcomes);
            var page = OnboardingPage.Heading(
                stopped != null ? L10n.Get("AdminPlanNothingChanged") : done == asked ? L10n.Get("AdminPlanAllDone") : L10n.Format("AdminPlanSomeDone01", done, asked),
                stopped == AdminOutcome.Declined ? L10n.Get("AdminPlanDeclinedDescription")
                    : stopped == AdminOutcome.Blocked ? L10n.Get("AdminPlanBlockedDescription")
                    : done == asked ? L10n.Format("AdminPlanUndoPlace0", AdminSetupSettingsRows.UndoPlace())
                    : L10n.Get("AdminPlanSomeFailedDescription"));
            var rows = new StackPanel { Spacing = 7, Margin = new Thickness(0, 8, 0, 0) };
            foreach (var item in AdminItems.All.Where(item => outcomes.ContainsKey(item) || _adminLeftOut.Contains(item)))
            {
                bool wasAsked = outcomes.TryGetValue(item, out var outcome);
                var state = OnboardingPage.Text(L10n.Get(!wasAsked ? "AdminPlanStateLeftOut"
                    : outcome != AdminOutcome.Done ? stopped != null ? "PanelOffStateNotSetUp" : "AdminPlanStateFailed"
                    : item == AdminItem.SystemButton ? "SystemButtonSetupStatePending" : "PanelOffStateSetUp"), TypeRamp.Body,
                    wasAsked && outcome != AdminOutcome.Done && stopped == null ? new SolidColorBrush(Palette.DangerText) : wasAsked ? OnboardingPage.White : OnboardingPage.Muted, strong: wasAsked);
                rows.Children.Add(OnboardingPage.DetailRow(AdminSetupSettingsRows.Name(item), AdminSetupSettingsRows.PlanSummary(item), AdminSetupSettingsRows.Glyph(item), state));
            }
            page.Children.Add(rows);
            if (Went(AdminItem.Access) && AdminChanges.AccessNeedsSignOut)
                page.Children.Add(OnboardingPage.Text(L10n.Get("EnhancedSleepSetUpSignOut"), TypeRamp.Body, OnboardingPage.Muted));
            bool Went(AdminItem item) => outcomes.TryGetValue(item, out var outcome) && outcome == AdminOutcome.Done;

            var go = _host.AddAction(L10n.Get("Continue"), () =>
            {
                // Setup starts the list anew when it comes back here: an answer before it may be another by then.
                if (_setup) _adminOutcomes = null;
                _host.Next();
            }, primary: true);
            if (again.Count > 0) _host.AddAction(L10n.Get("TryAgain"), () => _ = SetUpAdminAsync(again, Array.Empty<ToggleSwitch>()));
            _host.InitialFocus = go;
            _host.AddBack();
            _host.SetHint(again.Count > 0 ? L10n.Format("AdminPlanLater0", SettingsPlaces.Path(L10n.Get("Settings"))) : "");

            var card = AdminCard();
            card.Child = again.Count > 0 ? AdminSetupSettingsRows.PlanCard(again[0]) : AdminSetupSettingsRows.Card(outcomes.Keys.Min(), AdminItemState.SetUp);
            return OnboardingPage.Split(page, card);
        }

        private static Border AdminCard() => new()
        {
            Padding = new Thickness(28), CornerRadius = Shape.CornerXL, VerticalAlignment = VerticalAlignment.Center,
            BorderBrush = OnboardingPage.Outline, BorderThickness = new Thickness(1),
        };

        private void SkipAdminSetup(string why)
        {
            if (_adminRunning) return;
            DebugLogger.Log($"{_log} administrator set-up: {why}, nothing was asked");
            _host.Next();
        }

        /// <summary>
        /// One prompt for <paramref name="items"/>. Declined on the list: the page stays as it is and says so, for another
        /// try or to go on. Otherwise the result. Nothing on the screen can be pressed meanwhile.
        /// </summary>
        private async Task SetUpAdminAsync(IReadOnlyList<AdminItem> items, IReadOnlyList<ToggleSwitch> switches)
        {
            if (_adminRunning) return;
            _adminRunning = true;
            _host.Busy = true;
            foreach (var toggle in switches) toggle.IsEnabled = false;
            _host.SetHint(L10n.Get("WaitingForWindowsApproval"));
            IReadOnlyDictionary<AdminItem, AdminOutcome>? outcomes = null;
            try
            {
                DebugLogger.Log($"{_log} administrator set-up: asking once for {string.Join(", ", items)}");
                if (_preview && DevPreview.AdminSetup == null)
                {
                    // Only ever seen by a developer: never an admin prompt from a preview.
                    await Task.Delay(1000);
                    outcomes = items.ToDictionary(item => item, _ => AdminOutcome.Done);
                }
                else outcomes = await AdminChanges.SetUpAsync(items);
                if (outcomes == null) return;
                if (outcomes.TryGetValue(AdminItem.Access, out var access) && access == AdminOutcome.Done) _access = null; // read again where it stands
                if (outcomes.TryGetValue(AdminItem.SystemButton, out var button) && button == AdminOutcome.Done && !_preview && DevPreview.AdminSetup == null)
                {
                    InGameSettingsRows.TurnOnQuickAccessForSystemButton();
                    if (SettingsStore.Data.QuickAccessReplacesGameBar) _quickAccess = true;
                    _systemButtonSetUp = true;
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"{_log} administrator set-up failed: {ex.Message}");
                outcomes = items.ToDictionary(item => item, _ => AdminOutcome.Failed);
            }
            finally
            {
                _adminRunning = false;
                _host.Busy = false;
                bool declined = _adminOutcomes == null && outcomes != null && AdminPlan.Stopped(outcomes) == AdminOutcome.Declined;
                if (outcomes != null && !declined)
                {
                    if (_adminOutcomes == null) _adminLeftOut = _adminShown.Select(line => line.Item).Except(items).ToList();
                    _adminOutcomes = AdminPlan.Merge(_adminOutcomes, outcomes);
                    _adminMoved.Clear();
                }
                if (_host.IsOnScreen(AdminSetupId))
                {
                    // Drawn again also after a No: the prompt took the focus.
                    _host.Redraw();
                    if (declined) _host.SetHint(L10n.Get("AdminPlanDeclined"));
                }
            }
        }
    }
}
