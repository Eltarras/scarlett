using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>The devices with extra front buttons Scarlett handles, as far as the buttons' names and limits differ.</summary>
    internal enum DeviceButtonFamily
    {
        /// <summary>ROG Xbox Ally and Xbox Ally X: Armoury Crate (left, code 166) and Library (right).</summary>
        XboxAlly,
        /// <summary>ROG Ally and Ally X, the ones without an Xbox button: Command Center (left, 166) and Armoury Crate (right).</summary>
        Ally,
        /// <summary>Legion Go: Legion L (left, reported as the Library button) and Legion R (right, as Command Center).</summary>
        LegionGo,
    }

    /// <summary>A device button's slots: Press and Hold per map, one global Secondary.</summary>
    internal enum DeviceSlot { Press, Hold, Secondary }

    /// <summary>
    /// What a slot of a device button does: an action (<see cref="DeviceButtons.Nothing"/>, one of Scarlett's, or a
    /// Windows action by its HoldShortcuts id), or a keyboard key or combination (a KeyCombo value), tapped once.
    /// </summary>
    internal readonly record struct DeviceFunction(string? Action, int Key = 0)
    {
        public static DeviceFunction None => new(DeviceButtons.Nothing);
        public static DeviceFunction Of(string action) => new(action);
        public static DeviceFunction Keyboard(int keyCombo) => new(null, keyCombo);
        public bool IsKey => KeyCombo.Key(Key) != 0;
        public bool IsNothing => !IsKey && (Action == null || Action == DeviceButtons.Nothing);
    }

    /// <summary>
    /// The device buttons' maps: what a press and a hold of each button does in games, outside games and in one game or
    /// app, and what a press does while a Secondary-function paddle is held. The buttons are the two HoldShortcuts
    /// slots: <see cref="CommandCenter"/> (press code 166: Command Center on the Ally and Ally X, Armoury Crate on the
    /// Xbox Allys, Legion R on a Legion Go) and <see cref="Library"/> (147 and 56: the Library button, the older Allys'
    /// Armoury Crate button, Legion L).
    /// A slot's value comes from the game's or app's own map when one is in front and sets that slot; otherwise from
    /// the base map that applies (In games with a library game or app in front, Outside games everywhere else), and a
    /// base map that doesn't set it has the default. The secondary is one global value per button and replaces the
    /// press, since Scarlett handles the press in software.
    /// This is the part that decides; MainWindow listens and runs, ControllerMap edits. Free of Windows calls so it can
    /// be tested. Settings are never changed in place: every change returns a new <see cref="DeviceButtonSettings"/>.
    /// </summary>
    internal static class DeviceButtons
    {
        internal const string CommandCenter = HoldShortcuts.CommandCenterSlot, Library = HoldShortcuts.LibrarySlot;
        /// <summary>Both buttons, the left one of the Allys first.</summary>
        internal static readonly string[] Buttons = { CommandCenter, Library };

        internal const string Nothing = HoldShortcuts.Nothing;
        /// <summary>Scarlett's own actions: the in-game menu, the Command Center widget in Game Bar, Scarlett's Library.</summary>
        internal const string Menu = "menu", Widget = "widget", OpenLibrary = "library";
        internal static readonly string[] ScarlettActions = { Menu, Widget, OpenLibrary };
        /// <summary>The Windows actions a slot can run (HoldShortcuts ids), in display order.</summary>
        internal static readonly string[] WindowsActions = HoldShortcuts.Actions.Where(a => a != HoldShortcuts.Nothing).ToArray();

        internal static bool IsKnownAction(string? action) =>
            action == Nothing || Array.IndexOf(ScarlettActions, action) >= 0 || Array.IndexOf(WindowsActions, action) >= 0;

        // ------------------------------------------------------------------ devices

        /// <summary>The family for the hardware found, or null where Scarlett handles no device buttons (also a living-room PC).</summary>
        internal static DeviceButtonFamily? FamilyFor(bool ally, bool hasXboxButton, bool legion, bool livingRoom) =>
            livingRoom ? null
            : ally ? (hasXboxButton ? DeviceButtonFamily.XboxAlly : DeviceButtonFamily.Ally)
            : legion ? DeviceButtonFamily.LegionGo : null;

        /// <summary>The resource key of a button's name on a device: each device's own name for it.</summary>
        internal static string NameKey(DeviceButtonFamily family, string button) => (family, button == CommandCenter) switch
        {
            (DeviceButtonFamily.XboxAlly, true) => "DeviceButtonArmouryCrate",
            (DeviceButtonFamily.XboxAlly, false) => "DeviceButtonLibrary",
            (DeviceButtonFamily.Ally, true) => "DeviceButtonCommandCenter",
            (DeviceButtonFamily.Ally, false) => "DeviceButtonArmouryCrate",
            (_, true) => "DeviceButtonLegionR",
            _ => "DeviceButtonLegionL",
        };

        /// <summary>Whether the button is on the left of the device (Legion L is the Library slot, so the sides swap there).</summary>
        internal static bool IsLeft(DeviceButtonFamily family, string button) =>
            (button == CommandCenter) != (family == DeviceButtonFamily.LegionGo);

        /// <summary>
        /// Whether a button has the slot on a device at all. The Legion buttons have a press only: nothing times a hold
        /// for them, and the secondary layer only knows the Ally's paddles. The Ally and Ally X have no Command Center
        /// hold: the device types Ctrl+Alt+Del itself (<see cref="HoldShortcuts.SlotCanHold"/>). Whether the secondary
        /// layer works on this Ally (chip remapping) is the caller's to check.
        /// </summary>
        internal static bool SlotExists(DeviceButtonFamily family, string button, DeviceSlot slot) => slot switch
        {
            DeviceSlot.Press => true,
            DeviceSlot.Hold => family != DeviceButtonFamily.LegionGo && HoldShortcuts.SlotCanHold(button, family == DeviceButtonFamily.XboxAlly),
            _ => family != DeviceButtonFamily.LegionGo,
        };

        /// <summary>
        /// Whether a button (by press code) obeys its map now; otherwise the press keeps what Scarlett does with it
        /// without any setting. On an Ally: the older Allys' Armoury Crate code (56) always, the others while Scarlett
        /// is in control (Armoury Crate acts on them otherwise). On a Legion Go: while Scarlett is in control (Legion
        /// Space opens itself on them otherwise). Never on a living-room PC, and a third-party app in control keeps
        /// the Library button.
        /// </summary>
        internal static bool Applies(byte code, DeviceButtonFamily? family, bool scarlettControl, bool thirdPartyHasButtons)
        {
            if (family == null || HoldShortcuts.SlotFor(code) is not { } button) return false;
            if (thirdPartyHasButtons && button == Library) return false;
            if (family == DeviceButtonFamily.LegionGo) return scarlettControl;
            return code == AllyButtonGestures.ArmouryCratePress || scarlettControl;
        }

        /// <summary>The same for a button as Settings shows it: the Ally and Ally X's Armoury Crate button is the one that always counts.</summary>
        internal static bool NeedsScarlettControl(DeviceButtonFamily family, string button) =>
            !(family == DeviceButtonFamily.Ally && button == Library);

        // ------------------------------------------------------------------ reading

        /// <summary>
        /// What a slot does until changed. Command Center: the in-game menu in games and the Command Center widget
        /// outside them, Game Bar on a hold. Library: Scarlett's Library, Task View on a hold. No secondary.
        /// </summary>
        internal static DeviceFunction Default(string button, DeviceSlot slot, bool inGames) => slot switch
        {
            DeviceSlot.Press => DeviceFunction.Of(button == CommandCenter ? (inGames ? Menu : Widget) : OpenLibrary),
            DeviceSlot.Hold => DeviceFunction.Of(HoldShortcuts.Default(button)),
            _ => DeviceFunction.None,
        };

        /// <summary>A saved value as a function, or null when there is none or this version doesn't know it.</summary>
        internal static DeviceFunction? Read(DeviceButtonFunction? saved)
        {
            if (saved == null) return null;
            if (KeyCombo.Key(saved.Key) != 0) return DeviceFunction.Keyboard(saved.Key);
            return IsKnownAction(saved.Action) ? DeviceFunction.Of(saved.Action!) : null;
        }

        /// <summary>A base map's own value for a press or hold, or null when it has the default.</summary>
        internal static DeviceFunction? BaseOwn(DeviceButtonSettings? settings, bool inGames, string button, DeviceSlot slot) =>
            SlotOf(inGames ? settings?.InGames : settings?.OutsideGames, button, slot);

        /// <summary>What a press or hold does in a base map: its own value, else the default.</summary>
        internal static DeviceFunction BaseValue(DeviceButtonSettings? settings, bool inGames, string button, DeviceSlot slot) =>
            BaseOwn(settings, inGames, button, slot) ?? Default(button, slot, inGames);

        /// <summary>A game's or app's own value for a press or hold, or null when it follows the In games map.</summary>
        internal static DeviceFunction? GameOwn(DeviceButtonSettings? settings, string gameKey, string button, DeviceSlot slot) =>
            settings != null && settings.Games.TryGetValue(gameKey, out var map) ? SlotOf(map, button, slot) : null;

        /// <summary>
        /// What a press or hold does in a context. gameKey: the library game or app in front (the In games map, under
        /// its own map); null: nothing from the library is in front (the Outside games map).
        /// </summary>
        internal static DeviceFunction Resolve(DeviceButtonSettings? settings, string button, DeviceSlot slot, string? gameKey) =>
            gameKey != null && GameOwn(settings, gameKey, button, slot) is { } own ? own
            : BaseValue(settings, gameKey != null, button, slot);

        /// <summary>A button's secondary function (global), <see cref="DeviceFunction.None"/> when it has none.</summary>
        internal static DeviceFunction SecondaryOf(DeviceButtonSettings? settings, string button) =>
            settings != null && settings.Secondary.TryGetValue(button, out var saved) && Read(saved) is { } f ? f : DeviceFunction.None;

        /// <summary>Whether the game or app has any setting of its own.</summary>
        internal static bool HasGameMap(DeviceButtonSettings? settings, string gameKey) =>
            settings != null && settings.Games.TryGetValue(gameKey, out var map) && map.Count > 0;

        // ------------------------------------------------------------------ deciding

        /// <summary>
        /// What a press runs, or null for nothing. While a Secondary-function paddle is held (layerHeld) a button with
        /// a secondary runs that instead of its press; one without keeps its press.
        /// </summary>
        internal static DeviceFunction? ForPress(DeviceButtonSettings? settings, DeviceButtonFamily family, string button, string? gameKey, bool layerHeld)
        {
            if (layerHeld && SlotExists(family, button, DeviceSlot.Secondary) && SecondaryOf(settings, button) is { IsNothing: false } secondary)
                return secondary;
            var press = Resolve(settings, button, DeviceSlot.Press, gameKey);
            return press.IsNothing ? null : press;
        }

        /// <summary>What a hold runs, or null for nothing (also where the button has no hold on this device).</summary>
        internal static DeviceFunction? ForHold(DeviceButtonSettings? settings, DeviceButtonFamily family, string button, string? gameKey)
        {
            if (!SlotExists(family, button, DeviceSlot.Hold)) return null;
            var hold = Resolve(settings, button, DeviceSlot.Hold, gameKey);
            return hold.IsNothing ? null : hold;
        }

        /// <summary>
        /// Whether the Command Center button's press still opens the in-game menu in a context (as <see cref="Resolve"/>).
        /// That press is the only button for the menu on the device, so Settings warns when it is moved off it.
        /// </summary>
        internal static bool PressOpensMenu(DeviceButtonSettings? settings, string? gameKey) =>
            Resolve(settings, CommandCenter, DeviceSlot.Press, gameKey) is { IsKey: false, Action: Menu };

        // ------------------------------------------------------------------ changing

        /// <summary>
        /// A base map with a press or hold set; value null: back to the default. A value equal to the default isn't
        /// kept. Returns the new settings, null when nothing differs from the defaults any more.
        /// </summary>
        internal static DeviceButtonSettings? WithBase(DeviceButtonSettings? settings, bool inGames, string button, DeviceSlot slot, DeviceFunction? value)
        {
            var next = Copy(settings);
            if (value is { } v && v == Default(button, slot, inGames)) value = null;
            SetSlot(inGames ? next.InGames : next.OutsideGames, button, slot, value);
            return Trim(next);
        }

        /// <summary>
        /// A game's or app's map with a press or hold set; value null: follow the In games map again. A value equal to
        /// the In games map's is kept: it stays when that map changes.
        /// </summary>
        internal static DeviceButtonSettings? WithGame(DeviceButtonSettings? settings, string gameKey, string button, DeviceSlot slot, DeviceFunction? value)
        {
            var next = Copy(settings);
            if (!next.Games.TryGetValue(gameKey, out var map)) next.Games[gameKey] = map = new();
            SetSlot(map, button, slot, value);
            return Trim(next);
        }

        /// <summary>A button's secondary set; null or nothing removes it.</summary>
        internal static DeviceButtonSettings? WithSecondary(DeviceButtonSettings? settings, string button, DeviceFunction? value)
        {
            var next = Copy(settings);
            if (value is { IsNothing: false } v) next.Secondary[button] = Write(v);
            else next.Secondary.Remove(button);
            return Trim(next);
        }

        /// <summary>A base map back to its defaults.</summary>
        internal static DeviceButtonSettings? WithoutBase(DeviceButtonSettings? settings, bool inGames)
        {
            var next = Copy(settings);
            (inGames ? next.InGames : next.OutsideGames).Clear();
            return Trim(next);
        }

        /// <summary>A game's or app's own map removed: it follows the In games map again.</summary>
        internal static DeviceButtonSettings? WithoutGame(DeviceButtonSettings? settings, string gameKey)
        {
            var next = Copy(settings);
            next.Games.Remove(gameKey);
            return Trim(next);
        }

        /// <summary>How many slots a base map (gameKey null) or a game's or app's map sets itself.</summary>
        internal static int ChangeCount(DeviceButtonSettings? settings, bool inGames, string? gameKey)
        {
            if (settings == null) return 0;
            var map = gameKey != null ? settings.Games.GetValueOrDefault(gameKey) : inGames ? settings.InGames : settings.OutsideGames;
            return map == null ? 0 : map.Sum(entry => (Read(entry.Value.Press) != null ? 1 : 0) + (Read(entry.Value.Hold) != null ? 1 : 0));
        }

        // ------------------------------------------------------------------ settings from before the maps

        /// <summary>
        /// Settings saved before the maps existed (Settings → In game → Button shortcuts): one press choice and one hold
        /// choice per button, which applied everywhere, so each goes into both base maps. A press left at "default"
        /// (the in-game menu or the widget, the Library) is what the maps' defaults do, so nothing is written for it;
        /// neither for a value this version doesn't know. A slot the maps already set is kept. Returns the settings to
        /// save (null: all defaults); the caller drops the old entries.
        /// </summary>
        internal static DeviceButtonSettings? Migrate(IReadOnlyDictionary<string, string>? press, IReadOnlyDictionary<string, string>? holds,
            DeviceButtonSettings? existing)
        {
            var next = existing;
            foreach (var button in Buttons)
            {
                Move(press, button, DeviceSlot.Press);
                Move(holds, button, DeviceSlot.Hold);
            }
            return next;

            void Move(IReadOnlyDictionary<string, string>? saved, string button, DeviceSlot slot)
            {
                if (saved == null || !saved.TryGetValue(button, out var action) || Array.IndexOf(HoldShortcuts.Actions, action) < 0) return;
                foreach (bool inGames in new[] { true, false })
                    if (BaseOwn(next, inGames, button, slot) == null)
                        next = WithBase(next, inGames, button, slot, DeviceFunction.Of(action));
            }
        }

        // ------------------------------------------------------------------ setup and update screens

        /// <summary>
        /// The holds as first-run setup and the update screen offer them: one choice per button that applies everywhere,
        /// stepped through the Windows actions (a HoldShortcuts slot → action map; null: all default). Read from the In
        /// games map; a hold set there to something those screens can't show (one of Scarlett's actions, a key) reads
        /// as the default and is only replaced when the choice is changed on the screen.
        /// </summary>
        internal static Dictionary<string, string>? SetupHolds(DeviceButtonSettings? settings)
        {
            var holds = new Dictionary<string, string>();
            foreach (var button in Buttons)
                if (BaseOwn(settings, true, button, DeviceSlot.Hold) is { IsKey: false, Action: { } action }
                    && Array.IndexOf(HoldShortcuts.Actions, action) >= 0 && action != HoldShortcuts.Default(button))
                    holds[button] = action;
            return holds.Count == 0 ? null : holds;
        }

        /// <summary>
        /// The settings after one of those screens: every hold whose choice changed on it (before → after, as
        /// <see cref="SetupHolds"/> gives them) goes into both base maps; the others, and every game's own map, stay.
        /// </summary>
        internal static DeviceButtonSettings? WithSetupHolds(DeviceButtonSettings? settings,
            IReadOnlyDictionary<string, string>? before, IReadOnlyDictionary<string, string>? after)
        {
            var next = settings;
            foreach (var button in Buttons)
            {
                string now = HoldShortcuts.ActionFor(button, after);
                if (now == HoldShortcuts.ActionFor(button, before)) continue;
                foreach (bool inGames in new[] { true, false })
                    next = WithBase(next, inGames, button, DeviceSlot.Hold, DeviceFunction.Of(now));
            }
            return next;
        }

        // ------------------------------------------------------------------ storage

        private static DeviceFunction? SlotOf(Dictionary<string, DeviceButtonSlots>? map, string button, DeviceSlot slot) =>
            map != null && map.TryGetValue(button, out var slots) ? Read(slot == DeviceSlot.Hold ? slots.Hold : slots.Press) : null;

        private static void SetSlot(Dictionary<string, DeviceButtonSlots> map, string button, DeviceSlot slot, DeviceFunction? value)
        {
            if (slot == DeviceSlot.Secondary) return;
            if (!map.TryGetValue(button, out var slots)) map[button] = slots = new();
            var saved = value is { } v ? Write(v) : null;
            if (slot == DeviceSlot.Hold) slots.Hold = saved; else slots.Press = saved;
        }

        private static DeviceButtonFunction Write(DeviceFunction f) =>
            f.IsKey ? new DeviceButtonFunction { Key = f.Key } : new DeviceButtonFunction { Action = f.Action ?? Nothing };

        private static DeviceButtonFunction? CopyOf(DeviceButtonFunction? f) => f == null ? null : new DeviceButtonFunction { Key = f.Key, Action = f.Action };

        private static Dictionary<string, DeviceButtonSlots> CopyOf(Dictionary<string, DeviceButtonSlots>? map) =>
            (map ?? new()).ToDictionary(e => e.Key, e => new DeviceButtonSlots { Press = CopyOf(e.Value?.Press), Hold = CopyOf(e.Value?.Hold) });

        private static DeviceButtonSettings Copy(DeviceButtonSettings? s) => new()
        {
            InGames = CopyOf(s?.InGames),
            OutsideGames = CopyOf(s?.OutsideGames),
            Games = (s?.Games ?? new()).ToDictionary(e => e.Key, e => CopyOf(e.Value)),
            Secondary = (s?.Secondary ?? new()).Where(e => e.Value != null).ToDictionary(e => e.Key, e => CopyOf(e.Value)!),
        };

        /// <summary>Drop what holds nothing; null when nothing is left.</summary>
        private static DeviceButtonSettings? Trim(DeviceButtonSettings s)
        {
            Prune(s.InGames);
            Prune(s.OutsideGames);
            foreach (var key in s.Games.Keys.ToList())
            {
                Prune(s.Games[key]);
                if (s.Games[key].Count == 0) s.Games.Remove(key);
            }
            return s.InGames.Count == 0 && s.OutsideGames.Count == 0 && s.Games.Count == 0 && s.Secondary.Count == 0 ? null : s;

            static void Prune(Dictionary<string, DeviceButtonSlots> map)
            {
                foreach (var key in map.Keys.ToList())
                    if (map[key].Press == null && map[key].Hold == null) map.Remove(key);
            }
        }
    }
}
