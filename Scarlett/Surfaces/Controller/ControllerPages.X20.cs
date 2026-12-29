using Microsoft.UI.Xaml;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;

namespace Scarlett.Surfaces
{
    // The ROG Xbox Ally X20's option to set M1 and M2 in Scarlett (GameControllerMapping.X20.cs; Experimental channel, off
    // until turned on): on M1's and M2's own pages, where the player looks for it, and on the page under the picture. It
    // asks before it turns on, since what Armoury Crate has on the two buttons stops working then.
    internal sealed partial class ControllerPages
    {
        /// <summary>Turned off in this run, after the controller had taken Scarlett's: what to do when the buttons aren't back as set in Armoury Crate stays under the switch.</summary>
        private static bool _x20TurnedOff;

        private IEnumerable<PadRow> X20BackButtonRows(Func<UIElement>? preview = null)
        {
            if (!GameControllerMapping.X20BackButtonsOffered) yield break;
            yield return PadRow.Section(L10n.Get("BackButtons"));
            yield return new PadRow
            {
                Label = L10n.Get("X20BackButtonsOption"),
                Detail = L10n.Get("X20BackButtonsDescription"),
                IsOn = () => SettingsStore.Data.X20BackButtons,
                Note = X20BackButtonsNote,
                Preview = preview ?? (() => ControllerMapArt.Picture(new[] { GamepadInputId.BackLeft, GamepadInputId.BackRight })),
                Adjust = _ =>
                {
                    if (SettingsStore.Data.X20BackButtons)
                    {
                        _x20TurnedOff = SettingsStore.Data.X20BackButtonsWritten;
                        GameControllerMapping.SetX20BackButtons(false);
                        return;
                    }
                    ConfirmMapping(L10n.Get("X20BackButtonsQuestion"), L10n.Get("TurnOn"), () => GameControllerMapping.SetX20BackButtons(true),
                        L10n.Format("X20BackButtonsWarning", ControllerMap.X20BackButtonStartsAs(GamepadInputId.BackRight),
                            ControllerMap.X20BackButtonStartsAs(GamepadInputId.BackLeft)));
                },
            };
        }

        /// <summary>Under the switch: who has the buttons if not Scarlett, what went wrong, or what to do after turning it off.</summary>
        private static string? X20BackButtonsNote()
        {
            if (!SettingsStore.Data.X20BackButtons)
                return GameControllerMapping.X20BackButtonsOwed ? L10n.Get("X20BackButtonsNotGivenBack")
                    : _x20TurnedOff ? L10n.Get("ArmouryCrateButtonsNotBack") : null;
            if (PowerService.ThirdPartyHasButtons) return L10n.Format("ButtonsHeldByApp0", ButtonOwnerName());
            if (ControllerMap.LeftToMaker) return L10n.Get("ButtonsSetInArmouryCrate");
            return X20Trouble();
        }

        /// <summary>Why M1 and M2 aren't doing what the map says, in words; null when nothing is known to be wrong.</summary>
        private static string? X20Trouble() => ControllerMap.X20BackButtonsTroubleKey is { } trouble ? L10n.Get(trouble) : null;
    }
}
