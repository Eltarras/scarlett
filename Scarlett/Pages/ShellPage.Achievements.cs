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
    // Library → Achievements: the games you've unlocked achievements in, the latest first, with how far along each is,
    // and the newest unlocks across them. Built from the record of unlocks (PlayStats.Live.cs), so it shows without
    // asking any store.
    public sealed partial class ShellPage
    {
        /// <summary>A game's tile on the Achievements page.</summary>
        private sealed record AchievementTile(Game Game);

        private const string RecentUnlocksTag = "achievements:recent";

        /// <summary>The record's games that are in the library (for their art and their achievement list), the latest first.</summary>
        private static List<(Game Game, AchievementGameSummary Summary)> AchievementGamesInLibrary()
        {
            var byKey = new Dictionary<string, Game>();
            foreach (var g in LibraryService.Games)
                if (PlayStats.AchievementKey(g) is string key) byKey.TryAdd(key, g);
            var shown = new List<(Game, AchievementGameSummary)>();
            var seen = new HashSet<string>();
            foreach (var s in PlayStats.AchievementGames())
                if (byKey.TryGetValue(s.GameKey, out var g) && seen.Add(s.GameKey)) shown.Add((g, s));
            return shown;
        }

        /// <summary>The page's tiles: Recent unlocks first, then each game with its count of unlocked achievements.</summary>
        private int AddAchievementTiles(List<CoverItem> items, List<(Game Game, AchievementGameSummary Summary)> games, string query)
        {
            if (query.Length == 0)
                items.Add(new CoverItem { Title = L10n.Get("RecentUnlocks"), Icon = "", Tag = RecentUnlocksTag });
            int count = 0;
            foreach (var (g, s) in games)
            {
                if (!LibraryCatalog.MatchesSearch(g.Name, query)) continue;
                items.Add(new CoverItem
                {
                    Title = g.Name, Tag = new AchievementTile(g),
                    Badge = s.Total > 0 ? L10n.Format("AchievementsCount", s.Unlocked, s.Total) : L10n.Format("Unlocked0", s.Unlocked),
                    Artwork = () => CoverArtAsync(g),
                });
                count++;
            }
            return count;
        }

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
