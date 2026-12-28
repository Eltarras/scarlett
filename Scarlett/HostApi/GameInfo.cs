using Scarlett.Models;
using System;
using System.Security.Cryptography;
using System.Text;

namespace Scarlett.HostApi
{
    /// <summary>
    /// A game as plugins and themes see it: the projected, plugin-safe view of <see cref="Game"/>. It holds what a
    /// collection, shelf or event handler needs and nothing that points into the device or the player's accounts: no
    /// file paths, no launch target or arguments, no account IDs, no local artwork files, and no store IDs except where a
    /// public artwork URL carries one.
    /// </summary>
    /// <param name="Id">Opaque and stable (see <see cref="IdFor"/>): the same game has the same ID across restarts.</param>
    /// <param name="Title">The name Scarlett shows, the player's own name for it if they renamed it.</param>
    /// <param name="Source">Where it comes from: steam, xbox, epic, gog, manual, emulated, ubisoft, ea, battlenet, or unknown.</param>
    /// <param name="LastPlayed">Null when it has never been played (as far as Scarlett or its store knows).</param>
    /// <param name="Playtime">Total time played, null when nothing has been recorded anywhere.</param>
    /// <param name="Artwork">Public artwork URLs, where the store publishes them at a known address.</param>
    public sealed record GameInfo(
        string Id,
        string Title,
        string Source,
        bool Installed,
        DateTimeOffset? LastPlayed,
        TimeSpan? Playtime,
        GameArtwork Artwork)
    {
        /// <summary>Played at some point: has a last-played time or recorded play time.</summary>
        public bool Played => LastPlayed != null || Playtime > TimeSpan.Zero;

        /// <summary>The <see cref="Source"/> of a game whose library entry is gone (for example uninstalled while frozen).</summary>
        public const string UnknownSource = "unknown";

        /// <summary>
        /// Project a library game. <paramref name="secondsPlayed"/> is its play time as Scarlett records it
        /// (PlayStats), passed in so the projection itself reads nothing else. Library games are installed ones.
        /// </summary>
        public static GameInfo From(Game game, long? secondsPlayed = null, bool installed = true) => new(
            IdFor(game.Key),
            game.Name,
            SourceName(game.Source),
            installed,
            game.LastPlayed > 0 ? DateTimeOffset.FromUnixTimeSeconds(game.LastPlayed) : null,
            secondsPlayed is long s ? TimeSpan.FromSeconds(s) : null,
            ArtworkFor(game));

        /// <summary>
        /// A game Scarlett knows only by key and name, no longer in the library: still reported when it ends, so a
        /// plugin that saw it start isn't left thinking it runs.
        /// </summary>
        public static GameInfo Unlisted(string key, string title) =>
            new(IdFor(key), title, UnknownSource, false, null, null, GameArtwork.None);

        /// <summary>
        /// The opaque ID of the game with this library key: "g-" and 16 hex digits of a SHA-256 of the key. The same on
        /// every run and every device, so a plugin can keep notes per game. Keys are internal (a Steam app ID, an Xbox
        /// package family name, a hash of an emulated game's file) and may change shape, so plugins never see them and
        /// can't come to rely on their format.
        /// </summary>
        public static string IdFor(string key) =>
            "g-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("scarlett.game/" + key)), 0, 8).ToLowerInvariant();

        public static string SourceName(GameSource source) => source switch
        {
            GameSource.Steam => "steam",
            GameSource.Xbox => "xbox",
            GameSource.Epic => "epic",
            GameSource.Gog => "gog",
            GameSource.Manual => "manual",
            GameSource.Emulated => "emulated",
            GameSource.Ubisoft => "ubisoft",
            GameSource.Ea => "ea",
            GameSource.BattleNet => "battlenet",
            GameSource.RecompLauncher => "recomplauncher",
            _ => UnknownSource,
        };

        /// <summary>
        /// Steam publishes every game's art on its CDN under the app ID, so those addresses are public. Other stores' art
        /// is found by a lookup (some through the player's own SteamGridDB key) and cached as local files: left out.
        /// </summary>
        private static GameArtwork ArtworkFor(Game game)
        {
            if (game.Source != GameSource.Steam || game.SourceId.Length == 0 || !ulong.TryParse(game.SourceId, out _))
                return GameArtwork.None;
            var root = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{game.SourceId}/";
            return new GameArtwork(root + "library_600x900.jpg", root + "header.jpg", root + "library_hero.jpg", root + "logo.png");
        }
    }

    /// <summary>Public artwork URLs for a game; each is null when there is none to give.</summary>
    /// <param name="Cover">Portrait, 2:3.</param>
    /// <param name="Landscape">Wide header art.</param>
    /// <param name="Hero">The wide background behind a game's page.</param>
    /// <param name="Logo">The game's logo, transparent.</param>
    public sealed record GameArtwork(string? Cover, string? Landscape, string? Hero, string? Logo)
    {
        public static readonly GameArtwork None = new(null, null, null, null);
    }
}
