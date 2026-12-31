using Microsoft.UI.Xaml;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Gaming.Input;

namespace Scarlett.Surfaces
{
    // On the Adjust page under the picture, after the touchpad: a Switch Pro Controller's page while one is connected
    // (SwitchPro), and the built-in controls off while another controller is connected (ExternalControllerSwitch), where the
    // device has built-in controls Scarlett can switch. One setting each for the device, the same in every map; the Command
    // Center tile changes the built-in controls for one connection only.
    internal sealed partial class ControllerPages
    {
        /// <summary>The Adjust page's Other controllers section (setting.changed for the switch to follow); nothing without a row.</summary>
        private IEnumerable<PadRow> OtherControllerRows()
        {
            bool switchPro = SwitchProConnected();
            if (!switchPro && !ExternalControllerSwitch.Available) yield break;
            var d = SettingsStore.Data;
            yield return PadRow.Section(L10n.Get("OtherControllers"));
            if (switchPro)
                yield return new PadRow
                {
                    Label = L10n.Get("SwitchProController"), OpensPage = true,
                    PreviewDetail = L10n.Get("SwitchProControllerDescription"),
                    Invoke = OpenSwitchProPage,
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

        /// <summary>
        /// A Switch Pro Controller's own page. What is chosen stays saved while it is away. The page stays open if it goes:
        /// a Bluetooth blip would take it from under the player.
        /// </summary>
        private void OpenSwitchProPage()
        {
            var d = SettingsStore.Data;
            string title = L10n.Get("SwitchProController");
            var panel = NewMappingPage(title);
            panel.List.SetRows(new[]
            {
                new PadRow
                {
                    Label = L10n.Get("SwitchProButtonLayout"),
                    PreviewDetail = L10n.Get("SwitchProButtonLayoutDescription"),
                    Note = () => L10n.Get("SwitchProButtonLayoutNote"),
                    Options = new[] { L10n.Get("SwitchProLayoutLetters"), L10n.Get("SwitchProLayoutXbox") },
                    Selected = () => d.SwitchProXboxLayout ? 1 : 0,
                    Choose = index =>
                    {
                        d.SwitchProXboxLayout = index == 1;
                        SettingsRowsBase.Saved(nameof(ScarlettSettingsData.SwitchProXboxLayout));
                    },
                },
                new PadRow
                {
                    Label = L10n.Get("SwitchProHomeButton"),
                    PreviewDetail = L10n.Get("SwitchProHomeButtonDescription"),
                    Note = () => L10n.Get("SwitchProHomeButtonNote"),
                    Options = new[] { L10n.Get("Off"), L10n.Get("DeviceActionMenu") },
                    Selected = () => d.SwitchProHomeMenu ? 1 : 0,
                    Choose = index =>
                    {
                        d.SwitchProHomeMenu = index == 1;
                        SettingsRowsBase.Saved(nameof(ScarlettSettingsData.SwitchProHomeMenu));
                    },
                },
            }, 0);
            PushMappingPage(panel, title, null);
        }

        /// <summary>Whether Windows lists a Switch Pro Controller. One that shows itself as an Xbox pad over USB isn't one here.</summary>
        private static bool SwitchProConnected()
        {
            try { return RawGameController.RawGameControllers.Any(pad => SwitchPro.IsId(pad.HardwareVendorId, pad.HardwareProductId)); }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Controller] looking for a Switch Pro Controller failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>Build a page again as a controller comes or goes, while it is on screen.</summary>
        private static void RebuildOnControllers(FrameworkElement element, Action build)
        {
            void Changed(object? sender, RawGameController pad) => element.DispatcherQueue.TryEnqueue(() => { if (element.IsLoaded) build(); });
            element.Loaded += (_, _) =>
            {
                RawGameController.RawGameControllerAdded -= Changed;
                RawGameController.RawGameControllerRemoved -= Changed;
                RawGameController.RawGameControllerAdded += Changed;
                RawGameController.RawGameControllerRemoved += Changed;
            };
            element.Unloaded += (_, _) =>
            {
                RawGameController.RawGameControllerAdded -= Changed;
                RawGameController.RawGameControllerRemoved -= Changed;
            };
        }
    }
}
