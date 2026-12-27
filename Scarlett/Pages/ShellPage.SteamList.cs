using Microsoft.UI.Dispatching;
using Scarlett.Services;
using Scarlett.Surfaces;
using System;

namespace Scarlett.Pages
{
    // The games you own on Steam, read again a moment after Scarlett comes to the front or the screen comes back on with
    // Scarlett there, at most every LibraryRefresh.OwnedAgainAfterMs. A handheld sleeps rather than restarts, and the list
    // was read only at the start: a game bought on a phone stayed out of the Library until Refresh library.
    public sealed partial class ShellPage
    {
        private DispatcherQueueTimer? _steamListSoon;

        private void ReadSteamListSoon(int afterMs)
        {
            var soon = _steamListSoon ?? WatchToReadSteamList();
            soon.Stop();
            soon.Interval = TimeSpan.FromMilliseconds(afterMs);
            soon.Start();
        }

        /// <summary>The timer and the look at the screen, from the first time Scarlett is in front; released with the page.</summary>
        private DispatcherQueueTimer WatchToReadSteamList()
        {
            var soon = _steamListSoon = DispatcherQueue.CreateTimer();
            soon.IsRepeating = false;
            soon.Tick += (_, _) => { if (LauncherIsActive) _ = _libraryFeed.ReadSteamOwnedAgainAsync(); };
            Lifetime.Defer(soon.Stop, "the Steam list's timer");
            Action<bool> display = on =>
            {
                if (on) DispatcherQueue.TryEnqueue(() => { if (LauncherIsActive) ReadSteamListSoon(LibraryRefresh.AfterWakeMs); });
            };
            Lifetime.On(() => OverlayService.DisplayChanged += display, () => OverlayService.DisplayChanged -= display, "OverlayService.DisplayChanged (Steam list)");
            return soon;
        }
    }
}
