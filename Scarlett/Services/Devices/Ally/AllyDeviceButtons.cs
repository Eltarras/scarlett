using Scarlett.Services.Power;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// A known Ally's two front buttons, named as the model names them (its Xbox button tells which names). A newer
    /// Ally Scarlett doesn't know yet has none of these: which buttons it has isn't known. The Xbox Allys' Xbox button is
    /// their system button, free for Scarlett while HidHide keeps the gamepad from Windows' shell.
    /// </summary>
    internal sealed class AllyDeviceButtons : IDeviceButtons
    {
        private readonly AllyModel _model;

        internal AllyDeviceButtons(AllyModel model)
        {
            _model = model;
            // The set-up is offered on the Experimental channel only (ExperimentalFeature.XboxButtonSetup), and in a
            // developer's preview of its screens (Debug builds).
            if (model.HasXboxButton) SystemButton = new HidHideSystemButton("DeviceButtonXbox", AllyGamepad.InstancePaths, AllyGamepad.ParentPaths,
                () => HidHideSetupRules.SetupOffered(ExperimentalFeatures.Channel) || DevPreview.HidHide != null);
        }

        public DeviceButtonFamily? Family =>
            DeviceButtons.FamilyFor(ally: true, hasXboxButton: _model.HasXboxButton, legion: false, livingRoom: false);
        public bool OemOwnsButtonsWhileOemInControl => false;
        public string MenuButtonName => "Command Center";
        public ISystemButton? SystemButton { get; }
    }
}
