using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>The window's list columns, which it sorts by.</summary>
    internal enum WindowColumn { Name, Store, Played, Last }

    /// <summary>What a line of the window's list is sorted by.</summary>
    internal readonly record struct WindowLine(string Name, string Store, long Played, long Last, bool Installed);

    /// <summary>How the window's list is ordered. No XAML, so it can be tested.</summary>
    internal static class WindowLibrary
    {
        /// <summary>Click on a column: sorted by it, or the other way round when it is already. Times start with the most and the latest.</summary>
        internal static (WindowColumn Column, bool Descending) Clicked(WindowColumn now, bool descending, WindowColumn clicked) =>
            clicked == now ? (now, !descending) : (clicked, clicked is WindowColumn.Played or WindowColumn.Last);

        /// <summary>The library's sort (Sort and filter in full screen) as the window's first one.</summary>
        internal static (WindowColumn Column, bool Descending) From(LibrarySort sort) => sort switch
        {
            LibrarySort.Recent => (WindowColumn.Last, true),
            LibrarySort.MostPlayed => (WindowColumn.Played, true),
            _ => (WindowColumn.Name, false),
        };

        /// <summary>Installed titles first, whatever the order, as in full screen; equal ones by name.</summary>
        internal static List<T> Sort<T>(IEnumerable<T> items, Func<T, WindowLine> line, WindowColumn column, bool descending)
        {
            var lines = items.Select(item => (Item: item, Line: line(item))).OrderByDescending(x => x.Line.Installed);
            var names = NameOrder.Comparer;
            var ordered = (column, descending) switch
            {
                (WindowColumn.Store, false) => lines.ThenBy(x => x.Line.Store, StringComparer.CurrentCultureIgnoreCase),
                (WindowColumn.Store, true) => lines.ThenByDescending(x => x.Line.Store, StringComparer.CurrentCultureIgnoreCase),
                (WindowColumn.Played, false) => lines.ThenBy(x => x.Line.Played),
                (WindowColumn.Played, true) => lines.ThenByDescending(x => x.Line.Played),
                (WindowColumn.Last, false) => lines.ThenBy(x => x.Line.Last),
                (WindowColumn.Last, true) => lines.ThenByDescending(x => x.Line.Last),
                (_, true) => lines.ThenByDescending(x => NameOrder.Key(x.Line.Name), names),
                _ => lines.ThenBy(x => NameOrder.Key(x.Line.Name), names),
            };
            return ordered.ThenBy(x => NameOrder.Key(x.Line.Name), names).Select(x => x.Item).ToList();
        }
    }
}
