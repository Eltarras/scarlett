using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Services;
using Scarlett.Services.Streaming;
using Scarlett.Theming;
using System;
using System.Collections.Generic;

namespace Scarlett.Controls
{
    /// <summary>A PC's PIN typed with the controller, touch or the mouse: its six digits, and the number pad under them (<see cref="PinPad"/>).</summary>
    internal sealed class PinPadView : StackPanel
    {
        private const double KeyWidth = 92, KeyHeight = 56, DigitWidth = 52;
        private readonly PinPad _pad = new();
        private readonly List<TextBlock> _digits = new();
        private readonly List<Border?> _keys = new();
        private readonly TextBlock _note = new() { FontSize = TypeRamp.Body, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.WrapWholeWords, MinHeight = 24 };
        private bool _active = true, _busy;

        public PinPadView()
        {
            Spacing = 18;
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Center;
            // Digits and keys are laid out as on a phone in every language, also one written from the right.
            var typed = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.LeftToRight };
            for (int i = 0; i < HostProtocol.PinLength; i++)
            {
                var digit = new TextBlock { FontSize = TypeRamp.Display, FontWeight = TypeRamp.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                _digits.Add(digit);
                typed.Children.Add(new Border
                {
                    Width = DigitWidth, Height = 64, CornerRadius = Shape.CornerLarge, Background = new SolidColorBrush(Palette.LightAt(Theming.Opacity.Subtle)), Child = digit,
                });
            }
            Children.Add(typed);
            Children.Add(_note);

            var keys = new Grid { RowSpacing = 10, ColumnSpacing = 10, HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.LeftToRight };
            for (int i = 0; i < PinPad.Columns; i++) keys.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int i = 0; i < PinPad.Keys.Length; i++)
            {
                if (i % PinPad.Columns == 0) keys.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                char key = PinPad.Keys[i];
                if (key == ' ') { _keys.Add(null); continue; }
                var border = new Border
                {
                    Width = KeyWidth, Height = KeyHeight, CornerRadius = Shape.CornerLarge, BorderThickness = Shape.FocusRingThicknessLarge,
                    Background = new SolidColorBrush(Palette.LightAt(Theming.Opacity.Subtle)),
                    Child = key == PinPad.Delete
                        ? new FontIcon { Glyph = "\uE750", FontSize = TypeRamp.Subtitle }
                        : new TextBlock { Text = key.ToString(), FontSize = TypeRamp.TitleLarge, FontWeight = TypeRamp.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
                AutomationProperties.SetName(border, key == PinPad.Delete ? L10n.Get("DeleteDigit") : key.ToString());
                border.Tapped += (_, e) =>
                {
                    e.Handled = true;
                    Touched?.Invoke();
                    if (!_busy && _pad.Press(key)) Typed();
                };
                Grid.SetRow(border, i / PinPad.Columns);
                Grid.SetColumn(border, i % PinPad.Columns);
                keys.Children.Add(border);
                _keys.Add(border);
            }
            Children.Add(keys);
            Draw();
        }

        /// <summary>All six digits are in: the PIN. The view takes no more until <see cref="Again"/> or <see cref="Say"/>.</summary>
        public Action<string>? Entered { get; set; }
        /// <summary>A key was touched: the page should have the controller's focus.</summary>
        public Action? Touched { get; set; }

        /// <summary>A controller press; true for the pad's own buttons.</summary>
        public bool Handle(PadButton button)
        {
            string before = _pad.Typed;
            int at = _pad.At;
            if (_busy) return button is PadButton.A or PadButton.X or PadButton.Left or PadButton.Right or PadButton.Up or PadButton.Down;
            if (!_pad.Handle(button)) return false;
            if (_pad.Typed != before) Typed();
            else if (_pad.At != at) { UiSound.Play(ElementSoundKind.Focus); Draw(); }
            return true;
        }

        /// <summary>Draws the ring only while the page has the controller's focus.</summary>
        public void SetActive(bool active)
        {
            _active = active;
            Draw();
        }

        /// <summary>Says something under the digits; <paramref name="busy"/>: and takes no press meanwhile.</summary>
        public void Say(string text, bool busy, bool error = false)
        {
            _busy = busy;
            _note.Text = text;
            _note.Foreground = Palette.SharedPaint(error ? Palette.DangerText : Palette.Text);
            Draw();
        }

        /// <summary>The digits taken away, for another try, with what was wrong.</summary>
        public void Again(string text)
        {
            _pad.Clear();
            Say(text, busy: false, error: true);
        }

        private void Typed()
        {
            UiSound.Play(ElementSoundKind.Invoke);
            _note.Text = "";
            Draw();
            if (!_pad.Full) return;
            _busy = true;
            Entered?.Invoke(_pad.Typed);
        }

        private void Draw()
        {
            for (int i = 0; i < _digits.Count; i++) _digits[i].Text = i < _pad.Typed.Length ? _pad.Typed[i].ToString() : "";
            for (int i = 0; i < _keys.Count; i++)
                if (_keys[i] is { } key)
                {
                    key.BorderBrush = _active && !_busy && i == _pad.At ? Palette.SharedPaint(Palette.Accent) : null;
                    key.Opacity = _busy ? 0.45 : 1;
                }
        }
    }
}
