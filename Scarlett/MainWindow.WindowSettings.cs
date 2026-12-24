using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Scarlett.Controls;
using Scarlett.Pages;
using Scarlett.Services;
using System;
using Windows.Graphics;

namespace Scarlett
{
    // Settings in a window of its own beside Scarlett's window (WindowSettingsPage): made when it is asked for, and closed
    // with Scarlett's window or as that goes full screen, where Settings is a page.
    public sealed partial class MainWindow
    {
        private const double SettingsWidth = 1000, SettingsHeight = 740, SettingsMinWidth = 720, SettingsMinHeight = 480;

        private Window? _settingsWindow;
        private WindowSettingsPage? _settingsPage;

        private void OpenSettingsWindow(SettingsView.Position? at)
        {
            if (!WindowMode.Active || _shuttingDown) return;
            if (_settingsWindow is { } open)
            {
                if (at != null) ((Surfaces.ISettingsWindow)_settingsPage!).GoTo(at);
                if (open.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } small) small.Restore();
                open.Activate();
                return;
            }
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            var page = _settingsPage = new WindowSettingsPage(OpenFullScreen);
            page.Start(ShellPageControl.HandSettingsTo(page).Categories, at);
            var window = _settingsWindow = new Window { Title = L10n.Get("Settings"), Content = page, ExtendsContentIntoTitleBar = true };
            window.SetTitleBar(page.TitleBar);
            window.Closed += OnSettingsWindowClosed;
            try
            {
                ColourTitleBar(window.AppWindow.TitleBar);
                window.AppWindow.SetIcon(System.IO.Path.Combine(Windows.ApplicationModel.Package.Current.InstalledLocation.Path, "Assets", "AppIcon.ico"));
                PlaceSettingsWindow(window.AppWindow);
            }
            catch (Exception ex) { DebugLogger.Log($"[Window] Settings' frame or place failed: {ex.Message}"); }
            window.Activate();
            DebugLogger.Log($"[Window] Settings open after {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms");
        }

        /// <summary>Over the middle of Scarlett's window, inside the display it is on.</summary>
        private void PlaceSettingsWindow(AppWindow settings)
        {
            var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
            double scale = ScaleOf(display);
            var room = display.WorkArea;
            int width = Math.Min((int)(SettingsWidth * scale), room.Width), height = Math.Min((int)(SettingsHeight * scale), room.Height);
            int x = AppWindow.Position.X + (AppWindow.Size.Width - width) / 2, y = AppWindow.Position.Y + (AppWindow.Size.Height - height) / 2;
            if (settings.Presenter is OverlappedPresenter overlapped)
            {
                overlapped.PreferredMinimumWidth = Math.Min((int)(SettingsMinWidth * scale), width);
                overlapped.PreferredMinimumHeight = Math.Min((int)(SettingsMinHeight * scale), height);
            }
            settings.MoveAndResize(new RectInt32(Math.Clamp(x, room.X, room.X + room.Width - width), Math.Clamp(y, room.Y, room.Y + room.Height - height), width, height));
        }

        private void OnSettingsWindowClosed(object sender, WindowEventArgs args)
        {
            if (_settingsWindow is { } window)
            {
                window.Closed -= OnSettingsWindowClosed;
                window.Content = null;
            }
            _settingsPage?.Close();
            _settingsWindow = null;
            _settingsPage = null;
        }

        private void CloseSettingsWindow() => _settingsWindow?.Close();
    }
}
