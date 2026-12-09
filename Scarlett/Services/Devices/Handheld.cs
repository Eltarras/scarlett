using Scarlett.Models;
using Scarlett.Services.Power;
using System;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// The handheld Scarlett runs on, from the one place that detects it: <see cref="AllyModel"/> and
    /// <see cref="LegionModel"/>, with no detection of its own. Built the first time it is asked, from models that are
    /// themselves detected on first use, so a development preview set at startup (DevPreview) counts as before. Never
    /// null: a PC that isn't a handheld Scarlett knows is a generic one, with no capabilities.
    /// </summary>
    internal static partial class Handheld
    {
        private static readonly Lazy<IHandheld> Detected = new(() => For(AllyModel.Current ?? AllyModel.Unrecognized, LegionModel.Current));

        /// <summary>This device.</summary>
        internal static IHandheld Current => Detected.Value;

        /// <summary>The handheld these models make (<see cref="FamilyFor"/>): an Ally Scarlett doesn't know yet is an Ally too.</summary>
        internal static IHandheld For(AllyModel? ally, LegionModel? legion) => FamilyFor(ally, legion) switch
        {
            HandheldFamily.Ally => new AllyHandheld(ally!),
            HandheldFamily.LegionGo or HandheldFamily.LegionGoS => new LegionHandheld(legion!),
            _ => GenericHandheld.Instance,
        };

        /// <summary>
        /// One of the controller's back buttons, on any device: desktop controls and the controller maps ask on a
        /// generic PC too. These are the Ally's ids, which every device uses for now; the Legion Go's back buttons
        /// come with its own controller support.
        /// </summary>
        // Bridge until the Legion Go's controller support (PR "legion-buttons"): then each family answers through its own
        // IControllerConfig.IsBackButton, and this goes.
        internal static bool IsBackButton(GamepadInputId id) => AllyController.IsBackButton(id);

        /// <summary>
        /// A gamepad with these USB ids is the built-in controller of any handheld Scarlett knows, whichever device
        /// this is: an Ally's or a Legion Go's own controls are never an external controller.
        /// </summary>
        internal static bool IsBuiltInGamepad(ushort vendorId, ushort productId) =>
            AllyController.IsBuiltInGamepad(vendorId, productId) || LegionButtons.IsBuiltInGamepad(vendorId, productId);

        /// <summary>
        /// The charge limits the Settings row and the in-game menu offer. Those rows show wherever power control is, a
        /// Legion Go included, where setting one fails for now: a device without a <see cref="IHandheld.ChargeLimit"/>
        /// offers the Ally's, as before, until the rows ask for the capability.
        /// </summary>
        // Bridge until the Legion Go's firmware support (PR "legion-firmware"): its IChargeLimit replaces the fallback, the
        // rows ask for the capability, and this goes.
        internal static int[] ChargeLimitChoices => Current.ChargeLimit?.Choices ?? AllyChargeLimit.Percentages;
    }

    /// <summary>
    /// A PC that isn't a handheld Scarlett knows: nothing device-specific is offered, except the ASUS sensor reads the
    /// Command Center widget has always tried on any PC (<see cref="AsusAcpiSensors"/>).
    /// </summary>
    internal sealed class GenericHandheld : IHandheld
    {
        internal static readonly GenericHandheld Instance = new();

        private GenericHandheld() { }

        public string Name => "Windows PC";
        public HandheldFamily Family => HandheldFamily.Generic;
        public bool Experimental => false;
        public string? OemSoftware => null;
        public IThermalControl? Thermal => null;
        public IChargeLimit? ChargeLimit => null;
        public ISensorReadings? Sensors => AsusAcpiSensors.Instance;
        public IControllerPower? ControllerPower => null;
        public IPowerButton? PowerButton => null;
        public IStickLighting? Lighting => null;
        public IControllerConfig? ControllerConfig => null;
        public IDeviceButtons? DeviceButtons => null;
    }
}
