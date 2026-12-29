using Scarlett.Models;
using Scarlett.Services.Devices;
using Scarlett.Services.Power;
using System;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    // The ROG Xbox Ally X20's back buttons, by an option that is off until the player turns it on (Devices.AllyRemapping).
    // Everything else of the mapping stays as it is on an X20 without it: the front buttons are themselves with their keys
    // typed beside them, and there are no secondary functions, trigger ranges, dead zones or vibration strength.
    internal sealed partial class GameControllerMapping
    {
        private static bool IsX20 => AllyModel.Current?.BoardPrefix == AllyModel.XboxAllyX20Board;

        /// <summary>The option for M1 and M2 is there (an X20 on the Experimental channel).</summary>
        internal static bool X20BackButtonsOffered => AllyRemapping.X20Offered(AllyModel.Current?.BoardPrefix, ExperimentalFeatures.Channel);

        /// <summary>Scarlett writes M1 and M2 on this X20, and nothing else.</summary>
        internal static bool X20BackButtonsOn =>
            AllyRemapping.X20On(AllyModel.Current?.BoardPrefix, ExperimentalFeatures.Channel, SettingsStore.Data.X20BackButtons);

        /// <summary>The back buttons can be mapped here: every Ally with <see cref="HardwareRemappingAvailable"/>, and an X20 with the option on.</summary>
        internal static bool BackButtonsMappable => HardwareRemappingAvailable || X20BackButtonsOn;

        /// <summary>What this button sends is Scarlett's to write: on an X20 the back buttons at most.</summary>
        internal static bool Remaps(GamepadInputId id) =>
            AllyRemapping.Remaps(AllyModel.Current?.BoardPrefix, ExperimentalFeatures.Channel, SettingsStore.Data.X20BackButtons, id);

        /// <summary>Scarlett's M1 and M2 are still on the controller although the option is off.</summary>
        internal static bool X20BackButtonsOwed => IsX20 && !X20BackButtonsOn && SettingsStore.Data.X20BackButtonsWritten;

        /// <summary>The two-minute upkeep has something to do on this X20.</summary>
        private static bool X20BackButtonsUpkeep => X20BackButtonsOn || X20BackButtonsOwed;

        /// <summary>The player turned the option on or off. The save has the mapping look again: it writes M1 and M2, or gives them back. UI thread.</summary>
        internal static void SetX20BackButtons(bool on)
        {
            if (SettingsStore.Data.X20BackButtons == on) return;
            SettingsStore.Data.X20BackButtons = on;
            DebugLogger.Log($"[Ally] X20 back buttons: turned {(on ? "on" : "off")} in Settings");
            AllyController.TryX20BackButtonsAgain();
            if (_instance is { } m) m._x20GiveBacks = 0;
            SettingsStore.Save();
        }

        /// <summary>The pair as it should be on the controller, and in words for the log. Null: not Scarlett's. Swapped whole.</summary>
        private sealed record X20Mapping(AllyChipWrites.PairMapping Pair, string Text);
        private volatile X20Mapping? _x20Wanted;

        /// <summary>How often giving the buttons back is tried in one run, two minutes or a saved setting apart.</summary>
        private const int MostX20GiveBacks = 5;
        private int _x20GiveBacks;
        private volatile bool _x20GivingBack;

        private static X20Mapping X20MappingOf(AllyController.Output left, AllyController.Output right) =>
            new(AllyChipReports.BackButtons((left.Pad, left.Key), (right.Pad, right.Key)), $"M2 {PaddleText(left)}, M1 {PaddleText(right)}");

        /// <summary>
        /// <see cref="ApplyChip"/> on an X20: M1 and M2 as the map in front has them (outside games the Global map's, with
        /// desktop controls on the Desktop map's), or, once the option is off, the controller's own.
        /// </summary>
        private void ApplyX20BackButtons(Game? game, bool inGame, bool force)
        {
            _chipDesktop = false;
            if (!X20BackButtonsOn)
            {
                _x20Wanted = null;
                GiveBackX20BackButtons();
                return;
            }
            if (PowerService.ThirdPartyHasButtons)
            {
                LogOnce(ref _paddleLog, "[Keys] another app is in control of the controller: M1 and M2 aren't written while it runs");
                _x20Wanted = null;
                return;
            }
            bool desktop = _chipDesktop = _desktop && !inGame;
            var map = inGame ? game : null;
            AllyController.Output Of(GamepadInputId id) => desktop ? DesktopPaddle(id) : new(OutputOf(map, id), ChipKey(map, id));
            var wanted = X20MappingOf(Of(GamepadInputId.BackLeft), Of(GamepadInputId.BackRight));
            LogOnce(ref _paddleLog, $"[Keys] X20 back buttons wanted: {wanted.Text}");
            _x20Wanted = wanted;
            _ = Task.Run(() => WriteX20BackButtons(force));
        }

        private void WriteX20BackButtons(bool force)
        {
            try { AllyController.WriteX20BackButtons(() => _x20Wanted is { } now ? (now.Pair, now.Text) : null, force); }
            catch (Exception ex) { DebugLogger.Log("[Ally] X20 back buttons: writing them failed: " + ex.Message); }
        }

        /// <summary>The option is off (or the channel Stable) with Scarlett's mapping still on the controller: its own goes back, once it takes it.</summary>
        private void GiveBackX20BackButtons()
        {
            // Another app has the buttons now, and wrote its own: given back once it is gone.
            if (!X20BackButtonsOwed || PowerService.ThirdPartyHasButtons || _x20GivingBack || _x20GiveBacks >= MostX20GiveBacks) return;
            _x20GiveBacks++;
            _x20GivingBack = true;
            _ = Task.Run(() =>
            {
                try { AllyController.GiveBackX20BackButtons(() => !X20BackButtonsOn, tries: 4); }
                catch (Exception ex) { DebugLogger.Log("[Ally] X20 back buttons: giving them back failed: " + ex.Message); }
                finally { _x20GivingBack = false; }
            });
        }

        /// <summary>
        /// The controller's mode was set, or an app that writes the buttons was switched: M1 and M2 again. Only them: no
        /// mode and no lights. Does nothing without the option. UI thread.
        /// </summary>
        internal static void RewriteX20BackButtons()
        {
            if (X20BackButtonsOn && _instance is { } m) m.ApplyChip(m._chipGame, m._chipInGame, force: true);
        }

        /// <summary>Armoury Crate already runs with the buttons and may have written its own: there is nothing left to give back.</summary>
        private static void X20BackButtonsAreMakers()
        {
            if (IsX20) NoteX20BackButtonsWritten(false);
        }

        /// <summary>Scarlett closes: M1 and M2 keep the Global map's setting, but no stand-in key.</summary>
        private void RestoreX20BackButtonsForExit()
        {
            if (_x20Wanted == null || SafeStart.Active || !X20BackButtonsOn || PowerService.AppHasMapping
                || AllyController.X20BackButtons != X20BackButtonState.Taken) return;
            // Writes still under way take this one too.
            _x20Wanted = X20MappingOf(WithoutScarlett(GamepadInputId.BackLeft), WithoutScarlett(GamepadInputId.BackRight));
            WriteX20BackButtons(force: false);
        }

        private void StartX20BackButtons()
        {
            if (!IsX20) return;
            var data = SettingsStore.Data;
            DebugLogger.Log("[Ally] X20 back buttons: " + (X20BackButtonsOn ? "on, so Scarlett writes M1 and M2 and no other button"
                : (!X20BackButtonsOffered ? data.X20BackButtons ? "on, but not on the Stable channel" : "not offered on the Stable channel" : "off")
                    + (X20BackButtonsOwed ? ". The controller still has Scarlett's: they are given back" : ": nothing is written to the controller's mapping")));
            AllyController.X20BackButtonsWritten += OnX20BackButtonsWritten;
            AllyController.X20BackButtonsChanged += OnX20BackButtonsChanged;
        }

        private void StopX20BackButtons()
        {
            AllyController.X20BackButtonsWritten -= OnX20BackButtonsWritten;
            AllyController.X20BackButtonsChanged -= OnX20BackButtonsChanged;
        }

        private void OnX20BackButtonsWritten(bool on) => _dispatcher.TryEnqueue(() => NoteX20BackButtonsWritten(on));
        private void OnX20BackButtonsChanged() => _dispatcher.TryEnqueue(ControllerMap.ShowAgain);

        /// <summary>Kept over a restart, so a mapping left on the controller is given back also by a later run. UI thread.</summary>
        private static void NoteX20BackButtonsWritten(bool on)
        {
            if (SettingsStore.Data.X20BackButtonsWritten == on) return;
            SettingsStore.Data.X20BackButtonsWritten = on;
            SettingsStore.Save();
        }
    }
}
