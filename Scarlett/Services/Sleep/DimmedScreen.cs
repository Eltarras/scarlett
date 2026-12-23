using System;
using System.IO;

namespace Scarlett.Services.Sleep
{
    /// <summary>
    /// <see cref="ScreenPower"/>'s work, with the display and the state file passed in so it can be tested: brightness 0
    /// under the black sleep screen, the player's own brightness on disk first, so any later run can put it back.
    /// </summary>
    internal sealed class DimmedScreen
    {
        private readonly Func<string> _file;
        private readonly Func<int?> _brightness;
        private readonly Action<int> _set;

        /// <param name="brightness">The display's brightness in percent, or null when it doesn't say.</param>
        public DimmedScreen(Func<string> file, Func<int?> brightness, Action<int> set)
        {
            _file = file;
            _brightness = brightness;
            _set = set;
        }

        public bool IsOff => File.Exists(_file());

        public void TurnOff()
        {
            if (IsOff) return; // already off: keep the original brightness
            if (_brightness() is not int brightness) { DebugLogger.Log("[Sleep] brightness unknown; screen left on"); return; }
            try { File.WriteAllText(_file(), brightness.ToString()); }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] brightness not saved, screen left on: {ex.Message}"); return; }
            _set(0);
            DebugLogger.Log($"[Sleep] screen off (brightness {brightness}% → 0)");
        }

        public void TurnOn()
        {
            try
            {
                if (!IsOff) return;
                bool known = int.TryParse(File.ReadAllText(_file()).Trim(), out int brightness);
                if (known) _set(Math.Clamp(brightness, 0, 100));
                File.Delete(_file());
                DebugLogger.Log($"[Sleep] screen on (brightness {(known ? brightness + "%" : "unknown")})");
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] screen not turned back on: {ex.Message}"); }
        }
    }
}
