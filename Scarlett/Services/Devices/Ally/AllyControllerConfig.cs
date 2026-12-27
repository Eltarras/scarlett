using Scarlett.Models;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// The Ally's controller chip: what <see cref="GameControllerMapping"/> writes to it on this model, once the chip
    /// was found and answered (<see cref="AllyController.Present"/>). The model is checked first, so the chip is only
    /// asked on a model that may take it.
    /// </summary>
    internal sealed class AllyControllerConfig : IControllerConfig
    {
        public bool HardwareRemapping => GameControllerMapping.HardwareRemappingAvailable;
        public bool TriggerRanges => GameControllerMapping.TriggerRangesAvailable && AllyController.Present;
        public bool TriggerRangesConfirmed => AllyController.TriggersConfirmed;
        public bool Feel => GameControllerMapping.ControllerFeelAvailable && AllyController.Present;
        public bool IsBackButton(GamepadInputId id) => AllyController.IsBackButton(id);
        public bool IsBuiltInGamepad(ushort vendorId, ushort productId) => AllyController.IsBuiltInGamepad(vendorId, productId);
        /// <summary>The Ally's vibration strength is part of <see cref="Feel"/>, with the dead zones.</summary>
        public IVibrationStrength? Vibration => null;
        public ITouchpadSwitch? Touchpad => null;
        public IBackButtonRemap? BackButtons => null;
    }
}
