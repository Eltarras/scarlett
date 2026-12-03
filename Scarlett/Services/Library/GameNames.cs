using Scarlett.Models;
using System.Collections.Generic;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// Names you gave games. Kept in settings by game key and applied to every scan, so a library refresh doesn't undo them.
    /// The store's name is kept in <see cref="Game.StoreName"/> for Reset to default and for matching store data.
    /// </summary>
    public static class GameNames
    {
        /// <summary>Show the custom name if there is one, otherwise the store's. Safe to call more than once.</summary>
        public static void Apply(Game g)
        {
            var store = g.StoreName ?? g.Name;
            if (SettingsStore.Data.GameNames.TryGetValue(g.Key, out var custom) && !string.IsNullOrWhiteSpace(custom))
            {
                g.StoreName = store;
                g.Name = custom;
            }
            else if (g.StoreName != null)
            {
                g.Name = g.StoreName;
                g.StoreName = null;
            }
        }

        public static void Apply(IEnumerable<Game> games)
        {
            foreach (var g in games) Apply(g);
        }

        public static bool IsRenamed(Game g) => SettingsStore.Data.GameNames.ContainsKey(g.Key);

        /// <summary>Rename (or with null / blank / the store's own name, go back to the default name).</summary>
        public static void Set(Game g, string? name)
        {
            name = name?.Trim();
            if (string.IsNullOrEmpty(name) || name == (g.StoreName ?? g.Name))
                SettingsStore.Data.GameNames.Remove(g.Key);
            else
                SettingsStore.Data.GameNames[g.Key] = name;
            SettingsStore.Save();
            Apply(g);
        }
    }
}
