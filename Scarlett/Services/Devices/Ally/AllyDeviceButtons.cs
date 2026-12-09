using Scarlett.Services.Power;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// A known Ally's two front buttons, named as the model names them (its Xbox button tells which names). A newer
    /// Ally Scarlett doesn't know yet has none of these: which buttons it has isn't known.
    /// </summary>
    internal sealed class AllyDeviceButtons : IDeviceButtons
    {
        private readonly AllyModel _model;

        internal AllyDeviceButtons(AllyModel model) => _model = model;

        public DeviceButtonFamily? Family =>
            DeviceButtons.FamilyFor(ally: true, hasXboxButton: _model.HasXboxButton, legion: false, livingRoom: false);
        public bool OemOwnsButtonsWhileOemInControl => false;
        public string MenuButtonName => "Command Center";
    }
}
