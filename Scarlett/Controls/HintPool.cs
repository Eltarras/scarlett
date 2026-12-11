using System;
using System.Collections.Generic;

namespace Scarlett.Controls
{
    /// <summary>
    /// The footer's button hints (a glyph and its words), kept once built. Every tab, and the cursor's place on it, brings
    /// its own set of hints, and building a hint's elements again for each (a keycap, a label and the panel holding them)
    /// was most of the footer's cost on a tab switch at low power. A hint asked for again is taken back as it was, words
    /// and all, so going back and forth between tabs builds nothing and sets no text.
    /// Up to <see cref="PerGlyph"/> hints are kept for each glyph. Past that, words keep changing (the Friends tab's "Play"
    /// and the friend's game, with every friend): a hint with that glyph changes only its words, the one already in that
    /// place if there is one (as the footer did before), else the least recently shown.
    /// Invalidation: <see cref="Clear"/> whenever what a hint looks like changes rather than what it says: the theme's
    /// colours, or the pad's button faces (a PlayStation "A" and an Xbox "A" are the same glyph here). The words come
    /// with each take, so a change of language only changes words.
    /// WinUI-free: <typeparamref name="T"/> is whatever holds one hint's elements.
    /// </summary>
    internal sealed class HintPool<T> where T : class
    {
        /// <summary>Hints kept per glyph: enough for every tab's words for it ("Play", "Open", "Play / Install", "Select"...).</summary>
        internal const int PerGlyph = 6;

        private sealed class Entry
        {
            public required string Glyph;
            public required string Label;
            public required T Item;
            /// <summary>The <see cref="Take"/> that last showed it; equal to the current one while a take is choosing.</summary>
            public long Used;
        }

        private readonly Func<string, string, T> _build;
        private readonly Action<T, string> _relabel;
        private readonly List<Entry> _entries = new();
        private List<Entry> _shown = new();
        private long _clock;

        /// <param name="build">Builds a hint's elements for a glyph and its words.</param>
        /// <param name="relabel">Changes a kept hint's words.</param>
        public HintPool(Func<string, string, T> build, Action<T, string> relabel)
        {
            _build = build;
            _relabel = relabel;
        }

        /// <summary>How many hints are kept, shown or not.</summary>
        public int Count => _entries.Count;

        /// <summary>The items for these hints, in their order: kept ones wherever possible, each item at most once.</summary>
        public IReadOnlyList<T> Take(IReadOnlyList<(string Glyph, string Label)> hints)
        {
            long now = ++_clock;
            var taken = new Entry?[hints.Count];

            // The same hint as before.
            for (int i = 0; i < hints.Count; i++)
                foreach (var e in _entries)
                    if (e.Used != now && e.Glyph == hints[i].Glyph && e.Label == hints[i].Label) { taken[i] = Use(e, now); break; }

            for (int i = 0; i < hints.Count; i++)
            {
                if (taken[i] != null) continue;
                var (glyph, label) = hints[i];
                int kept = 0;
                Entry? spare = null;
                foreach (var e in _entries)
                {
                    if (e.Glyph != glyph) continue;
                    kept++;
                    if (e.Used != now && (spare == null || e.Used < spare.Used)) spare = e;
                }
                // Room for one more with this glyph (or none to spare): a new one.
                if (kept < PerGlyph || spare == null)
                {
                    var made = new Entry { Glyph = glyph, Label = label, Item = _build(glyph, label), Used = now };
                    _entries.Add(made);
                    taken[i] = made;
                    continue;
                }
                // Words that keep changing: the one in that place takes them if it can, else the least recently shown.
                if (i < _shown.Count && _shown[i].Used != now && _shown[i].Glyph == glyph) spare = _shown[i];
                taken[i] = Relabel(Use(spare, now), label);
            }

            _shown = new List<Entry>(taken.Length);
            var items = new T[taken.Length];
            for (int i = 0; i < taken.Length; i++)
            {
                _shown.Add(taken[i]!);
                items[i] = taken[i]!.Item;
            }
            return items;
        }

        /// <summary>Forget every hint (their look changed); the next <see cref="Take"/> builds what it needs.</summary>
        public void Clear()
        {
            _entries.Clear();
            _shown.Clear();
        }

        private static Entry Use(Entry e, long now)
        {
            e.Used = now;
            return e;
        }

        private Entry Relabel(Entry e, string label)
        {
            if (e.Label != label)
            {
                e.Label = label;
                _relabel(e.Item, label);
            }
            return e;
        }
    }

    /// <summary>Changing a panel's children to a new order with as few removals and insertions as it takes.</summary>
    internal static class PanelOrder
    {
        /// <summary>
        /// Bring <paramref name="shown"/>, a copy of a panel's children, to <paramref name="target"/> (distinct items),
        /// telling the panel each step: children not wanted are removed, children kept stay where they can, and only items
        /// out of place are moved or inserted. Returns whether anything changed.
        /// </summary>
        public static bool Match<T>(List<T> shown, IReadOnlyList<T> target, Action<int> removeAt, Action<int, T> insert) where T : class
        {
            bool changed = false;
            for (int i = shown.Count - 1; i >= 0; i--)
            {
                if (IndexOf(target, shown[i]) >= 0) continue;
                removeAt(i);
                shown.RemoveAt(i);
                changed = true;
            }
            for (int i = 0; i < target.Count; i++)
            {
                if (i < shown.Count && ReferenceEquals(shown[i], target[i])) continue;
                int at = IndexOf(shown, target[i]);
                if (at >= 0)
                {
                    removeAt(at);
                    shown.RemoveAt(at);
                }
                insert(i, target[i]);
                shown.Insert(i, target[i]);
                changed = true;
            }
            return changed;
        }

        private static int IndexOf<T>(IReadOnlyList<T> list, T item) where T : class
        {
            for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], item)) return i;
            return -1;
        }
    }
}
