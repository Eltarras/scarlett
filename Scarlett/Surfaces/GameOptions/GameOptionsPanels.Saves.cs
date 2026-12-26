using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.SaveBackups;
using Scarlett.Surfaces.Themes;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Scarlett.Surfaces
{
    // ≡ Options → Save backups, for a game added by hand: its dated backups, making one now, bringing one back, and which
    // game of Ludusavi's list it is or where its saves are (SaveBackupService).
    internal sealed partial class GameOptionsPanels
    {
        private const string Ticked = "\uE73E", History = "\uE81C";

        private static string When(DateTimeOffset at) => at.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

        private void OpenSaveBackups(Game g)
        {
            var p = new PadPanel(PanelSide.Right, L10n.Get("SaveBackups"), g.Name, 440);
            p.SetHints(("A", L10n.Get("Select")), ("B", L10n.Get("Back")));
            // Follows a backup that ends while it is open, made here or by itself.
            void Updated(string key) { if (key == g.Key) FillSaveBackups(p, g); }
            SaveBackupService.Updated += Updated;
            p.Closed += () => SaveBackupService.Updated -= Updated;
            FillSaveBackups(p, g);
            _host.OpenPanel(p);
        }

        /// <summary>The rows that are known at once, then the saves and the backups when Ludusavi has listed them.</summary>
        private async void FillSaveBackups(PadPanel p, Game g)
        {
            Show(null, null, looking: true, failed: false);
            CurrentSaves? now = null;
            List<SaveCopy>? copies = null;
            bool failed = false;
            try
            {
                // One after the other: they share Ludusavi, and the first also settles which game it is.
                now = await SaveBackupService.CurrentAsync(g);
                copies = await SaveBackupService.CopiesAsync(g);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Saves] {g.Name}'s page: {ex.GetType().Name} {ex.Message}");
                failed = true;
            }
            Show(now, copies, looking: false, failed);

            void Show(CurrentSaves? now, List<SaveCopy>? copies, bool looking, bool failed)
            {
                var (title, own, lastFailed) = SaveBackupService.Chosen(g);
                bool settled = own != null || (title != null && now?.Known != false);
                string saves = looking ? L10n.Get("LookingForSaves")
                    : failed ? L10n.Get("SavesCouldntBeListed")
                    : now is not { Files: > 0 } ? L10n.Get("SavesNoneNow")
                    : now.Written is { } written ? L10n.Format("SavesFound012", now.Files, DownloadFailures.Size(now.Bytes), When(written))
                    : L10n.Format("SavesFound01", now.Files, DownloadFailures.Size(now.Bytes));
                var rows = new List<PadRow>
                {
                    new()
                    {
                        Label = L10n.Get("WhichSaves"), Glyph = "\uE721",
                        Detail = own ?? (settled ? L10n.Format("SavesListedAs0", title!)
                            : looking || failed ? saves : L10n.Get("SavesNotSettled")),
                        Invoke = () => OpenSaveMatch(g),
                    },
                    new()
                    {
                        Label = L10n.Get("BackUpNow"), Glyph = "\uE74E", Enabled = settled,
                        Detail = !settled ? null : lastFailed && !looking ? L10n.Get("SavesLastFailed") : saves,
                        Invoke = () => BackUpNow(g, now, copies?.Where(c => !c.BeforeRestoring).Select(c => (DateTimeOffset?)c.When).FirstOrDefault()),
                    },
                };
                if (!SaveBackupService.CanTell(g)) rows.Add(new PadRow { Label = L10n.Get("SavesByHandOnly"), Detail = L10n.Get("SavesCantTell"), Glyph = "\uE946", Fact = true });
                var usual = copies?.Where(c => !c.BeforeRestoring).ToList();
                rows.Add(PadRow.Section(L10n.Get("Backups")));
                if (usual is { Count: > 0 }) rows.AddRange(usual.Select(Copy));
                else rows.Add(new PadRow { Label = looking ? L10n.Get("LookingForBackups") : failed ? L10n.Get("SavesCouldntBeListed") : L10n.Get("NoBackupsYet"), Enabled = false });
                if (copies?.Where(c => c.BeforeRestoring).ToList() is { Count: > 0 } before)
                {
                    rows.Add(PadRow.Section(L10n.Get("BackupsBeforeRestoring")));
                    rows.AddRange(before.Select(Copy));
                }
                p.List.SetRows(rows, Math.Clamp(p.List.Index, 0, rows.Count - 1));

                PadRow Copy(SaveCopy copy) => new()
                {
                    Label = When(copy.When), Detail = RelativeTime.Ago(copy.When.ToUnixTimeSeconds()), Glyph = History,
                    Invoke = () => AskToRestore(g, copy, now),
                };
            }
        }

        private async void BackUpNow(Game g, CurrentSaves? now, DateTimeOffset? newest, bool evenOlder = false)
        {
            if (ThemePreview.Holds(PreviewGate.SaveSetting)) return;
            _host.ShowToast(L10n.Format("BackingUpSaves0", g.Name), NoticeKind.Working);
            var outcome = await SaveBackupService.BackUpAsync(g, byHand: true, evenOlder);
            if (outcome == SaveOutcome.Older)
            {
                // The newest backup is newer than any save there is: an older one was brought back, most likely.
                _host.HideToast();
                Ask(g, L10n.Get("BackUpOlderSaves"), L10n.Get("NewestBackup"), newest, now, L10n.Get("BackUpAnyway"), null,
                    () => BackUpNow(g, now, newest, evenOlder: true));
                return;
            }
            var (text, kind) = outcome switch
            {
                SaveOutcome.Done => ("SavesBackedUp0", NoticeKind.Info),
                SaveOutcome.Same => ("SavesAlreadyBackedUp0", NoticeKind.Info),
                SaveOutcome.Running => ("SavesCloseFirst0", NoticeKind.Error),
                SaveOutcome.NotSure => ("SavesWhichGame0", NoticeKind.Error),
                SaveOutcome.Nothing or SaveOutcome.NoMatch => ("SavesNoneFound0", NoticeKind.Error),
                _ => ("SavesNotBackedUp0", NoticeKind.Error),
            };
            _host.ShowToast(L10n.Format(text, g.Name), kind);
        }

        /// <summary>
        /// A question about a backup and the saves there are now, always with the date of both. Rows of their own: a question's
        /// title has room for two lines, which cut the second date off.
        /// </summary>
        private void Ask(Game g, string question, string backup, DateTimeOffset? when, CurrentSaves? now, string yes, string? detail, Action action)
        {
            if (ThemePreview.Holds(PreviewGate.SaveSetting)) return;
            var p = new PadPanel(PanelSide.Right, g.Name, question, 440);
            p.SetHints(("A", L10n.Get("Select")), ("B", L10n.Get("Back")));
            string current = now is not { Files: > 0 } ? L10n.Get("SavesNoneNow") : now.Written is { } written ? When(written) : L10n.Get("DateNotKnown");
            p.List.SetRows(new[]
            {
                new PadRow { Label = backup, Detail = when is { } at ? When(at) : L10n.Get("DateNotKnown"), Glyph = History, Fact = true },
                new PadRow { Label = L10n.Get("SavesOnThisDevice"), Detail = current, Glyph = "\uE74E", Fact = true },
                new PadRow { Label = yes, Detail = detail, Glyph = "\uE73E", Invoke = () => { p.Back?.Invoke(); action(); } },
                new PadRow { Label = L10n.Get("Cancel"), Glyph = "\uE711", Invoke = () => p.Back?.Invoke() },
            }, 2);
            p.List.HoldTaps();
            _host.OpenPanel(p);
        }

        /// <summary>Always asked, with the date of the backup and of the saves it takes the place of.</summary>
        private void AskToRestore(Game g, SaveCopy copy, CurrentSaves? now)
        {
            Ask(g, L10n.Get("RestoreThisBackup"), L10n.Get("ThisBackup"), copy.When, now, L10n.Get("RestoreSaves"),
                now is { Files: 0 } ? null : L10n.Get("RestoreSavesDescription"), async () =>
            {
                _host.ShowToast(L10n.Format("RestoringSaves0", g.Name), NoticeKind.Working);
                switch (await SaveBackupService.RestoreAsync(g, copy))
                {
                    case SaveOutcome.Done: _host.ShowToast(L10n.Format("RestoredSaves01", g.Name, When(copy.When))); break;
                    case SaveOutcome.Running: _host.ShowToast(L10n.Format("SavesCloseFirst0", g.Name), NoticeKind.Error); break;
                    case SaveOutcome.NotKept: _host.ShowToast(L10n.Format("RestoreNotKept0", g.Name), NoticeKind.Error); break;
                    default: _host.ShowToast(L10n.Format("RestoreFailed01", g.Name, L10n.Get("BackupsBeforeRestoring")), NoticeKind.Error); break;
                }
            });
        }

        /// <summary>Which game of Ludusavi's list this is: the names like its own, a search, or a folder the player knows.</summary>
        private void OpenSaveMatch(Game g)
        {
            var p = new PadPanel(PanelSide.Right, L10n.Get("WhichSaves"), g.Name, 440);
            p.SetHints(("A", L10n.Get("Select")), ("B", L10n.Get("Back")));
            _host.OpenPanel(p);
            Search(g.MatchName);

            async void Search(string name)
            {
                Show(name, null, false);
                SaveMatch? found = null;
                try { found = await SaveBackupService.SearchAsync(name); }
                catch (Exception ex) { DebugLogger.Log($"[Saves] search: {ex.GetType().Name} {ex.Message}"); }
                Show(name, found, found == null);
            }

            void Show(string name, SaveMatch? found, bool failed)
            {
                var (title, own, _) = SaveBackupService.Chosen(g);
                var rows = new List<PadRow>
                {
                    new()
                    {
                        Label = L10n.Get("SearchByAnotherName"), Glyph = "\uE721", Detail = name,
                        Invoke = () => _textEntry.Edit(L10n.Get("SearchByAnotherName"), L10n.Get("NameOfTheGame"), name, typed => { if (typed != null) Search(typed); }),
                    },
                    new()
                    {
                        Label = L10n.Get("ChooseItsSaveFolder"), Glyph = own != null ? Ticked : "\uE8B7", Detail = own ?? L10n.Get("ChooseItsSaveFolderDescription"),
                        Invoke = () => PickSaveFolder(g, p),
                    },
                    PadRow.Section(L10n.Get("InLudusavisList")),
                };
                var names = found?.Likely.ToList() ?? new List<string>();
                if (own == null && title != null && !names.Contains(title)) names.Insert(0, title);
                rows.AddRange(names.Select(n => new PadRow
                {
                    Label = n, Glyph = own == null && n == title ? Ticked : "\uE7FC",
                    Invoke = () =>
                    {
                        if (ThemePreview.Holds(PreviewGate.SaveSetting)) return;
                        SaveBackupService.Choose(g, n, null);
                        p.Back?.Invoke();
                    },
                }));
                if (failed) rows.Add(new PadRow { Label = L10n.Get("LudusavisListNotLoaded"), Enabled = false });
                else if (found == null) rows.Add(new PadRow { Label = L10n.Get("LookingInTheList"), Enabled = false });
                else if (names.Count == 0) rows.Add(new PadRow { Label = L10n.Format("NothingInTheListLike0", name), Enabled = false });
                // On the names once they are there: they are what the page is for.
                p.List.SetRows(rows, names.Count > 0 ? 3 : Math.Clamp(p.List.Index, 0, 1));
            }
        }

        /// <summary>The folder browser, from the user's own folder, where most games' save folders are.</summary>
        private void PickSaveFolder(Game g, PadPanel match)
        {
            if (ThemePreview.Holds(PreviewGate.SaveSetting)) return;
            string start = SaveBackupService.Chosen(g).OwnFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            _addGame.BrowseForFile(L10n.Get("ChooseItsSaveFolder"), g.Name, _ => false, (_, _) => { }, start, L10n.Get("Open"),
                (folder, browser) => new PadRow
                {
                    Label = L10n.Get("UseThisFolder"), Glyph = Ticked, Detail = folder,
                    Invoke = () =>
                    {
                        if (!SaveBackupService.CanBeSaves(folder))
                        {
                            _host.ShowToast(L10n.Get("SaveFolderTooWide"), NoticeKind.Error);
                            return;
                        }
                        SaveBackupService.Choose(g, null, folder);
                        browser.Back?.Invoke();
                        match.Back?.Invoke();
                    },
                });
        }
    }
}
