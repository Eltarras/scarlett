using Scarlett.Models;

namespace Scarlett.Services
{
    /// <summary>
    /// Scarlett in a window on the desktop, beside its full screen (<see cref="WindowModeRules"/>): whether it is in one, and
    /// whether it can be. MainWindow does the switch and is the only one to set <see cref="Active"/>.
    /// </summary>
    internal static class WindowMode
    {
        private static volatile bool _active;

        /// <summary>Scarlett is in its window, not full screen. Any thread.</summary>
        internal static bool Active { get => _active; set => _active = value; }

        /// <summary>The window can be had here and now. Any thread.</summary>
        internal static bool Offered => WindowModeRules.Offered(ExperimentalFeatures.IsOn(ExperimentalFeature.Window),
            DeviceProfile.IsLivingRoom, SettingsStore.Data.OnboardingCompleted, DesktopMode.XboxModeOn);

        /// <summary>Goes to the window, from full screen's own screens; false when something in the way keeps full screen. Set by MainWindow.</summary>
        internal static System.Func<bool>? Switch { get; set; }

        /// <summary>Settings in its own window, at a place or at the top, while Scarlett is in its window. Set by MainWindow.</summary>
        internal static System.Action<Controls.SettingsView.Position?>? OpenSettings { get; set; }

        /// <summary>The window's own notice, for what full screen's page has to say while it is behind the window. Set by WindowPage while it is there.</summary>
        internal static System.Action<string, NoticeKind>? Say { get; set; }
    }
}
