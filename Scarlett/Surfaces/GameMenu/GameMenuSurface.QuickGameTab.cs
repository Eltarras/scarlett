using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Quick access's Game tab: the full menu's Game tab laid out for a narrow column, doing what it does with the same
    /// commands, questions and messages (MenuGoHome's Quick access form, MenuSuspend, MenuAskClose, MenuSwitchTo,
    /// AskKillSuspended). Its parts, each built on its own and knowing nothing of the others' insides (as
    /// docs/layout-renderer.md cuts a screen into parts): the game's header, its actions (the Resume bar, then a tile for
    /// each other button the model offers), and the list of games to switch to with the memory they hold. Built only
    /// while the tab shows, with no timer of its own: the header's status line is the menu's, kept current by its state.
    /// </summary>
    internal sealed partial class GameMenuSurface
    {
        /// <summary>A Game tab button's icon and name, by its ID: the full menu's tiles and Quick access's draw it the same.</summary>
        private static (string Glyph, string Label) GameActionLook(string id) => id switch
        {
            GameMenuViewModel.Home => ("", L10n.Get("Home")),
            GameMenuViewModel.Suspend => ("", L10n.Get("Suspend")),
            GameMenuViewModel.CloseGame => ("", L10n.Get("CloseGame")),
            _ => ("", L10n.Get("Resume")),
        };

        /// <summary>
        /// The Game tab in Quick access: header, actions and Switch to, one under the other across the sidebar's list
        /// width, scrolling when they don't fit. The cursor starts on Resume.
        /// </summary>
        private void BuildQuickGameTab()
        {
            var column = new StackPanel
            {
                Spacing = BoardCardGap, Width = MenuListWidth, HorizontalAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(0, SettingsTopPad, 0, SidebarInset),
            };
            _menuList = column; // follows the sidebar's width (FitMenuList)
            column.Children.Add(QuickGameHeader());
            column.Children.Add(QuickGameActions());
            var others = _model.SwitchTargets(_menuGame?.Key ?? "");
            if (others.Count > 0) column.Children.Add(QuickSwitchList(others));
            _menuBody!.Children.Add(new ScrollViewer { Content = column, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
        }

        /// <summary>
        /// The header part: the game's art across the sidebar with its name and status line over the art's darkened foot
        /// (QuickGameBanner), or just the two lines where there is no art to show (what is in front isn't a library game,
        /// or its art isn't on disk). The status line, running · playing for · FPS, is kept current by ApplyMenuState.
        /// </summary>
        private FrameworkElement QuickGameHeader()
        {
            string? art = _menuGame is { } game ? game.LocalHero ?? game.LocalLandscape ?? game.LocalCover : null;
            bool banner = art != null && ClipSheet.ArtBrush(art, QuickBannerPixels) != null;
            var title = new TextBlock
            {
                Text = _menuGame?.Name ?? L10n.Get("QuickAccessNoGame"), FontSize = banner ? TypeRamp.Title : TypeRamp.TitleLarge, FontWeight = TypeRamp.DisplayWeight,
                TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2, TextWrapping = TextWrapping.WrapWholeWords,
            };
            var status = new TextBlock { FontSize = TypeRamp.Body, Foreground = Paint(Palette.TextBody), Text = MenuStatusLine(), TextTrimming = TextTrimming.CharacterEllipsis };
            _menuLiveStatus = status;
            var words = new StackPanel { Spacing = Shape.RingGap, Children = { title, status } };
            if (banner) return QuickGameBanner(art!, words);
            words.Margin = new Thickness(Shape.RadiusSmall, 0, Shape.RadiusSmall, 0);
            return words;
        }

        // The banner's art is decoded for the sidebar at its widest, at twice the units for a sharp picture on a dense screen.
        private static int QuickBannerPixels => (int)(SidebarMaxWidth * 2);

        /// <summary>
        /// The banner part: <paramref name="art"/> filling a rounded card, darkened towards its foot so
        /// <paramref name="words"/> read over any picture, with the tiles' hairline edge.
        /// </summary>
        private static Border QuickGameBanner(string art, FrameworkElement words)
        {
            var shade = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(0, 1) };
            shade.GradientStops.Add(new GradientStop { Color = Palette.ShadeAt(0), Offset = 0 });
            shade.GradientStops.Add(new GradientStop { Color = Palette.ShadeAt(Theming.Opacity.Half), Offset = 0.6 });
            shade.GradientStops.Add(new GradientStop { Color = Palette.ShadeAt(Theming.Opacity.Badge), Offset = 1 });
            words.VerticalAlignment = VerticalAlignment.Bottom;
            return new Border
            {
                Height = Metrics.GameMenu.QuickBannerHeight, CornerRadius = Shape.CornerXL, Background = ClipSheet.ArtBrush(art, QuickBannerPixels),
                BorderBrush = Paint(MenuTileEdge), BorderThickness = new Thickness(1),
                // The shade is a child with the card's corners, so it stays inside them.
                Child = new Border { CornerRadius = Shape.CornerXL, Background = shade, Padding = new Thickness(CardPadX, 0, CardPadX, Shape.RadiusMedium), Child = words },
            };
        }

        /// <summary>
        /// The actions part: Resume across the top (A closes the sidebar and the game is in front again), then the model's
        /// other buttons as tiles side by side (Home, Suspend and Close game over a library game; Home alone otherwise).
        /// </summary>
        private FrameworkElement QuickGameActions()
        {
            var actions = _model.Actions;
            var tiles = actions.Where(id => id != GameMenuViewModel.Resume).ToList();
            var grid = new Grid { RowSpacing = QuickTileGap, ColumnSpacing = QuickTileGap };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < Math.Max(1, tiles.Count); c++) grid.ColumnDefinitions.Add(new ColumnDefinition());

            if (actions.Contains(GameMenuViewModel.Resume))
            {
                var dark = Paint(Palette.TextOnAccent);
                var resume = new Border
                {
                    Height = ResumeHeight, CornerRadius = Shape.CornerXL, Padding = new Thickness(CardPadX, 0, CardPadX, 0), Background = Palette.AccentBrush,
                    Child = new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = QuickTileGap, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            KeyGlyph("A", dark),
                            new TextBlock { Text = L10n.Get("Resume"), FontSize = TypeRamp.TitleSmall, FontWeight = TypeRamp.Bold, Foreground = dark, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
                        },
                    },
                };
                Grid.SetColumnSpan(resume, Math.Max(1, tiles.Count));
                grid.Children.Add(resume);
                AddItem(resume, 0, 0, () => _model.Run(GameMenuViewModel.Resume));
            }

            for (int i = 0; i < tiles.Count; i++)
            {
                var id = tiles[i];
                var (glyph, label) = GameActionLook(id);
                var tile = new Border
                {
                    Height = QuickTileHeight, CornerRadius = Shape.CornerXL, Padding = new Thickness(Shape.RadiusMedium), Background = TileFill,
                    Child = new StackPanel
                    {
                        Spacing = Shape.RadiusSmall, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new FontIcon { Glyph = glyph, FontSize = TypeRamp.Title, HorizontalAlignment = HorizontalAlignment.Center },
                            new TextBlock { Text = label, FontSize = TypeRamp.BodySmall, FontWeight = TypeRamp.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
                        },
                    },
                };
                Grid.SetRow(tile, 1);
                Grid.SetColumn(tile, i);
                grid.Children.Add(tile);
                AddItem(tile, 1, i, () => _model.Run(id)).Idle = Paint(MenuTileEdge);
            }
            return grid;
        }

        /// <summary>
        /// The Switch to part: its heading (with "X  Close suspended game" while the cursor is on one of its games), a row
        /// for each game frozen by Quick Resume, latest first (the game's art, its name and how long ago it was
        /// suspended), and the memory they hold. A switches to the game as the full menu's shelf does, suspending the one
        /// in front first if the setting says so; X force closes it after the full menu's question (Y is Full menu here).
        /// No gameplay clips: a still picture, so nothing plays beside the game.
        /// </summary>
        private FrameworkElement QuickSwitchList(List<SuspendedGame> others)
        {
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new TextBlock
            {
                Text = L10n.Get("SwitchToHeading"), FontSize = TypeRamp.BodySmall, FontWeight = TypeRamp.Bold, CharacterSpacing = TypeRamp.OverlineSpacing,
                Foreground = Paint(MenuMuted), VerticalAlignment = VerticalAlignment.Center,
            });
            var closeHint = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = Shape.RadiusSmall, Visibility = Visibility.Collapsed,
                Children = { PadPanel.Glyph("X"), new TextBlock { Text = L10n.Get("CloseSuspendedGame"), FontSize = TypeRamp.Label, Foreground = Paint(MenuMuted), VerticalAlignment = VerticalAlignment.Center } },
            };
            Grid.SetColumn(closeHint, 1);
            head.Children.Add(closeHint);
            _menuCloseHint = closeHint;

            var list = new StackPanel { Spacing = QuickTileGap, Children = { head } };
            int row = 2;
            foreach (var other in others)
            {
                var el = QuickSwitchRow(other);
                list.Children.Add(el);
                var key = other.Key;
                var item = AddItem(el, row++, 0, () => _model.Run(GameMenuViewModel.SwitchTo, key));
                item.Suspended = other;
                item.Idle = Paint(MenuTileEdge);
            }

            long held = QuickResume.Games.Sum(x => x.CommitBytes);
            if (held > 0)
                list.Children.Add(new TextBlock
                {
                    Text = L10n.Format("Text000GBHeldBySuspendedGames", held / 1073741824.0),
                    FontSize = TypeRamp.BodySmall, Foreground = Paint(MenuMuted), Margin = new Thickness(Shape.RadiusSmall, 0, Shape.RadiusSmall, 0),
                });
            return list;
        }

        /// <summary>One game in the Switch to list: its picture (the art on disk, or Scarlett's copy, as the shelf's cards get it), name and "Suspended … ago".</summary>
        private Border QuickSwitchRow(SuspendedGame other)
        {
            var game = LibraryService.Games.FirstOrDefault(x => x.Key == other.Key);
            string? art = game?.LocalLandscape ?? game?.LocalHero ?? game?.LocalCover;
            var thumb = new Border
            {
                Height = ResumeHeight, Width = Math.Round(ResumeHeight * 16 / 9), CornerRadius = Shape.CornerLarge,
                Background = art != null ? ClipSheet.ArtBrush(art) : null,
            };
            // Under the picture: a game mark on a faint tile, seen while there is no picture (none yet, or its file is gone).
            var picture = new Grid
            {
                Children =
                {
                    new Border
                    {
                        CornerRadius = Shape.CornerLarge, Background = Paint(Palette.LightAt(Theming.Opacity.Subtle)),
                        Child = new FontIcon { Glyph = "\uE7FC" /* Game */, FontSize = TypeRamp.Title, Foreground = Paint(MenuMuted) },
                    },
                    thumb,
                },
            };
            if (art == null && game != null) _ = FillCardArtAsync(thumb, game);

            var words = new StackPanel
            {
                Spacing = Shape.RingGap, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = other.Name, FontSize = TypeRamp.BodyLarge, FontWeight = TypeRamp.Bold, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = L10n.Format("Suspended0Ago", Duration(DateTime.Now - other.At)), FontSize = TypeRamp.Label, Foreground = Paint(MenuMuted), TextTrimming = TextTrimming.CharacterEllipsis },
                },
            };
            var g = new Grid { ColumnSpacing = QuickTileGap };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(picture);
            Grid.SetColumn(words, 1);
            g.Children.Add(words);
            return new Border { CornerRadius = Shape.CornerXL, Padding = new Thickness(Shape.RadiusMedium), Background = TileFill, Child = g };
        }
    }
}
