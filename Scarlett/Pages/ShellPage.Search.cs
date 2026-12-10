using Microsoft.UI.Xaml;
using Scarlett.Layout;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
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
        // Each screen keeps its own box (ISearchable); the bar is a region of the screen (ScreenRegions.Search), so the
        // cursor on it is the focus manager's.

        private bool SearchSelected => _focus.On(ScreenRegions.Search);

        private bool SearchEditing => ShowingTab is ISearchable search && search.SearchEditing;

        /// <summary>The cursor is on the current page's search bar (typing or not), so the page's own ring steps aside.</summary>
        private bool CursorOnSearch => (SearchSelected || SearchEditing) && ShowingTab is ISearchable;

        private void BeginSearch()
        {
            if (!SearchSelected) CursorTo(new FocusSpot(false, ScreenRegions.Search));
            (ShowingTab as ISearchable)?.BeginTyping();
            UpdateFooter();
        }

        /// <summary>Off the search bar by its moves: Down (and B) back to the games, Up on to the header.</summary>
        private void LeaveSearch(bool toHeader)
        {
            if (SearchEditing)
            {
                OnScreenKeyboard.Hide();
                // The page itself takes focus back (Root is a plain Grid and can't, which left the box focused).
                Focus(FocusState.Programmatic);
            }
            var to = _focus.Find(new FocusSpot(false, ScreenRegions.Search), toHeader ? FocusManager.Up : FocusManager.Down) ?? _focus.Start;
            if (to is { } spot) CursorTo(spot);
        }

        private void SelectCatalogContent()
        {
            if (CursorOnSearch) { LeaveSearch(false); return; }
            // Keep arrow keys on the page's controller path after a pointer selection inside a ScrollViewer.
            Focus(FocusState.Programmatic);
            if (!InContent && _focus.Start is { } start) CursorTo(start);
        }

        /// <summary>Lets go of the search box's typing when switching pages; showing the page puts the cursor where it starts.</summary>
        private void ResetSearchCursor()
        {
            if (SearchEditing) { OnScreenKeyboard.Hide(); Focus(FocusState.Programmatic); }
        }

        private bool CatalogSearchInput(PadButton button)
        {
            if (!CursorOnSearch) return false;
            if (SearchEditing)
            {
                if (button is PadButton.LB or PadButton.RB) return false;
                if (button == PadButton.A && ShowingTab is ISearchable search) search.SubmitSearch();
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

        /// <summary>Play it if installed, show its download if one is running, otherwise download it in Scarlett.</summary>
        private async Task GetStoreItemAsync(StoreItem s)
        {
            if (GameOptionsPanels.InstalledFor(s) is Game installed) { _gamePage.OpenGame(installed); return; }
            if (DownloadManager.Find(s) is DownloadJob job && job.Active) { _gameOptions.OpenOptions(); return; }
            if (s.Source == GameSource.Epic)
            {
                try { _signIn.EpicSignedIn = await Legendary.IsSignedInAsync(); }
                catch { _signIn.EpicSignedIn = false; }
                if (!_signIn.EpicSignedIn)
                {
                    _signIn.OpenEpicSignIn(() => StartStoreDownload(s));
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
            _librarySurface.ShowNext(LibraryViewModel.Downloads);
            ShowTab(_librarySurface);
        }

        /// <summary>Keep tile badges, the Downloads section and the header indicator in sync with downloads.</summary>
        private void OnDownloadsChanged()
        {
            _gamePassFeed.RefreshBadges();
            _storeFeed.RefreshPrices();
            if (_gamePage.Product != null) _gamePage.Refresh();
            _librarySurface.DownloadsChanged();

            var active = DownloadManager.ActiveJobs.ToList();
            bool wasShowing = DownloadIndicator.Visibility == Visibility.Visible;
            DownloadIndicator.Visibility = active.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (wasShowing != active.Count > 0) KeepHeaderPlace(wasShowing);
            if (active.Count > 0)
                DownloadIndicatorText.Text = active.Count == 1 ? active[0].Badge : $"{active.Count} · {active.Average(j => j.Progress):P0}";
        }
    }
}
