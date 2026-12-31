using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Streaming;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// PlayStation remote play: a row that says which app its tile opens and what that app needs, and a page with the switch
    /// and both apps. One that isn't installed opens its makers' own download page; Scarlett downloads, pairs and signs in to nothing.
    /// </summary>
    internal sealed partial class StreamingSettingsRows
    {
        private const string PlayStationGlyph = "\uE7F4";

        private PadRow PlayStationRow() => new()
        {
            Label = L10n.Get("PlayStationRemotePlay"), Glyph = PlayStationGlyph, OpensPage = true, Detail = L10n.Get("PlayStationRemotePlayDescription"),
            Value = () => !S.PlayStation ? L10n.Get("Off") : PlayStationRemote.InUse?.App.Name ?? L10n.Get(PlayStationRemote.Installed.Count == 0 ? "NotInstalled" : "On"),
            Note = PlayStationNote, Invoke = OpenPlayStationPage,
        };

        /// <summary>What the app in use needs, that there is none, or that Scarlett will ask; nothing while it is off.</summary>
        private static string? PlayStationNote() => !S.PlayStation ? null
            : PlayStationRemote.InUse is { } install ? L10n.Get(install.App == PlayStationApps.Sony ? "PsRemotePlayNeedsItsController" : "NotMadeOrApprovedBySony")
            : L10n.Get(PlayStationRemote.Installed.Count == 0 ? "PlayStationNeedsAnApp" : "PlayStationAsksWhichApp");

        private void OpenPlayStationPage()
        {
            string name = L10n.Get("PlayStationRemotePlay");
            var panel = new PadPanel(PanelSide.Full, L10n.Get("Streaming"), name, settingsRows: true);
            panel.List.SetRows(new[]
            {
                new PadRow
                {
                    Label = L10n.Get("ShowPlayStationInTheLibrary"), Glyph = PlayStationGlyph, Detail = L10n.Get("ShowPlayStationInTheLibraryDescription"),
                    IsOn = () => S.PlayStation, Adjust = _ => { S.PlayStation = !S.PlayStation; Changed(); },
                },
                PadRow.Section(L10n.Get("App")),
                PlayStationAppRow(PlayStationApps.Sony, "PsRemotePlayDescription", "PsRemotePlayNeedsItsController"),
                PlayStationAppRow(PlayStationApps.Chiaki, "ChiakiDescription", "NotMadeOrApprovedBySony"),
                new PadRow { Label = L10n.Get("PlayStationButtonInChiaki"), Glyph = "\uE946", Fact = true, Detail = L10n.Get("PlayStationButtonInChiakiDescription") },
            });
            Settings.OpenPage(panel, name);
        }

        /// <summary>One of the two apps: A uses it, or opens its download page while it isn't here.</summary>
        private PadRow PlayStationAppRow(PlayStationApp app, string detail, string summary)
        {
            bool Here() => PlayStationRemote.Installed.Any(install => install.App == app);
            return new PadRow
            {
                Label = app.Name, Glyph = "\uECAA", Detail = L10n.Get(detail), Summary = () => L10n.Get(summary),
                Note = () => Here() ? null : L10n.Get("OpensItsDownloadPage"),
                Value = () => L10n.Get(!Here() ? "NotInstalled" : PlayStationRemote.InUse?.App == app ? "InUse" : "ThemeMarkInstalled"),
                Invoke = () =>
                {
                    if (!Here()) { Host.OpenUri(app.DownloadPage); return; } // what the player installs from it is found when they come back
                    PlayStationRemote.Pick(app);
                    Changed();
                },
            };
        }

        /// <summary>The apps are looked for again, in the background: their rows follow (PlayStationRemote.Changed).</summary>
        private static void LookForPlayStationApps() => _ = Task.Run(PlayStationRemote.Find);
    }
}
