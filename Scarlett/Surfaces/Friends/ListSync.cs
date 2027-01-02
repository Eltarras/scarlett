using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Brings a list that is on screen to what it should show, line by line: what stays keeps its place on screen, where a
    /// new list would scroll back to the top. No XAML, so it can be tested.
    /// </summary>
    internal static class ListSync
    {
        /// <param name="id">What makes two lines the same one; different for every line of a list.</param>
        /// <param name="update">Brings a line that stays (the first) up to date with the one wanted (the second).</param>
        internal static void Match<T>(ObservableCollection<T> shown, IReadOnlyList<T> wanted, Func<T, string> id, Action<T, T> update)
        {
            var ids = wanted.Select(id).ToHashSet(StringComparer.Ordinal);
            for (int i = shown.Count - 1; i >= 0; i--)
                if (!ids.Contains(id(shown[i]))) shown.RemoveAt(i);
            for (int i = 0; i < wanted.Count; i++)
            {
                string key = id(wanted[i]);
                int at = i;
                while (at < shown.Count && id(shown[at]) != key) at++;
                if (at == shown.Count) { shown.Insert(i, wanted[i]); continue; }
                if (at != i) shown.Move(at, i);
                update(shown[i], wanted[i]);
            }
            while (shown.Count > wanted.Count) shown.RemoveAt(shown.Count - 1);
        }
    }
}
