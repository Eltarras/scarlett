using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.SaveBackups;
using Scarlett.Surfaces.Themes;
using System;
using System.Collections.Generic;
using System.IO;

namespace Scarlett.Surfaces
{
    // Settings → Library → Save backups: the switch, the folder and how many are kept. Experimental channel only.
    internal sealed partial class LibrarySettingsRows
    {
        /// <summary>The folder backups go in when the player picks one that has other things in it (OneDrive itself).</summary>
        private const string BackupFolderName = "Scarlett Save Backups";

        /// <summary>Ludusavi and its list are being downloaded.</summary>
        private static bool _preparingSaves;

        /// <summary>Copying the saves of games added by hand after they close (library.saves).</summary>
        private PadRow[] SaveBackupRows()
        {
            if (!SaveBackupService.Offered) return [];
            var d = SettingsStore.Data;
            var rows = new List<PadRow>
            {
                PadRow.Section(L10n.Get("SaveBackups")),
                new()
                {
                    Label = L10n.Get("BackUpSaves"), Glyph = "\uE81C",
                    Detail = L10n.Get("SaveBackupsDescription"),
                    Note = () => _preparingSaves ? L10n.Get("DownloadingLudusavi") : null,
                    IsOn = () => d.SaveBackups,
                    Adjust = _ =>
                    {
                        d.SaveBackups = !d.SaveBackups;
                        Saved(nameof(d.SaveBackups));
                        SaveBackupService.Changed();
                        Settings.Rebuild(); // its own rows come and go with it
                        if (d.SaveBackups) PrepareSaves();
                    },
                },
            };
            if (!d.SaveBackups) return [.. rows];
            rows.Add(new()
            {
                Label = L10n.Get("SaveBackupFolder"), Glyph = "\uE8B7", Indent = true, OpensPage = true,
                Detail = L10n.Get("SaveBackupFolderDescription"),
                Value = () => SaveBackupRules.ShortPath(SaveBackupService.Folder),
                Note = () => SaveBackupService.Folder is var folder && SaveBackupRules.ShortPath(folder) != folder ? folder : null,
                Invoke = PickBackupFolder,
                XLabel = () => SettingsStore.Clean(d.SaveBackupFolder) == null ? null : L10n.Get("ResetToDefault"),
                XAction = () => UseBackupFolder(null),
            });
            rows.Add(new()
            {
                Label = L10n.Get("SaveBackupCopies"), Glyph = "\uE8C8", Indent = true, Stepper = true,
                Detail = L10n.Get("SaveBackupCopiesDescription"),
                Value = () => SaveBackupRules.Copies(d.SaveBackupCopies).ToString(),
                Adjust = dir =>
                {
                    int copies = SaveBackupRules.Copies(SaveBackupRules.Copies(d.SaveBackupCopies) + dir);
                    if (copies == d.SaveBackupCopies) return;
                    d.SaveBackupCopies = copies;
                    Saved(nameof(d.SaveBackupCopies));
                },
            });
            return [.. rows];
        }

        private async void PrepareSaves()
        {
            if (_preparingSaves) return;
            _preparingSaves = true;
            Settings.Refresh();
            bool ready = await SaveBackupService.PrepareAsync();
            _preparingSaves = false;
            Settings.Refresh();
            if (!ready && SaveBackupService.On) Host.ShowToast(L10n.Get("LudusaviNotDownloaded"), NoticeKind.Error);
        }

        /// <summary>The folder browser, opening where backups go now or else in the user's own folder.</summary>
        private void PickBackupFolder()
        {
            if (ThemePreview.Holds(PreviewGate.SaveSetting)) return;
            string start = Directory.Exists(SaveBackupService.Folder) ? SaveBackupService.Folder : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            _files.BrowseForFile(L10n.Get("SaveBackupFolder"), L10n.Get("SaveBackupFolderChoose"), _ => false, (_, _) => { }, start,
                L10n.Get("Open"), (folder, browser) => new PadRow
                {
                    Label = L10n.Get("UseThisFolder"), Glyph = "\uE73E", Detail = InBackupFolder(folder),
                    Invoke = () => { if (UseBackupFolder(InBackupFolder(folder))) browser.Back?.Invoke(); },
                });
        }

        private static string InBackupFolder(string picked) =>
            Path.GetFileName(Path.TrimEndingDirectorySeparator(picked)).Equals(BackupFolderName, StringComparison.OrdinalIgnoreCase)
                || picked.Equals(SettingsStore.Data.SaveBackupFolder, StringComparison.OrdinalIgnoreCase)
                ? picked : Path.Combine(picked, BackupFolderName);

        /// <summary>
        /// Backups go here from now on (null: the usual folder). Nothing is moved: the earlier ones stay in each game's list.
        /// Ludusavi makes the folder with the first backup, not Scarlett (see Ludusavi).
        /// </summary>
        private bool UseBackupFolder(string? folder)
        {
            if (!SaveBackupService.CanHoldCopies(folder ?? SaveBackupService.DefaultFolder))
            {
                Host.ShowToast(L10n.Get("SaveBackupFolderInSaves"), NoticeKind.Error);
                return false;
            }
            SettingsStore.Data.SaveBackupFolder = folder;
            Saved(nameof(ScarlettSettingsData.SaveBackupFolder));
            Settings.Refresh();
            return true;
        }
    }
}
