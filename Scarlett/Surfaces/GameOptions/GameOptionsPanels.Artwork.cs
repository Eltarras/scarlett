using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Surfaces.Themes;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    // A game's artwork: the art menu and pickers of ≡ Options, refreshing a game's art, and the one-time offer to fix Xbox
    // tile art.
    internal sealed partial class GameOptionsPanels
    {
        private void OpenArtMenu(Game g)
        {
            // Every page under it picks or resets the game's art: a theme preview opens none of them.
            if (ThemePreview.Holds(PreviewGate.SaveSetting)) return;
            var p = new PadPanel(PanelSide.Right, L10n.Get("ChangeArtwork"), g.Name);
            p.List.SetRows(new[]
            {
                new PadRow { Label = L10n.Get("Cover"), Detail = L10n.Get("LibraryGridAndHomePortraitTiles"), Glyph = "\uE8B9", Invoke = () => OpenArtPicker(g, ArtKind.Cover) },
                new PadRow { Label = L10n.Get("RectangleTile"), Detail = L10n.Get("WideAndExpandedTilesOnHome"), Glyph = "\uE8B9", Invoke = () => OpenArtPicker(g, ArtKind.Landscape) },
                new PadRow { Label = L10n.Get("Banner"), Detail = L10n.Get("HomeBackground"), Glyph = "\uE8B9", Invoke = () => OpenArtPicker(g, ArtKind.Hero) },
                new PadRow { Label = L10n.Get("Logo"), Detail = L10n.Get("TitleOnHome"), Glyph = "\uE8B9", Invoke = () => OpenArtPicker(g, ArtKind.Logo) },
                new PadRow { Label = L10n.Get("SquareTile"), Detail = L10n.Get("HomeRowInSquareAndFixedSquare"), Glyph = "\uE8B9", Invoke = () => OpenArtPicker(g, ArtKind.Square) },
                new PadRow { Label = L10n.Get("ResetAllToDefault"), Glyph = "\uE777", Invoke = () => { ArtworkService.Reset(g); _host.CloseAllPanels(); RefreshArt(g); } },
            });
            _host.OpenPanel(p);
        }

        private void OpenArtPicker(Game g, ArtKind kind)
        {
            var name = L10n.Get(kind switch { ArtKind.Cover => "Cover", ArtKind.Landscape => "RectangleTile", ArtKind.Hero => "Banner", ArtKind.Square => "SquareTile", _ => "Logo" });
            var grid = new CoverGrid { WidensWithScreen = true }; // a full-screen panel
            switch (kind)
            {
                case ArtKind.Cover: grid.SetAspectColumns(6, ArtworkService.CoverAspect); break;
                case ArtKind.Landscape: grid.SetAspectColumns(3, ArtworkService.LandscapeAspect); break;
                case ArtKind.Hero: grid.SetColumns(2, 500, 180); break;
                case ArtKind.Square: grid.SetAspectColumns(4, ArtworkService.TileAspect(kind)); break;
                default: grid.SetColumns(4, 240, 140); break;
            }
            var searchButton = new Button { Content = L10n.Get("SearchByGameName") };
            var ownButton = new Button { Content = L10n.Get("ArtworkOwnImage") };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(6, 0, 0, 8) };
            buttons.Children.Add(searchButton);
            buttons.Children.Add(ownButton);
            // Says when SteamGridDB wasn't part of the choices (no key, key turned down, no answer): otherwise the other
            // sources' art looks like everything there is.
            var sgdbNote = new TextBlock
            {
                FontSize = TypeRamp.BodySmall,
                Foreground = Palette.Paint(Palette.TextSecondary),
                TextWrapping = TextWrapping.WrapWholeWords,
                Margin = new Thickness(6, 0, 0, 8),
                Visibility = Visibility.Collapsed,
            };
            var head = new StackPanel();
            head.Children.Add(buttons);
            head.Children.Add(sgdbNote);
            var p = new PadPanel(PanelSide.Full, L10n.Format("ChooseA", name), g.Name) { Extra = head };
            p.SetBody(grid);
            p.SetHints(("A", L10n.Get("UseThis")), ("X", L10n.Get("ArtworkOwnImage")), ("Y", L10n.Get("Search")), ("B", L10n.Get("Back")));

            string? currentSearch = null;
            int searchRequest = 0;
            bool applying = false;
            void EditSearch()
            {
                if (!applying) OpenArtworkSearch(currentSearch ?? g.LookupName, query => _ = SearchAsync(query));
            }
            searchButton.Click += (_, _) => EditSearch();
            ownButton.Click += (_, _) => ChooseOwn();
            p.ExtraInput = b =>
            {
                if (b == PadButton.Y) { EditSearch(); return true; }
                if (b == PadButton.X) { ChooseOwn(); return true; }
                return b != PadButton.B && grid.Handle(b);
            };
            grid.Activated += async item =>
            {
                if (applying || item.Tag is not ArtChoice choice) return;
                applying = true;
                _host.ShowToast(L10n.Format("Applying0", name), NoticeKind.Working);
                var file = await ArtworkService.SetChoiceAsync(g, kind, choice.Url);
                applying = false;
                if (file == null) { _host.ShowToast(L10n.Get("CouldnTDownloadThatImage"), NoticeKind.Error); return; }
                if (_host.TopPanel == p) _host.CloseAllPanels();
                RefreshArtworkViews();
                _host.ShowToast(L10n.Get("ArtworkUpdated"));
            };
            _host.OpenPanel(p);
            _ = LoadChoicesAsync(null);

            // A picture of the player's own, from the controller's file browser, which opens in Pictures.
            void ChooseOwn()
            {
                if (applying) return;
                _addGame.BrowseForFile(L10n.Get("ArtworkOwnImage"), g.Name, OwnArt.Accepts, async (path, browser) =>
                {
                    if (applying) return;
                    applying = true;
                    _host.ShowToast(L10n.Format("Applying0", name), NoticeKind.Working);
                    var file = await ArtworkService.SetOwnAsync(g, kind, path);
                    applying = false;
                    if (file == null) { _host.ShowToast(L10n.Get("ArtworkOwnImageUnreadable"), NoticeKind.Error); return; }
                    if (_host.IsPanelOpen(browser)) _host.CloseAllPanels();
                    RefreshArtworkViews();
                    _host.ShowToast(L10n.Get("ArtworkUpdated"));
                }, Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), L10n.Get("UseThis"), pictures: true);
            }

            // SteamGridDB often has several games of one name or a like one (a remake, a sequel, a demo), and only the player
            // knows which is theirs: they choose, and get all of that game's art. The likeliest one's loads meanwhile.
            async Task SearchAsync(string? query)
            {
                if (query == null) { await LoadChoicesAsync(null); return; }
                int request = ++searchRequest;
                currentSearch = query;
                p.Title = query;
                grid.SetItems(Array.Empty<CoverItem>(), L10n.Get("LookingForArtwork"));
                sgdbNote.Visibility = Visibility.Collapsed;
                var games = new List<SgdbGame>();
                try { games = await ArtworkService.FindSgdbGamesAsync(query); }
                catch (Exception ex) { DebugLogger.Log($"[Art] game search failed: {ex.Message}"); }
                if (request != searchRequest || !_host.IsPanelOpen(p)) return;
                var likeliest = games.FirstOrDefault();
                _ = LoadChoicesAsync(query, likeliest);
                if (games.Count < 2 || _host.TopPanel != p) return;
                var list = new PadPanel(PanelSide.Right, "SteamGridDB", L10n.Get("ChooseTheGame"), 440);
                list.List.SetRows(games.Select(game => new PadRow
                {
                    Label = game.Name, Detail = game.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture), Glyph = "\uE7FC",
                    Invoke = () =>
                    {
                        _host.ClosePanel();
                        if (game != likeliest) _ = LoadChoicesAsync(query, game);
                    },
                }).ToList());
                list.SetHints(("A", L10n.Get("Select")), ("B", L10n.Get("Back")));
                _host.OpenPanel(list);
            }

            async Task LoadChoicesAsync(string? query, SgdbGame? game = null)
            {
                int request = ++searchRequest;
                currentSearch = query;
                p.Title = game?.Name ?? query ?? g.Name;
                grid.SetItems(Array.Empty<CoverItem>(), L10n.Get("LookingForArtwork"));
                sgdbNote.Visibility = Visibility.Collapsed;
                try
                {
                    // SteamGridDB's art comes a page at a time: the first shows at once, the rest goes below it. Leaving the
                    // loop (another search, another game chosen, the picker closed) stops the asking.
                    bool first = true;
                    await foreach (var (choices, sgdb) in ArtworkService.GetChoicesAsync(g, kind, game?.Name ?? query, game?.Id))
                    {
                        if (request != searchRequest || !_host.IsPanelOpen(p)) return;
                        if (!first) { grid.AddItems(choices.Select(Tile)); continue; }
                        first = false;
                        var note = sgdb switch
                        {
                            SgdbSearchState.NoKey => L10n.Get("ArtworkSgdbNoKey"),
                            SgdbSearchState.KeyRejected => L10n.Get("ArtworkSgdbKeyRejected"),
                            SgdbSearchState.Unreachable => L10n.Get("ArtworkSgdbUnreachable"),
                            _ => null,
                        };
                        sgdbNote.Text = note ?? "";
                        sgdbNote.Visibility = note == null ? Visibility.Collapsed : Visibility.Visible;
                        grid.SetItems(choices.Select(Tile), L10n.Get("NoArtworkFoundTryAnotherName"));
                    }
                }
                catch (Exception ex)
                {
                    DebugLogger.Log($"[Art] picker search failed: {ex.Message}");
                    if (request == searchRequest && _host.IsPanelOpen(p) && grid.Items.Count == 0)
                        grid.SetItems(Array.Empty<CoverItem>(), L10n.Get("CouldntLoadArtworkSearchAgain"));
                }
            }

            CoverItem Tile(ArtChoice choice) => new()
            {
                Tag = choice,
                Badge = choice.Label,
                Artwork = () => ArtworkService.GetUrlAsync(choice.ThumbUrl, ArtCacheNames.ForUrl(choice.ThumbUrl)),
                DecodeWidth = kind == ArtKind.Cover ? 300 : 600,
                ArtStretch = kind == ArtKind.Landscape || choice.CropToFill ? Stretch.UniformToFill : Stretch.Uniform,
            };
        }

        private void OpenArtworkSearch(string current, Action<string?> search, string? title = null, string? subtitle = null)
        {
            var box = new TextBox { Text = current, PlaceholderText = L10n.Get("GameName"), MaxLength = 180, IsSpellCheckEnabled = false };
            var p = new PadPanel(PanelSide.Right, title ?? L10n.Get("ArtworkSearch"), subtitle ?? L10n.Get("SearchByGameName"), 440) { Extra = box };
            void Submit(string? query)
            {
                _host.ClosePanel();
                search(SettingsStore.Clean(query));
            }
            void TypeTitle()
            {
                box.Focus(FocusState.Programmatic);
                box.SelectAll();
                OnScreenKeyboard.Show();
            }
            box.KeyDown += (_, e) =>
            {
                if (e.Key != Windows.System.VirtualKey.Enter || e.KeyStatus.WasKeyDown) return; // not the Enter still held from opening this
                e.Handled = true;
                Submit(box.Text);
            };
            p.Closed += OnScreenKeyboard.Hide;
            p.List.SetRows(new[]
            {
                new PadRow { Label = L10n.Get("Search"), Glyph = "\uE721", Invoke = () => Submit(box.Text) },
                new PadRow { Label = L10n.Get("TypeATitle"), Glyph = "\uE765", Invoke = TypeTitle },
                new PadRow { Label = L10n.Get("UseOriginalGame"), Glyph = "\uE777", Invoke = () => Submit(null) },
            });
            p.SetHints(("A", L10n.Get("Select")), ("B", L10n.Get("Back")));
            _host.OpenPanel(p);
            box.DispatcherQueue.TryEnqueue(TypeTitle);
        }

        internal void OfferArtworkRefresh()
        {
            long probe = FrameProbe.Stamp();
            try { OfferArtworkRefreshCore(); }
            finally { FrameProbe.AddWorkSince("queued:artwork-offer", probe); }
        }

        private void OfferArtworkRefreshCore()
        {
            var settings = SettingsStore.Data;
            if (!settings.OnboardingCompleted || settings.XboxArtworkUpdateSeen || !_host.ShellVisible
                || _host.ShowingTab != _homeSurface || _host.TopPanel != null || _tour.TourActive || _gamePage.IsOpen || _host.GameMenuOpen || _gamePage.Viewer.IsOpen
                || _launch.GameStarting || !GameSession.IsForeground(App.MainHwnd))
                return;
            var xboxGames = LibraryService.Games.Where(game => game.Source == GameSource.Xbox).ToArray();
            if (xboxGames.Length == 0) return;

            var panel = new PadPanel(PanelSide.Full, L10n.Get("ArtworkUpdate"), L10n.Get("FixXboxTileArtwork"))
            {
                Extra = new TextBlock
                {
                    Text = L10n.Get("XboxArtworkThatUsedOldTile"),
                    FontSize = TypeRamp.Subtitle,
                    TextWrapping = TextWrapping.WrapWholeWords,
                    Margin = new Thickness(16, 0, 16, 20),
                }
            };
            panel.Closed += () =>
            {
                settings.XboxArtworkUpdateSeen = true;
                SettingsStore.Save();
            };
            panel.List.SetRows(new[]
            {
                new PadRow { Label = L10n.Get("FixXboxArtwork"), Glyph = "\uE72C", Invoke = async () =>
                    {
                        _host.ClosePanel();
                        _host.ShowToast(L10n.Get("LookingForXboxArtworkThatFits"), NoticeKind.Working);
                        try
                        {
                            int updated = await ArtworkService.RefreshXboxTileArtAsync(xboxGames);
                            if (updated > 0) RefreshArtworkViews();
                            _host.ShowToast(updated switch
                            {
                                0 => L10n.Get("XboxArtworkNoReplacement"),
                                1 => L10n.Get("XboxArtworkUpdatedSingle"),
                                _ => L10n.Format("XboxArtworkUpdatedCount", updated),
                            });
                        }
                        catch (Exception ex)
                        {
                            DebugLogger.Log($"[Art] artwork refresh failed: {ex.Message}");
                            _host.ShowToast(L10n.Get("CouldnTRefreshXboxArtwork"), NoticeKind.Error);
                        }
                    } },
                new PadRow { Label = L10n.Get("KeepCurrentArtwork"), Glyph = "\uE73E", Invoke = _host.ClosePanel },
            }, 1);
            panel.SetHints(("A", L10n.Get("Select")), ("B", L10n.Get("KeepCurrent")));
            _host.OpenPanel(panel);
        }

        private void RefreshArt(Game game)
        {
            if (ThemePreview.Holds(PreviewGate.SaveSetting)) return;
            ArtworkService.Forget(game);
            RefreshArtworkViews();
            _host.ShowToast(L10n.Format("RefreshingArtworkFor0", game.Name));
        }

        private void RefreshArtworkViews()
        {
            _homeSurface.ForgetHeroArt();
            _homeSurface.RedrawQuickResume();
            _host.Rebuild();
            _gamePage.ReloadArt();
        }
    }
}
