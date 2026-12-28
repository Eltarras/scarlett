using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Devices;
using Scarlett.Services.MouseControls;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Scarlett.Surfaces
{
    // The controller's touchpad switch (ITouchpadSwitch), where the device has one: on the Adjust page under the picture,
    // after vibration, and on the in-game menu's Controller card (GameMenuSurface). One setting for the device, the same
    // in every map.
    internal sealed partial class ControllerPages
    {
        /// <summary>The touchpad switch, or null where the controller has none Scarlett can set (the row is hidden then).</summary>
        internal static ITouchpadSwitch? Touchpad => Handheld.Current.ControllerConfig?.Touchpad;

        /// <summary>"On" / "Off", as the row shows it.</summary>
        internal static string TouchpadValue(ITouchpadSwitch touchpad) => L10n.Get(touchpad.On ? "On" : "Off");

        /// <summary>What the switch does, with its note (experimental on this device): the in-game menu's line under the row.</summary>
        internal static string TouchpadDetail(ITouchpadSwitch touchpad) =>
            L10n.Get("TouchpadDescription") + (touchpad.NoteKey is { } note ? " " + L10n.Get(note) : "");

        /// <summary>Why the switch can't be used now, as text, or null.</summary>
        internal static string? TouchpadBlocked(ITouchpadSwitch touchpad) =>
            touchpad.UnavailableReasonKey is { } reason ? L10n.Get(reason) : null;

        /// <summary>The user switched it: the other way from what the row shows, when it can be switched now.</summary>
        internal static void ToggleTouchpad(ITouchpadSwitch touchpad)
        {
            if (!touchpad.Available) return;
            touchpad.Set(!touchpad.On);
        }

        /// <summary>
        /// A game's Controls page, Touchpad section, while Enhanced trackpad is on: whether it works in this game (on at first), which one
        /// with Mouse controls doesn't ask, as it does there already; and Trackball where it works.
        /// </summary>
        private static IEnumerable<PadRow> GameTouchpadRows(Game game)
        {
            if (!TrackpadStart.Offered || !SettingsStore.Data.EnhancedTrackpad) yield break;
            bool mouse = GameControlsService.InUse(game) == GameControls.Mouse;
            // Anti-cheat, or a game that can't be checked for it: nothing is sent there whatever is chosen.
            string? Blocked() => GameControlsService.Known(game.Key)?.Allowed switch
            {
                MouseControlsAllowed.AntiCheat => GameControlsService.OffReason(game),
                MouseControlsAllowed.Unchecked => L10n.Get("EnhancedTrackpadGameUnchecked"),
                _ => null,
            };
            yield return PadRow.Section(L10n.Get("Touchpad"));
            if (!mouse) yield return new PadRow
            {
                Label = L10n.Get("EnhancedTrackpad"),
                Detail = L10n.Get("EnhancedTrackpadGameDetail"),
                IsOn = () => Blocked() == null && GameTrackpads.Enhanced(game.Key),
                Blocked = Blocked,
                Adjust = _ => { if (Blocked() == null) GameTrackpads.Change(game.Key, own => own.Enhanced = own.Enhanced == false); },
            };
            if (mouse || (Blocked() == null && GameTrackpads.Enhanced(game.Key))) yield return GameTrackballRow(game, indent: !mouse, Blocked);
        }

        /// <summary>
        /// The Adjust page's Touchpad section: On / Off, and on a Legion Go 2 (Experimental channel) Enhanced trackpad, off
        /// until the player turns it on, with Trackball, Trackpad speed and Pointer acceleration while it is, and Palm rejection.
        /// </summary>
        private static IEnumerable<PadRow> TouchpadRows()
        {
            if (Touchpad is not { } touchpad) yield break;
            yield return PadRow.Section(L10n.Get("Touchpad"));
            yield return new PadRow
            {
                Label = L10n.Get("Touchpad"),
                PreviewDetail = L10n.Get("TouchpadDescription"),
                IsOn = () => touchpad.On,
                Blocked = () => TouchpadBlocked(touchpad),
                Note = () => touchpad.NoteKey is { } note ? L10n.Get(note) : null,
                Adjust = _ => ToggleTouchpad(touchpad),
            };
            var d = SettingsStore.Data;
            if (TrackpadStart.Offered) yield return new PadRow
            {
                Label = L10n.Get("EnhancedTrackpad"),
                PreviewDetail = L10n.Get("EnhancedTrackpadDescription"),
                IsOn = () => d.EnhancedTrackpad,
                Note = TrackpadStart.NearNote,
                Adjust = _ => { d.EnhancedTrackpad = !d.EnhancedTrackpad; SettingsStore.Save(); },
            };
            // They come and go with it. Not on a Windows whose touchpad settings can't be changed (before 11 24H2).
            if (TrackpadStart.Offered && d.EnhancedTrackpad && WindowsTouchpad.Available)
            {
                yield return new PadRow
                {
                    Label = L10n.Get("TrackpadSpeed"), Indent = true, Stepper = true,
                    PreviewDetail = L10n.Get("TrackpadSpeedDescription"),
                    Value = () => WindowsTouchpadRules.Speed(d.TrackpadSpeed) is { } speed
                        ? speed.ToString(CultureInfo.CurrentCulture) : L10n.Get("TrackpadSpeedAsInWindows"),
                    Fraction = () => (WindowsTouchpadRules.Speed(d.TrackpadSpeed) ?? 0) / (double)WindowsTouchpadRules.Fastest,
                    Adjust = step =>
                    {
                        int? next = WindowsTouchpadRules.Step(d.TrackpadSpeed, step);
                        if (next == d.TrackpadSpeed) return;
                        d.TrackpadSpeed = next;
                        SettingsStore.Save();
                    },
                };
                yield return new PadRow
                {
                    Label = L10n.Get("TrackpadAcceleration"), Indent = true,
                    PreviewDetail = L10n.Get("TrackpadAccelerationDescription"),
                    IsOn = () => d.TrackpadAcceleration,
                    Adjust = _ => { d.TrackpadAcceleration = !d.TrackpadAcceleration; SettingsStore.Save(); },
                };
            }
            if (TrackpadStart.Offered && d.EnhancedTrackpad) yield return TrackballRow(L10n.Get("TrackpadTrackballDescription"),
                () => d.TrackpadTrackball, value => { d.TrackpadTrackball = value; SettingsStore.Save(); });
            if (TrackpadStart.PalmOffered) yield return new PadRow
            {
                Label = L10n.Get("TrackpadPalmRejection"),
                PreviewDetail = L10n.Get("TrackpadPalmRejectionDescription"),
                IsOn = () => d.TrackpadPalmRejection,
                Adjust = _ => { d.TrackpadPalmRejection = !d.TrackpadPalmRejection; SettingsStore.Save(); },
            };
        }

        /// <summary>Trackball in one game, on its Controls page. Off at first, whatever is chosen for Scarlett and Windows.</summary>
        private static PadRow GameTrackballRow(Game game, bool indent, Func<string?> blocked) => TrackballRow(L10n.Get("GameTrackballDescription"),
            () => GameTrackpads.Of(game.Key).Trackball, value => GameTrackpads.Change(game.Key, own => own.Trackball = value), indent, blocked);

        private static PadRow TrackballRow(string description, Func<string> get, Action<string> set, bool indent = true, Func<string?>? blocked = null) => new()
        {
            Label = L10n.Get("TrackpadTrackball"), Indent = indent, Blocked = blocked,
            PreviewDetail = description,
            Options = new[] { "Off", "TrackballShort", "TrackballMedium", "TrackballLong" }.Select(key => L10n.Get(key)).ToList(),
            Selected = () => (int)TrackpadGlideRules.LengthOf(get()),
            Choose = index => set(TrackpadGlideRules.Saved[index]),
        };
    }
}
