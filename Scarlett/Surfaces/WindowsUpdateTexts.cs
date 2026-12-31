using Scarlett.Services;
using Scarlett.Services.WindowsUpdates;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>What Scarlett says about finishing Windows' updates, the same on Home, on their page and in the power menu.</summary>
    internal static class WindowsUpdateTexts
    {
        /// <summary>Game names in a sentence: "Hades II, Balatro".</summary>
        internal static string Names(IEnumerable<(string Key, string Name)> games) => string.Join(", ", games.Select(g => g.Name));

        /// <summary>What else the restart does, or needs: the charger, the downloads that stop, Windows' own restart. One sentence each.</summary>
        internal static string Rest()
        {
            var parts = new List<string>();
            if (WindowsRestart.PlugInFirst()) parts.Add(L10n.Get("WindowsRestartPlugIn"));
            if (WindowsRestart.Downloads() is > 0 and int downloads) parts.Add(L10n.Format("WindowsRestartDownloads0", downloads));
            if (WindowsUpdateService.ActiveHours is { } hours) parts.Add(L10n.Format("WindowsRestartByItself01", Hour(hours.Start), Hour(hours.End)));
            return string.Join(" ", parts);
        }

        private static string Hour(int hour) => QuickStatus.Clock(DateTime.Today.AddHours(hour), SettingsStore.Data.Clock24h);

        /// <summary>Why the restart didn't go on, for a toast; null when it did, or when a question says it instead.</summary>
        internal static string? Stopped(UpdateRestartResult result) => result.Step switch
        {
            UpdateRestartStep.GameRunning => L10n.Get("DriverBlockedGameRunning"),
            UpdateRestartStep.Installing => L10n.Get("WindowsRestartInstalling"),
            UpdateRestartStep.OthersSignedIn => L10n.Get("WindowsRestartOthersSignedIn"),
            UpdateRestartStep.CouldntEnd => L10n.Format("WindowsDidntLetScarlettClose0", Names(result.Games)),
            _ => null,
        };

        internal static string Yes(UpdateRestartWay way) => L10n.Get(way == UpdateRestartWay.Restart ? "UpdateAndRestart" : "UpdateAndShutDown");
        internal static string Anyway(UpdateRestartWay way) => L10n.Get(way == UpdateRestartWay.Restart ? "RestartAnyway" : "ShutDownAnyway");
    }
}
