using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Pages
{
    // Emulated games: the panel that lists what was found on this device, by platform, and adds it to the library.
    public sealed partial class ShellPage
    {
        /// <summary>
        /// "Add emulated games": the platforms that have games on this device. A on a platform lists its games;
        /// "Add all" takes everything that has an emulator.
        /// </summary>
        private void OpenAddEmulated()
        {
            bool inSettings = ActiveSettings != null;
            string title = L10n.Get("AddEmulatedGames");
            var p = new PadPanel(PanelSide.Full, title, L10n.Get("ChooseAPlatform"), settingsRows: inSettings);
            p.SetHints(("A", L10n.Get("Select")), ("B", L10n.Get("Back")));
            PushSettingsPage(p, title);

            void Search(bool again)
            {
                p.List.SetRows(new[] { new PadRow { Label = L10n.Get("LookingForEmulatedGames"), Enabled = false } });
                _ = EmulatedLibrary.ScanAsync(again).ContinueWith(t => DispatcherQueue.TryEnqueue(() =>
                {
                    if (t.IsFaulted)
                    {
                        DebugLogger.Log($"[Emulation] scan failed: {t.Exception?.GetBaseException().Message}");
                        p.List.SetRows(new[] { new PadRow { Label = L10n.Get("EmulatedSearchFailed"), Glyph = "", Invoke = () => Search(true) } });
                        return;
                    }
                    Fill(t.Result, 0);
                }), TaskScheduler.Default);
            }

            void Fill(EmulationScanResult found, int focus)
            {
                var rows = new List<PadRow>();
                var addable = found.Games.Where(g => g.Playable && !EmulatedLibrary.Has(g)).ToList();
                if (found.Games.Count == 0)
                    rows.Add(new PadRow
                    {
                        Label = found.Emulators.Count == 0 ? L10n.Get("NoEmulatorsFound") : L10n.Get("NoEmulatedGamesFound"),
                        Detail = L10n.Get("EmulatedSearchPlaces"), PreviewDetail = L10n.Get("EmulatedSearchPlaces"), Enabled = false,
                    });
                if (addable.Count > 1)
                    rows.Add(new PadRow
                    {
                        Label = L10n.Format("AddAllEmulatedGames", addable.Count), Glyph = "",
                        Detail = L10n.Get("AddAllEmulatedGamesDescription"),
                        Invoke = () => { AddEmulated(addable); Fill(found, p.List.Index); },
                    });
                if (found.Games.Count > 0) rows.Add(PadRow.Section(L10n.Get("Platforms")));
                foreach (var group in found.Games.GroupBy(g => g.Platform).OrderBy(g => g.Key.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    var platform = group.Key;
                    var games = group.ToList();
                    int inLibrary = games.Count(EmulatedLibrary.Has);
                    string starts = games.FirstOrDefault(g => g.Playable) is { } playable
                        ? L10n.Format("StartsWithEmulator", Emulators.Describe(playable.Emulator))
                        : L10n.Format("NoEmulatorFor", Emulators.Needed(platform));
                    rows.Add(new PadRow
                    {
                        Label = platform.Name,
                        Detail = L10n.Format("EmulatedFoundCount", games.Count, inLibrary) + "  ·  " + starts,
                        PreviewDetail = starts, Glyph = "", OpensPage = inSettings,
                        Invoke = () => OpenAddEmulatedPlatform(platform, games, () => Fill(found, p.List.Index)),
                    });
                }
                rows.Add(PadRow.Section(L10n.Get("Emulators")));
                rows.Add(new PadRow
                {
                    Label = L10n.Get("SearchAgain"), Glyph = "",
                    Detail = found.Emulators.Count == 0 ? L10n.Get("NoEmulatorsFound")
                        : L10n.Format("FoundEmulators", string.Join(", ", found.Emulators.Select(e => e.Def.Name))),
                    Invoke = () => Search(true),
                });
                p.List.SetRows(rows, Math.Clamp(focus, 0, rows.Count - 1));
            }

            Search(again: false);
        }

        /// <summary>
        /// The update screen's (and setup's) "Look for emulated games", once Home is showing: the same panel as the
        /// Library's entry. Not over the welcome tour, which starts on Home for anyone who hasn't finished it and expects
        /// no panel open.
        /// </summary>
        internal void OpenAddEmulatedGames()
        {
            if (TourActive)
            {
                DebugLogger.Log("[Update] not opening Add emulated games over the welcome tour");
                return;
            }
            OpenAddEmulated();
        }

        /// <summary>First-run setup asked for "Add emulated games" and the welcome tour comes next: open it after the tour.</summary>
        private bool _addEmulatedAfterTour;

        /// <summary>
        /// First-run setup's "Look for emulated games": setup is followed by the welcome tour, so the panel opens when
        /// the tour is finished or skipped (FinishWelcomeTour), or straight away if there is no tour. Kept for this run
        /// only: closing Scarlett first drops it, and the panel is in Library → Emulated and Settings.
        /// </summary>
        internal void OpenAddEmulatedGamesAfterTour()
        {
            if (SettingsStore.Data.WelcomeTourCompleted)
            {
                OpenAddEmulatedGames();
                return;
            }
            _addEmulatedAfterTour = true;
            DebugLogger.Log("[Onboarding] Add emulated games opens when the welcome tour is over");
        }

        /// <summary>One platform's games. A adds a game and stays in the list, so several can be added in a row.</summary>
        private void OpenAddEmulatedPlatform(EmuPlatform platform, List<FoundRom> games, Action changed)
        {
            bool inSettings = ActiveSettings != null;
            var p = new PadPanel(PanelSide.Full, L10n.Get("AddEmulatedGames"), platform.Name, settingsRows: inSettings);
            p.SetHints(("A", L10n.Get("AddToLibrary")), ("B", L10n.Get("Back")));

            void Fill(int focus)
            {
                var rows = new List<PadRow>();
                var addable = games.Where(g => g.Playable && !EmulatedLibrary.Has(g)).ToList();
                if (addable.Count > 1)
                    rows.Add(new PadRow
                    {
                        Label = L10n.Format("AddAllEmulatedGames", addable.Count), Glyph = "",
                        Invoke = () => { AddEmulated(addable); changed(); Fill(p.List.Index); },
                    });
                rows.Add(PadRow.Section(L10n.Format("EmulatedGamesFound", games.Count)));
                foreach (var game in games)
                {
                    bool added = EmulatedLibrary.Has(game);
                    string detail = added ? L10n.Get("AlreadyInYourLibrary")
                        : game.Playable ? game.Origin + "  ·  " + L10n.Format("StartsWithEmulator", Emulators.Describe(game.Emulator))
                        : L10n.Format("NoEmulatorFor", Emulators.Needed(platform));
                    rows.Add(new PadRow
                    {
                        Label = game.Name, Detail = detail, PreviewDetail = detail + "\n" + game.Path,
                        Glyph = added ? "" : "", Enabled = game.Playable && !added,
                        Invoke = () => { AddEmulated(new[] { game }); changed(); Fill(p.List.Index); },
                    });
                }
                // Opens on the first game, not on "Add all". After a game is added its row is no longer selectable, so
                // focus lands on the next one.
                p.List.SetRows(rows, focus < 0 ? rows.FindIndex(r => r.Header) + 1 : Math.Min(focus, rows.Count - 1));
            }

            Fill(-1);
            PushSettingsPage(p, platform.Name);
        }

        private void AddEmulated(IReadOnlyCollection<FoundRom> games)
        {
            int added = LibraryService.AddEmulated(games);
            if (added == 0) return;
            // Show them where they landed the next time the Library is in view.
            _pendingLibraryRail = RailKind.Emulated;
            _libraryDirty = true;
            ShowToast(added == 1 ? L10n.Format("AddedToEmulated", games.First().Name) : L10n.Format("AddedCountToEmulated", added));
        }
    }
}
