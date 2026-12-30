using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Library
{
    /// <summary>One artwork option offered in the artwork picker.</summary>
    public sealed record ArtChoice(string Label, string ThumbUrl, string Url, bool CropToFill = false);

    /// <summary>
    /// One tile of the artwork picker: the pick it stands for (an address, or a copy of the player's own picture:
    /// <see cref="OwnArt"/>), or null for the game's original art, which is there without a pick.
    /// </summary>
    /// <param name="Choice">What a source offered, for a tile that came from a search.</param>
    internal sealed record ArtTile(string? Pick, ArtChoice? Choice = null)
    {
        internal static readonly ArtTile Original = new((string?)null);
    }

    /// <summary>
    /// The artwork picker's tiles: the original first, then the picture in use when it is a pick, then what was found. The
    /// picker stays open after a pick, so the tiles keep their places and only the mark for the one in use moves.
    /// </summary>
    internal static class ArtTiles
    {
        /// <summary>The tiles that are there before anything was searched for.</summary>
        internal static List<ArtTile> First(string? pick) =>
            pick == null ? new() { ArtTile.Original } : new() { ArtTile.Original, new(pick) };

        /// <summary>What was found, as tiles to go below those <paramref name="shown"/>; a picture already shown isn't added again.</summary>
        internal static List<ArtTile> More(IEnumerable<ArtTile> shown, IEnumerable<ArtChoice> found)
        {
            var there = shown.Select(tile => tile.Pick).OfType<string>().ToHashSet(StringComparer.Ordinal);
            return found.Where(choice => there.Add(choice.Url)).Select(choice => new ArtTile(choice.Url, choice)).ToList();
        }

        /// <summary>
        /// The tiles once <paramref name="pick"/> is in use: a new picture of the player's own comes in after the original,
        /// and one no longer in use goes, as its copy is deleted. Every other tile stays where it is.
        /// </summary>
        internal static List<ArtTile> AfterPick(IEnumerable<ArtTile> shown, string? pick)
        {
            var tiles = shown.Where(tile => tile.Pick == pick || OwnArt.NameOf(tile.Pick) == null).ToList();
            if (tiles.All(tile => tile.Pick != pick)) tiles.Insert(Math.Min(1, tiles.Count), new(pick));
            return tiles;
        }
    }

    /// <summary>
    /// Several things asked for one place where only the last asked counts, whichever ends first: a slow download picked
    /// before another picture mustn't replace it when it finally arrives.
    /// </summary>
    internal sealed class LatestAsked
    {
        private readonly Dictionary<string, int> _newest = new(StringComparer.Ordinal);

        /// <summary>Asks for <paramref name="place"/>; the answer is handed to <see cref="Finish"/>.</summary>
        internal int Ask(string place)
        {
            lock (_newest) return _newest[place] = _newest.GetValueOrDefault(place) + 1;
        }

        /// <summary>Runs <paramref name="apply"/> unless something else was asked for the place since; false when it was.</summary>
        internal bool Finish(string place, int asked, Action apply)
        {
            lock (_newest)
            {
                if (_newest.GetValueOrDefault(place) != asked) return false;
                apply();
                return true;
            }
        }
    }
}
