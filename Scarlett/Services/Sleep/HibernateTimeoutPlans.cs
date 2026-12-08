using System;
using System.Collections.Generic;

namespace Scarlett.Services.Sleep
{
    /// <summary>
    /// The Hibernate setting's hand on Windows: the "hibernate after" timeout, which Windows itself counts down while the device
    /// is in standby (nothing of Scarlett's runs then). Like the power button action it lives in every power plan
    /// separately and Scarlett switches plans, so the on-battery value is written to every plan. The plugged-in value
    /// is only set when asked (standby costs no battery there) and is the plan's own otherwise. The originals go to a
    /// marker file before anything changes and are put back when Scarlett closes or the setting is switched off, or
    /// by the power button daemon or the next start when Scarlett didn't get to. A marker that already exists keeps
    /// its originals.
    /// </summary>
    internal sealed class HibernateTimeoutPlans
    {
        public static readonly Guid SleepSubgroup = new("238c9fa8-0aad-41ed-83f4-97be242c8f20");
        public static readonly Guid HibernateTimeout = new("9d7815a6-7ee4-497e-8888-515a05f02364");
        public const string MarkerFileName = "hibernate-timeout-plans.json";

        private readonly IPowerPlanStore _store;
        private readonly IPlanMarker _marker;
        private readonly object _gate = new();
        // The timeout Scarlett last wrote to the plans; the plugged-in one is null when it was the plan's own.
        private uint? _wroteDc, _wroteAc;

        public HibernateTimeoutPlans(IPowerPlanStore store, IPlanMarker marker)
        {
            _store = store;
            _marker = marker;
        }

        public bool HasMarker => _marker.Exists;

        /// <summary>
        /// Record the originals of any plan not in the marker yet, then set every plan's on-battery timeout to
        /// <paramref name="seconds"/> and its plugged-in timeout to <paramref name="pluggedIn"/>, or back to the
        /// plan's own when that is null. A plan that can't be read is neither recorded nor changed until it can be. A
        /// plan that turns up after the first backup already holding Scarlett's timeout is a copy of another plan
        /// (made while Scarlett's value was in it), so its original is taken from the plan it was most likely copied
        /// from. Safe to call again at any time. Returns whether the active plan now has them.
        /// </summary>
        public bool Set(uint seconds, uint? pluggedIn = null)
        {
            lock (_gate)
            {
                var plans = _store.Plans();
                var active = _store.ActivePlan();
                var loaded = _marker.Load();
                var originals = loaded ?? new Dictionary<Guid, ButtonAction>();
                bool added = false;
                foreach (var plan in plans)
                {
                    if (originals.ContainsKey(plan)) continue;
                    if (_store.Read(plan) is not var (planAc, planDc))
                    {
                        PowerButtonLog.Log($"plan {plan}: couldn't read the hibernate timeout; leaving it alone until it can be read");
                        continue;
                    }
                    added = true;
                    if (loaded != null && HoldsOurs(planAc, planDc, seconds, pluggedIn) is bool oursAc)
                    {
                        var (original, source) = CopiedOriginal(plan, active, originals, oursAc, planAc);
                        originals[plan] = original;
                        PowerButtonLog.Log($"plan {plan}: new and already has Scarlett's hibernate timeout, so it's a copy; "
                            + $"original taken {source}: AC {Describe(original.Ac)}, DC {Describe(original.Dc)}");
                        continue;
                    }
                    originals[plan] = new ButtonAction(planAc, planDc);
                    PowerButtonLog.Log($"plan {plan}: hibernate timeout was AC {Describe(planAc)}, DC {Describe(planDc)}");
                }
                if ((added || !_marker.Exists) && !_marker.Save(originals))
                {
                    PowerButtonLog.Log("couldn't write the hibernate marker; leaving the hibernate timeout alone");
                    return false;
                }
                _wroteDc = seconds;
                _wroteAc = pluggedIn;

                bool activeChanged = false;
                foreach (var plan in plans)
                {
                    if (!originals.TryGetValue(plan, out var original) || _store.Read(plan) is not var (ac, dc)) continue;
                    uint wantAc = pluggedIn ?? original.Ac ?? ac;
                    if (dc == seconds && ac == wantAc) continue;
                    if (_store.Write(plan, wantAc, seconds))
                    {
                        if (plan == active) activeChanged = true;
                    }
                    else PowerButtonLog.Log($"plan {plan}: couldn't change the hibernate timeout");
                }
                if (activeChanged && active is Guid a) _store.Apply(a);
                return active is Guid current && _store.Read(current) is var (nowAc, nowDc)
                    && nowDc == seconds && (pluggedIn == null || nowAc == pluggedIn);
            }
        }

        /// <summary>
        /// Whether a plan's values are the timeout Scarlett last wrote or is writing now: null if not, otherwise
        /// whether the plugged-in value was Scarlett's too.
        /// </summary>
        private bool? HoldsOurs(uint ac, uint dc, uint seconds, uint? pluggedIn)
        {
            if (_wroteDc is uint lastDc && dc == lastDc && (_wroteAc == null || ac == _wroteAc)) return _wroteAc != null;
            if (dc == seconds && (pluggedIn == null || ac == pluggedIn)) return pluggedIn != null;
            return null;
        }

        /// <summary>
        /// The original of a plan copied while Scarlett's timeout was in it: the active plan's, else the one every other
        /// recorded plan agrees on, else unknown. A plugged-in value Scarlett didn't write is the copy's own.
        /// </summary>
        private static (ButtonAction Original, string From) CopiedOriginal(Guid plan, Guid? active,
            Dictionary<Guid, ButtonAction> originals, bool oursAc, uint nowAc)
        {
            ButtonAction Take(ButtonAction source) => new(oursAc ? source.Ac : nowAc, source.Dc);
            if (active is Guid a && a != plan && originals.TryGetValue(a, out var fromActive) && fromActive.Dc != null)
                return (Take(fromActive), "from the active plan");
            var agreed = new HashSet<ButtonAction>();
            foreach (var (other, original) in originals)
                if (other != plan && original.Dc != null) agreed.Add(Take(original));
            if (agreed.Count == 1) foreach (var original in agreed) return (original, "from the other plans");
            return (new ButtonAction(oursAc ? null : nowAc, null), "as unknown (the other plans don't agree)");
        }

        /// <summary>
        /// Put the recorded originals back on every plan that still exists, apply the active plan, and delete the
        /// marker. Without a marker nothing happens. A value whose original wasn't readable is left as it is. A plan
        /// that still exists but can't be read now keeps the marker, to try again next time.
        /// </summary>
        public void Restore(string why)
        {
            lock (_gate)
            {
                var originals = _marker.Load();
                if (originals == null) return;
                PowerButtonLog.Log($"restoring the hibernate timeout ({why})");
                var plans = _store.Plans();
                bool ok = true;
                foreach (var (plan, original) in originals)
                {
                    if (!Contains(plans, plan)) continue;
                    if (_store.Read(plan) is not var (nowAc, nowDc))
                    {
                        // Nothing recorded (older versions did that for a plan they couldn't read): nothing to put back.
                        if (original.Ac == null && original.Dc == null) continue;
                        ok = false;
                        PowerButtonLog.Log($"plan {plan}: couldn't read the hibernate timeout to put it back");
                        continue;
                    }
                    uint ac = original.Ac ?? nowAc, dc = original.Dc ?? nowDc;
                    if (ac == nowAc && dc == nowDc) continue;
                    if (_store.Write(plan, ac, dc)) PowerButtonLog.Log($"plan {plan}: hibernate timeout back to AC {ac} s, DC {dc} s");
                    else { ok = false; PowerButtonLog.Log($"plan {plan}: couldn't put the hibernate timeout back"); }
                }
                if (_store.ActivePlan() is Guid active) _store.Apply(active);
                if (ok) _marker.Delete();
                else PowerButtonLog.Log("kept the hibernate marker to try again next time");
            }
        }

        private static bool Contains(IReadOnlyList<Guid> plans, Guid plan)
        {
            foreach (var p in plans) if (p == plan) return true;
            return false;
        }

        private static string Describe(uint? value) => value == null ? "unknown" : $"{value} s";
    }
}
