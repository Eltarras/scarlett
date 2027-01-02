using Scarlett.Models;
using Scarlett.Services.Library;
using Scarlett.Services.Streaming;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>A tile at the end of All games that opens something outside the library.</summary>
    /// <param name="Tag">What the grid and themes know it by, kept across rebuilds.</param>
    /// <param name="Store">The store filter it stays under; null: it only shows while no store is picked.</param>
    /// <param name="Text">Its name's resource key, with a place for <paramref name="Name"/> if there is one.</param>
    /// <param name="Icon">Its glyph.</param>
    /// <param name="Badge">A second line's resource key, for a name that doesn't say what it opens.</param>
    internal sealed record EndTile(string Tag, GameSource? Store, string Text, string Icon, string? Name = null, string? Badge = null)
    {
        public string Title(Func<string, string> text) => Name == null ? text(Text) : string.Format(text(Text), Name);
    }

    /// <summary>
    /// The tiles All games ends with, after the games whatever the sort and before Add a game: the launchers that have more
    /// games of the player's than Scarlett can list, then Xbox remote play, the PlayStation and GeForce NOW. A further one goes in here, in
    /// <see cref="Shown"/>, and in LibrarySurface.OpenEndTile, which opens it. No XAML: the app and the tests share it.
    /// </summary>
    internal static class EndTiles
    {
        /// <summary>The launchers with a tile (<see cref="LauncherSource.KeepsMore"/>): "launcher:ubisoft".</summary>
        public static readonly IReadOnlyList<EndTile> Launchers = LauncherGames.All.Where(launcher => launcher.KeepsMore)
            .Select(launcher => new EndTile("launcher:" + launcher.Source.ToString().ToLowerInvariant(), launcher.Source, "MoreIn0", "\uE8A7" /* OpenInNewWindow */, launcher.Name))
            .ToList();

        /// <summary>Xbox remote play without a game (Experimental: ConsoleLibrary).</summary>
        public static readonly EndTile RemotePlay = new(ConsoleGames.RemotePlayKey, GameSource.Xbox, "XboxRemotePlay", "\uE7FC" /* Game */);

        /// <summary>The player's own PlayStation remote play app (Experimental: PlayStationTile). No store's: it goes when one is picked.</summary>
        public static readonly EndTile PlayStation = new(PlayStationApps.TileKey, null, "PlayStation", "\uE7F4" /* TVMonitor */, Badge: "RemotePlay");

        /// <summary>GeForce NOW (Experimental: GeForceNowTile). Its name as text and a plain cloud, never NVIDIA's logo. No store's either.</summary>
        public static readonly EndTile GeForceNow = new(Services.Streaming.GeForceNow.TileKey, null, "GeForceNow", "\uE753" /* Cloud */, Badge: "CloudStreaming");

        /// <summary>All there are, in the order they show.</summary>
        public static readonly IReadOnlyList<EndTile> All = [.. Launchers, RemotePlay, PlayStation, GeForceNow];

        /// <summary>The tile a tag stands for; null for every other tag.</summary>
        public static EndTile? Of(object? tag) => tag is string text ? All.FirstOrDefault(tile => tile.Tag == text) : null;

        /// <summary>The ones that show now.</summary>
        /// <param name="launchers">The launchers that are installed and on (LauncherGames.Tiles).</param>
        /// <param name="remotePlay">The player has an Xbox to play from (XboxConsoleShelf).</param>
        /// <param name="playStation">There is an app to open for the PlayStation (PlayStationRemote).</param>
        /// <param name="geForceNow">GeForce NOW is on (GeForceNowPlayer).</param>
        public static IEnumerable<EndTile> Shown(IReadOnlyCollection<GameSource> launchers, bool remotePlay, bool playStation, bool geForceNow) =>
            All.Where(tile => tile == RemotePlay ? remotePlay : tile == PlayStation ? playStation : tile == GeForceNow ? geForceNow : launchers.Contains(tile.Store!.Value));
    }
}
