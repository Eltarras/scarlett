using Scarlett.Models;
using System;
using System.Collections.Generic;

namespace Scarlett.Layout
{
    /// <summary>The art an item field names, by shape. The renderer asks ArtworkService for it; a layout never sees where it is.</summary>
    internal enum ItemArt { Cover, Wide, Square, Logo }

    /// <summary>
    /// The fields of one kind of item, as a template binds them (docs/layout-renderer.md, "Item fields"). A projection
    /// only ever gives text, a yes or no, or which art to show: never a file path, a launch target or an account ID.
    /// </summary>
    internal interface IItemProjection
    {
        /// <summary>A text field's value for <paramref name="item"/>; empty for an item of another kind or a field that isn't text.</summary>
        string Text(object? item, string field);

        /// <summary>A yes-or-no field's value for <paramref name="item"/>; false for an item of another kind.</summary>
        bool Flag(object? item, string field);

        /// <summary>The art an art field names for <paramref name="item"/>, or null when the field isn't art or the item isn't this kind.</summary>
        ItemArt? Art(object? item, string field);
    }

    /// <summary>
    /// A <see cref="Game"/>'s fields. The names and meanings are the plugin API's (GameInfo) where it has them; the text
    /// a player reads is Home's own, which the app hands in (its translated strings live with the app's resources), so
    /// this stays free of XAML and is tested.
    /// </summary>
    internal sealed class GameProjection : IItemProjection
    {
        private readonly Func<Game, string> _store, _subtitle, _lastPlayed;
        private readonly Func<Game, string?> _playTime, _badge;
        private readonly Func<Game, bool> _installed;

        /// <param name="store">The store's name as Home's source pill shows it.</param>
        /// <param name="subtitle">The game's state line as Home's hero shows it (running, suspended, or when it was played last).</param>
        /// <param name="lastPlayed">"Last played …" or "Not played yet", as Home's hero shows them for a game that isn't running.</param>
        /// <param name="playTime">Time played as the hero's pill shows it, or null when nothing is recorded.</param>
        /// <param name="badge">The Quick Resume badge ("Running", "Suspended"), or null when the game isn't in Quick Resume.</param>
        /// <param name="installed">Whether the game is installed; library games are, as GameInfo has it.</param>
        public GameProjection(Func<Game, string> store, Func<Game, string> subtitle, Func<Game, string> lastPlayed, Func<Game, string?> playTime,
            Func<Game, string?> badge, Func<Game, bool>? installed = null)
        {
            _store = store;
            _subtitle = subtitle;
            _lastPlayed = lastPlayed;
            _playTime = playTime;
            _badge = badge;
            _installed = installed ?? (_ => true);
        }

        /// <summary>The fields this projection gives, which are exactly the catalog's item fields.</summary>
        public static IEnumerable<string> Fields => LayoutCatalog.ItemFieldKinds.Keys;

        public string Text(object? item, string field)
        {
            if (item is not Game g) return "";
            return field switch
            {
                "title" => g.Name,
                "subtitle" => _subtitle(g),
                "store" => _store(g),
                "lastPlayed" => _lastPlayed(g),
                "playTime" => _playTime(g) ?? "",
                "badge" => _badge(g) ?? "",
                _ => "",
            };
        }

        public bool Flag(object? item, string field) => item is Game g && field == "installed" && _installed(g);

        public ItemArt? Art(object? item, string field)
        {
            if (item is not Game) return null;
            return field switch
            {
                "art.cover" => ItemArt.Cover,
                "art.wide" => ItemArt.Wide,
                "art.square" => ItemArt.Square,
                "art.logo" => ItemArt.Logo,
                _ => null,
            };
        }
    }
}
