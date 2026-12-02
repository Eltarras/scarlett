using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Foundation;

namespace Scarlett.Pages
{
    /// <summary>
    /// The first-run tour: a guided walk through the real launcher. Each stop highlights one part of the screen and asks
    /// for the button that uses it (move along Home, open options, close them, switch tabs, ...); the press goes through
    /// to the launcher, so the user learns by doing. Buttons that would leave the tour (playing a game, closing one) are
    /// held back until it's over. Holding B for a second skips the tour; Settings → About can start it again.
    /// </summary>
    public sealed partial class ShellPage
    {
        private enum TourStop { Welcome, Browse, Options, CloseOptions, System, CloseSystem, Library, BackHome, QuickResume, GameMenu, GameMenuPreview, Done }

        private static readonly TimeSpan TourSkipHold = TimeSpan.FromSeconds(1.1);
        private static bool CanShowTourMenu => PowerService.Supported && PowerService.ScarlettControl && SettingsStore.Data.InGameMenu;

        private List<TourStop> _tourStops = new();
        private int _tourIndex;
        private int _tourMoves;
        private bool _tourMenuShowing;
        private DispatcherTimer? _tourTimer;
        private DateTime? _tourSkipSince;
        private int _tourNudge;

        private bool TourActive => WelcomeTour.Visibility == Visibility.Visible;
        private TourStop CurrentTourStop => _tourStops[_tourIndex];

        /// <summary>Start the tour the first time the launcher shows Home after setup; keep it on screen while it runs.</summary>
        private void ShowWelcomeTourIfNeeded()
        {
            var settings = SettingsStore.Data;
            if (Visibility != Visibility.Visible || !settings.OnboardingCompleted || settings.WelcomeTourCompleted)
            {
                if (TourActive) HideWelcomeTour();
                return;
            }
            if (TourActive)
            {
                CheckTourProgress();
                return;
            }
            if (_tab != Tab.Home || _menuOpen || _pageOpen) return;

            CloseAllPanels();
            _tourStops = new List<TourStop> { TourStop.Welcome, TourStop.Browse, TourStop.Options, TourStop.CloseOptions,
                TourStop.System, TourStop.CloseSystem, TourStop.Library, TourStop.BackHome, TourStop.QuickResume };
            if (CanShowTourMenu) _tourStops.AddRange(new[] { TourStop.GameMenu, TourStop.GameMenuPreview });
            _tourStops.Add(TourStop.Done);
            _tourIndex = 0;
            _tourSkipSince = null;
            if (_zone != Zone.Content) SetZone(Zone.Content, 0); // the tour starts on the game row
            WelcomeTour.Visibility = Visibility.Visible;
            if (_tourTimer == null)
            {
                _tourTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
                _tourTimer.Tick += (_, _) => TourTick();
            }
            _tourTimer.Start();
            EnterTourStop();
            DebugLogger.Log("[Onboarding] tour started");
        }

        /// <summary>Settings → About → Take the tour.</summary>
        private void RestartWelcomeTour()
        {
            SettingsStore.Data.WelcomeTourCompleted = false;
            SettingsStore.Save();
            CloseAllPanels();
            if (_tab != Tab.Home) ShowTab(Tab.Home); // starts the tour
            else ShowWelcomeTourIfNeeded();
        }

        // ── Stops ───────────────────────────────────────────────────────

        /// <summary>Stops that don't fit the current state (no game to show options for) are passed over.</summary>
        private bool TourStopApplies(TourStop stop) => stop switch
        {
            TourStop.Options or TourStop.CloseOptions => HeroGame != null,
            _ => true,
        };

        private void EnterTourStop()
        {
            while (_tourIndex < _tourStops.Count - 1 && !TourStopApplies(CurrentTourStop)) _tourIndex++;
            _tourMoves = 0;
            var stop = CurrentTourStop;
            bool hasGame = HeroGame != null;
            bool moreTabs = IsTabVisible(Tab.GamePass) || IsTabVisible(Tab.Store);

            (string title, string body, (string Glyph, string Text)[] prompt) = stop switch
            {
                TourStop.Welcome => ("Welcome to Scarlett",
                    "Let’s take a quick tour so you know your way around. It takes about a minute, and you’ll try each button as you go.",
                    new[] { ("A", "Start the tour") }),
                TourStop.Browse => ("This is Home",
                    hasGame ? "Your most recent games line up here. Move left and right to pick one; the art and buttons above follow along. The last tile opens your full library."
                            : "Your recent games line up here once you’ve played some. Move left and right along the row; the last tile opens your full library.",
                    new[] { ("◂ ▸", "Move along the row") }),
                TourStop.Options => ("Game options",
                    "Every game has its own options: power limits for battery and plugged in, artwork, its install folder and more.",
                    new[] { ("≡", "Open options for this game") }),
                TourStop.CloseOptions => ("That’s the options panel",
                    "Move up and down to look through it. B always takes you back one step, anywhere in Scarlett.",
                    new[] { ("B", "Close the panel") }),
                TourStop.System => ("The System panel",
                    "View opens System from anywhere: friends, sleep, restart and shut down, performance, and Scarlett’s Settings.",
                    new[] { ("⧉", "Open System") }),
                TourStop.CloseSystem => ("Power and Settings live here",
                    "Settings is at the bottom of this list. Move up and down to look around, then close it when you’re ready.",
                    new[] { ("B", "Close System") }),
                TourStop.Library => ("Switch pages with the bumpers",
                    moreTabs ? "LB and RB move between Home, Library and the other pages along the top." : "LB and RB move between Home and Library along the top.",
                    new[] { ("RB", "Go to Library") }),
                TourStop.BackHome => ("Your whole library",
                    "Every game from Steam, Epic, Xbox and Game Pass in one place, installed or not. The list on the left filters it; move around to look.",
                    new[] { ("LB", "Back to Home"), ("B", "also works") }),
                TourStop.QuickResume => ("Quick Resume",
                    QuickResumeExplainer(),
                    new[] { ("A", "Next") }),
                TourStop.GameMenu => ("The in-game menu",
                    "While you play, the Command Center button (left of the Xbox button) opens Scarlett’s menu over your game: resume, suspend, power and display. Try it here.",
                    new[] { ("⊞", "Command Center"), ("A", "also works here") }),
                TourStop.GameMenuPreview => ("This is what you’ll see in a game",
                    "Resume where you left off, suspend to free up the device, or change power and display settings without leaving the game.",
                    new[] { ("A", "Next") }),
                _ => ("You’re all set",
                    "That’s everything. You can take this tour again from Settings → About. Have fun!",
                    new[] { ("A", "Start playing") }),
            };

            int shown = _tourStops.Take(_tourIndex + 1).Count(TourStopApplies);
            int total = _tourStops.Count(s => s is not (TourStop.Options or TourStop.CloseOptions) || hasGame);
            WelcomeTourCount.Text = $"TOUR · {Math.Min(shown, total)} OF {total}";
            WelcomeTourTitle.Text = title;
            WelcomeTourBody.Text = body;
            TourPromptRow.Children.Clear();
            foreach (var (glyph, text) in prompt)
            {
                TourPromptRow.Children.Add(PadPanel.Glyph(glyph));
                TourPromptRow.Children.Add(new TextBlock { Text = text, FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            }
            PlaceTourSpotlight();
            DebugLogger.Log($"[Onboarding] tour: {stop}");
        }

        private string QuickResumeExplainer()
        {
            string where = DockLayout ? "in the panel on the right" : RowLayout ? "at the start of the row" : "in the strip above your recent games";
            return SettingsStore.Data.AutoSuspendOnSwitch
                ? $"When you switch games, Scarlett suspends the one you were playing and keeps it {where}. Pick it to carry on exactly where you left off."
                : $"Suspend a game from its in-game menu and it waits {where}. Pick it to carry on exactly where you left off.";
        }

        /// <summary>The part of the screen the current stop is about (null: dim everything).</summary>
        private FrameworkElement? TourTarget() => CurrentTourStop switch
        {
            TourStop.Browse => RowHost,
            TourStop.Options => OptionsButton,
            TourStop.CloseOptions or TourStop.CloseSystem => _panels.Count > 0 ? _panels[^1] : null,
            TourStop.System => HeaderPower,
            TourStop.Library => TabStripHost,
            TourStop.BackHome => LibraryView,
            TourStop.QuickResume => DockLayout && QrDock.Visibility == Visibility.Visible ? QrDock
                : QrStripRow.Visibility == Visibility.Visible ? QrStripRow : RowHost,
            _ => null,
        };

        /// <summary>Which presses go through to the launcher at this stop. Everything else waits until the tour is over.</summary>
        private bool TourAllows(PadButton b) => CurrentTourStop switch
        {
            TourStop.Browse => b is PadButton.Left or PadButton.Right,
            TourStop.Options => b is PadButton.Menu,
            TourStop.CloseOptions or TourStop.CloseSystem => b is PadButton.B or PadButton.Up or PadButton.Down,
            TourStop.System => b is PadButton.View,
            TourStop.Library => b is PadButton.RB,
            TourStop.BackHome => b is PadButton.LB or PadButton.B or PadButton.Up or PadButton.Down or PadButton.Left or PadButton.Right,
            _ => false,
        };

        /// <summary>True once the launcher is where the current stop asked the user to go.</summary>
        private bool TourStopDone() => CurrentTourStop switch
        {
            TourStop.Browse => _tourMoves >= 2,
            TourStop.Options or TourStop.System => _panels.Count > 0,
            TourStop.CloseOptions or TourStop.CloseSystem => _panels.Count == 0,
            TourStop.Library => _tab == Tab.Library,
            TourStop.BackHome => _tab == Tab.Home,
            TourStop.GameMenu => _tourMenuShowing,
            _ => false,
        };

        private void CheckTourProgress()
        {
            if (!TourActive || !TourStopDone()) return;
            NextTourStop();
        }

        private void NextTourStop()
        {
            if (_tourIndex >= _tourStops.Count - 1) { FinishWelcomeTour(); return; }
            if (CurrentTourStop == TourStop.GameMenuPreview) CloseTourMenu();
            _tourIndex++;
            UiSound.Play(ElementSoundKind.MoveNext);
            EnterTourStop();
        }

        // ── Input ───────────────────────────────────────────────────────

        /// <summary>Called first for every press. Returns true when the tour used the press (the launcher doesn't see it).</summary>
        private bool HandleWelcomeTour(PadButton button)
        {
            if (!TourActive) return false;
            if (button == PadButton.B) _tourSkipSince ??= DateTime.UtcNow;

            var stop = CurrentTourStop;
            if (button == PadButton.A && stop is TourStop.Welcome or TourStop.QuickResume or TourStop.GameMenuPreview or TourStop.Done)
            {
                UiSound.Play(ElementSoundKind.Invoke);
                NextTourStop();
                return true;
            }
            if (button == PadButton.A && stop == TourStop.GameMenu)
            {
                UiSound.Play(ElementSoundKind.Invoke);
                TryOpenTourMenu();
                return true;
            }
            if (!TourAllows(button))
            {
                if (button != PadButton.B) NudgeTour(); // B may be the start of a hold
                return true;
            }

            if (stop == TourStop.Browse) _tourMoves++;
            DispatcherQueue.TryEnqueue(CheckTourProgress); // after the launcher has handled the press
            return false;
        }

        /// <summary>Runs while the tour is up: follows the highlighted element (panels slide in) and times the B hold.</summary>
        private void TourTick()
        {
            if (!TourActive) { _tourTimer?.Stop(); return; }

            if (_tourSkipSince is DateTime since)
            {
                if (!_input.IsHeld(PadButton.B))
                {
                    _tourSkipSince = null;
                    TourSkipBar.Width = 0;
                }
                else
                {
                    double progress = Math.Clamp((DateTime.UtcNow - since) / TourSkipHold, 0, 1);
                    TourSkipBar.Width = progress * ((FrameworkElement)TourSkipBar.Parent).ActualWidth;
                    if (progress >= 1)
                    {
                        DebugLogger.Log($"[Onboarding] tour skipped at {CurrentTourStop}");
                        FinishWelcomeTour();
                        return;
                    }
                }
            }

            CheckTourProgress();
            if (TourActive) PlaceTourSpotlight();
        }

        /// <summary>A press the tour holds back: flash the prompt so it's clear what to press instead.</summary>
        private async void NudgeTour()
        {
            int token = ++_tourNudge;
            TourPrompt.Background = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
            await System.Threading.Tasks.Task.Delay(220);
            if (token == _tourNudge) TourPrompt.Background = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
        }

        // ── Spotlight ───────────────────────────────────────────────────

        private Rect _tourHole = Rect.Empty;

        private void PlaceTourSpotlight()
        {
            double w = WelcomeTour.ActualWidth, h = WelcomeTour.ActualHeight;
            if (w <= 0 || h <= 0) return;

            Rect hole = Rect.Empty;
            if (TourTarget() is { } target && target.Visibility == Visibility.Visible && target.ActualWidth > 0 && target.ActualHeight > 0)
            {
                try
                {
                    var bounds = target.TransformToVisual(WelcomeTour).TransformBounds(new Rect(0, 0, target.ActualWidth, target.ActualHeight));
                    const double pad = 10;
                    double x = Math.Max(0, bounds.X - pad), y = Math.Max(0, bounds.Y - pad);
                    hole = new Rect(x, y, Math.Min(w, bounds.Right + pad) - x, Math.Min(h, bounds.Bottom + pad) - y);
                }
                catch (ArgumentException) { } // not in the tree yet
            }

            bool menu = CurrentTourStop == TourStop.GameMenuPreview;
            TourDim.Visibility = menu ? Visibility.Collapsed : Visibility.Visible;
            if (hole != _tourHole || TourDim.Data == null)
            {
                _tourHole = hole;
                var dim = new GeometryGroup { FillRule = FillRule.EvenOdd };
                dim.Children.Add(new RectangleGeometry { Rect = new Rect(0, 0, w, h) });
                if (!hole.IsEmpty) dim.Children.Add(new RectangleGeometry { Rect = hole });
                TourDim.Data = dim;

                TourRing.Visibility = hole.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
                if (!hole.IsEmpty)
                {
                    TourRing.Margin = new Thickness(hole.X, hole.Y, 0, 0);
                    TourRing.Width = hole.Width;
                    TourRing.Height = hole.Height;
                }
            }

            // Keep the card clear of the highlight: below it when the highlight is near the top, above it otherwise.
            bool top = menu || !hole.IsEmpty && hole.Y + hole.Height / 2 > h * 0.55;
            TourCard.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            TourCard.Margin = top ? new Thickness(0, 88, 0, 0) : new Thickness(0, 0, 0, 64);
            if (!hole.IsEmpty && !menu && hole.Height > h * 0.6)
            {
                // A tall panel: sit the card beside it instead.
                bool panelOnLeft = hole.X + hole.Width / 2 < w / 2;
                TourCard.HorizontalAlignment = panelOnLeft ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                TourCard.VerticalAlignment = VerticalAlignment.Center;
                TourCard.Margin = new Thickness(48, 0, 48, 0);
            }
            else TourCard.HorizontalAlignment = HorizontalAlignment.Center;
        }

        // ── In-game menu preview ────────────────────────────────────────

        /// <summary>The Command Center button while the tour asks for it: show the real in-game menu with a sample game.</summary>
        internal bool TryOpenTourMenu()
        {
            if (!TourActive || !CanShowTourMenu || _menuOpen) return false;
            if (CurrentTourStop == TourStop.GameMenuPreview)
            {
                NextTourStop(); // pressed again: close it
                return true;
            }
            if (CurrentTourStop != TourStop.GameMenu) return false;

            // Reuse the real Game tab in a read-only host. No game window, game timer or hardware actions are involved.
            CloseAllPanels();
            _tourMenuShowing = true;
            _menuGame = new Game { Key = "tour:trailbound", Name = "Trailbound", Source = GameSource.Steam };
            _menuTab = 0;
            _menuFocus = 0;
            _menuState = null;
            BuildGameMenu(WelcomeTourMenuHost);
            CheckTourProgress();
            return true;
        }

        private void CloseTourMenu()
        {
            if (!_tourMenuShowing) return;
            WelcomeTourMenuHost.Child = null;
            _tourMenuShowing = false;
            _menuGame = null;
            _menuVisuals = null;
            _menuBody = null;
            _menuItems.Clear();
            _menuTabEls.Clear();
        }

        // ── End ─────────────────────────────────────────────────────────

        private void WelcomeTourSkip_Click(object sender, RoutedEventArgs e) => FinishWelcomeTour();

        /// <summary>Take the tour off screen without finishing it (the launcher went away); it starts over next time.</summary>
        private void HideWelcomeTour()
        {
            CloseTourMenu();
            _tourTimer?.Stop();
            _tourSkipSince = null;
            TourSkipBar.Width = 0;
            WelcomeTour.Visibility = Visibility.Collapsed;
        }

        private void FinishWelcomeTour()
        {
            HideWelcomeTour();
            CloseAllPanels();
            SettingsStore.Data.WelcomeTourCompleted = true;
            SettingsStore.Save();
            if (_tab != Tab.Home) ShowTab(Tab.Home);
            Focus(FocusState.Programmatic);
            DebugLogger.Log("[Onboarding] tour finished");
        }
    }
}
