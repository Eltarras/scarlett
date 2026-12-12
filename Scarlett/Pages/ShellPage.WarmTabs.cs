using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Scarlett.Services;
using Scarlett.Surfaces;
using System;
using System.Collections.Generic;

namespace Scarlett.Pages
{
    // A tab is laid out the first time it is shown, and the Library and Friends build their lists then: 200–350 ms on
    // the Ally at 7 W, in the middle of the first switch to each. After start, while Scarlett is in front and left
    // alone, the tabs are laid out one at a time behind Home instead (a hidden tab's view is drawn but not shown, see
    // LayerFade), so that the first switch is like any other. The timer runs only while Scarlett is in front: it stops
    // when a game, another app or desktop mode (the window hidden) takes the screen, and starts again when Scarlett is
    // back in front with tabs left to warm (ResumeWarmingTabs).
    public sealed partial class ShellPage
    {
        private Microsoft.UI.Dispatching.DispatcherQueueTimer? _warmTimer;
        // Two steps a tab, in the tabs' order: lay its view out, then build what it shows.
        private int _warmStep;
        private long _lastInput = Environment.TickCount64;
        // Tabs whose content changed while they were hidden (IShellHost.WarmSoon), built again one at a time.
        private readonly List<IWarmSurface> _warmAgain = new();
        private long _warmedAgain;
        private bool _warmedFirst;

        // A step takes the UI thread for up to a few frames: only when nobody has pressed or touched anything for this long.
        private const int WarmAfterIdleMs = 2500;
        // A library or a friends list that keeps changing (a scan, people coming and going) isn't rebuilt more often than this.
        private const int WarmAgainEveryMs = 5000;

        private void StartWarmingTabs()
        {
            AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => _lastInput = Environment.TickCount64), handledEventsToo: true);
            _warmTimer = DispatcherQueue.CreateTimer();
            _warmTimer.Interval = TimeSpan.FromMilliseconds(1200);
            _warmTimer.Tick += (_, _) => WarmNextTab();
            _warmTimer.Start();
            Lifetime.Defer(_warmTimer.Stop, "the tab warm-up");
        }

        void IShellHost.WarmSoon(IWarmSurface surface)
        {
            if (!_warmAgain.Contains(surface)) _warmAgain.Add(surface);
            // Not started yet (the page is still being put together): the first round covers it. Not while Scarlett isn't
            // in front either: it starts when Scarlett is (ResumeWarmingTabs).
            if (_warmTimer is { IsRunning: false } && LauncherIsActive) _warmTimer.Start();
        }

        /// <summary>Scarlett is in front: the timer runs again if there are tabs left to lay out or build again. Cheap.</summary>
        private void ResumeWarmingTabs()
        {
            if (_warmTimer is { IsRunning: false } && (_warmStep < _views.Length * 2 || _warmAgain.Count > 0)) _warmTimer.Start();
        }

        private void WarmNextTab()
        {
            // Nothing to do while Scarlett isn't in front (a game, another app, desktop mode): no ticks until it is again.
            if (!LauncherIsActive)
            {
                _warmTimer?.Stop();
                return;
            }
            if (GameStarting || TourActive || _perfRunning || !SettingsStore.Data.OnboardingCompleted) return;
            if (Environment.TickCount64 - _lastInput < WarmAfterIdleMs) return;
            while (_warmStep < _views.Length * 2)
            {
                int at = _warmStep / 2;
                bool build = _warmStep % 2 == 1;
                _warmStep++;
                var tab = _tabs[at];
                // A tab switched off in Settings is laid out if it's ever switched on and opened.
                if (!tab.IsVisible(SettingsStore.Data) || tab.Value.Surface == ShowingTab) continue;
                long t = FrameProbe.Stamp();
                if (!build)
                {
                    if (_views[at].Visibility == Visibility.Visible) continue;
                    _views[at].Visibility = Visibility.Visible;
                    return;
                }
                if (tab.Value.Surface is not IWarmSurface warm) continue;
                _warmAgain.Remove(warm);
                warm.Warm();
                FrameProbe.AddWorkSince("warm:" + tab.Id, t);
                return;
            }
            if (!_warmedFirst)
            {
                _warmedFirst = true;
                DebugLogger.Log("[Shell] tabs laid out ahead");
            }
            if (_warmAgain.Count > 0)
            {
                if (Environment.TickCount64 - _warmedAgain < WarmAgainEveryMs) return;
                var again = _warmAgain[0];
                _warmAgain.RemoveAt(0);
                // The tab showing keeps itself up to date.
                if (again is ISurface surface && surface == ShowingTab) return;
                _warmedAgain = Environment.TickCount64;
                long t = FrameProbe.Stamp();
                again.Warm();
                FrameProbe.AddWorkSince("warm-again", t);
                return;
            }
            _warmTimer?.Stop();
        }
    }
}
