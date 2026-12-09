using Scarlett.Services.Power;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// A Lenovo Legion Go (<see cref="LegionModel"/>), supported as experimental. Only its extra buttons are handled
    /// so far; power limits are PowerService's (LegionPower). Lighting, fan profiles, the charge limit, sensors and
    /// the controller's own settings aren't there yet: those capabilities are null, so their rows stay hidden.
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
        public IStickLighting? Lighting => null;
        public IControllerConfig? ControllerConfig => null;
        public IDeviceButtons? DeviceButtons { get; } = new LegionDeviceButtons();
    }
}
