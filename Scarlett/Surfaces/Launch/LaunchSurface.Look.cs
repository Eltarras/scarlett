using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Theming;
using System;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The loading screen's quieter look (<see cref="ExperimentalFeature.LoadingScreenLook"/>), and what it says about time and
    /// progress: how long it has been, and the bar (<see cref="LoadingBar"/>). Both follow the look that is taken anyway;
    /// only the compositor moves the bar in between, and only while it can be seen.
    /// </summary>
    internal sealed partial class LaunchSurface
    {
        /// <summary>Not for a stream: its bar is its own.</summary>
        private bool Quiet => _streamStop == null && ExperimentalFeatures.IsOn(ExperimentalFeature.LoadingScreenLook);

        private static SolidColorBrush PickedFill => Palette.SharedPaint(Palette.ButtonPrimary);
        private static SolidColorBrush PickedInk => Palette.SharedPaint(Palette.Background);

        private bool _stageShown = true;
        /// <summary>This start's bar in the quieter look.</summary>
        private LoadingBar _bar = new(null);
        private LoadingBarMotion? _barMotion;
        private bool _barHas = true;

        /// <summary>What the start is at, its bar and its time: hidden while a question has the screen.</summary>
        private void ShowStage(bool show)
        {
            _stageShown = show;
            GpStageText.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            GpStageBar.Visibility = show && (_barHas || !Quiet) ? Visibility.Visible : Visibility.Collapsed;
            if (!show) _barMotion?.Stop(); // the next look sets it going again
            GpTimeText.Visibility = show && GpTimeText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>The bar at a look at the start. Without the quieter look it is the launch's own stages, as it always was.</summary>
        private void ShowBar(OngoingStart start, LaunchDoing doing, double? done = null)
        {
            if (!Quiet)
            {
                _barMotion?.Stop(); // the look was switched off since the last start
                GpStageBar.Value = _model.Progress;
                GpStageBar.Visibility = _stageShown ? Visibility.Visible : Visibility.Collapsed;
                return;
            }
            var look = _bar.Look(start.Elapsed, doing, done);
            _barHas = LoadingBarMotion.Shows(look);
            GpStageBar.Visibility = _stageShown && _barHas ? Visibility.Visible : Visibility.Collapsed;
            _barMotion ??= new LoadingBarMotion(GpStageBar);
            if (BarSeen) _barMotion.Show(look);
            else _barMotion.Stop();
        }

        /// <summary>Somebody can see the bar: no card, launcher or game has its place, and the screen is on.</summary>
        private bool BarSeen => _stageShown && _launching && !OverlayService.ScreenOff
            && _placement.Place is not (LaunchPlace.BehindGame or LaunchPlace.Launcher or LaunchPlace.Away);

        /// <summary>The time since Play. Only this look has it.</summary>
        private void ShowTime(OngoingStart? start, bool held = true)
        {
            string text = Quiet && start != null ? TimeLine(start, held) : "";
            if (GpTimeText.Text == text) return;
            GpTimeText.Text = text;
            GpTimeText.Visibility = _stageShown && text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>The option picked is white with its button on it, as Play is on Home; the others are plain.</summary>
        private static void PaintOption(Border option, bool picked)
        {
            if (option.Child is not Grid line) return;
            bool tick = line.Children.OfType<FontIcon>().Any();
            option.Background = picked ? PickedFill : tick ? NoRing : new SolidColorBrush(Palette.LightAt(Theming.Opacity.Fill));
            var ink = picked ? PickedInk : Palette.SharedPaint(Palette.Text);
            foreach (var child in line.Children)
                switch (child)
                {
                    case TextBlock text: text.Foreground = ink; break;
                    case FontIcon icon: icon.Foreground = ink; break;
                    default: child.Visibility = picked ? Visibility.Visible : Visibility.Collapsed; break;
                }
        }
    }
}
