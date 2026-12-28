using System;
using System.Diagnostics;
using System.Threading.Tasks;
using State = Scarlett.Services.Sleep.SleepFlowState;

namespace Scarlett.Services.Sleep
{
    // The Hibernate tile (HibernateTile): this one time, whatever the Hibernate setting says.
    internal static partial class SleepCoordinator
    {
        /// <summary>How the tile hibernates this PC.</summary>
        internal static HibernateWay HibernateWayHere => HibernateWays.For(PowerActions.States.ModernStandby);

        /// <summary>
        /// Hibernate through the sleep flow, as <see cref="Request()"/> sleeps: games suspended first, downloads paused, never
        /// download mode. False when Enhanced sleep is off: then <see cref="HibernateWithoutFlow"/>.
        /// </summary>
        public static bool RequestHibernate()
        {
            if (!SleepGate.Enabled || _ui == null) return false;
            if (Active || _previewing) return true;
            if (JustWoke)
            {
                DebugLogger.Log("[Sleep] hibernate ignored: the device has only just woken");
                return true;
            }
            _ui.TryEnqueue(() =>
            {
                if (Current == State.Idle && !_previewing) Begin("Hibernate from Scarlett", hibernate: true);
            });
            return true;
        }

        /// <summary>
        /// Hibernate with Enhanced sleep off: no sleep screen, and games are left to Windows, as with Sleep there. Downloads
        /// are paused and go on after the wake. Any thread.
        /// </summary>
        public static void HibernateWithoutFlow() => _ui?.TryEnqueue(async () =>
        {
            if (Active || _previewing || JustWoke) return;
            long sleptAt = 0;
            var way = HibernateWayHere;
            DebugLogger.Log($"[Sleep] Hibernate from Scarlett, Enhanced sleep off: {way}");
            try
            {
                Current = State.Asleep; // the screen's notices are for this, and nothing pressed now does anything
                OverlayService.Changed();
                if (DownloadsWorking()) PauseDownloadsForSleep();
                if (way == HibernateWay.AfterStandby) await HibernatePlannedAsync(Hibernation.PrepareAsync(once: true));
                sleptAt = await SleepUntilWakeAsync(way == HibernateWay.AtOnce);
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] hibernating failed: {ex}"); }
            finally
            {
                // Windows' own timeouts come back at once, not with the first input: with a game in front, a controller isn't
                // heard while Enhanced sleep is off, and the short one must not stay in the plans while someone plays.
                Hibernation.FlowOver(0);
                ResumePausedDownloads();
                _screenOff = _screenOn = null;
                _sawScreenOff = false;
                Current = State.Idle;
                OverlayService.Changed();
                App.CheckMainWindowFullScreen("back from hibernate");
                if (sleptAt == 0) DebugLogger.Log("[Sleep] the device didn't go to sleep");
            }
        });
    }
}
