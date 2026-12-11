using Scarlett.Services.Power;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// A Lenovo Legion Go (<see cref="LegionModel"/>), supported as experimental: its extra buttons, the stick lights,
    /// the controller's vibration strength, the fan (full speed, and curve presets on the Go S), the charge limit and
    /// the APU's temperature; power limits are PowerService's (LegionPower). Switching the controller off around sleep
    /// and the power button for Enhanced sleep aren't there yet: those capabilities are null, so their rows stay hidden.
    /// </summary>
    internal sealed class LegionHandheld : IHandheld
    {
        private readonly LegionModel _model;

        internal LegionHandheld(LegionModel model)
        {
            _model = model;
            Thermal = new LegionThermal(model);
            Sensors = new LegionSensors(model);
        }

        public string Name => _model.Name;
        public HandheldFamily Family => Handheld.FamilyFor(null, _model);
        public bool Experimental => true;
        public string? OemSoftware => "Legion Space";
        public IThermalControl? Thermal { get; }
        public IChargeLimit? ChargeLimit { get; } = new LegionChargeLimit();
        public ISensorReadings? Sensors { get; }
        public IControllerPower? ControllerPower => null;
        public IPowerButton? PowerButton => null;
        public IStickLighting? Lighting { get; } = new LegionStickLighting();
        public IControllerConfig? ControllerConfig { get; } = new LegionControllerConfig();
        public IDeviceButtons? DeviceButtons { get; } = new LegionDeviceButtons();
    }
}
