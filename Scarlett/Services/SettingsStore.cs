using Scarlett.Models;
using System;
using System.IO;
using System.Text.Json;
using Windows.Storage;

namespace Scarlett.Services
{
    /// <summary>Scarlett's own settings, kept in LocalState\scarlett-settings.json.</summary>
    public static class SettingsStore
    {
        private static readonly string PathOnDisk = Path.Combine(ApplicationData.Current.LocalFolder.Path, "scarlett-settings.json");
        private static ScarlettSettingsData? _data;

        public static event Action? Changed;

        public static ScarlettSettingsData Data
        {
            get
            {
                if (_data != null) return _data;
                try
                {
                    if (File.Exists(PathOnDisk))
                        _data = JsonSerializer.Deserialize(File.ReadAllText(PathOnDisk), ScarlettJsonContext.Default.ScarlettSettingsData);
                }
                catch (Exception ex) { DebugLogger.Log($"[Settings] read failed: {ex.Message}"); }
                return _data ??= new ScarlettSettingsData();
            }
        }

        public static void Save()
        {
            try { File.WriteAllText(PathOnDisk, JsonSerializer.Serialize(Data, ScarlettJsonContext.Default.ScarlettSettingsData)); }
            catch (Exception ex) { DebugLogger.Log($"[Settings] save failed: {ex.Message}"); }
            Changed?.Invoke();
        }

        public static string? Clean(string? key) => string.IsNullOrWhiteSpace(key) ? null : key.Trim();
    }
}
