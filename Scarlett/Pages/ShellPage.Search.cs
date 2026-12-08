using Microsoft.UI.Xaml;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Pages
{
    // The search bars' cursor, getting store games, and keeping the screens in step with downloads.
    public sealed partial class ShellPage
    {
        private static string StoreName(GameSource s) => UnifiedStore.StoreName(s);

        // ── Search bars (Library, Game Pass, Store) ─────────────────────
        // Moving onto a search bar only puts the cursor there; A starts typing and brings up the keyboard. Y does both.
        // Each screen keeps its own box (ISearchable); the cursor on it is kept here.

        private bool _searchSelected;

        private bool SearchEditing => SurfaceOf(_tab) is ISearchable search && search.SearchEditing;

        /// <summary>The cursor is on the current page's search bar (typing or not), so the page's own ring steps aside.</summary>
        private bool CursorOnSearch => (_searchSelected || SearchEditing) && SurfaceOf(_tab) is ISearchable;

        private void SelectSearch()
        {
            _searchSelected = true;
            _zone = Zone.Content;
            RefreshFocusVisuals();
            UpdateFooter();
            UiSound.Play(ElementSoundKind.Focus);
        }

        private void BeginSearch()
        {
            if (!_searchSelected) SelectSearch();
            (SurfaceOf(_tab) as ISearchable)?.BeginTyping();
            UpdateFooter();
        }

        /// <summary>Off the search bar: back to the games, or on up to the header.</summary>
        private void LeaveSearch(bool toHeader)
        {
            bool editing = SearchEditing;
            _searchSelected = false;
            if (editing)
            {
                OnScreenKeyboard.Hide();
                // The page itself takes focus back (Root is a plain Grid and can't, which left the box focused).
                Focus(FocusState.Programmatic);
            }
            if (toHeader) SetZone(Zone.Header, HeaderItems().Count - 1);
            else SetZone(Zone.Content);
        }

        private void SelectCatalogContent()
        {
            if (CursorOnSearch) { LeaveSearch(false); return; }
            // Keep arrow keys on the page's controller path after a pointer selection inside a ScrollViewer.
            Focus(FocusState.Programmatic);
            if (_zone != Zone.Content) SetZone(Zone.Content);
        }

        /// <summary>Drop the search bar's cursor without moving anywhere (switching pages).</summary>
        private void ResetSearchCursor()
        {
            if (SearchEditing) { OnScreenKeyboard.Hide(); Focus(FocusState.Programmatic); }
            _searchSelected = false;
        }

        private bool CatalogSearchInput(PadButton button)
        {
            if (!CursorOnSearch) return false;
            if (SearchEditing)
            {
                if (button is PadButton.LB or PadButton.RB) return false;
                if (button == PadButton.A && SurfaceOf(_tab) is ISearchable search) search.SubmitSearch();
                if (button is PadButton.A or PadButton.B or PadButton.Down) LeaveSearch(false);
                else if (button == PadButton.Up) LeaveSearch(true);
                return true;
            }
            switch (button)
            {
                case PadButton.A or PadButton.Y: BeginSearch(); return true;
                case PadButton.B or PadButton.Down: LeaveSearch(false); return true;
                case PadButton.Up: LeaveSearch(true); return true;
                case PadButton.Left or PadButton.Right: return true;
                default: return false; // bumpers, X, Menu and View work as usual
            }
        }

        private static Game? InstalledFor(StoreItem s) => LibraryService.Games.FirstOrDefault(g =>
            (s.Source == GameSource.Xbox && g.StoreId != null && g.StoreId.Equals(s.Id, StringComparison.OrdinalIgnoreCase)) ||
            (s.Source != GameSource.Xbox && g.Source == s.Source && g.SourceId == s.Id));

        /// <summary>Play it if installed, show its download if one is running, otherwise download it in Scarlett.</summary>
        private async Task GetStoreItemAsync(StoreItem s)
        {
            if (InstalledFor(s) is Game installed) { _gamePage.OpenGame(installed); return; }
            if (DownloadManager.Find(s) is DownloadJob job && job.Active) { OpenOptions(); return; }
            if (s.Source == GameSource.Epic)
            {
                try { _epicSignedIn = await Legendary.IsSignedInAsync(); }
                catch { _epicSignedIn = false; }
                if (!_epicSignedIn)
                {
                    OpenEpicSignIn(() => StartStoreDownload(s));
                    return;
                }
            }
            StartStoreDownload(s);
        }

        private void StartStoreDownload(StoreItem s)
        {
            if (DownloadManager.Find(s) is { Active: true }) return;
            UiSound.Play(ElementSoundKind.Invoke);
            DownloadManager.Start(s);
            ShowToast(L10n.Format("Downloading0", s.Title));
        }

        /// <summary>Library → Downloads, from the header's download indicator.</summary>
        private void ShowDownloads()
        {
            _librarySurface.ShowNext(LibrarySection.Downloads);
            ShowTab(Tab.Library);
        }

        /// <summary>Keep tile badges, the Downloads section and the header indicator in sync with downloads.</summary>
        private void OnDownloadsChanged()
        {
            _gamePassFeed.RefreshBadges();
            _storeFeed.RefreshPrices();
            if (_gamePage.Product != null) _gamePage.Refresh();
            _librarySurface.DownloadsChanged();

            var active = DownloadManager.ActiveJobs.ToList();
            DownloadIndicator.Visibility = active.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (active.Count > 0)
                DownloadIndicatorText.Text = active.Count == 1 ? active[0].Badge : $"{active.Count} · {active.Average(j => j.Progress):P0}";
        }
    }
}
