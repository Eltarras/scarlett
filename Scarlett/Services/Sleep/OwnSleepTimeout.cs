using System;
using System.Threading;

namespace Scarlett.Services.Sleep
{
    /// <summary>What the power plans hold from Scarlett: the on-battery hibernate timeout and, when set, the plugged-in one (seconds).</summary>
    internal sealed record HibernateTimes(int Dc, int? Ac);

    /// <summary>
    /// A sleep Scarlett started, whose own hibernate timeout is in force: under way from the moment it is planned until
    /// the flow is over, then held until someone uses the device. A wake nobody asked for (the charger plugged in, Windows
    /// waking by itself) is followed by Windows sleeping again, and that sleep must hibernate like the one before it.
    /// <see cref="Hibernation"/> writes the plans; this only says whose timeout they should hold. No Windows calls, so
    /// it can be tested. Any thread.
    /// </summary>
    internal sealed class OwnSleepTimeout
    {
        /// <summary>What <see cref="FlowOver"/> found: no sleep was under way, its timeout can go now, or it stays until someone is back.</summary>
        internal enum Over { NotUnderWay, Released, Held }

        private const int None = 0, UnderWay = 1, Held = 2;

        // Changed under the gate only.
        private readonly object _gate = new();
        private int _state;
        // Held: when the device went to sleep (a Stopwatch timestamp); else 0.
        private long _heldSince;
        // 1 when the sleep Scarlett started last began on battery: its timeout then counts plugged in too.
        private int _onBattery;

        /// <summary>A sleep of Scarlett's is under way, or held: the plans are its own.</summary>
        public bool InForce => Volatile.Read(ref _state) != None;

        /// <summary>Scarlett is about to put the device to sleep. A sleep still held from before is replaced by this one.</summary>
        public void Begin()
        {
            lock (_gate)
            {
                Volatile.Write(ref _state, UnderWay);
                Interlocked.Exchange(ref _heldSince, 0);
            }
        }

        /// <summary>
        /// The sleep flow is over. <paramref name="sleptAt"/>: when the device went to sleep, 0 when it never did: then, or
        /// with the setting not in use (<paramref name="enabled"/>), the timeout goes at once.
        /// </summary>
        public Over FlowOver(long sleptAt, Func<bool> enabled)
        {
            lock (_gate)
            {
                if (Volatile.Read(ref _state) != UnderWay) return Over.NotUnderWay;
                if (sleptAt == 0 || !enabled())
                {
                    Volatile.Write(ref _state, None);
                    return Over.Released;
                }
                Volatile.Write(ref _state, Held);
                Interlocked.Exchange(ref _heldSince, sleptAt);
                return Over.Held;
            }
        }

        /// <summary>Someone is using the device again: true when a held sleep ended with it.</summary>
        public bool UserBack()
        {
            lock (_gate)
            {
                if (Volatile.Read(ref _state) != Held) return false;
                Volatile.Write(ref _state, None);
                Interlocked.Exchange(ref _heldSince, 0);
                return true;
            }
        }

        /// <summary>A sleep is held and there was input since the device went to sleep (<paramref name="inputSince"/>).</summary>
        public bool UsedSince(Func<long, bool> inputSince)
        {
            long since = Interlocked.Read(ref _heldSince);
            return since != 0 && inputSince(since);
        }

        /// <summary>The setting is off: nothing of a sleep Scarlett started is kept.</summary>
        public void Clear()
        {
            lock (_gate)
            {
                Volatile.Write(ref _state, None);
                Interlocked.Exchange(ref _heldSince, 0);
            }
        }

        /// <summary>
        /// A beat that gets through while the device sleeps (<paramref name="why"/> null), or the look back after a wake
        /// ("wake") while the sleep is held, must not touch that sleep's timeout: Windows may sleep again with it.
        /// </summary>
        public static bool LeaveAlone(bool own, string? why) => own && why is null or "wake";

        /// <summary>
        /// What the plans should hold for <paramref name="plan"/>: the sleep's own timeout (<paramref name="own"/>), plugged
        /// in too when it began on battery, else the everyday one. "sleep" (<paramref name="why"/>) is the moment it
        /// begins, when <paramref name="onBattery"/> is remembered for it.
        /// </summary>
        public HibernateTimes Want(HibernatePlan plan, bool own, string? why, bool onBattery)
        {
            if (why == "sleep") Volatile.Write(ref _onBattery, onBattery ? 1 : 0);
            return own
                ? new HibernateTimes(plan.OwnSleepSeconds, HibernatePlanner.OwnSleepPluggedInSeconds(plan, Volatile.Read(ref _onBattery) == 1))
                : new HibernateTimes(plan.TimeoutSeconds, null);
        }
    }
}
