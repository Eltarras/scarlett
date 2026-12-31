using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Power;
using Scarlett.Theming;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Details on ☰ (<see cref="ExperimentalFeature.LoadingScreenLook"/>): what the start went through and when, the power it
    /// runs at and how long the last ones took. Closed at first. It is Scarlett's own part over the page, so every theme has
    /// it, and it is drawn again only when a step is new.
    /// </summary>
    internal sealed partial class LaunchSurface
    {
        private const double DetailsWidth = 420;
        /// <summary>A narrower screen has no room for it beside a question's card.</summary>
        private const double RoomForBoth = 1180;

        private StartSteps _steps = new();
        private Border? _details;
        private bool _detailsOpen;

        /// <summary>☰ does something: a start has the screen, and there is room.</summary>
        private bool HasDetails => Quiet && _start != null && (GpPromptCard.Visibility == Visibility.Collapsed || _ui.GamePageOverlay.ActualWidth >= RoomForBoth);

        private void ToggleDetails()
        {
            _detailsOpen = !_detailsOpen;
            ShowDetails();
        }

        private void NoteStep(OngoingStart start, string text)
        {
            if (_steps.Note(text, start.Elapsed)) ShowDetails();
        }

        /// <summary>Draws it as it is now, or takes it away.</summary>
        private void ShowDetails()
        {
            if (!_detailsOpen || !_launching || !HasDetails)
            {
                if (_details != null) _details.Visibility = Visibility.Collapsed;
                return;
            }
            if (_details == null)
            {
                _details = new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Width = DetailsWidth,
                    Margin = new Thickness(0, 84, 56, 0), Padding = new Thickness(24, 20, 24, 20), CornerRadius = Shape.CornerLarge,
                    BorderThickness = new Thickness(1),
                };
                _ui.GamePageOverlay.Children.Add(_details);
            }
            _details.Background = new SolidColorBrush(Palette.Alpha(Palette.Surface, 0xF2));
            _details.BorderBrush = new SolidColorBrush(Palette.LightAt(Theming.Opacity.Fill));

            var lines = new StackPanel { Spacing = 10 };
            lines.Children.Add(new TextBlock { Text = L10n.Get("Details"), FontSize = TypeRamp.Subtitle, FontWeight = TypeRamp.Bold, Margin = new Thickness(0, 0, 0, 4) });
            for (int i = 0; i < _steps.All.Count; i++)
            {
                var (at, text) = _steps.All[i];
                bool now = i == _steps.All.Count - 1;
                lines.Children.Add(Row(OngoingStart.Time(at), text, now, left: true));
            }
            var facts = Facts(_start!.Game).ToList();
            if (facts.Count > 0)
                lines.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 4, 0, 4), Background = new SolidColorBrush(Palette.LightAt(Theming.Opacity.Fill)) });
            foreach (var (label, value) in facts) lines.Children.Add(Row(label, value, false, left: false));
            _details.Child = lines;
            _details.Visibility = Visibility.Visible;
        }

        /// <summary>A step has its time in front; a fact has its value at the end.</summary>
        private static Grid Row(string first, string second, bool now, bool left)
        {
            var row = new Grid { ColumnSpacing = 16 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = left ? new GridLength(48) : GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new TextBlock { Text = first, FontSize = TypeRamp.Body, Foreground = Palette.SharedPaint(Palette.TextSecondary) });
            var text = new TextBlock
            {
                Text = second, FontSize = TypeRamp.Body, TextWrapping = TextWrapping.WrapWholeWords, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = Palette.SharedPaint(now ? Palette.Text : Palette.TextStrong), FontWeight = now ? TypeRamp.SemiBold : TypeRamp.Regular,
                HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            return row;
        }

        /// <summary>The power this start runs at, the game's own preset, and its last starts: only what is known.</summary>
        private static IEnumerable<(string Label, string Value)> Facts(Game game)
        {
            int now = PowerService.AppliedWatts;
            if (QuickLaunch.Active && now > 0) yield return (L10n.Get("QuickLaunch"), L10n.Format("0WUntilTheGameIsUp", now));
            else if (now > 0) yield return (L10n.Get("OverlayPowerLimit"), $"{now} W");
            if (GamePresets.IsOn(game))
            {
                int own = GamePresets.Watts(game, PowerService.Source);
                yield return (L10n.Get("GamePreset"), own > 0 ? $"{own} W" : L10n.Get("On"));
            }
            if (LastStarts(game) is { Count: > 0 } last)
                yield return (L10n.Get("LastStarts"), string.Join(" · ", last.Select(seconds => OngoingStart.Time(System.TimeSpan.FromSeconds(seconds)))));
        }

        // ── The usual time ──────────────────────────────────────────────

        private static List<int>? LastStarts(Game game) => SettingsStore.Data.LastStarts.TryGetValue(game.Key, out var last) ? last : null;

        /// <summary>The game is up: how long it took is kept, unless something held this start up that the next one won't have.</summary>
        private void KeepStart(OngoingStart start, bool held)
        {
            if (!Quiet || held || start.Game.IsApp) return;
            SettingsStore.Data.LastStarts[start.Game.Key] = LoadingTime.With(LastStarts(start.Game), start.Elapsed);
            SettingsStore.Save();
        }

        /// <summary>"0:14 · usually about 25 seconds", "1:20 · longer than usual".</summary>
        private static string TimeLine(OngoingStart start, bool held)
        {
            string time = LoadingTime.Line(start.Elapsed);
            if (time.Length == 0) return "";
            int? usual = LoadingTime.Usual(LastStarts(start.Game));
            string? pace = LoadingTime.Pace(start.Elapsed, usual, held) switch
            {
                StartPace.Longer => L10n.Get("LongerThanUsual"),
                StartPace.Usual when LoadingTime.About(usual!.Value) is var about =>
                    about < 60 ? L10n.Format("UsuallyAbout0Seconds", about) : L10n.Format("UsuallyAbout0", OngoingStart.Time(System.TimeSpan.FromSeconds(about))),
                _ => null,
            };
            return pace == null ? time : $"{time} · {pace}";
        }
    }
}
