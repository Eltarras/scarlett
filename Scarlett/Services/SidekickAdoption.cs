using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>
    /// When a sidekick's window may be taken for the game. A launcher that is going to start the game starts it:
    /// the window is taken only once it has been up a while with nothing started from it, and only when it looks
    /// like a game's own window — fills the screen, without an app frame, not maximised. A sidekick that starts
    /// something of its own in the meantime is a launcher, never the game: what it started is the next hop, the
    /// game or another launcher, and the launch follows that instead. Kept free of Windows calls so it can be
    /// tested; the monitor supplies the window's shape and the processes it knows.
    /// </summary>
    public sealed class SidekickAdoption
    {
        private readonly Dictionary<uint, DateTime> _windowUp = new();
        private readonly HashSet<uint> _refused = new();
        private readonly TimeSpan _quiet;

        /// <param name="quiet">
        /// How long the window must stay up, with nothing started from it, before it is taken for the game.
        /// </param>
        public SidekickAdoption(TimeSpan quiet) => _quiet = quiet;

        /// <summary>
        /// What a game's own window looks like: fills the screen, minus a taskbar's worth, with no app frame and not
        /// maximised. A launcher's windowed UI — a sign-in, a Play screen — is desktop-app UI however large, and a
        /// maximised window is an app's however frameless; neither is ever taken for the game.
        /// </summary>
        public static bool LooksLikeTheGame(int w, int h, int screenW, int screenH, bool appFrame, bool maximized) =>
            w >= screenW * 0.9 && h >= screenH * 0.9 && !appFrame && !maximized;

        /// <summary>
        /// Whether the sidekick started something of its own at or after <paramref name="since"/>: a process whose
        /// parent is it, as Windows recorded it live or through the lineage, that isn't a background helper. What it
        /// started before its window came up (its own workers, an updater) doesn't count — a window that is the game
        /// can start things too; what matters is a launcher going on to start the game.
        /// </summary>
        public static bool StartedSomething(IEnumerable<(uint Pid, uint Parent, uint? Recorded, string Name, DateTime? Started)> procs,
            uint pid, DateTime since, Func<string, bool> isHelper) =>
            procs.Any(p => p.Pid != pid && (p.Parent == pid || p.Recorded == pid) && !isHelper(p.Name)
                && p.Started is DateTime started && started >= since);

        /// <summary>The processes whose window is up and looks like the game's, to check for what they start.</summary>
        public IEnumerable<uint> Watching => _windowUp.Keys;

        /// <summary>When the sidekick's window first looked like the game's, if it ever has.</summary>
        public DateTime? FirstUp(uint pid) => _windowUp.TryGetValue(pid, out var at) ? at : null;

        /// <summary>Remember that the sidekick's window is up and looks like the game's; the first time it does.</summary>
        public void WindowUp(uint pid, DateTime now) => _windowUp.TryAdd(pid, now);

        /// <summary>The sidekick went on to start something of its own: it is a launcher, never the game. Not taken again.</summary>
        public void Refuse(uint pid) => _refused.Add(pid);

        public bool Refused(uint pid) => _refused.Contains(pid);

        /// <summary>
        /// One poll's worth of processes, as the monitor checks it each poll: a sidekick whose window is up that goes on
        /// to start something of its own is a launcher, never the game — refused for good, and the launch follows what it
        /// started instead. <paramref name="isHelper"/> rules out programs that are never part of a game (a crash
        /// reporter); what the sidekick started before its window came up doesn't count either — a window that is the
        /// game can start things too.
        /// </summary>
        public void Update(IEnumerable<(uint Pid, uint Parent, uint? Recorded, string Name, DateTime? Started)> procs, Func<string, bool> isHelper)
        {
            foreach (var pid in _windowUp.Keys.ToArray())
                if (_windowUp.TryGetValue(pid, out var at) && StartedSomething(procs, pid, at, isHelper))
                    _refused.Add(pid);
        }

        /// <summary>May the window be taken for the game now: up and game-like since long enough, and nothing refused.</summary>
        public bool QuietEnough(uint pid, DateTime now) =>
            !_refused.Contains(pid) && _windowUp.TryGetValue(pid, out var at) && now - at >= _quiet;
    }
}
