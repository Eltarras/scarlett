using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using System.Collections.Generic;

namespace Scarlett.Surfaces
{
    // On the Adjust page under the picture, after the touchpad: a Switch Pro Controller's button layout and Home
    // button (SwitchPro), and the built-in controls off while another controller is connected (ExternalControllerSwitch), where the device has built-in
    // controls Scarlett can switch. One setting each for the device, the same in every map; the Command Center tile changes
    // the built-in controls for one connection only.
    internal sealed partial class ControllerPages
    {
        /// <summary>The Adjust page's Other controllers section: On / Off rows (setting.changed for the switch to follow).</summary>
        private static IEnumerable<PadRow> OtherControllerRows()
        {
            var d = SettingsStore.Data;
            yield return PadRow.Section(L10n.Get("OtherControllers"));
            yield return new PadRow
            {
                Label = L10n.Get("SwitchProXboxLayout"),
                PreviewDetail = L10n.Get("SwitchProXboxLayoutDescription"),
                IsOn = () => d.SwitchProXboxLayout,
                Note = () => L10n.Get("SwitchProXboxLayoutNote"),
                Adjust = _ =>
                {
                    d.SwitchProXboxLayout = !d.SwitchProXboxLayout;
                    SettingsRowsBase.Saved(nameof(ScarlettSettingsData.SwitchProXboxLayout));
                },
            };
            yield return new PadRow
            {
                Label = L10n.Get("SwitchProHomeMenu"),
                PreviewDetail = L10n.Get("SwitchProHomeMenuDescription"),
                IsOn = () => d.SwitchProHomeMenu,
                Note = () => L10n.Get("SwitchProHomeMenuNote"),
                Adjust = _ =>
                {
                    d.SwitchProHomeMenu = !d.SwitchProHomeMenu;
                    SettingsRowsBase.Saved(nameof(ScarlettSettingsData.SwitchProHomeMenu));
                },
            };
            if (!ExternalControllerSwitch.Available) yield break;
            yield return new PadRow
            {
                Label = L10n.Get("BuiltInControlsOffForOtherController"),
                PreviewDetail = L10n.Get("BuiltInControlsOffForOtherControllerDescription"),
                IsOn = () => d.BuiltInControlsOffForOtherController,
                Note = () => L10n.Get("BuiltInControlsOffForOtherControllerNote"),
                Adjust = _ =>
                {
                    d.BuiltInControlsOffForOtherController = !d.BuiltInControlsOffForOtherController;
                    SettingsRowsBase.Saved(nameof(ScarlettSettingsData.BuiltInControlsOffForOtherController));
                },
            };
        }
    }
}
