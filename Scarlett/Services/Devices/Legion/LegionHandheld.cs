using Scarlett.Services.Power;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// A Lenovo Legion Go (<see cref="LegionModel"/>), supported as experimental: its extra buttons, the stick lights
    /// and the controller's vibration strength; power limits are PowerService's (LegionPower). Fan profiles, the charge
    /// limit and sensors aren't there yet: those capabilities are null, so their rows stay hidden.
    /// </summary>
    internal sealed class LegionHandheld : IHandheld
    {
        private readonly LegionModel _model;

        internal LegionHandheld(LegionModel model) => _model = model;

        public string Name => _model.Name;
        public HandheldFamily Family => Handheld.FamilyFor(null, _model);
        public bool Experimental => true;
        public string? OemSoftware => "Legion Space";
        public IThermalControl? Thermal => null;
        public IChargeLimit? ChargeLimit => null;
        public ISensorReadings? Sensors => null;
        public IControllerPower? ControllerPower => null;
        public IPowerButton? PowerButton => null;
        public IStickLighting? Lighting { get; } = new LegionStickLighting();
        public IControllerConfig? ControllerConfig { get; } = new LegionControllerConfig();
        public IDeviceButtons? DeviceButtons { get; } = new LegionDeviceButtons();
    }
}
