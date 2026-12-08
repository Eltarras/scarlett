using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Services;
using Scarlett.Services.Library;
using System;

namespace Scarlett.Controls
{
    /// <summary>
    /// Sleep when idle's warning, "Going to sleep in 30 s" counting down over everything (a game or Scarlett itself),
    /// at the top of the screen. A non-activating, click-through <see cref="GameSurfaceWindow"/>, as the achievement
    /// pop-ups use: it never takes focus or input from the game. UI thread only.
    /// </summary>
    internal sealed class IdleSleepNotice
    {
        // Design units (the Interface size scales them), and the achievement pop-ups' distance from the edges.
        private const double NoticeWidth = 400, NoticeHeight = 76, Edge = 28, Side = 24;

        // Home's colours, as the achievement pop-ups have them.
        private static readonly Windows.UI.Color Green = ColorHelper.FromArgb(255, 0x84, 0xE0, 0x8C),
            Glass = ColorHelper.FromArgb(0xF0, 0x17, 0x1A, 0x19), Well = ColorHelper.FromArgb(255, 0x2A, 0x2E, 0x2B),
            Edging = ColorHelper.FromArgb(0x24, 255, 255, 255), Grey = ColorHelper.FromArgb(255, 0xA9, 0xB7, 0xAE);

        private GameSurfaceWindow? _window;
        private TextBlock? _title;
        private int _shownSeconds = -1;

        public bool Showing { get; private set; }

        /// <summary>Show the notice (or update it) with this many seconds left. False when it couldn't be shown (logged).</summary>
        public bool Show(int seconds)
        {
            if (Showing && _title != null)
            {
                if (seconds != _shownSeconds) _title.Text = L10n.Format("IdleSleepNotice0", seconds);
                _shownSeconds = seconds;
                return true;
            }
            try
            {
                _window ??= new GameSurfaceWindow(clickThrough: true);
                _window.Content = Build(seconds);
                _shownSeconds = seconds;
                // Over whatever is in front, on its display; Scarlett's own window when nothing is.
                var front = LaunchMonitor.Foreground;
                _window.ShowPopup(front != IntPtr.Zero ? front : App.MainHwnd, NoticeWidth, NoticeHeight, AchievementPopupLook.Top, Edge, Side);
                Showing = true;
                return true;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Sleep] idle sleep notice unavailable: {ex.Message}");
                return false;
            }
        }

        public void Hide()
        {
            if (!Showing) return;
            Showing = false;
            _shownSeconds = -1;
            try
            {
                _window?.Hide();
                if (_window != null) _window.Content = null;
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] hiding the idle sleep notice failed: {ex.Message}"); }
            _title = null;
        }

        private UIElement Build(int seconds)
        {
            _title = new TextBlock
            {
                Text = L10n.Format("IdleSleepNotice0", seconds), FontSize = 17, FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Colors.White), TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var hint = new TextBlock
            {
                Text = L10n.Get("IdleSleepNoticeHint"), FontSize = 14, Foreground = new SolidColorBrush(Grey),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var lines = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { _title, hint } };

            var moon = new Grid { Width = 44, Height = 44, VerticalAlignment = VerticalAlignment.Center };
            moon.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Fill = new SolidColorBrush(Well) });
            moon.Children.Add(new FontIcon { Glyph = "", FontSize = 20, Foreground = new SolidColorBrush(Green) });

            var row = new Grid { ColumnSpacing = 14, Margin = new Thickness(16, 0, 18, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(lines, 1);
            row.Children.Add(moon);
            row.Children.Add(lines);

            var body = new Border
            {
                Width = NoticeWidth, Height = NoticeHeight, CornerRadius = new CornerRadius(16),
                Background = new SolidColorBrush(Glass), BorderBrush = new SolidColorBrush(Edging), BorderThickness = new Thickness(1),
                RequestedTheme = ElementTheme.Dark, Child = row,
            };
            // On a transparent ground, so only its own shape shows.
            var strip = new Grid { Background = new SolidColorBrush(Colors.Transparent) };
            strip.Children.Add(body);
            return strip;
        }
    }
}
