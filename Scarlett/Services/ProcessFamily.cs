using System;
using System.Collections.Generic;

namespace Scarlett.Services
{
    /// <summary>One running process, as far as following who started whom needs.</summary>
    /// <param name="Started">When it started (UTC), or null when Windows wouldn't say.</param>
    public sealed record ProcessEntry(uint Pid, uint ParentPid, string Name, DateTime? Started);

    /// <summary>
    /// The processes of one launch: the ones Scarlett knows are the title's, plus everything they start. A game added
    /// by hand is often started by something else (a small launcher that hands over and exits, a batch file, a
    /// shortcut), so the game is whatever that program started. Members that have exited are remembered, because
    /// Windows still names them as the parent of what they started.
    /// </summary>
    public sealed class ProcessFamily
    {
        /// <summary>Member process id → when it started (null when not known).</summary>
        private readonly Dictionary<uint, DateTime?> _members = new();

        public bool Contains(uint pid) => _members.ContainsKey(pid);

        public int Count => _members.Count;

        /// <summary>Add a process known to belong to the title.</summary>
        public void Add(uint pid, DateTime? started)
        {
            if (!_members.TryGetValue(pid, out var known) || known == null) _members[pid] = started;
        }

        /// <summary>
        /// Add every process started (directly or through others) by a member. Only processes that started after
        /// <paramref name="since"/> and no earlier than their parent count, so a process id Windows has handed to an
        /// unrelated program doesn't pull that program in. <paramref name="follow"/> rules out programs that are never
        /// part of a game (a browser a launcher opened, a crash reporter). <paramref name="alsoParents"/> are processes
        /// whose new children count although they aren't members themselves (a store client asked to start the game).
        /// <paramref name="recordedParent"/> gives the parent a process was created with, as Windows reported it at
        /// the time, for parents that have since exited: a launcher that hands over and quits between two polls is
        /// gone from the snapshot, but what it started still names it. A process whose parent has exited and whose
        /// parent was never recorded is taken in only while it could still be that hand-over: the parent was in no
        /// snapshot at all (<paramref name="everSeen"/>, the polls' and the constructor's — a parent a poll caught was
        /// up long enough to be known, not gone between two polls), and not long after the launch or the family's last
        /// growth (<paramref name="orphanUntil"/>): minutes in, a program exiting is just a program exiting. Returns
        /// true when the family grew.
        /// </summary>
        public bool Grow(IReadOnlyList<ProcessEntry> processes, DateTime since, Func<ProcessEntry, bool> follow,
            IReadOnlyDictionary<uint, DateTime?>? alsoParents = null, Func<uint, uint?>? recordedParent = null,
            IReadOnlySet<uint>? everSeen = null, DateTime? orphanUntil = null)
        {
            // A member's id now belongs to a process that started at another time: the member exited and Windows reused its
            // id. Forget it, so what the newcomer starts isn't taken for the title's.
            foreach (var process in processes)
                if (_members.TryGetValue(process.Pid, out var known) && known is DateTime was && process.Started is DateTime now
                    && Math.Abs((now - was).TotalSeconds) > 1)
                    _members.Remove(process.Pid);

            // The ids of this snapshot: a process whose parent isn't among them has already exited.
            var alive = new HashSet<uint>(processes.Count);
            foreach (var process in processes) alive.Add(process.Pid);

            bool grew = false, added;
            do
            {
                added = false;
                foreach (var process in processes)
                {
                    if (_members.ContainsKey(process.Pid) || process.Started is not DateTime started || started < since) continue;
                    DateTime? parentStarted;
                    if (_members.TryGetValue(process.ParentPid, out parentStarted)
                        || (alsoParents != null && alsoParents.TryGetValue(process.ParentPid, out parentStarted)))
                    {
                        // Its parent is here, in the family or a store client asked to start the game.
                    }
                    else if (recordedParent != null && ReachedKnown(process.ParentPid, recordedParent, alsoParents, out uint reached))
                    {
                        // The parent exited between two polls: the recorded chain is followed until it reaches someone
                        // the family knows (a launcher that handed over and quit, a helper that started the game).
                        if (!_members.TryGetValue(reached, out parentStarted)
                            && (alsoParents == null || !alsoParents.TryGetValue(reached, out parentStarted))) continue;
                    }
                    else if (process.ParentPid > 4 && !alive.Contains(process.ParentPid)
                        && (recordedParent == null || recordedParent(process.ParentPid) is null)
                        && (everSeen == null || !everSeen.Contains(process.ParentPid))
                        && (orphanUntil is not DateTime until || started <= until))
                    {
                        // The process that started this exited before any poll saw it, and nothing recorded who it
                        // was: a hand-over between two polls where no spawn record reaches (the record needs an
                        // elevation this app doesn't have). Only a parent no poll ever caught counts — one a poll
                        // caught was up long enough to be known, not gone between two polls — and only not long
                        // after the launch or the family's last growth. It can't be named any more, but a process
                        // started for this launch by a parent that's gone and unrecorded is the launch's: taken in,
                        // so the chain goes on below it. A parent the record does know is left to the record's judgement.
                    }
                    else continue;
                    if (parentStarted is DateTime parent && started < parent) continue;
                    if (!follow(process)) continue;
                    _members[process.Pid] = started;
                    added = grew = true;
                }
            } while (added);
            return grew;
        }

        /// <summary>
        /// Follow the recorded spawn chain from <paramref name="from"/> until it reaches a member or an also-parent.
        /// Bounded: a launch's chains are a few launchers deep, and a pid Windows reused would otherwise walk far.
        /// </summary>
        private bool ReachedKnown(uint from, Func<uint, uint?> recordedParent,
            IReadOnlyDictionary<uint, DateTime?>? alsoParents, out uint reached)
        {
            uint? hop = from;
            for (int hops = 0; hop is uint h && hops < 8; hops++)
            {
                if (_members.ContainsKey(h) || (alsoParents != null && alsoParents.ContainsKey(h))) { reached = h; return true; }
                hop = recordedParent(h);
            }
            reached = 0;
            return false;
        }
    }
}
