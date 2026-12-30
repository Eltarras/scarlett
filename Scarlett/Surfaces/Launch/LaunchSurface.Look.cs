using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Services;
using Scarlett.Theming;
using System;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The loading screen's quieter look (<see cref="ExperimentalFeature.LoadingScreenLook"/>), and what it says about time and
    /// progress: a bar only where Windows or a launcher says how far it is, and how long it has been. Nothing here moves by
    /// itself: the time is written with the look that is taken anyway.
    /// </summary>
    internal sealed partial class LaunchSurface
    {
        /// <summary>Not for a stream: its bar is its own.</summary>
        private bool Quiet => _streamStop == null && ExperimentalFeatures.IsOn(ExperimentalFeature.LoadingScreenLook);

        private static SolidColorBrush PickedFill => Palette.SharedPaint(Palette.ButtonPrimary);
        private static SolidColorBrush PickedInk => Palette.SharedPaint(Palette.Background);

        private bool _stageShown = true;
        private double? _done;

        /// <summary>What the start is at, its bar and its time: hidden while a question has the screen.</summary>
        private void ShowStage(bool show)
        {
            _stageShown = show;
            GpStageText.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            ShowBar(_done);
            GpTimeText.Visibility = show && GpTimeText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowBar(double? done)
        {
            _done = done;
            if (!Quiet) GpStageBar.Value = _model.Progress;
            else if (done is double fraction) GpStageBar.Value = fraction;
            GpStageBar.Visibility = _stageShown && LoadingTime.Bar(Quiet, done) ? Visibility.Visible : Visibility.Collapsed;
        }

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
