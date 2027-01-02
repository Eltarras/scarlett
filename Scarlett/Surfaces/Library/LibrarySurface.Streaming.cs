using Scarlett.Controls;
using Scarlett.HostApi;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Services.Streaming;
using Scarlett.Surfaces.Themes;
using System;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The player's consoles and GeForce NOW in the Library (Experimental: ConsoleLibrary, PlayStationTile, GeForceNowTile). The Xbox: the games that are only on it, among the others,
    /// and at the end of All games the tile that opens remote play without a game, as <see cref="XboxConsoleShelf"/> has them. The
    /// PlayStation: only a tile, which opens the player's own remote play app (<see cref="PlayStationRemote"/>). GeForce NOW: only
    /// a tile as well, which opens NVIDIA's app or website (<see cref="GeForceNowPlayer"/>).
    /// </summary>
    internal sealed partial class LibrarySurface
    {
        private static bool RemotePlayShows => XboxConsoleShelf.Current.Tile;

        private void FollowConsoles()
        {
            Action changed = () => _view.DispatcherQueue.TryEnqueue(_feed.ConsolesChanged);
            _host.Lifetime.On(() => XboxConsoleShelf.Changed += changed, () => XboxConsoleShelf.Changed -= changed, "XboxConsoleShelf.Changed");
            _host.Lifetime.Add(HostEvents.Bus.Subscribe<SettingChanged>(e =>
            {
                if (e.Setting != nameof(ScarlettSettingsData.Streaming)) return;
                XboxConsoleShelf.SettingsChanged();
                Build(); // the PlayStation's tile and GeForce NOW's come and go
            }), "setting.changed");
            Action apps = () => _view.DispatcherQueue.TryEnqueue(Build);
            _host.Lifetime.On(() => PlayStationRemote.Changed += apps, () => PlayStationRemote.Changed -= apps, "PlayStationRemote.Changed");
            _host.Lifetime.On(() => GeForceNowPlayer.Changed += apps, () => GeForceNowPlayer.Changed -= apps, "GeForceNowPlayer.Changed");
        }

        /// <summary>The Library shows: the consoles are asked for what they have when that was a while ago, in the background.</summary>
        private static void LookAtConsoles() => XboxConsoleShelf.LookSoon();

        /// <summary>A game that is only on the player's Xbox: not dimmed, as it can be played, with the console's name on it.</summary>
        private CoverItem ConsoleCover(LibraryEntry entry)
        {
            var game = entry.OnConsole!;
            var item = game.Item;
            string key = item.Id.Length > 0 ? item.Id : UnifiedStore.Key(item.Title);
            return new CoverItem
            {
                Title = entry.Name, Tag = entry, Badge = L10n.Format("OnConsole0", game.Where),
                StoreIcons = [MakeStoreIcon(GameSource.Xbox)],
                Artwork = () => ArtworkService.StoreArtAsync(item.CoverUrl, entry.MatchName, ArtKind.Cover, $"store_{item.Source}_{key}_cover"),
            };
        }

        /// <summary>Xbox remote play with no game picked: straight to the one console, asking which of several, or Xbox's own page while they aren't known.</summary>
        private void OpenRemotePlay()
        {
            var title = ConsoleGames.RemotePlay(L10n.Get("XboxRemotePlay"));
            var routes = ConsoleGames.RemotePlayRoutes(XboxConsoleShelf.Current.Consoles, title.Name);
            if (routes.Count == 1) { _host.StreamWithoutPage(routes[0], title); return; }
            var rows = routes.Select(route => new PadRow
            {
                Label = StreamRoutes.Describe(route), Glyph = "\uE7FC", Detail = StreamRoutes.Detail(route),
                Invoke = () => { _host.ClosePanel(); _host.StreamWithoutPage(route, title); },
            }).ToList();
            var panel = new PadPanel(PanelSide.Right, L10n.Get("PlayOn"), title.Name, 460);
            string? last = StreamRoutes.LastUsed(title);
            panel.List.SetRows(rows, Math.Max(0, routes.ToList().FindIndex(route => route.Id == last)));
            panel.SetHints(("A", L10n.Get("Select")), ("B", L10n.Get("Back")));
            _host.OpenPanel(panel);
        }

        /// <summary>The PlayStation: the app picked or the only one there is. With two and no pick yet, which one is asked once.</summary>
        private void OpenPlayStation()
        {
            if (ThemePreview.Holds(PreviewGate.Launch)) return;
            var title = PlayStationApps.Title(L10n.Get("PlayStation"));
            if (PlayStationRemote.InUse is { } install) { _host.StreamWithoutPage(PlayStationApps.Route(install.App), title); return; }
            var rows = PlayStationRemote.Installed.Select(found => new PadRow
            {
                Label = found.App.Name, Glyph = "\uE7F4", Detail = L10n.Get(found.App == PlayStationApps.Sony ? "PsRemotePlayNeedsItsController" : "NotMadeOrApprovedBySony"),
                Invoke = () =>
                {
                    PlayStationRemote.Pick(found.App);
                    _host.ClosePanel();
                    _host.StreamWithoutPage(PlayStationApps.Route(found.App), title);
                },
            }).ToList();
            if (rows.Count == 0) return; // gone since the tile was drawn
            var panel = new PadPanel(PanelSide.Right, L10n.Get("PlayStation"), L10n.Get("WhichPlayStationApp"), 460);
            panel.List.SetRows(rows);
            panel.SetHints(("A", L10n.Get("Select")), ("B", L10n.Get("Back")));
            _host.OpenPanel(panel);
        }

        /// <summary>GeForce NOW: NVIDIA's app or the website, as Settings say.</summary>
        private void OpenGeForceNow()
        {
            if (ThemePreview.Holds(PreviewGate.Launch)) return;
            _host.StreamWithoutPage(GeForceNow.Route(GeForceNowPlayer.UsesWebsite), GeForceNow.Title);
        }
    }
}
