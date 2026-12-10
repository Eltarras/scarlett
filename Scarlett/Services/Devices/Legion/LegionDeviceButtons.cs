namespace Scarlett.Services.Devices
{
    /// <summary>
    /// Legion L and Legion R (LegionButtons). Legion Space opens itself on them while it runs, so they are Scarlett's
    /// only once it controls the device; Legion R opens Scarlett's menu over a game.
    /// </summary>
    internal sealed class LegionDeviceButtons : IDeviceButtons
    {
        public DeviceButtonFamily? Family =>
            DeviceButtons.FamilyFor(ally: false, hasXboxButton: false, legion: true, livingRoom: false);
        public bool OemOwnsButtonsWhileOemInControl => true;
        public string MenuButtonName => "Legion R";
        public ISystemButton? SystemButton => null;
    }
}
