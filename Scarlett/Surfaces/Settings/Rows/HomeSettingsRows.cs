using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Theming;
using System;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Settings → Home: the look of Home, the tabs along the header and how many games Home's row shows, a group of rows
    /// each. Home, the Library and the header follow a change by themselves (setting.changed).
    /// </summary>
    internal sealed class HomeSettingsRows : SettingsRowsBase
    {
        public HomeSettingsRows(SettingsRowsContext context) : base(context) { }

        public override void Register()
        {
            AddCategory(SettingsViewModel.HomeId, rail: 0, hub: 0, () => new(L10n.Get("Home"), "\uE80F", HomeSummary));
            AddRows("home.look", SettingsViewModel.HomeId, 0, LookRows);
            AddRows("home.tabs", SettingsViewModel.HomeId, 100, TabRows);
            AddRows("home.jumpBackIn", SettingsViewModel.HomeId, 200, JumpBackInRows);
        }

        /// <summary>The look of Home, what its tiles and hero show, and the header's clock (home.look).</summary>
        private PadRow[] LookRows()
        {
            var d = SettingsStore.Data;
            return
            [
                PadRow.Section(L10n.Get("Look")),
                new() { Label = L10n.Get("Theme"), Glyph = "",
                    PreviewDetail = L10n.Get("ThemeDescription"),
                    Options = HomeTheme.All.Select(theme => theme.Title).ToArray(),
                    Selected = () => Array.IndexOf(HomeTheme.All, HomeTheme.FromId(d.HomeTileStyle)),
                    Choose = i => { d.HomeTileStyle = HomeTheme.All[i].Id; Saved(nameof(d.HomeTileStyle)); },
                    Preview = () => HomePreview(d.HomeQuickResume, HomeTheme.FromId(d.HomeTileStyle)),
                    PreviewOption = i => HomePreview(d.HomeQuickResume, HomeTheme.All[i]) },
                new() { Label = L10n.Get("GameLogos"), Glyph = "",
                    Detail = L10n.Get("GameLogosDescription"),
                    IsOn = () => !d.HideHomeGameLogos,
                    Adjust = _ => { d.HideHomeGameLogos = !d.HideHomeGameLogos; Saved(nameof(d.HideHomeGameLogos)); } },
                new() { Label = L10n.Get("HomeArtFit"), Glyph = "\uE91B",
                    Detail = L10n.Get("HomeArtFitDescription"),
                    Options = new[] { L10n.Get("HomeArtCrop"), L10n.Get("HomeArtWhole") },
                    Selected = () => d.HomeArtWhole ? 1 : 0,
                    Choose = i => { d.HomeArtWhole = i == 1; Saved(nameof(d.HomeArtWhole)); } },
                new() { Label = L10n.Get("MinimalUi"), Glyph = "",
                    Detail = L10n.Get("MinimalUiDescription"),
                    IsOn = () => d.MinimalHomeUi,
                    Adjust = _ => { d.MinimalHomeUi = !d.MinimalHomeUi; Saved(nameof(d.MinimalHomeUi)); } },
                new() { Label = L10n.Get("TimePlayedAndAchievements"), Glyph = "",
                    PreviewDetail = L10n.Get("TimePlayedAndAchievementsDescription"),
                    IsOn = () => !d.HidePlayStats,
                    Adjust = _ => { d.HidePlayStats = !d.HidePlayStats; Saved(nameof(d.HidePlayStats)); Settings.Rebuild(); } },
                .. AchievementPopupRows(),
                new() { Label = L10n.Get("Clock"), Glyph = "", Detail = L10n.Get("ChooseTheTimeFormatInTheLauncherHeader"),
                    Options = new[] { L10n.Get("Text12Hour"), L10n.Get("Text24Hour") },
                    Selected = () => d.Clock24h ? 1 : 0,
                    Choose = i => { d.Clock24h = i == 1; Saved(nameof(d.Clock24h)); } },
            ];
        }

        /// <summary>The tabs that can be hidden (home.tabs).</summary>
        private PadRow[] TabRows()
        {
            var d = SettingsStore.Data;
            return
            [
                PadRow.Section(L10n.Get("Tabs")),
                new() { Label = L10n.Get("GamePassPage"), Glyph = "",
                    IsOn = () => !d.HideGamePass, Adjust = _ => { d.HideGamePass = !d.HideGamePass; Saved(nameof(d.HideGamePass)); } },
                new() { Label = L10n.Get("StorePage"), Glyph = "",
                    IsOn = () => !d.HideStore, Adjust = _ => { d.HideStore = !d.HideStore; Saved(nameof(d.HideStore)); } },
                new() { Label = L10n.Get("FriendsPage"), Glyph = "",
                    IsOn = () => !d.HideFriends, Adjust = _ => { d.HideFriends = !d.HideFriends; Saved(nameof(d.HideFriends)); } },
            ];
        }

        /// <summary>How many games Home's row shows (home.jumpBackIn).</summary>
        private PadRow[] JumpBackInRows()
        {
            var d = SettingsStore.Data;
            return
            [
                PadRow.Section(L10n.Get("JumpBackIn")),
                new() { Label = L10n.Get("GamesShown"), Glyph = "", Detail = L10n.Get("GamesShownDescription"), Stepper = true,
                    Value = () => d.RecentCount.ToString(),
                    Adjust = dir => { d.RecentCount = Math.Clamp(d.RecentCount + dir, 3, 30); Saved(nameof(d.RecentCount)); } },
            ];
        }

        /// <summary>
        /// Achievement pop-ups, under Time played and achievements, and only while those are shown: with them hidden
        /// there are no pop-ups either. The default leaves them to the store where it shows its own (Steam's overlay, the
        /// Epic launcher's), so only Epic games started through Legendary get Scarlett's.
        /// </summary>
        private PadRow[] AchievementPopupRows()
        {
            var d = SettingsStore.Data;
            if (d.HidePlayStats) return [];
            var modes = AchievementPopupRule.Modes;
            return
            [
                new() { Label = L10n.Get("AchievementPopups"), Glyph = "\uEA8F", Indent = true,
                    Detail = L10n.Get("AchievementPopupsDescription"),
                    Options = new[] { L10n.Get("Off"), L10n.Get("AchievementPopupsAuto"), L10n.Get("AchievementPopupsAlways") },
                    Selected = () => Array.IndexOf(modes, AchievementPopupRule.ModeFor(d.AchievementPopups)),
                    Choose = i => { d.AchievementPopups = modes[i]; Saved(nameof(d.AchievementPopups)); } },
                // Style and position only while there are pop-ups to show.
                .. (AchievementPopupRule.ModeFor(d.AchievementPopups) == AchievementPopupRule.Off ? [] : AchievementPopupLookRows()),
            ];
        }

        private PadRow[] AchievementPopupLookRows()
        {
            var d = SettingsStore.Data;
            var styles = AchievementPopupLook.Styles;
            var positions = AchievementPopupLook.Positions;
            return
            [
                new() { Label = L10n.Get("AchievementPopupStyle"), Glyph = "\uE771", Indent = true,
                    Options = new[] { L10n.Get("AchievementPopupCapsule"), L10n.Get("AchievementPopupCard"), L10n.Get("AchievementPopupChip"), L10n.Get("AchievementPopupTile") },
                    Selected = () => Array.IndexOf(styles, AchievementPopupLook.StyleFor(d.AchievementPopupStyle)),
                    Choose = i => { d.AchievementPopupStyle = styles[i]; SettingsStore.Save(); } },
                new() { Label = L10n.Get("AchievementPopupPosition"), Glyph = "\uE8A0", Indent = true,
                    Options = new[] { L10n.Get("TopLeft"), L10n.Get("Top"), L10n.Get("TopRight"), L10n.Get("BottomLeft"), L10n.Get("Bottom"), L10n.Get("BottomRight") },
                    Selected = () => Array.IndexOf(positions, AchievementPopupLook.PositionFor(d.AchievementPopupPosition)),
                    Choose = i => { d.AchievementPopupPosition = positions[i]; SettingsStore.Save(); } },
            ];
        }

        /// <summary>"Square · 10 games".</summary>
        private static string HomeSummary()
        {
            var d = SettingsStore.Data;
            return $"{HomeTheme.FromId(d.HomeTileStyle).Title} · {L10n.Format("GameCount", d.RecentCount)}";
        }

        /// <summary>The Home mock-up for Theme and Position, with this layout and theme and the tabs as they are set now.</summary>
        internal static Viewbox HomePreview(string layout, HomeTheme theme)
        {
            var d = SettingsStore.Data;
            return ShellPreview.Home(layout, theme, gamePass: !d.HideGamePass, store: !d.HideStore, friends: !d.HideFriends);
        }
    }
}
