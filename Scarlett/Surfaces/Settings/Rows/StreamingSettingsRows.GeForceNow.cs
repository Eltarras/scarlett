using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Streaming;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// GeForce NOW: its tile's switch, and under it whether the tile opens NVIDIA's app or the website. Without the app that row
    /// opens NVIDIA's own download page instead; Scarlett downloads and signs in to nothing.
    /// </summary>
    internal sealed partial class StreamingSettingsRows
    {
        private const string GeForceNowGlyph = "\uE753";

        private IEnumerable<PadRow> GeForceNowRows() =>
        [
            new PadRow
            {
                Label = L10n.Get("GeForceNow"), Glyph = GeForceNowGlyph,
                Detail = L10n.Get("GeForceNowSummary"), PreviewDetail = L10n.Get("GeForceNowDescription"),
                IsOn = () => GeForceNowPlayer.SwitchedOn, Adjust = _ => { S.GeForceNow = !GeForceNowPlayer.SwitchedOn; Changed(); },
                Note = () => L10n.Get("NotMadeOrApprovedByNvidia"),
            },
            GeForceNowPlayer.Program == null
                ? new PadRow
                {
                    Label = L10n.Get("GetNvidiasApp"), Glyph = "\uE896", Indent = true, Detail = L10n.Get("GetNvidiasAppDescription"),
                    Note = () => L10n.Get("OpensItsDownloadPage"), Invoke = () => Host.OpenUri(GeForceNow.DownloadPage), // found when they come back
                }
                : new PadRow
                {
                    Label = L10n.Get("OpenGeForceNowIn"), Glyph = "\uECAA", Indent = true, Detail = L10n.Get("OpenGeForceNowInDescription"),
                    Options = [L10n.Get("NvidiasApp"), L10n.Get("Website")], Selected = () => GeForceNowPlayer.UsesWebsite ? 1 : 0,
                    Choose = i => { S.GeForceNowIn = i == 1 ? GeForceNow.WebTargetId : GeForceNow.AppTargetId; Changed(); },
                },
        ];

        /// <summary>NVIDIA's app is looked for again, in the background: the rows follow (GeForceNowPlayer.Changed).</summary>
        private static void LookForGeForceNow() => _ = Task.Run(GeForceNowPlayer.Find);
    }
}
