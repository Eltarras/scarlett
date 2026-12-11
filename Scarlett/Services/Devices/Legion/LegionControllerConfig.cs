using Scarlett.Models;

namespace Scarlett.Services.Devices
{
    /// <summary>
    /// What a Legion's controller takes from Scarlett (experimental): no button remapping, trigger ranges or dead zones
    /// (no open protocol for them), and vibration strength on the Go and Go 2 (none known on the Go S). Gyro aiming
    /// needs nothing here: on the Go 2 Windows lists the tablet's own gyroscope, which gyro aiming reads, so it follows
    /// the tablet rather than a detached controller.
    /// </summary>
    internal sealed class LegionControllerConfig : IControllerConfig
    {
        private readonly LegionVibrationStrength _vibration = new();

        /// <summary>The Go S, with built-in controls (the Go and Go 2 share their detachable controllers).</summary>
        private static bool GoS => Handheld.Current.Family == HandheldFamily.LegionGoS;

        public bool HardwareRemapping => false;
        public bool TriggerRanges => false;
        public bool Feel => false;
        // The bridge every device answers through until the Legion's back buttons get maps of their own.
        public bool IsBackButton(GamepadInputId id) => Handheld.IsBackButton(id);
        public bool IsBuiltInGamepad(ushort vendorId, ushort productId) => LegionButtons.IsBuiltInGamepad(vendorId, productId);
        public IVibrationStrength? Vibration => GoS ? null : _vibration;
    }
}
