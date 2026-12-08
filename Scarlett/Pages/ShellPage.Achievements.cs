using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Scarlett.Pages
{
    // What Library → Achievements opens: a game's achievements, and the newest unlocks across every game. Built from the
    // record of unlocks (PlayStats.Live.cs), so it shows without asking any store. The page itself is the Library's
    // (Surfaces/Library).
    public sealed partial class ShellPage
    {
        /// <summary>A game's list from the Achievements page. Epic's and Xbox's may still be on their way the first time they're asked for.</summary>
        private void OpenAchievementsFromLibrary(Game g)
        {
            if (PlayStats.Achievements(g) is { Count: > 0 }) OpenAchievements(g);
            else ShowToast(L10n.Get("AchievementsNotReady"));
        }

        /// <summary>The newest unlocks across every game, from the record. A opens that game's achievements.</summary>
        private void OpenRecentUnlocks()
        {
            var games = new Dictionary<string, Game>();
            foreach (var g in LibraryService.Games)
                if (PlayStats.AchievementKey(g) is string key) games.TryAdd(key, g);
            var recent = PlayStats.RecentUnlocks(100);
            var rows = new List<PadRow>();
            foreach (var u in recent)
            {
                games.TryGetValue(u.GameKey, out var game);
                rows.Add(new PadRow
                {
                    Label = u.Name,
                    Detail = L10n.Format("AchievementGameAndDate", u.GameName, u.When.LocalDateTime.ToString("d MMM yyyy", CultureInfo.CurrentCulture)),
                    Glyph = "", ImageUrl = u.IconUrl,
                    Invoke = game != null ? () => OpenAchievementsFromLibrary(game) : null,
                });
            }
            if (rows.Count == 0) rows.Add(new PadRow { Label = L10n.Get("NoUnlocksYet"), Detail = L10n.Get("NoUnlocksYetDescription"), Enabled = false });
            var p = new PadPanel(PanelSide.Right, L10n.Get("Achievements"), L10n.Get("RecentUnlocks"), 480);
            p.List.SetRows(rows);
            p.SetHints(("A", L10n.Get("Select")), ("B", L10n.Get("Back")));
            Push(p);
        }

        /// <summary>"12 / 50", with whole numbers as whole numbers.</summary>
        private static string AchievementProgress(Achievement a)
        {
            static string Number(double d) => d.ToString(Math.Abs(d - Math.Round(d)) < 0.005 ? "N0" : "N1", CultureInfo.CurrentCulture);
            return L10n.Format("AchievementProgress", Number(a.Current ?? 0), Number(a.Target ?? 0));
        }

        /// <summary>Scarlett's own toast, for an unlock while Scarlett is in front (the pop-up shows over games only).</summary>
        internal void ShowAchievementToast(string text) => ShowToast(text, ms: 4000);
    }
}
