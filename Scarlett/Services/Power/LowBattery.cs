using Microsoft.UI.Dispatching;
using Scarlett.Controls;
using Scarlett.Services.Sleep;
using System;
using System.Diagnostics;
using Windows.Gaming.Input;

namespace Scarlett.Services.Power
{
    /// <summary>
    /// The low battery limit (Settings → Performance; rules: <see cref="LowBatteryRules"/>): with little battery left
    /// PowerService.Tick lowers the limit to a few watts, and a notification says so and offers to keep the player's power.
    /// Nothing of the player's own limit is changed, so there is nothing to put back: with the charger in, or the power kept,
    /// the next tick works it out without this. UI thread.
    /// </summary>
    internal static class LowBattery
    {
        /// <summary>How long the notification waits for an answer, and how long it then says what was done.</summary>
        private static readonly TimeSpan Ask = TimeSpan.FromSeconds(12), Answered = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan ButtonLook = TimeSpan.FromMilliseconds(50);

        private static readonly LowBatteryState State = new();
        private static readonly LowBatteryNotice Notice = new();
        private static DispatcherQueueTimer? _timer;
        private static NoticeHold _hold = new();
        private static long _shownAt;
        private static bool _asking, _idleNotice, _wired;

        /// <summary>The device can do it: its rows show.</summary>
        internal static bool Offered => PowerService.Supported;

        /// <summary>The player's choice, or what it is without one.</summary>
        internal static bool On => SettingsStore.Data.LowBatteryLimit ?? LowBatteryRules.OnByDefault;

        internal static int Watts => LowBatteryRules.Watts(SettingsStore.Data.LowBatteryWatts, PowerService.MinWatts, PowerService.MaxWatts);

        /// <summary>The player keeps their own power until the battery is charged.</summary>
        internal static bool Kept => On && State.Low && State.Kept;

        internal static void Set(bool on)
        {
            SettingsStore.Data.LowBatteryLimit = on;
            SettingsStore.Save();
            DebugLogger.Log($"[Power] low battery limit {(on ? $"on, {Watts} W" : "off")}");
            if (on) State.Again();
            PowerService.Reapply();
        }

        internal static void SetWatts(int watts)
        {
            SettingsStore.Data.LowBatteryWatts = LowBatteryRules.Watts(watts, PowerService.MinWatts, PowerService.MaxWatts);
            SettingsStore.Save();
            PowerService.Reapply();
        }

        /// <summary>Each of PowerService's ticks: how the battery is now.</summary>
        internal static void Look(PowerSource source)
        {
            if (!On) return;
            Wire();
            bool kept = State.Kept;
            int? charge = Charge();
            if (State.Look(source == PowerSource.Battery, charge))
                DebugLogger.Log($"[Power] the battery is {(State.Low ? "low" : "no longer low")}: {charge?.ToString() ?? "?"} %, {(source == PowerSource.Battery ? "on battery" : "plugged in")}{(State.Kept ? ", the player keeps their power" : "")}");
            if (kept && !State.Kept) DebugLogger.Log("[Power] the battery was charged: the low battery limit counts again next time");
        }

        /// <summary>The most the limit may be now under this way, or null. Battery life is left alone: the player gave it a time to last.</summary>
        internal static int? Limit(PowerWay way) => way == PowerWay.BatteryLife ? null : State.Limit(On, Watts);

        /// <summary>The player keeps their own power, from the notification or Settings.</summary>
        internal static void Keep(string how)
        {
            if (State.Kept) return;
            State.Keep();
            DebugLogger.Log($"[Power] the player keeps their power at a low battery ({how})");
            PowerService.Reapply();
        }

        /// <summary>The player set a limit by hand: the one in use was <paramref name="before"/> and is <paramref name="now"/> (before it is applied).</summary>
        internal static void SetByHand(int before, int now)
        {
            if (PowerService.Lowered == null || !LowBatteryRules.Keeps(before, now, Watts)) return;
            State.Keep();
            DebugLogger.Log($"[Power] the player raised the limit at a low battery ({before} → {now} W): their power is kept");
            if (_asking) Close();
        }

        /// <summary>
        /// This finding is about the low battery limit and the notification that is still to come says it, with the way out:
        /// not also the usual one.
        /// </summary>
        internal static bool Says(LimitRefusal refusal) => !State.Said && PowerService.Lowered is { } low && refusal.Watts == low.Watts;

        /// <summary>A press of View on Scarlett's own screens belongs to the notification while it asks (ShellPage.OnPad).</summary>
        internal static bool TakesPadPress(PadButton button) => _asking && button == PadButton.View;

        /// <summary>
        /// After each of PowerService's ticks: the notification, once each time the battery gets low and that lowers the
        /// power. Not before the device took the limit or was found not to, as it says which.
        /// </summary>
        internal static void Watch()
        {
            if (PowerService.Lowered is not { } low)
            {
                if (_asking) Close();
                return;
            }
            if (State.Said || _idleNotice || SleepCoordinator.Active) return;
            var refused = PowerService.LimitNotApplied is { } found && (found.Watts == low.Watts || low.Own == null) ? found : null;
            if (refused == null && (PowerService.LimitNotApplied != null || !PowerService.LimitInForce || PowerService.LimitUncertain)) return;
            var (key, values) = LowBatteryTexts.Notice(Charge() ?? LowBatteryRules.StartsAt, PowerService.AsRun(low).Watts, refused);
            string text = L10n.Format(key, values);
            if (!Notice.Show(text, L10n.Get("LowBatteryNoticeKeep"))) return;
            DebugLogger.Log($"[Power] low battery notification: {text}");
            State.Said = true;
            _hold = new NoticeHold();
            _shownAt = Stopwatch.GetTimestamp();
            _asking = true;
            BackgroundGamepad.SetNoticeWatch(true);
            _timer!.Start();
        }

        private static void Wire()
        {
            if (_wired) return;
            _wired = true;
            _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            _timer.Interval = ButtonLook;
            _timer.Tick += (_, _) => LookAtNotice();
            Notice.Tapped += () => { if (_asking) KeepFromNotice("tap"); };
            // The countdown to sleep has the same spot, and nobody is there to answer: asked again after it.
            IdleSleepNotice.CoverChanged += on =>
            {
                _idleNotice = on;
                if (!on || !Notice.Showing) return;
                if (_asking) State.Said = false;
                Close();
            };
        }

        private static void LookAtNotice()
        {
            var shown = Stopwatch.GetElapsedTime(_shownAt);
            if (!_asking)
            {
                if (shown >= Answered) Close();
                return;
            }
            var buttons = BackgroundGamepad.Current.Buttons | DualSenseInput.Current.Buttons;
            // View + Menu together is the menu's shortcut.
            bool view = (buttons & GamepadButtons.View) != 0 && (buttons & GamepadButtons.Menu) == 0;
            if (_hold.Look(view, shown.TotalSeconds)) KeepFromNotice("View held");
            else if (SleepCoordinator.Active)
            {
                // Nobody saw it out: asked again after the sleep.
                State.Said = false;
                Close();
            }
            else if (shown >= Ask) Close();
        }

        private static void KeepFromNotice(string how)
        {
            _asking = false;
            BackgroundGamepad.SetNoticeWatch(false);
            _shownAt = Stopwatch.GetTimestamp();
            Notice.Show(L10n.Get("LowBatteryNoticeKept"), null);
            Keep(how);
        }

        private static void Close()
        {
            _asking = false;
            BackgroundGamepad.SetNoticeWatch(false);
            _timer?.Stop();
            Notice.Hide();
        }

        private static int? Charge()
        {
            try { return Windows.System.Power.PowerManager.RemainingChargePercent; }
            catch { return null; }
        }
    }
}
