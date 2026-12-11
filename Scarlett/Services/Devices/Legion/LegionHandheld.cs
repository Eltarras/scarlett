using Scarlett.Services.Power;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// A Lenovo Legion Go (<see cref="LegionModel"/>), supported as experimental: its extra buttons, the fan (full speed,
    /// and curve presets on the Go S), the charge limit and the APU's temperature; power limits are PowerService's
    /// (LegionPower). Lighting and the controller's own settings aren't there yet: those capabilities are null, so their
    /// rows stay hidden.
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
        public IStickLighting? Lighting => null;
        public IControllerConfig? ControllerConfig => null;
        public IDeviceButtons? DeviceButtons { get; } = new LegionDeviceButtons();
    }
}
