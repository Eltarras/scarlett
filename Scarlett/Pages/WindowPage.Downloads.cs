using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using Scarlett.Surfaces;
using Scarlett.Surfaces.Themes;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Pages
{
    // The window's Downloads, in place of the games: the same queue, words and rules as full screen's Library → Downloads,
    // with ordinary buttons. A step of a download changes its line in place; the lines are only put in order again when
    // the queue changes. While another section shows, only the number on the left follows.
    public sealed partial class WindowPage
    {
        private const int DownloadArtWidth = 256;

        private sealed class DownloadLine
        {
            internal required DownloadJob Job { get; init; }
            internal required Border Root { get; init; }
            internal required TextBlock Status { get; init; }
            internal required ProgressBar Progress { get; init; }
            internal required TextBlock IsNext { get; init; }
            internal required Button Main { get; init; }
            internal required Button First { get; init; }
            internal required Button Cancel { get; init; }
            internal required Button FreeSpace { get; init; }
        }

        private readonly List<DownloadLine> _downloads = new();
        private StackPanel? _allDownloads;
        private Button? _pauseAll, _cancelAll;
        private TextBlock? _upNext;

        private bool OnDownloads => _section == LibraryViewModel.Downloads;

        private void StartDownloads() => DownloadManager.Changed += DownloadsChanged;

        private void StopDownloads()
        {
            DownloadManager.Changed -= DownloadsChanged;
            DownloadsList.Children.Clear();
            _downloads.Clear();
        }

        /// <summary>The number beside Downloads: those under way or waiting; none, no number.</summary>
        private static string ActiveDownloads() => DownloadManager.ActiveJobs.Count() is > 0 and var active ? active.ToString() : "";

        /// <summary>Told on this page's thread, at every step of a download.</summary>
        private void DownloadsChanged()
        {
            if (_closed) return;
            if (_sections.FirstOrDefault(s => s.Id == LibraryViewModel.Downloads) is { } section) section.Count = ActiveDownloads();
            if (OnDownloads) RefreshDownloads();
        }

        /// <summary>Shows the downloads when their section is picked, and the games again when another is. True for the downloads.</summary>
        private bool ShowDownloads()
        {
            bool shown = DownloadsPage.Visibility == Visibility.Visible;
            if (!OnDownloads)
            {
                if (!shown) return false;
                DownloadsPage.Visibility = Visibility.Collapsed;
                ListButton.Visibility = CoversButton.Visibility = Visibility.Visible;
                ShowCovers(SettingsStore.Data.WindowCovers);
                return false;
            }
            _lastSection = _section;
            if (!shown)
            {
                DownloadsPage.Visibility = Visibility.Visible;
                GamesList.Visibility = GamesCovers.Visibility = Columns.Visibility = Stores.Visibility =
                    ListButton.Visibility = CoversButton.Visibility = Visibility.Collapsed;
                Heading.Text = L10n.Get("Downloads");
                Nothing.Text = L10n.Get("WindowNothingDownloading");
                ShowDetails();
            }
            RefreshDownloads();
            return true;
        }

        /// <summary>The search box finds games: what is typed on Downloads looks among all of them.</summary>
        private void SearchGames()
        {
            if (_closed || SearchStorePage()) return;
            if (OnFriends) { FillFriends(); return; }
            if (OnDownloads && SearchBox.Text.Trim().Length > 0 && _sections.FirstOrDefault(s => s.Id == LibraryViewModel.AllGames) is { } all)
                Sections.SelectedItem = all;
            else FillGames();
        }

        // ── The lines ───────────────────────────────────────────────────

        private void RefreshDownloads()
        {
            var jobs = DownloadQueue.Listed(DownloadManager.Jobs, job => job.State);
            if (_allDownloads == null || !_downloads.Select(line => line.Job).SequenceEqual(jobs)) ListDownloads(jobs);
            Nothing.Visibility = jobs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _allDownloads!.Visibility = jobs.Any(job => job.Active) ? Visibility.Visible : Visibility.Collapsed;
            Label(_pauseAll!, L10n.Get(DownloadManager.ResumesAll ? "ResumeAll" : "PauseAll"));
            foreach (var line in _downloads) Refresh(line);
        }

        /// <summary>Puts the lines in the queue's order. A download keeps its line, and the button that had the focus keeps it.</summary>
        private void ListDownloads(List<DownloadJob> jobs)
        {
            if (_allDownloads == null)
            {
                _pauseAll = DownloadButton(L10n.Get("PauseAll"), PauseOrResumeAll);
                _cancelAll = DownloadButton(L10n.Get("CancelAll"), CancelAll);
                _allDownloads = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _pauseAll, _cancelAll } };
                _upNext = new TextBlock
                {
                    Text = L10n.Get("UpNext"), FontSize = TypeRamp.Caption, FontWeight = TypeRamp.SemiBold,
                    Foreground = Palette.Paint(Palette.TextTertiary), Margin = new Thickness(0, 8, 0, 0),
                };
            }
            var focused = XamlRoot == null ? null : FocusManager.GetFocusedElement(XamlRoot) as Button;
            var state = focused?.FocusState ?? FocusState.Unfocused;

            var lines = jobs.Select(job => _downloads.FirstOrDefault(line => ReferenceEquals(line.Job, job)) ?? NewLine(job)).ToList();
            _downloads.Clear();
            _downloads.AddRange(lines);
            DownloadsList.Children.Clear();
            DownloadsList.Children.Add(_allDownloads);
            for (int i = 0; i < lines.Count; i++)
            {
                if (i == 1) DownloadsList.Children.Add(_upNext!);
                DownloadsList.Children.Add(lines[i].Root);
            }

            if (focused == null || state == FocusState.Unfocused) return;
            if (focused != _pauseAll && focused != _cancelAll && !lines.Any(l => focused == l.Main || focused == l.First || focused == l.Cancel || focused == l.FreeSpace)) return;
            DownloadsList.UpdateLayout();
            focused.Focus(state);
        }

        private DownloadLine NewLine(DownloadJob job)
        {
            var art = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            ShowDownloadArt(job, art);
            var picture = new Border { Width = 112, Height = 63, CornerRadius = Shape.CornerSmall, Background = Palette.Paint(Palette.ArtPlaceholder), Child = art };

            var status = new TextBlock
            {
                FontSize = TypeRamp.Caption, Foreground = Palette.Paint(Palette.TextSecondary),
                TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var progress = new ProgressBar { Minimum = 0, Maximum = 1, Foreground = Palette.Paint(Palette.Accent) };
            AutomationProperties.SetName(progress, job.Title);
            var text = new StackPanel
            {
                Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = job.Title, FontSize = TypeRamp.BodySmall, FontWeight = TypeRamp.SemiBold,
                        Foreground = Palette.Paint(Palette.Text), TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                    new TextBlock
                    {
                        Text = UnifiedStore.StoreName(job.Source) + (job.Updates != null ? " · " + L10n.Get("UpdateGame") : ""),
                        FontSize = TypeRamp.Caption, Foreground = Palette.Paint(Palette.TextTertiary), TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                    progress,
                    status,
                },
            };

            var isNext = new TextBlock
            {
                Text = L10n.Get("DownloadIsNext"), FontSize = TypeRamp.Caption, FontWeight = TypeRamp.SemiBold,
                Foreground = Palette.Paint(Palette.Accent), VerticalAlignment = VerticalAlignment.Center,
            };
            var main = DownloadButton(job.MainLabel, () => PressMain(job));
            var first = DownloadButton(L10n.Get("DownloadFirst"), () => { if (!Held()) DownloadManager.DownloadFirst(job); });
            var cancel = DownloadButton(L10n.Get("Cancel"), () => CancelOrRemove(job));
            var freeSpace = DownloadButton(L10n.Get("FreeUpSpace") + "…", _freeSpace);
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center,
                Children = { isNext, main, first, freeSpace, cancel },
            };

            var grid = new Grid { ColumnSpacing = 14 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(text, 1);
            Grid.SetColumn(buttons, 2);
            grid.Children.Add(picture);
            grid.Children.Add(text);
            grid.Children.Add(buttons);
            return new DownloadLine
            {
                Job = job, Status = status, Progress = progress, IsNext = isNext, Main = main, First = first, Cancel = cancel, FreeSpace = freeSpace,
                Root = new Border { Padding = new Thickness(10), CornerRadius = Shape.CornerMedium, Background = Palette.Paint(Palette.SurfaceRaised), Child = grid },
            };
        }

        private static Button DownloadButton(string text, Action pressed)
        {
            var button = new Button { Content = text, FontSize = TypeRamp.Caption, VerticalAlignment = VerticalAlignment.Center };
            button.Click += (_, _) => pressed();
            return button;
        }

        private static void Label(Button button, string text)
        {
            if (button.Content as string != text) button.Content = text;
        }

        /// <summary>A line's words, bar and buttons as its download is now.</summary>
        private static void Refresh(DownloadLine line)
        {
            var job = line.Job;
            string status = job.StatusLine;
            if (line.Status.Text != status) line.Status.Text = status;
            line.Progress.Value = job.Progress;
            line.Progress.IsIndeterminate = job.State is DownloadState.Starting or DownloadState.Installing;
            line.Progress.Opacity = job.State == DownloadState.Queued ? 0.4 : 1;
            Label(line.Main, job.MainLabel);
            line.Main.Visibility = Shown(job.MainAction != DownloadAction.None);
            line.First.Visibility = Shown(DownloadManager.CanGoFirst(job));
            line.IsNext.Visibility = Shown(DownloadManager.IsNext(job));
            line.FreeSpace.Visibility = Shown(job.State == DownloadState.Failed && job.Failure == DownloadFailure.DiskSpace);
            Label(line.Cancel, L10n.Get(job.Active ? "Cancel" : "Remove"));
        }

        private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

        /// <summary>The picture full screen's Downloads shows: the store's wide one, or an installed game's own.</summary>
        private async void ShowDownloadArt(DownloadJob job, Image image)
        {
            try
            {
                string? path = null;
                if (job.Updates is { } installed)
                    path = await Task.Run(async () => await ArtworkService.GetAsync(installed, ArtKind.Hero) ?? await LibraryFeed.CoverArtAsync(installed));
                else if ((job.Item.HeroUrl ?? job.Item.CoverUrl) is { } url)
                    path = await ArtworkService.GetUrlAsync(url, $"store_{job.Source}_{job.Item.Id}_{(job.Item.HeroUrl != null ? "hero" : "cover")}");
                if (path == null || _closed) return;
                image.Source = new BitmapImage { DecodePixelWidth = DownloadArtWidth, UriSource = new Uri(path) };
            }
            catch (Exception ex) { DebugLogger.Log($"[Window] a download's picture failed: {ex.Message}"); }
        }

        // ── The buttons ─────────────────────────────────────────────────

        /// <summary>A theme that is only tried on changes no download (docs/theme-packages.md, section 4).</summary>
        private static bool Held() => ThemePreview.Holds(PreviewGate.Install);

        private void PressMain(DownloadJob job)
        {
            if (Held()) return;
            if (job.NeedsSteamSignIn) _openThere(shell => ((IShellHost)shell).OpenSteamAccount());
            else if (!DownloadManager.Press(job)) SayCantPause();
        }

        private void CancelOrRemove(DownloadJob job)
        {
            if (Held()) return;
            if (!job.Active) DownloadManager.Remove(job);
            else if (job.Updates == null)
                Ask(L10n.Format("CancelDownloading0", job.Title), "", L10n.Get("CancelDownload"), L10n.Get("No"), () => DownloadManager.Cancel(job));
            else if (!job.Begun) DownloadManager.Cancel(job);
            else Ask(UpdateText.StopQuestion(job), "", L10n.Get("StopUpdate"), L10n.Get("No"), () => DownloadManager.Cancel(job));
        }

        private void PauseOrResumeAll()
        {
            if (Held()) return;
            if (DownloadManager.ResumesAll) DownloadManager.ResumeAll();
            else if (!DownloadManager.PauseAll()) SayCantPause();
        }

        private void CancelAll()
        {
            if (Held() || !DownloadManager.Jobs.Any(job => job.Active)) return;
            Ask(L10n.Get("CancelAllDownloads"), "", L10n.Get("CancelAll"), L10n.Get("No"), () =>
            {
                foreach (var job in DownloadManager.Jobs.ToList()) DownloadManager.Cancel(job);
            });
        }

        private void SayCantPause() => Say(L10n.Get("SteamDownloadsCanTBePausedFromScarlettYet"), NoticeKind.Info);
    }
}
