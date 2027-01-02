using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Services.Streaming;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Settings → Library → Streaming: Xbox Cloud Gaming, and remote play from
    /// the consoles on the player's Xbox account.
    /// </summary>
    internal sealed class StreamingSettingsRows : SettingsRowsBase
    {
        private bool _listening;

        public StreamingSettingsRows(SettingsRowsContext context) : base(context) { }

        private static StreamingSettings S => StreamRoutes.Settings;

        public override void Register() => AddRows("library.streaming", SettingsViewModel.LibraryId, 270, Rows);

        private IReadOnlyList<PadRow> Rows()
        {
            if (!_listening)
            {
                _listening = true;
                var ui = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                Action found = () => ui.TryEnqueue(Settings.Refresh); // the consoles were read: the note says so
                Host.Lifetime.On(() => StreamRoutes.Changed += found, () => StreamRoutes.Changed -= found, "StreamRoutes.Changed");
            }
            StreamRoutes.RefreshSoon();
            var rows = new List<PadRow>
            {
                PadRow.Section(L10n.Get("Streaming")),
                new PadRow
                {
                    Label = L10n.Get("XboxCloudGaming"), Glyph = "\uE753", Detail = L10n.Get("XboxCloudGamingDescription"),
                    IsOn = () => S.XboxCloud, Adjust = _ => { S.XboxCloud = !S.XboxCloud; Changed(); },
                },
                new PadRow
                {
                    Label = L10n.Get("XboxRemotePlay"), Glyph = "\uE7FC", Detail = L10n.Get("XboxRemotePlayDescription"),
                    IsOn = () => S.XboxConsoles, Adjust = _ => { S.XboxConsoles = !S.XboxConsoles; Changed(); },
                    Note = () => S.XboxConsoles ? ConsolesNote() : null,
                },
            };
            // Not in this build yet: named, so players on the Experimental channel know it is on its way.
            if (ExperimentalFeatures.IsOn(ExperimentalFeature.PcStreaming))
                rows.Add(new PadRow { Label = L10n.Get("PcStreaming"), Glyph = "\uE977", Blocked = () => L10n.Get("ComingSoon") });
            return rows;
        }

        /// <summary>The consoles found, or what is in the way of finding or using them; null while that isn't known.</summary>
        private static string? ConsolesNote()
        {
            if (!XboxFriends.SignedIn) return L10n.Get("SignInToXboxForConsoles");
            if (StreamRoutes.Consoles.Failed) return L10n.Get("CouldntReadYourXboxConsoles");
            if (StreamRoutes.Consoles.Known?.List is not { } consoles) return null;
            if (consoles.Count == 0) return L10n.Get("NoXboxConsolesFound");
            var off = consoles.Where(c => c.State == XboxConsoleState.RemoteFeaturesOff).Select(c => c.Name).ToArray();
            return off.Length > 0 ? L10n.Format("TurnOnRemoteFeaturesOn0", string.Join(", ", off))
                : string.Join(", ", consoles.Select(c => $"{c.Name} ({c.Model})"));
        }

        private void Changed()
        {
            Saved(nameof(Models.ScarlettSettingsData.Streaming));
            StreamRoutes.RefreshSoon();
            Settings.Refresh();
        }
    }
}
