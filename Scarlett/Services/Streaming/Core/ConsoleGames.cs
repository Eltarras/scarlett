using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// A game installed on the player's own Xbox, as the Library lists it. It is never a <see cref="Game"/>: nothing on this
    /// device can start, freeze, update, uninstall or back it up.
    /// </summary>
    /// <param name="Item">Its name and art. The ID is the Microsoft Store product (empty when the console gave none); there is nothing to install it with.</param>
    /// <param name="ConsoleName">What the console calls it, which may leave out the edition the store names.</param>
    /// <param name="Consoles">The consoles it is on.</param>
    public sealed record ConsoleGame(StoreItem Item, string ConsoleName, IReadOnlyList<KeptConsole> Consoles)
    {
        /// <summary>Where it is, for a tile's badge: "Living room", with "+1" for a second console.</summary>
        public string Where => Consoles.Count == 0 ? "Xbox" : Consoles[0].Name + (Consoles.Count > 1 ? $" +{Consoles.Count - 1}" : "");

        /// <summary>Every console it is on, by name.</summary>
        public string Everywhere => Consoles.Count == 0 ? "Xbox" : string.Join(", ", Consoles.Select(c => c.Name));
    }

    /// <summary>A console as last read, to be named while Xbox doesn't answer.</summary>
    public sealed record KeptConsole(string Id, string Name);

    /// <summary>A console's game as kept on disk: what the console said, and what the Microsoft Store has for its product ID.</summary>
    public sealed class KeptConsoleGame
    {
        public string? ProductId { get; set; }
        public string Name { get; set; } = "";
        public List<string> ConsoleIds { get; set; } = new();
        /// <summary>The Microsoft Store was asked for this product, whether or not it has it.</summary>
        public bool Asked { get; set; }
        public string? Title { get; set; }
        public string? CoverUrl { get; set; }
        public string? WideUrl { get; set; }
        public string? HeroUrl { get; set; }

        [JsonIgnore]
        public string Key => ProductId is { Length: > 0 } id ? id.ToUpperInvariant() : "name:" + StreamNames.Key(Name);
    }

    /// <summary>
    /// The consoles on an Xbox account and the games on them, as last read: the Library lists these, so nothing vanishes from
    /// it while a console is off or Xbox doesn't answer.
    /// </summary>
    public sealed class KeptConsoles
    {
        /// <summary>The Xbox account it is of; another account's list is never shown.</summary>
        public string Account { get; set; } = "";
        /// <summary>The language the store's names were asked in.</summary>
        public string Language { get; set; } = "";
        public List<KeptConsole> Consoles { get; set; } = new();
        public List<KeptConsoleGame> Games { get; set; } = new();
    }

    /// <summary>What the Library shows of the player's consoles: the remote play tile, and the games on them.</summary>
    public sealed record ConsoleShelf(bool Tile, IReadOnlyList<KeptConsole> Consoles, IReadOnlyList<ConsoleGame> Games)
    {
        public static readonly ConsoleShelf None = new(false, [], []);

        /// <summary>The Library would show the same: nothing needs laying out again.</summary>
        public bool ShowsSame(ConsoleShelf other) => Tile == other.Tile && Consoles.SequenceEqual(other.Consoles)
            && Games.Select(Shown).SequenceEqual(other.Games.Select(Shown));

        private static (string, string, string, string?, string?, string?, string) Shown(ConsoleGame g) =>
            (g.Item.Id, g.Item.Title, g.ConsoleName, g.Item.CoverUrl, g.Item.WideUrl, g.Item.HeroUrl, string.Join('|', g.Consoles.Select(c => c.Id)));
    }

    /// <summary>What Scarlett knows of the Xbox sign-in and of the last time the consoles were asked for.</summary>
    public enum ConsoleAccount
    {
        /// <summary>Windows hasn't said yet whether there is a sign-in, or whose.</summary>
        NotKnown,
        SignedOut,
        /// <summary>Signed in; the consoles haven't been asked for in this run.</summary>
        SignedIn,
        /// <summary>Signed in; Xbox was asked and didn't answer.</summary>
        NoAnswer,
    }

    /// <summary>The rules for the player's consoles in the Library. No network, files or settings: XboxConsoleShelf has those.</summary>
    public static class ConsoleGames
    {
        /// <summary>
        /// The kept list after an answer: that account's consoles as they are now, each with the games it said it has. A
        /// console whose games weren't answered keeps those it had; one that left the account goes with its games. What the
        /// store said about a product is kept.
        /// </summary>
        public static KeptConsoles Merge(KeptConsoles? before, string account, XboxConsoles now)
        {
            if (before?.Account != account) before = null;
            var games = new Dictionary<string, KeptConsoleGame>(StringComparer.Ordinal);
            KeptConsoleGame Of(KeptConsoleGame like)
            {
                if (!games.TryGetValue(like.Key, out var game))
                    games[like.Key] = game = new KeptConsoleGame
                    {
                        ProductId = like.ProductId, Name = like.Name, Asked = like.Asked,
                        Title = like.Title, CoverUrl = like.CoverUrl, WideUrl = like.WideUrl, HeroUrl = like.HeroUrl,
                    };
                return game;
            }
            foreach (var console in now.List)
            {
                IEnumerable<KeptConsoleGame> on = now.Installed.TryGetValue(console.Id, out var apps)
                    ? apps.Where(a => a.IsGame && (a.ProductId is { Length: > 0 } || StreamNames.Key(a.Name).Length > 0))
                        .Select(a => new KeptConsoleGame { ProductId = a.ProductId is { Length: > 0 } id ? id : null, Name = a.Name ?? "" })
                    : before?.Games.Where(g => g.ConsoleIds.Contains(console.Id)) ?? [];
                foreach (var found in on)
                {
                    var game = Of(before?.Games.FirstOrDefault(g => g.Key == found.Key) is { } known && found.ProductId != null
                        ? new KeptConsoleGame
                        {
                            ProductId = found.ProductId, Name = found.Name.Length > 0 ? found.Name : known.Name, Asked = known.Asked,
                            Title = known.Title, CoverUrl = known.CoverUrl, WideUrl = known.WideUrl, HeroUrl = known.HeroUrl,
                        } : found);
                    if (!game.ConsoleIds.Contains(console.Id)) game.ConsoleIds.Add(console.Id);
                }
            }
            return new KeptConsoles
            {
                Account = account, Language = before?.Language ?? "",
                Consoles = now.List.Select(c => new KeptConsole(c.Id, c.Name)).ToList(), Games = games.Values.ToList(),
            };
        }

        /// <summary>The products the store hasn't been asked for yet; all of them in another language.</summary>
        public static List<string> ToAsk(KeptConsoles kept, string language) =>
            kept.Games.Where(g => g.ProductId != null && (!g.Asked || kept.Language != language)).Select(g => g.ProductId!).ToList();

        /// <summary>The store's answer for <paramref name="asked"/>: one it doesn't have keeps the console's name and isn't asked for again.</summary>
        public static void Take(KeptConsoles kept, IReadOnlyCollection<string> asked, IEnumerable<StoreItem> answer, string language)
        {
            var found = answer.GroupBy(i => i.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            foreach (var game in kept.Games.Where(g => g.ProductId != null && asked.Contains(g.ProductId)))
            {
                game.Asked = true;
                if (!found.TryGetValue(game.ProductId!, out var item)) continue;
                (game.Title, game.CoverUrl, game.WideUrl, game.HeroUrl) = (item.Title, item.CoverUrl, item.WideUrl, item.HeroUrl);
            }
            kept.Language = language;
        }

        /// <summary>
        /// A game's name in the Library: the store's, unless that is the console's with an edition after it ("Forza Horizon 5
        /// Standard Edition"). Null when neither has one.
        /// </summary>
        public static string? NameOf(KeptConsoleGame game)
        {
            static string Plain(string name) => name.Replace("™", "").Replace("®", "").Trim();
            string console = StreamNames.Key(game.Name), store = StreamNames.Key(game.Title);
            if (store.Length == 0) return console.Length == 0 ? null : Plain(game.Name);
            return console.Length > 0 && store.StartsWith(console, StringComparison.Ordinal) ? Plain(game.Name) : Plain(game.Title!);
        }

        /// <summary>
        /// What the Library shows. <paramref name="on"/>: streaming and Xbox remote play are both on. Without a sign-in, or when
        /// Xbox doesn't answer and nothing is kept, the tile is there (it opens Xbox's own page) and no games. An account with
        /// no console has neither, and nothing shows for one that hasn't been asked for yet, so the tile never comes and goes.
        /// </summary>
        public static ConsoleShelf Shelf(bool on, ConsoleAccount state, string? account, KeptConsoles? kept)
        {
            if (!on || state == ConsoleAccount.NotKnown) return ConsoleShelf.None;
            if (state == ConsoleAccount.SignedOut) return ConsoleShelf.None with { Tile = true };
            if (kept == null || account == null || kept.Account != account) return ConsoleShelf.None with { Tile = state == ConsoleAccount.NoAnswer };
            if (kept.Consoles.Count == 0) return ConsoleShelf.None;
            var games = new List<ConsoleGame>();
            foreach (var game in kept.Games)
            {
                var consoles = kept.Consoles.Where(c => game.ConsoleIds.Contains(c.Id)).ToList();
                if (consoles.Count == 0 || NameOf(game) is not { } name) continue;
                games.Add(new ConsoleGame(new StoreItem
                {
                    Id = game.ProductId ?? "", Title = name, Source = GameSource.Xbox, CoverUrl = game.CoverUrl, WideUrl = game.WideUrl, HeroUrl = game.HeroUrl,
                }, game.Name, consoles));
            }
            return new ConsoleShelf(true, kept.Consoles, games);
        }

        // ── Remote play without a game ──────────────────────────────────

        /// <summary>The title remote play is opened under when no game was picked: nothing is started on the console, so it is at its Home.</summary>
        public static StreamTitle RemotePlay(string name) => new(name, [RemotePlayKey], []);

        /// <summary>Its key, and its tile's tag in the Library.</summary>
        public const string RemotePlayKey = "remoteplay:xbox";

        /// <summary>
        /// Where the tile leads: each console (one opens at once, several are asked about), or Xbox's own page while they
        /// aren't known.
        /// </summary>
        /// <param name="webName">That page's name.</param>
        public static IReadOnlyList<StreamRoute> RemotePlayRoutes(IReadOnlyList<KeptConsole> consoles, string webName) => consoles.Count == 0
            ? [new StreamRoute(PlayRoute.XboxConsole, XboxConsoleRemote.WebTargetId, webName, RouteReach.Attemptable)]
            : consoles.Select(c => new StreamRoute(PlayRoute.XboxConsole, c.Id, c.Name, RouteReach.Attemptable)).ToArray();
    }
}
