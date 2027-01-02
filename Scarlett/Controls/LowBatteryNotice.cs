using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Theming;
using System;

namespace Scarlett.Controls
{
    /// <summary>
    /// "Battery low (18%). Power is limited to 13 W.", with how to keep the player's power under it: a
    /// <see cref="NoticeCard"/> at the top of the screen, over a game or Scarlett itself, as <see cref="IdleSleepNotice"/>.
    /// It never takes the focus from the game, but it can be tapped (<see cref="GameSurfaceWindow"/>), so the window is no larger than the card. What a tap or a
    /// held button does is Services.Power.LowBattery's. UI thread only.
    /// </summary>
    internal sealed class LowBatteryNotice
    {
        // Design units (the Interface size scales them): room for two lines of text and the hint, in every language.
        private const double NoticeWidth = 520, NoticeHeight = 112;

        /// <summary>It came up (true) or went (false): Scarlett's other notifications (<see cref="ShellNotice"/>) share its spot and wait under it.</summary>
        public static event Action<bool>? CoverChanged;

        /// <summary>The card was tapped or clicked.</summary>
        public event Action? Tapped;

        private GameSurfaceWindow? _window;

        public bool Showing { get; private set; }

        /// <summary>Show this text (or change to it). False when it couldn't be shown (logged).</summary>
        public bool Show(string text, string? hint)
        {
            try
            {
                _window ??= new GameSurfaceWindow(tapped: () => Tapped?.Invoke());
                _window.Content = Build(text, hint);
                if (Showing) return true;
                // Over whatever is in front, on its display; Scarlett's own window when nothing is.
                var front = LaunchMonitor.Foreground;
                _window.ShowPopup(front != IntPtr.Zero ? front : App.MainHwnd, NoticeWidth, NoticeHeight, AchievementPopupLook.Top,
                    Metrics.AchievementPopup.Edge, Metrics.AchievementPopup.Side);
                Showing = true;
                CoverChanged?.Invoke(true);
                return true;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Power] low battery notification unavailable: {ex.Message}");
                return false;
            }
        }

        public void Hide()
        {
            if (!Showing) return;
            Showing = false;
            CoverChanged?.Invoke(false);
            try
            {
                _window?.Hide();
                if (_window != null) _window.Content = null;
            }
            catch (Exception ex) { DebugLogger.Log($"[Power] hiding the low battery notification failed: {ex.Message}"); }
        }

        private UIElement Build(string text, string? hint)
        {
            var title = NoticeCard.Title(text, NoticeKind.Info);
            title.MaxLines = 2;
            var lines = new StackPanel { Spacing = 2, Children = { title } };
            if (hint != null) lines.Children.Add(NoticeCard.Hint(hint));
            var body = NoticeCard.Build(NoticeKind.Info, lines, "\uE851"); // a battery, nearly empty
            body.Width = NoticeWidth;
            body.Height = NoticeHeight;
            // On a transparent ground, so only its own shape shows.
            var strip = new Grid { Background = new SolidColorBrush(Colors.Transparent) };
            strip.Children.Add(body);
            return strip;
        }
    }
}
