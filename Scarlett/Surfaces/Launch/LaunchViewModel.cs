using Scarlett.Services;
using System;
using System.Collections.Generic;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// What a launcher put up while its game starts, as the loading screen relays it: a Windows dialog (<see cref="Native"/>,
    /// answered from the loading screen with its own <see cref="Buttons"/>), or a launcher's own window that may need the
    /// player and can be shown above the loading screen.
    /// </summary>
    internal sealed record LaunchPromptInfo(bool Native, string Owner, string Title, string Text, IReadOnlyList<string> Buttons);

    /// <summary>
    /// The loading screen's model: the stage the launch is at and how far along it is (never going back), the prompt it
    /// relays with the button picked on it, whether a launcher's window is offered (Y shows it) or shown above the loading
    /// screen (Y comes back), and what each button does meanwhile. The game page it turns into, the windows, the hand-over
    /// to the game and its timing are the view's (LaunchSurface), which also says what the prompt is and which window is
    /// offered or shown: they are other programs' windows, known by their handles.
    /// </summary>
    internal sealed class LaunchViewModel : SurfaceModel
    {
        // Data feeds
        public const string StageFeed = "launch.stage", ProgressFeed = "launch.progress", PromptFeed = "launch.prompt",
            PromptButtonFeed = "launch.prompt.button", WindowFeed = "launch.window";

        // Actions
        public const string PreviousButton = "launch.prompt.previous", NextButton = "launch.prompt.next",
            Answer = "launch.prompt.answer", ShowWindow = "launch.window.show", BackToLoading = "launch.window.back",
            Cancel = "launch.cancel";

        // What WindowFeed says about a launcher's window.
        public const string WindowOffered = "offered", WindowShown = "shown";

        /// <summary>How far the bar starts, so it shows something is happening before the first stage.</summary>
        public const double StartProgress = 0.05;

        private readonly Func<LaunchPromptInfo?> _prompt;
        private readonly Func<bool> _windowShown;
        private readonly Func<bool> _windowOffered;
        private readonly Func<string, bool> _press;

        /// <param name="prompt">The prompt relayed on the loading screen, null for none.</param>
        /// <param name="windowShown">A launcher's window is shown above the loading screen (it has the controller, but for Y).</param>
        /// <param name="windowOffered">A launcher's window may need the player: Y shows it.</param>
        /// <param name="press">Does what an action does, by its ID, once the model has moved its own state.</param>
        public LaunchViewModel(Func<LaunchPromptInfo?> prompt, Func<bool> windowShown, Func<bool> windowOffered, Func<string, bool> press)
        {
            _prompt = prompt;
            _windowShown = windowShown;
            _windowOffered = windowOffered;
            _press = press;

            AddFeed(StageFeed, () => Stage);
            AddFeed(ProgressFeed, () => Progress);
            AddFeed(PromptFeed, () => Prompt);
            AddFeed(PromptButtonFeed, () => Prompt != null ? PromptIndex : null);
            AddFeed(WindowFeed, () => _windowShown() ? WindowShown : _windowOffered() ? WindowOffered : null);

            AddAction(PreviousButton, _ =>
            {
                if (Prompt == null || PromptIndex <= 0) return false;
                PromptIndex--;
                return _press(PreviousButton);
            });
            AddAction(NextButton, _ =>
            {
                if (Prompt is not { } prompt || PromptIndex >= prompt.Buttons.Count - 1) return false;
                PromptIndex++;
                return _press(NextButton);
            });
            AddAction(Answer, _ => Prompt is { Native: true } && _press(Answer));
            AddAction(ShowWindow, _ => (Prompt is { Native: false } || _windowOffered()) && _press(ShowWindow));
            AddAction(BackToLoading, _ => _windowShown() && _press(BackToLoading));
            AddAction(Cancel, _ => _press(Cancel));
        }

        /// <summary>The stage the launch is at ("Starting", "Waiting for Steam", …).</summary>
        public string Stage { get; private set; } = "";

        /// <summary>How far along the launch is, 0 to 1: it only moves forward.</summary>
        public double Progress { get; private set; }

        public LaunchPromptInfo? Prompt => _prompt();

        /// <summary>The prompt's button picked (A answers with it).</summary>
        public int PromptIndex { get; private set; }

        /// <summary>What has the cursor, by logical ID: the prompt's button picked.</summary>
        public string? FocusId => Prompt != null ? "launch.prompt:" + PromptIndex : null;

        /// <summary>A launch starts: its first stage, the bar a little way along.</summary>
        public void Start(string stage)
        {
            Stage = stage;
            Progress = StartProgress;
        }

        /// <summary>The launch moved on: the stage it's at now, the bar never going back.</summary>
        public void Advance(string stage, double progress)
        {
            Stage = stage;
            Progress = Math.Max(Progress, progress);
        }

        /// <summary>Another prompt is relayed: its first button is picked.</summary>
        public void NewPrompt() => PromptIndex = 0;

        /// <summary>
        /// The action a press on the loading screen runs, null for none. While a launcher's window is shown above the
        /// loading screen it has the controller: only Y (back to the loading screen) is the loading screen's.
        /// </summary>
        public string? ActionFor(PadButton button)
        {
            bool shown = _windowShown();
            if (shown && button != PadButton.Y) return null;
            var prompt = Prompt;
            return button switch
            {
                PadButton.Left when prompt != null && PromptIndex > 0 => PreviousButton,
                PadButton.Right when prompt != null && PromptIndex < prompt.Buttons.Count - 1 => NextButton,
                PadButton.A when prompt is { Native: false } => ShowWindow,
                PadButton.A when prompt != null => Answer,
                PadButton.Y when shown => BackToLoading,
                PadButton.Y when _windowOffered() => ShowWindow,
                PadButton.B => Cancel,
                _ => null,
            };
        }

        /// <summary>A press on the loading screen: runs what it does. True when it did something.</summary>
        public bool Press(PadButton button) => ActionFor(button) is { } action && Run(action);
    }
}
