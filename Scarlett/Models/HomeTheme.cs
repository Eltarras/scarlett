using Scarlett.Services;
using Scarlett.Services.Library;
using System;

namespace Scarlett.Models
{
    /// <summary>The artwork and shape of Home tiles before and after selection.</summary>
    internal sealed record HomeTheme(string Id, string Title, string Description, ArtKind RestingArt, ArtKind FocusedArt)
    {
        internal static readonly HomeTheme[] All =
        {
            new("square", L10n.Get("Square"), L10n.Get("SquareTilesOpenIntoWideArtworkWhenSelected"), ArtKind.Square, ArtKind.Landscape),
            new("wide", L10n.Get("Wide"), L10n.Get("SteamStyleWideTilesGrowWhenSelected"), ArtKind.Landscape, ArtKind.Landscape),
            new("square-fixed", L10n.Get("FixedSquare"), L10n.Get("TheSelectedTileGrowsAndStaysSquare"), ArtKind.Square, ArtKind.Square),
            new("portrait", L10n.Get("Portrait"), L10n.Get("LibraryCoversOpenIntoWideArtwork"), ArtKind.Cover, ArtKind.Landscape),
            new("portrait-fixed", L10n.Get("FixedPortrait"), L10n.Get("LibraryCoversGrowStayVerticalWhen"), ArtKind.Cover, ArtKind.Cover),
        };

        internal static HomeTheme FromId(string id) => Array.Find(All, theme => theme.Id == id) ?? All[0];
    }
}
