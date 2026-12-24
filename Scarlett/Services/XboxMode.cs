using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>Why Scarlett can't run as the Xbox mode home screen yet.</summary>
    public enum XboxModeProblem
    {
        None,
        /// <summary>Xbox mode (Windows' full screen experience) isn't available on this PC.</summary>
        NotAvailable,
        /// <summary>Only the limited PC edition is available; home apps need the full handheld edition.</summary>
        LimitedEdition,
        /// <summary>Xbox mode works, but Scarlett isn't chosen as its home app.</summary>
        NotHomeApp,
    }

    /// <summary>
    /// Windows' Xbox mode ("gaming full screen experience"): whether it's available and on,
    /// whether Scarlett is its home app, and switching in and out of it.
    /// </summary>
    public static class XboxMode
    {
        // Exported by the gaming experience API set in Windows 11 (resolved by the OS loader).
        private const string GamingApi = "api-ms-win-gaming-experience-l1-1-0.dll";

        [DllImport(GamingApi, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsGamingFullScreenExperienceSupported();

        [DllImport(GamingApi, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsGamingFullScreenExperienceActive();

        [DllImport(GamingApi, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CanSetGamingFullScreenExperience();

        [DllImport(GamingApi, ExactSpelling = true)]
        private static extern int SetGamingFullScreenExperience([MarshalAs(UnmanagedType.Bool)] bool active);

        private delegate void ChangeCallback(IntPtr context);

        [DllImport(GamingApi, ExactSpelling = true)]
        private static extern int RegisterGamingFullScreenExperienceChangeNotification(ChangeCallback callback, IntPtr context, out IntPtr handle);

        [DllImport(GamingApi, ExactSpelling = true)]
        private static extern void UnregisterGamingFullScreenExperienceChangeNotification(IntPtr handle);

        /// <summary>Handheld form factor in HKLM\...\OEM\DeviceForm. Home apps only work on this edition.</summary>
        private const int HandheldDeviceForm = 46;

        /// <summary>Apps that pop up maximized over Xbox mode and steal focus right after it starts.</summary>
        private static readonly string[] FocusStealers = { "Nahimic3", "RtkUWP", "SystemSettings" };

        private static ChangeCallback? _callback; // kept alive for as long as Windows can call it
        private static IntPtr _watchHandle;

        /// <summary>Xbox mode turned on or off. Raised on a background thread.</summary>
        public static event Action? Changed;

        public static bool IsAvailable => Ask(IsGamingFullScreenExperienceSupported, nameof(IsAvailable));

        public static bool IsOn => Ask(IsGamingFullScreenExperienceActive, nameof(IsOn));

        /// <summary>True when Windows reports a handheld device form (native handhelds, or enabled through XFSET).</summary>
        public static bool IsHandheldEdition
        {
            get
            {
                if (!IsAvailable) return false;
                try
                {
                    using var oem = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\OEM");
                    return oem?.GetValue("DeviceForm") is int form && form == HandheldDeviceForm;
                }
                catch (Exception ex)
                {
                    DebugLogger.Log($"[XboxMode] device form check failed: {ex.Message}");
                    return false;
                }
            }
        }

        /// <summary>True when Windows' "Choose home app" setting points at this package.</summary>
        public static bool IsScarlettHomeApp
        {
            get
            {
                try
                {
                    string me = Windows.ApplicationModel.Package.Current.Id.FamilyName + "!App";
                    using var config = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\GamingConfiguration");
                    return string.Equals(config?.GetValue("GamingHomeApp") as string, me, StringComparison.OrdinalIgnoreCase);
                }
                catch (Exception ex)
                {
                    DebugLogger.Log($"[XboxMode] home app check failed: {ex.Message}");
                    return false;
                }
            }
        }

        /// <summary>The first thing stopping Scarlett from being the Xbox mode home screen, if any.</summary>
        public static XboxModeProblem Problem()
        {
            if (!IsAvailable) return XboxModeProblem.NotAvailable;
            if (!IsHandheldEdition) return XboxModeProblem.LimitedEdition;
            if (!Ask(CanSetGamingFullScreenExperience, "CanEnter") || !IsScarlettHomeApp) return XboxModeProblem.NotHomeApp;
            return XboxModeProblem.None;
        }

        /// <summary>Asks Windows to enter Xbox mode. Windows confirms with the user, then relaunches the home app.</summary>
        public static bool Enter() => Switch(true) >= 0;

        /// <summary>Asks Windows to leave Xbox mode (Windows shows its "switch to desktop" prompt).</summary>
        public static bool Leave() => Leave(out _);

        /// <summary>
        /// Asks Windows to leave Xbox mode, as <see cref="Leave()"/> does. When it doesn't, <paramref name="stayed"/> tells
        /// the user's answer (they chose to stay) from a failure.
        /// </summary>
        public static bool Leave(out bool stayed)
        {
            int hr = Switch(false);
            stayed = hr == Aborted;
            return hr >= 0;
        }

        /// <summary>E_ABORT: the user answered Windows' prompt with staying where they are ("Stay on desktop").</summary>
        private const int Aborted = unchecked((int)0x80004004);

        /// <summary>Windows' answer as an HRESULT: negative when nothing was switched (<see cref="Aborted"/>, or a failure).</summary>
        private static int Switch(bool on)
        {
            try
            {
                int hr = SetGamingFullScreenExperience(on);
                DebugLogger.Log($"[XboxMode] switch {(on ? "on" : "off")}: 0x{hr:X8}");
                return hr;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[XboxMode] switch {(on ? "on" : "off")} failed: {ex.Message}");
                return unchecked((int)0x80004005); // E_FAIL
            }
        }

        public static void Watch()
        {
            if (_watchHandle != IntPtr.Zero) return;
            _callback = _ => Changed?.Invoke();
            int hr = RegisterGamingFullScreenExperienceChangeNotification(_callback, IntPtr.Zero, out _watchHandle);
            DebugLogger.Log($"[XboxMode] watching: 0x{hr:X8}");
        }

        public static void StopWatching()
        {
            if (_watchHandle == IntPtr.Zero) return;
            UnregisterGamingFullScreenExperienceChangeNotification(_watchHandle);
            _watchHandle = IntPtr.Zero;
            _callback = null;
        }

        /// <summary>
        /// Windows bug: if Game Bar isn't fully running (common after waking from sleep), entering Xbox mode
        /// "succeeds" but nothing appears. Restart Game Bar and wait for its server process first.
        /// </summary>
        public static async Task MakeSureGameBarIsRunningAsync(int timeoutMs = 5000)
        {
            if (Running("GameBar") && Running("GameBarFTServer")) return;

            DebugLogger.Log("[XboxMode] Game Bar not ready; restarting it");
            Kill("GameBar");
            Kill("GameBarFTServer");
            _ = Windows.System.Launcher.LaunchUriAsync(new Uri("ms-gamebar://"));

            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < timeoutMs)
            {
                await Task.Delay(200);
                if (Running("GameBarFTServer")) { await Task.Delay(500); return; }
            }
            DebugLogger.Log("[XboxMode] Game Bar did not come back in time");
        }

        /// <summary>Close apps known to grab the screen when Xbox mode starts (audio panels, Settings).</summary>
        public static void CloseFocusStealers()
        {
            foreach (var name in FocusStealers) Kill(name);
        }

        private static bool Running(string processName)
        {
            var found = Process.GetProcessesByName(processName);
            foreach (var p in found) p.Dispose();
            return found.Length > 0;
        }

        private static void Kill(string processName)
        {
            foreach (var p in Process.GetProcessesByName(processName))
            {
                try { p.Kill(); DebugLogger.Log($"[XboxMode] closed {processName} ({p.Id})"); }
                catch (Exception ex) { DebugLogger.Log($"[XboxMode] couldn't close {processName}: {ex.Message}"); }
                finally { p.Dispose(); }
            }
        }

        private static bool Ask(Func<bool> query, string what)
        {
            try
            {
                bool answer = query();
                DebugLogger.Log($"[XboxMode] {what} = {answer}");
                return answer;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[XboxMode] {what} failed: {ex.Message}");
                return false;
            }
        }
    }
}
