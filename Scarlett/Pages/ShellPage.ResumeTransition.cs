using Scarlett.Services;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Models;
using Scarlett.Theming;
using System;
using System.Threading.Tasks;

namespace Scarlett.Pages
{
    public sealed partial class ShellPage
    {
        /// <summary>How long the Quick Resume screen shows before the game comes to the front.</summary>
        private static readonly TimeSpan ResumeTransitionTime = Motion.Scaled(1100);

        private Grid? _resumeTransition;

        /// <summary>
        /// Full-screen Quick Resume screen while a suspended game wakes up: the game's art, its logo where Home
        /// shows it, and "Quick Resume" in the corner. Removed once the game is in front.
        /// </summary>
        private void ShowResumeTransition(Game g)
        {
            HideResumeTransition();
            var grid = new Grid { Background = new SolidColorBrush(Palette.Background), Opacity = 0,
                OpacityTransition = new ScalarTransition { Duration = Motion.Normal } };

            // The art: the frame the game was left at if we have it, else its hero art.
            var entry = Services.QuickResume.Games is { } list ? System.Linq.Enumerable.FirstOrDefault(list, x => x.Key == g.Key) : null;
            string? art = g.LocalHero ?? entry?.Thumb;
            if (art != null)
            {
                try { grid.Children.Add(new Image { Source = new BitmapImage(new Uri(art)), Stretch = Stretch.UniformToFill }); } catch { }
            }
            grid.Children.Add(new Border
            {
                Background = new LinearGradientBrush
                {
                    StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 0),
                    GradientStops = { new GradientStop { Color = Palette.Alpha(Palette.Background, 0xD0), Offset = 0 }, new GradientStop { Color = Palette.Alpha(Palette.Background, 0x40), Offset = 0.6 } },
                },
            });
            grid.Children.Add(new Border
            {
                Background = new LinearGradientBrush
                {
                    StartPoint = new Windows.Foundation.Point(0, 1), EndPoint = new Windows.Foundation.Point(0, 0),
                    GradientStops = { new GradientStop { Color = Palette.Alpha(Palette.Background, 0xC0), Offset = 0 }, new GradientStop { Color = Palette.Alpha(Palette.Background, 0), Offset = 0.45 } },
                },
            });

            // Logo where Home's hero puts it (or the name in Home's title style).
            var hero = new StackPanel { Margin = new Thickness(64, 124, 0, 0), Width = 700, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            if (g.LocalLogo != null)
            {
                try { hero.Children.Add(new Image { Source = new BitmapImage(new Uri(g.LocalLogo)), MaxWidth = 420, MaxHeight = 120, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left }); }
                catch { }
            }
            if (hero.Children.Count == 0)
                hero.Children.Add(new TextBlock { Text = g.Name, FontSize = TypeRamp.Hero, FontWeight = TypeRamp.DisplayWeight, TextWrapping = TextWrapping.WrapWholeWords });
            grid.Children.Add(hero);

            // "Quick Resume" in the corner.
            grid.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 0, 40, 32),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Children =
                {
                    new StackPanel
                    {
                        Spacing = 1,
                        Children =
                        {
                            new TextBlock { Text = L10n.Get("QuickResumeHeading"), FontSize = TypeRamp.Body, FontWeight = TypeRamp.Bold, CharacterSpacing = TypeRamp.OverlineSpacing },
                            new TextBlock { Text = L10n.Get("PickingUpWhereYouLeftOff"), FontSize = TypeRamp.Label, Foreground = new SolidColorBrush(Palette.TextSecondary) },
                        },
                    },
                },
            });

            Root.Children.Add(grid);
            _resumeTransition = grid;
            grid.Opacity = 1;
        }

        private async void HideResumeTransition(int delayMs = 0)
        {
            var grid = _resumeTransition;
            if (grid == null) return;
            _resumeTransition = null;
            if (delayMs > 0) await Task.Delay(delayMs);
            grid.Opacity = 0;
            await Task.Delay(250);
            Root.Children.Remove(grid);
        }

        /// <summary>A game in Quick Resume, woken behind the resume screen (from Home or its page).</summary>
        private async Task ResumeSuspendedAsync(Game g)
        {
            _gamePage.Close();
            ShowResumeTransition(g);
            var ms = await QuickResume.ResumeAsync(g.Key, ResumeTransitionTime);
            HideResumeTransition(delayMs: ms == null ? 0 : 600);
            if (ms == null) ShowToast(L10n.Format("CouldntBring0Back", g.Name));
        }
    }
}
