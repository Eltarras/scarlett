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

        /// <summary>The kinds of art in the picker, in the order of the art menu.</summary>
        private static readonly ArtKind[] PickerKinds = { ArtKind.Cover, ArtKind.Landscape, ArtKind.Hero, ArtKind.Logo, ArtKind.Square };

        private static string KindName(ArtKind kind) =>
            L10n.Get(kind switch { ArtKind.Cover => "Cover", ArtKind.Landscape => "RectangleTile", ArtKind.Hero => "Banner", ArtKind.Square => "SquareTile", _ => "Logo" });

        /// <summary>
        /// The artwork picker: the game's original art, the picture in use and what the sources have, for one kind at a time.
        /// It stays open after a pick, and LB and RB go to the other kinds, so all of a game's art can be changed in one go.
        /// </summary>
        private void OpenArtPicker(Game g, ArtKind kind)
        {
            var grid = new CoverGrid { WidensWithScreen = true }; // a full-screen panel
            var searchButton = new Button { Content = L10n.Get("SearchByGameName") };
            var ownButton = new Button { Content = L10n.Get("ArtworkOwnImage") };
            // Beside the buttons, so the tiles stay where they are when it comes and goes: the picker is looking, found
            // nothing, or couldn't.
            var status = new TextBlock
            {
                FontSize = TypeRamp.BodySmall,
                Foreground = Palette.Paint(Palette.TextSecondary),
                TextWrapping = TextWrapping.WrapWholeWords,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
            };
            var buttons = new Grid { ColumnSpacing = 8, Margin = new Thickness(6, 0, 0, 8) };
            foreach (var width in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) }) buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            Grid.SetColumn(ownButton, 1);
            Grid.SetColumn(status, 2);
            buttons.Children.Add(searchButton);
            buttons.Children.Add(ownButton);
            buttons.Children.Add(status);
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
            var p = new PadPanel(PanelSide.Full, "", g.Name) { Extra = head };
            p.SetBody(grid);
            p.SetHints(("A", L10n.Get("UseThis")), ("X", L10n.Get("ArtworkOwnImage")), ("Y", L10n.Get("Search")), ("B", L10n.Get("Back")));

            // What was searched for stays when going to another kind: the game chosen has the art for that one too.
            string? currentSearch = null;
            SgdbGame? currentGame = null;
            bool foundName = false; // "Use original game" was chosen: the game goes by the name it was found under
            int searchRequest = 0;
            var sources = new Dictionary<string, string>(StringComparer.Ordinal); // a picture's source, also for one picked before
            var kindMarks = new List<Action>(); // each kind in the strip, drawn as the one shown or not
            void EditSearch() => OpenArtworkSearch(currentSearch ?? (foundName ? g.FoundName : g.LookupName), query => _ = SearchAsync(query));
            searchButton.Click += (_, _) => EditSearch();
            ownButton.Click += (_, _) => ChooseOwn();
            p.ExtraInput = b =>
            {
                switch (b)
                {
                    case PadButton.Y: EditSearch(); return true;
                    case PadButton.X: ChooseOwn(); return true;
                    case PadButton.LB or PadButton.RB:
                        int step = b == PadButton.LB ? PickerKinds.Length - 1 : 1; // round and round, as in Settings
                        ShowKind(PickerKinds[(Array.IndexOf(PickerKinds, kind) + step) % PickerKinds.Length]);
                        return true;
                    default: return b != PadButton.B && grid.Handle(b);
                }
            };
            grid.Activated += async item =>
            {
                if (item.Tag is not ArtTile tile) return;
                var of = kind;
                _host.ShowToast(L10n.Format("Applying0", KindName(of)), NoticeKind.Working);
                Picked(of, await ArtworkService.SetPickAsync(g, of, tile.Pick), L10n.Get("CouldnTDownloadThatImage"));
            };
            head.Children.Insert(0, KindStrip());
            _host.OpenPanel(p);
            ShowKind(kind, passing: false);

            // The art can be of a kind left meanwhile, or the picker closed: it is in use all the same.
            void Picked(ArtKind of, ArtPickResult result, string failed, bool goThere = false)
            {
                if (result == ArtPickResult.Overtaken) return; // the pick made since says how it went
                if (result == ArtPickResult.Failed) { _host.ShowToast(failed, NoticeKind.Error); return; }
                if (of == kind && _host.IsPanelOpen(p)) ShowInUse(goThere);
                RefreshArtworkViews();
                _host.ShowToast(L10n.Get("ArtworkUpdated"));
            }

            // A picture of the player's own, from the controller's file browser, which opens in Pictures.
            void ChooseOwn()
            {
                var of = kind;
                _addGame.BrowseForFile(L10n.Get("ArtworkOwnImage"), g.Name, OwnArt.Accepts, async (path, browser) =>
                {
                    _host.ShowToast(L10n.Format("Applying0", KindName(of)), NoticeKind.Working);
                    var result = await ArtworkService.SetOwnAsync(g, of, path);
                    bool back = result == ArtPickResult.InUse && _host.TopPanel == browser;
                    if (back) _host.ClosePanel();
                    Picked(of, result, L10n.Get("ArtworkOwnImageUnreadable"), goThere: back);
                }, Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), L10n.Get("UseThis"), pictures: true);
            }

            // passing: perhaps on the way to another one with LB and RB, so nothing is asked until the picker stays on it.
            void ShowKind(ArtKind next, bool passing = true)
            {
                kind = next;
                p.Eyebrow = L10n.Format("ChooseA", KindName(kind));
                kindMarks.ForEach(mark => mark());
                grid.SetItems(Array.Empty<CoverItem>(), ""); // the other kind's tiles have another shape
                switch (kind)
                {
                    case ArtKind.Cover: grid.SetAspectColumns(6, ArtworkService.CoverAspect); break;
                    case ArtKind.Landscape: grid.SetAspectColumns(3, ArtworkService.LandscapeAspect); break;
                    case ArtKind.Hero: grid.SetColumns(2, 500, 180); break;
                    case ArtKind.Square: grid.SetAspectColumns(4, ArtworkService.TileAspect(kind)); break;
                    default: grid.SetColumns(4, 240, 140); break;
                }
                _ = LoadChoicesAsync(currentSearch, currentGame, passing);
            }

            // SteamGridDB often has several games of one name or a like one (a remake, a sequel, a demo), and only the player
            // knows which is theirs: they choose, and get all of that game's art. The likeliest one's loads meanwhile.
            async Task SearchAsync(string? query)
            {
                foundName = query == null;
                if (query == null) { await LoadChoicesAsync(null); return; }
                int request = StartLooking(query);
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

            // The original and the picture in use are there at once; what is found goes below them.
            int StartLooking(string? query, SgdbGame? game = null)
            {
                currentSearch = query;
                currentGame = game;
                p.Title = game?.Name ?? query ?? g.Name;
                status.Text = L10n.Get("LookingForArtwork");
                sgdbNote.Visibility = Visibility.Collapsed;
                var pick = ArtworkService.PickOf(g, kind);
                var first = ArtTiles.First(pick);
                if (!Tiles().SequenceEqual(first)) grid.SetItems(first.Select(Tile), "", first[^1]);
                MarkInUse(pick);
                return ++searchRequest;
            }

            async Task LoadChoicesAsync(string? query, SgdbGame? game = null, bool passing = false)
            {
                int request = StartLooking(query, game);
                var of = kind;
                bool found = false;
                try
                {
                    if (passing) await Task.Delay(300);
                    if (request != searchRequest) return;
                    // SteamGridDB's art comes a page at a time: the first shows at once, the rest goes below it. Leaving the
                    // loop (another search, another game or kind chosen, the picker closed) stops the asking.
                    bool first = true;
                    await foreach (var (choices, sgdb) in ArtworkService.GetChoicesAsync(g, of, game?.Name ?? query, game?.Id, foundName))
                    {
                        if (request != searchRequest || !_host.IsPanelOpen(p)) return;
                        found |= choices.Count > 0;
                        foreach (var choice in choices) sources[choice.Url] = choice.Label;
                        grid.AddItems(ArtTiles.More(Tiles(), choices).Select(Tile));
                        MarkInUse(ArtworkService.PickOf(g, of));
                        if (!first) continue;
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
                        status.Text = found ? "" : L10n.Get("NoArtworkFoundTryAnotherName");
                    }
                }
                catch (Exception ex)
                {
                    DebugLogger.Log($"[Art] picker search failed: {ex.Message}");
                    if (request == searchRequest && !found) status.Text = L10n.Get("CouldntLoadArtworkSearchAgain");
                }
            }

            IEnumerable<ArtTile> Tiles() => grid.Items.Select(item => (ArtTile)item.Tag!);

            // The tiles stay as they are, but for a picture of the player's own, which comes and goes with its use.
            void ShowInUse(bool goThere)
            {
                var pick = ArtworkService.PickOf(g, kind);
                var tiles = ArtTiles.AfterPick(Tiles(), pick);
                if (!Tiles().SequenceEqual(tiles))
                {
                    var there = grid.Items.ToDictionary(item => (ArtTile)item.Tag!);
                    grid.SetItems(tiles.Select(tile => there.GetValueOrDefault(tile) ?? Tile(tile)).ToList(), "",
                        goThere ? tiles.First(tile => tile.Pick == pick) : grid.Current?.Tag);
                }
                MarkInUse(pick);
            }

            void MarkInUse(string? pick)
            {
                foreach (var item in grid.Items)
                {
                    var tile = (ArtTile)item.Tag!;
                    string source = tile.Pick == null ? L10n.Get("ArtworkOriginal") : OwnArt.NameOf(tile.Pick) != null ? L10n.Get("ArtworkOwn") : sources.GetValueOrDefault(tile.Pick, "");
                    item.Marked = tile.Pick == pick;
                    item.Badge = !item.Marked ? source : source.Length == 0 ? L10n.Get("ArtworkInUse") : $"{L10n.Get("ArtworkInUse")} · {source}";
                }
            }

            CoverItem Tile(ArtTile tile)
            {
                var of = kind;
                return new()
                {
                    Tag = tile,
                    Title = tile.Choice == null ? g.Name : "", // a game without art of this kind shows its name instead
                    TitleWithoutArtOnly = true,
                    Artwork = () => tile.Choice is { } choice ? ArtworkService.GetUrlAsync(choice.ThumbUrl, ArtCacheNames.ForUrl(choice.ThumbUrl))
                        : tile.Pick is { } pick ? ArtworkService.PickedAsync(pick) : ArtworkService.GetOriginalAsync(g, of),
                    DecodeWidth = of == ArtKind.Cover ? 300 : 600,
                    ArtStretch = of == ArtKind.Landscape || tile.Choice is { CropToFill: true } ? Stretch.UniformToFill : Stretch.Uniform,
                };
            }

            // LB, the kinds with a line under the one shown, and RB. A click or tap on a kind goes to it.
            FrameworkElement KindStrip()
            {
                var strip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(6, 0, 0, 12) };
                strip.Children.Add(PadPanel.Glyph("LB"));
                foreach (var one in PickerKinds)
                {
                    var name = new TextBlock { Text = KindName(one), FontSize = TypeRamp.Body };
                    var line = new Border { Background = Palette.Paint(Palette.Accent), Width = 18, Height = 2, CornerRadius = Shape.PillCorner(2) };
                    var tab = new Border { Background = Palette.Paint(Palette.Clear), Padding = new Thickness(6, 4, 6, 4), Child = new StackPanel { Spacing = 3, Children = { name, line } } };
                    tab.Tapped += (_, _) => { if (one != kind) ShowKind(one); };
                    kindMarks.Add(() =>
                    {
                        name.FontWeight = kind == one ? TypeRamp.SemiBold : TypeRamp.Medium;
                        name.Foreground = Palette.Paint(kind == one ? Palette.Text : Palette.TextSecondary);
                        line.Opacity = kind == one ? 1 : 0;
                    });
                    strip.Children.Add(tab);
                }
                strip.Children.Add(PadPanel.Glyph("RB"));
                return strip;
            }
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
                || _host.Launching || !GameSession.IsForeground(App.MainHwnd))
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
