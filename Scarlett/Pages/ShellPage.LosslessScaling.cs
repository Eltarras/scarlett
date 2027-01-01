using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Surfaces;
using Scarlett.Theming;
using System;
using System.Collections.Generic;

namespace Scarlett.Pages
{
    // Lossless Scaling (the player's own copy of a separate app): the in-game menu's card on the Performance tab (its rows
    // in Settings → Performance are PerformanceSettingsRows'). Shown only where it is installed; the work is in
    // Services/LosslessScaling.cs.
    public sealed partial class ShellPage
    {
        /// <summary>The frame generation picked with ‹ › on the card, applied with A (each change restarts Lossless Scaling); null: none picked.</summary>
        private int? _lsMenuChoice;

        /// <summary>The LSFG version picked with ‹ › on the card, applied with A; null: none picked.</summary>
        private int? _lsMenuLsfg;

        /// <summary>Adaptive's target picked with ‹ › on the card, applied with A; null: none picked.</summary>
        private int? _lsMenuTarget;

        /// <summary>The card's rows, through the menu's own Row builder (label, value, A action, ← / → change, detail).</summary>
        private void FillLosslessScalingCard(StackPanel body, Game game, Func<string, Func<string>, Action?, Action<int>?, string?, Border> row)
        {
            _lsMenuChoice = null;
            _lsMenuLsfg = null;
            _lsMenuTarget = null;
            // Frame generation through Lossless Scaling's settings, where Scarlett can change them.
            bool canAdapt = LosslessScaling.CanAdapt(_gameMenu.GameWindow);
            TextBlock? limit = LosslessScaling.AdaptiveOn ? LosslessNote(Palette.TextSecondary) : null;
            if (LosslessScaling.SettingsEditable)
                row(L10n.Get("LosslessFrameGeneration"), () => { ShowLosslessLimit(limit, game); return LosslessFrameGenValue(game); }, () => MenuLosslessFrameGen(game),
                    dir => _lsMenuChoice = LosslessScalingRules.SteppedFrameGen(LosslessPick(game) ?? LosslessScaling.ActiveFrameGen(game, _gameMenu.GameWindow), dir, LosslessAdapts(game)),
                    L10n.Get(canAdapt ? "LosslessFrameGenerationAdaptiveDescription" : "LosslessFrameGenerationDescription"));
            else if (LosslessScaling.NeverOpened)
                row(L10n.Get("LosslessFrameGeneration"), () => L10n.Get("LosslessOpenOnce"), MenuOpenLossless, null, L10n.Get("LosslessOpenOnceDescription"));
            // What Adaptive fills up to. Shown before Adaptive is on, so that one restart can bring both.
            if (canAdapt)
                row(L10n.Get("LosslessTargetRate"), () => LosslessMenuText.TargetLabel(_lsMenuTarget ?? LosslessScaling.AdaptiveTarget(game, _gameMenu.GameWindow)),
                    () => MenuLosslessTarget(game),
                    dir => _lsMenuTarget = LosslessScaling.SteppedTarget(_gameMenu.GameWindow, _lsMenuTarget ?? LosslessScaling.AdaptiveTarget(game, _gameMenu.GameWindow), dir),
                    L10n.Get("LosslessTargetRateDescription"));
            // LSFG 3 or 4, where the installed Lossless Scaling has both.
            if (LosslessScaling.CanChooseLsfg(_gameMenu.GameWindow))
                row(L10n.Get("LosslessLsfgVersion"), () => LosslessMenuText.LsfgLabel(_lsMenuLsfg ?? LosslessScaling.ShownLsfg(game, _gameMenu.GameWindow)),
                    () => MenuLosslessLsfg(game), dir => _lsMenuLsfg = dir > 0 ? 4 : 3, L10n.Get("LosslessLsfgVersionDescription"));
            var shortcut = LosslessScaling.Shortcut;
            row(L10n.Get("LosslessScaleThisGame"), () => LosslessValue(game), () => MenuLosslessScale(game), null,
                shortcut.Combo == 0
                    ? L10n.Format("LosslessShortcutUnsupported0", shortcut.Raw ?? "")
                    : L10n.Format("LosslessScaleThisGameDescription0", ControllerMap.KeyName(shortcut.Combo)));
            row(L10n.Format("LosslessScaleWhen0Starts", game.Name), () => L10n.Get(LosslessScaling.ScalesOnStart(game) ? "On" : "Off"), null,
                _ => LosslessScaling.SetScalesOnStart(game, !LosslessScaling.ScalesOnStart(game)),
                L10n.Get("LosslessScaleWhenStartsDescription"));
            row(L10n.Get("LosslessOpen"), () => "", MenuOpenLossless, null, L10n.Get("LosslessOpenMenuDescription"));
            if (limit != null) body.Children.Add(limit);
            // Driver frame generation on top of Lossless Scaling's generates frames twice over.
            if (AmdGraphics.Shown().FrameGen.On)
            {
                var both = LosslessNote(Palette.Warning);
                both.Text = L10n.Get("LosslessAndAfmf");
                body.Children.Add(both);
            }
        }

        private static TextBlock LosslessNote(Windows.UI.Color color) => new()
        {
            FontSize = TypeRamp.BodySmall, Foreground = Palette.Paint(color), TextWrapping = TextWrapping.WrapWholeWords, Margin = new Thickness(6, 4, 0, 0),
        };

        /// <summary>The line under the rows: the frame rate limit that goes with the choice shown. Scarlett doesn't set it. Nothing while it is off.</summary>
        private void ShowLosslessLimit(TextBlock? line, Game game)
        {
            if (line == null) return;
            int x = LosslessPick(game) ?? LosslessMenuText.ShownFrameGen(game, _gameMenu.GameWindow);
            int fits = LosslessScalingRules.FittingLimit(x, LosslessScaling.ScreenFastest(_gameMenu.GameWindow));
            string text = x == LosslessScalingRules.Adaptive ? L10n.Get("LosslessLimitAdaptive") : fits > 0 ? L10n.Format("LosslessLimitFits01", fits, x) : "";
            if (line.Text != text) line.Text = text;
            line.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Adaptive is a step of the card's frame generation: it can be chosen, and the LSFG version picked or in use has it.</summary>
        private bool LosslessAdapts(Game game) =>
            LosslessScaling.CanAdapt(_gameMenu.GameWindow) && LosslessScalingRules.AdaptiveWith(_lsMenuLsfg ?? LosslessScaling.ShownLsfg(game, _gameMenu.GameWindow));

        /// <summary>The frame generation picked on its row. Adaptive, picked or on, turns to 2× once an LSFG version without it is picked below.</summary>
        private int? LosslessPick(Game game)
        {
            if (_lsMenuLsfg is not int lsfg || LosslessScalingRules.AdaptiveWith(lsfg)) return _lsMenuChoice;
            int x = _lsMenuChoice ?? LosslessMenuText.ShownFrameGen(game, _gameMenu.GameWindow);
            return x == LosslessScalingRules.Adaptive ? LosslessScalingRules.Fitting(x, adaptive: false) : _lsMenuChoice;
        }

        private string LosslessValue(Game game) => LosslessMenuText.ScaleValue(game, _gameMenu.GameWindow);

        private string LosslessFrameGenValue(Game game) => LosslessMenuText.FrameGenValue(game, _gameMenu.GameWindow, LosslessPick(game));

        /// <summary>
        /// A: the choice picked with ‹ ›, else Off to 2× (or back to Adaptive) or anything on to Off, with the LSFG version still picked on its
        /// row. Back to the game; Lossless Scaling is restarted with it once the menu has gone.
        /// </summary>
        private void MenuLosslessFrameGen(Game game)
        {
            // Toggled from what the row shows: a switch still under way counts as done.
            LosslessApply(game, LosslessPick(game) ?? LosslessMenuText.Toggled(game, _gameMenu.GameWindow, LosslessAdapts(game)), _lsMenuLsfg);
        }

        /// <summary>
        /// A: the target picked with ‹ ›; with none picked nothing changes. With Adaptive on, or picked on its row, back to the
        /// game, where Lossless Scaling is restarted with it; else it is kept for the next time, and the menu stays.
        /// </summary>
        private void MenuLosslessTarget(Game game)
        {
            int? pick = _lsMenuTarget;
            _lsMenuTarget = null;
            if (pick is not int target) return;
            var window = _gameMenu.GameWindow;
            bool picked = LosslessPick(game) == LosslessScalingRules.Adaptive;
            if (target == LosslessScaling.AdaptiveTarget(game, window) && !picked) return;
            if (LosslessScaling.SetAdaptiveTarget(game, window, target)) ResumeFromMenu();
            else if (picked) LosslessApply(game, LosslessScalingRules.Adaptive, _lsMenuLsfg);
        }

        private void LosslessApply(Game game, int x, int? lsfg)
        {
            // The sidebar's rows apply together: a target still picked on its row goes along.
            if (_lsMenuTarget is int target) LosslessScaling.KeepAdaptiveTarget(game, _gameMenu.GameWindow, target);
            _lsMenuChoice = null;
            _lsMenuLsfg = null;
            _lsMenuTarget = null;
            var shortcut = LosslessScaling.Shortcut;
            if (x > 0 && shortcut.Combo == 0)
            {
                ShowToast(L10n.Format("LosslessShortcutUnsupported0", shortcut.Raw ?? ""), NoticeKind.Error);
                return;
            }
            var window = _gameMenu.GameWindow;
            ResumeFromMenu();
            LosslessScaling.SetFrameGen(game, window, x, TimeSpan.Zero, lsfg); // applied 700 ms later, after the menu has gone
        }

        /// <summary>
        /// A: the LSFG version picked with ‹ ›; with none picked, or the one it already has, nothing changes. With frame
        /// generation on, or a multiplier still picked on its row, back to the game, where Lossless Scaling is restarted with
        /// both; else it is kept for the next time frame generation goes on, and the menu stays.
        /// </summary>
        private void MenuLosslessLsfg(Game game)
        {
            var window = _gameMenu.GameWindow;
            int? pick = _lsMenuLsfg;
            int? choice = LosslessPick(game); // as the version picked has it
            _lsMenuLsfg = null;
            if (pick is not int lsfg || !LosslessScaling.IsNewLsfg(game, window, lsfg)) return;
            if (choice is int x) LosslessApply(game, x, lsfg);
            else if (LosslessScaling.SetLsfg(game, window, lsfg)) ResumeFromMenu();
        }

        /// <summary>Back to the game, then press the shortcut once the menu is gone (and the game has had its Esc, when the menu paused it).</summary>
        private void MenuLosslessScale(Game game)
        {
            var shortcut = LosslessScaling.Shortcut;
            if (shortcut.Combo == 0)
            {
                ShowToast(L10n.Format("LosslessShortcutUnsupported0", shortcut.Raw ?? ""), NoticeKind.Error);
                return;
            }
            var window = _gameMenu.GameWindow;
            ResumeFromMenu();
            LosslessScaling.Ask(game, window, auto: false, TimeSpan.FromMilliseconds(700));
        }

        /// <summary>Its own window over the game, left paused: profiles, frame generation and scaling are chosen there.</summary>
        private void MenuOpenLossless()
        {
            ResumeFromMenu(unpause: false);
            LosslessScaling.Open(TimeSpan.FromMilliseconds(500));
        }
    }
}
