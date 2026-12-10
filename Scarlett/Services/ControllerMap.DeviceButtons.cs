using Scarlett.Models;
using Scarlett.Services.Devices;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>A device button as the panel shows it: its id (a <see cref="DeviceButtons"/> button), this device's name for it, and its side.</summary>
    internal sealed record DeviceMapButton(string Id, string Name, bool Left);

    /// <summary>A device button's slot in the map being edited.</summary>
    /// <param name="Function">What it does there now.</param>
    /// <param name="IsDefault">Untouched: does what it does without any setting.</param>
    /// <param name="Inherited">A game's or app's map: it follows the In games map for this slot (no own setting).</param>
    internal sealed record DeviceSlotState(DeviceFunction Function, bool IsDefault, bool Inherited);

    // The device buttons in the Controller panel (the Ally's Command Center / Armoury Crate / Library, the Xbox Allys'
    // Xbox button, the Legion Go's Legion L and R), and the map scopes they add. The maps the panel edits are now: In
    // games (Editing == null, the map the gamepad buttons always called the default map: it only ever applied in
    // games), Outside games (EditingOutside), and a game's or app's own map. The gamepad buttons, triggers, dead zones
    // and vibration only follow games, so in the Outside games map and in an app's map their primaries are fixed
    // (PadLockedReasonKey) and the pages for them read and write PadMap. What the buttons do is decided in
    // DeviceButtons; this is the editing side.
    internal static partial class ControllerMap
    {
        // ------------------------------------------------------------------ map scopes

        private static bool _editingOutside;

        /// <summary>The Outside games map is being edited (<see cref="Editing"/> is null then).</summary>
        public static bool EditingOutside => _editing == null && _editingOutside;

        /// <summary>Choose the map to edit: a game's or app's own, or a base map (In games, or Outside games).</summary>
        public static void Edit(Game? game, bool outside = false)
        {
            outside &= game == null;
            if (ReferenceEquals(game, _editing) && outside == _editingOutside && !_desktop) return;
            _editing = game;
            _editingOutside = outside;
            _desktop = false;
            Changed?.Invoke();
        }

        /// <summary>
        /// The map the gamepad buttons, triggers, dead zones and vibration are read and written in while the map being
        /// edited is shown: a game's own, otherwise the In games map (null), which is also what they do outside games
        /// and in apps as far as it applies there.
        /// </summary>
        public static Game? PadMap => _editing is { IsApp: false } game ? game : null;

        /// <summary>
        /// Why the gamepad buttons' primaries can't be changed in the map being edited (a resource key), or null when
        /// they can: outside games and in apps every button is itself and the back paddles do what the In games map says.
        /// </summary>
        public static string? PadLockedReasonKey =>
            EditingOutside ? "PadFixedOutsideGames" : _editing is { IsApp: true } ? "PadFixedInApps" : null;

        /// <summary>The title of the map being edited, including the Desktop map when selected.</summary>
        public static string EditingTitle => _desktop ? DesktopMapTitle() : EditingOutside ? L10n.Get("MapOutsideGames") : MapTitle(_editing);

        /// <summary>How many buttons and slots the map being edited changes.</summary>
        public static int EditingChangeCount =>
            EditingOutside ? DeviceButtons.ChangeCount(SettingsStore.Data.DeviceButtons, false, null) : ChangeCount(_editing);

        /// <summary>Clear the map being edited (see <see cref="ClearMap"/>; the Outside games map only holds device buttons).</summary>
        public static void ClearEditing()
        {
            if (!EditingOutside) { ClearMap(_editing); return; }
            SettingsStore.Data.DeviceButtons = DeviceButtons.WithoutBase(SettingsStore.Data.DeviceButtons, inGames: false);
            SettingsStore.Save();
        }

        // ------------------------------------------------------------------ device and buttons

        /// <summary>The device's family as far as its extra buttons go, or null where Scarlett handles none (also a living-room PC).</summary>
        public static DeviceButtonFamily? DeviceFamily => DeviceProfile.IsLivingRoom ? null : Handheld.Current.DeviceButtons?.Family;

        /// <summary>
        /// The device's system button (the Xbox Allys' Xbox button) where Scarlett handles device buttons, or null: not
        /// on a living-room PC, nor on a device without one.
        /// </summary>
        public static ISystemButton? SystemButton => DeviceFamily == null ? null : Handheld.Current.DeviceButtons?.SystemButton;

        /// <summary>The system button is free for Scarlett: Windows' shell can't hear it (<see cref="ISystemButton.Free"/>).</summary>
        public static bool SystemButtonFree => SystemButton?.Free == true;

        /// <summary>"Open Quick access instead of Game Bar" (Settings → In game).</summary>
        public static bool QuickAccessReplacesGameBar => SettingsStore.Data.QuickAccessReplacesGameBar;

        /// <summary>
        /// The device buttons, the left ones first (on the Xbox Allys the Xbox button, then Armoury Crate), named as this
        /// device names them. Empty where there are none.
        /// </summary>
        public static IReadOnlyList<DeviceMapButton> DeviceButtonList() => DeviceFamily is not { } family
            ? Array.Empty<DeviceMapButton>()
            : DeviceButtons.ButtonsOn(family, SystemButtonFree)
                .Select(button => new DeviceMapButton(button, L10n.Get(DeviceButtons.NameKey(family, button)), DeviceButtons.IsLeft(family, button)))
                .OrderByDescending(button => button.Left).ToList();

        /// <summary>"Armoury Crate", "Library", "Command Center", "Legion L"… for a button on this device.</summary>
        public static string DeviceButtonName(string button) =>
            L10n.Get(DeviceButtons.NameKey(DeviceFamily ?? DeviceButtonFamily.XboxAlly, button));

        // ------------------------------------------------------------------ slots

        /// <summary>
        /// What a slot's picker offers (DeviceButtons.ChoicesFor): Windows, Scarlett's own actions (name them with
        /// <see cref="DeviceFunctionName"/>) and the Windows actions, as the settings now have them.
        /// </summary>
        public static DeviceChoices DeviceChoicesFor(string button, DeviceSlot slot) =>
            DeviceButtons.ChoicesFor(button, slot, QuickAccessReplacesGameBar, SystemButtonFree);

        /// <summary>A slot's function as the panel names and ticks it (DeviceButtons.Displayed): Quick access where it stands in for Game Bar.</summary>
        public static DeviceFunction DisplayedDeviceFunction(DeviceFunction function, DeviceSlot slot) =>
            DeviceButtons.Displayed(function, slot, QuickAccessReplacesGameBar, SystemButtonFree);

        /// <summary>
        /// Whether the panel shows the slot for a button on this device at all. The Legion buttons have a press only,
        /// the Xbox button a press and a hold. The Ally and Ally X's Command Center hold is shown, as a fact that can't
        /// be changed (<see cref="DeviceSlotAvailable"/>).
        /// </summary>
        public static bool DeviceSlotShown(string button, DeviceSlot slot) =>
            DeviceFamily is { } family && (button == DeviceButtons.Xbox ? DeviceButtons.SlotExists(family, button, slot)
                : slot == DeviceSlot.Press || family != DeviceButtonFamily.LegionGo);

        /// <summary>
        /// The button's hold is the device's own and can't be changed: the Ally and Ally X type Ctrl+Alt+Del on a held
        /// Command Center themselves. Shown as a fact, not as a choice.
        /// </summary>
        public static bool DeviceHoldIsFixed(string button) =>
            DeviceFamily is { } family && DeviceSlotShown(button, DeviceSlot.Hold) && !DeviceButtons.SlotExists(family, button, DeviceSlot.Hold);

        /// <summary>Whether a slot can be edited here, with the reason when it can't.</summary>
        public static Availability DeviceSlotAvailable(string button, DeviceSlot slot)
        {
            if (DeviceFamily is not { } family || !DeviceSlotShown(button, slot)) return Availability.No("ButtonNotOnThisDevice");
            // The device types Ctrl+Alt+Del on that hold itself.
            if (!DeviceButtons.SlotExists(family, button, slot)) return Availability.No("HoldCommandCenterCtrlAltDel");
            if (slot == DeviceSlot.Secondary && !ChipRemapping) return Availability.No("SecondaryNeedsChipRemapping");
            // Armoury Crate (or Legion Space) acts on the button otherwise.
            if (DeviceButtons.NeedsScarlettControl(family, button) && !PowerService.ScarlettControl)
                return Availability.No("NeedsScarlettPerformanceControl");
            return Availability.Yes;
        }

        /// <summary>A secondary while no paddle is set to Secondary function: kept, does nothing; show greyed with this reason.</summary>
        public static string? DeviceSlotInactiveReasonKey(DeviceSlot slot) =>
            slot == DeviceSlot.Secondary && ChipRemapping && !SecondaryLayerActive ? "SecondaryInactive" : null;

        /// <summary>A slot of a button in the map being edited (the secondary is the same in every map).</summary>
        public static DeviceSlotState GetDeviceSlot(string button, DeviceSlot slot)
        {
            var settings = SettingsStore.Data.DeviceButtons;
            if (slot == DeviceSlot.Secondary)
            {
                var secondary = DeviceButtons.SecondaryOf(settings, button);
                return new DeviceSlotState(secondary, secondary.IsNothing, false);
            }
            if (_editing is { } game)
            {
                var own = DeviceButtons.GameOwn(settings, game.Key, button, slot);
                bool baseDefault = DeviceButtons.BaseOwn(settings, true, button, slot) == null;
                return new DeviceSlotState(own ?? DeviceButtons.BaseValue(settings, true, button, slot), own == null && baseDefault, own == null);
            }
            bool inGames = !EditingOutside;
            return new DeviceSlotState(DeviceButtons.BaseValue(settings, inGames, button, slot),
                DeviceButtons.BaseOwn(settings, inGames, button, slot) == null, false);
        }

        /// <summary>
        /// Set a slot in the map being edited: nothing, one of Scarlett's or Windows' actions, or a key or combination.
        /// False when the slot can't be edited here or the function isn't one a device button can have.
        /// </summary>
        public static bool SetDeviceSlot(string button, DeviceSlot slot, DeviceFunction function)
        {
            if (!DeviceSlotAvailable(button, slot).Available) return false;
            if (!function.IsKey && !DeviceButtons.IsChoice(button, function.Action)) return false;
            WriteDeviceSlot(button, slot, function);
            return true;
        }

        /// <summary>
        /// X on a slot: a base map's slot goes back to its default, a game's or app's follows the In games map again,
        /// a secondary is removed.
        /// </summary>
        public static bool ResetDeviceSlot(string button, DeviceSlot slot)
        {
            if (!DeviceSlotAvailable(button, slot).Available) return false;
            WriteDeviceSlot(button, slot, null);
            return true;
        }

        /// <summary>
        /// A button back to default in the map being edited: its press and hold. The secondary is the same in every
        /// map, so it is cleared only while a base map is edited (as for the gamepad buttons).
        /// </summary>
        public static void ResetDeviceButton(string button)
        {
            var data = SettingsStore.Data;
            var before = data.DeviceButtons;
            foreach (var slot in new[] { DeviceSlot.Press, DeviceSlot.Hold })
                data.DeviceButtons = _editing is { } game
                    ? DeviceButtons.WithGame(data.DeviceButtons, game.Key, button, slot, null)
                    : DeviceButtons.WithBase(data.DeviceButtons, !EditingOutside, button, slot, null);
            if (_editing == null) data.DeviceButtons = DeviceButtons.WithSecondary(data.DeviceButtons, button, null);
            if (!ReferenceEquals(before, data.DeviceButtons)) SettingsStore.Save();
        }

        private static void WriteDeviceSlot(string button, DeviceSlot slot, DeviceFunction? value)
        {
            var data = SettingsStore.Data;
            data.DeviceButtons = slot == DeviceSlot.Secondary ? DeviceButtons.WithSecondary(data.DeviceButtons, button, value)
                : _editing is { } game ? DeviceButtons.WithGame(data.DeviceButtons, game.Key, button, slot, value)
                : DeviceButtons.WithBase(data.DeviceButtons, !EditingOutside, button, slot, value);
            SettingsStore.Save();
        }

        /// <summary>
        /// Whether to warn under a button's press in the map being edited: it is the button for the in-game menu
        /// (Command Center, by whatever name) and its press here does something else, which leaves no button for the
        /// menu. Not in the Outside games map, where there is no menu to open.
        /// </summary>
        public static bool DevicePressLeavesNoMenu(string button) =>
            button == DeviceButtons.CommandCenter && !EditingOutside && SettingsStore.Data.InGameMenu
            && !DeviceButtons.PressOpensMenu(SettingsStore.Data.DeviceButtons, _editing?.Key ?? "")
            // The Xbox Allys' Xbox button set to the menu still opens it.
            && !(SystemButtonFree && DeviceFamily == DeviceButtonFamily.XboxAlly
                && DeviceButtons.Resolve(SettingsStore.Data.DeviceButtons, DeviceButtons.Xbox, DeviceSlot.Press, _editing?.Key ?? "") is { IsKey: false, Action: DeviceButtons.Menu });

        /// <summary>
        /// A note under a slot in a device button's menu, as a resource key, or null: the press that leaves no button
        /// for the in-game menu (<see cref="DevicePressLeavesNoMenu"/>).
        /// </summary>
        public static string? DeviceSlotNoteKey(string button, DeviceSlot slot) =>
            slot == DeviceSlot.Press && DevicePressLeavesNoMenu(button) ? "DevicePressLeavesNoMenu" : null;

        // ------------------------------------------------------------------ names

        /// <summary>
        /// "Nothing", "Windows", "In-game menu", "Command Center widget", "Scarlett's Library", "Task View", "Ctrl + Shift + S"
        /// for a slot's saved function, named as it is displayed (<see cref="DisplayedDeviceFunction"/>): with
        /// "Open Quick access instead of Game Bar" on, what opens Game Bar is named Quick access.
        /// </summary>
        public static string DeviceFunctionName(DeviceFunction saved, DeviceSlot slot = DeviceSlot.Press) =>
            DisplayedDeviceFunction(saved, slot) is var function && function.IsKey ? KeyName(function.Key) : function.Action switch
            {
                DeviceButtons.Menu => L10n.Get("DeviceActionMenu"),
                DeviceButtons.Widget => L10n.Get("DeviceActionWidget"),
                DeviceButtons.OpenLibrary => L10n.Get("DeviceActionLibrary"),
                DeviceButtons.Windows => L10n.Get("DeviceActionWindows"),
                { } action when action != DeviceButtons.Nothing => ActionName(action),
                _ => L10n.Get("Nothing"),
            };

        /// <summary>What a press or hold does in the In games map, as a game's or app's "Use In games" choice names it.</summary>
        public static string DeviceInGamesText(string button, DeviceSlot slot) =>
            DeviceFunctionName(DeviceButtons.BaseValue(SettingsStore.Data.DeviceButtons, true, button, slot), slot);

        /// <summary>A slot as one line in the map being edited: "In-game menu", "Task View  ·  default" (a game's map following a changed In games map).</summary>
        public static string DeviceSlotText(string button, DeviceSlot slot)
        {
            var state = GetDeviceSlot(button, slot);
            string text = DeviceFunctionName(state.Function, slot);
            return state.Inherited && !state.IsDefault ? text + L10n.Get("DefaultSuffixMid") : text;
        }
    }
}
