using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Services;
using System;
using System.Diagnostics;
using System.IO;

namespace Scarlett.Pages
{
    /// <summary>
    /// Shown instead of the launcher when Scarlett can't be the Xbox mode home screen yet:
    /// says what's missing and offers the one step that fixes it.
    /// </summary>
    public sealed partial class SetupPage : UserControl
    {
        // Xbox Full Screen Experience Tool (by 8bit2qubit): unlocks the full handheld edition of Xbox mode on any PC.
        private const string XfsetExe = @"C:\Program Files\8bit2qubit\Xbox FullScreen Experience Tool\XboxFullScreenExperienceTool.exe";
        private const string XfsetPage = "https://github.com/8bit2qubit/XboxFullScreenExperienceTool";
        private const string XboxModeSettings = "ms-settings:gaming-fullscreen";

        private ControllerInput? _controller;
        private XboxModeProblem _problem;

        public event EventHandler? ReturnToDesktopRequested;

        public SetupPage()
        {
            InitializeComponent();
        }

        public void Show(XboxModeProblem problem)
        {
            _problem = problem;
            (TitleText.Text, BodyText.Text, ActionButton.Content) = problem switch
            {
                XboxModeProblem.NotAvailable => (
                    "Xbox mode isn't turned on",
                    "Scarlett is a home screen for Windows' Xbox mode (the full screen experience). Turn Xbox mode on with the Xbox Full Screen Experience Tool, then open Scarlett again.",
                    "Get the tool"),
                XboxModeProblem.LimitedEdition => (
                    "This PC has the limited Xbox mode",
                    "Windows only lets you change the home screen in the full handheld edition of Xbox mode. Switch to it with the Xbox Full Screen Experience Tool, then open Scarlett again.",
                    "Get the tool"),
                _ => (
                    "Make Scarlett your home screen",
                    "In Windows Settings, go to Gaming → Xbox mode and pick Scarlett under \"Choose home app\". Then open Scarlett again.",
                    "Open Xbox mode settings"),
            };

            Visibility = Visibility.Visible;
            ActionButton.Focus(FocusState.Programmatic);
            _controller ??= CreateController();
            _controller.Start();
        }

        public void Hide()
        {
            _controller?.Stop();
            Visibility = Visibility.Collapsed;
        }

        private ControllerInput CreateController()
        {
            var input = new ControllerInput(DispatcherQueue);
            input.Pressed += button =>
            {
                switch (button)
                {
                    case PadButton.Left: MoveFocus(ActionButton); break;
                    case PadButton.Right: MoveFocus(DesktopButton); break;
                    case PadButton.A:
                        UiSound.Play(ElementSoundKind.Invoke);
                        if (DesktopButton.FocusState != FocusState.Unfocused) DesktopButton_Click(this, new RoutedEventArgs());
                        else ActionButton_Click(this, new RoutedEventArgs());
                        break;
                    case PadButton.B: DesktopButton_Click(this, new RoutedEventArgs()); break;
                }
            };
            return input;
        }

        private static void MoveFocus(Button button)
        {
            if (button.FocusState != FocusState.Unfocused) return;
            button.Focus(FocusState.Keyboard);
            UiSound.Play(ElementSoundKind.Focus);
        }

        private async void ActionButton_Click(object sender, RoutedEventArgs e)
        {
            if (_problem == XboxModeProblem.NotHomeApp)
            {
                await Windows.System.Launcher.LaunchUriAsync(new Uri(XboxModeSettings));
                return;
            }

            if (File.Exists(XfsetExe))
                Process.Start(new ProcessStartInfo(XfsetExe) { UseShellExecute = true })?.Dispose();
            else
                await Windows.System.Launcher.LaunchUriAsync(new Uri(XfsetPage));
        }

        private void DesktopButton_Click(object sender, RoutedEventArgs e) => ReturnToDesktopRequested?.Invoke(this, EventArgs.Empty);
    }
}
