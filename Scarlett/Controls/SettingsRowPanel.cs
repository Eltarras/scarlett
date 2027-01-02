using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using Windows.Foundation;

namespace Scarlett.Controls
{
    /// <summary>
    /// The inside of a settings row: its icon, its words and its control (a switch, choices, a value). The control is at the
    /// right of the words, or on its own line under them where it would squeeze them
    /// (<see cref="SettingsRowFit"/>).
    /// </summary>
    internal sealed class SettingsRowPanel : Panel
    {
        private const double PadX = 16, PadY = 6, Gap = 14, LineGap = 8;
        private readonly FrameworkElement? _lead;
        private readonly FrameworkElement _words;
        private readonly TextBlock _name;
        private FrameworkElement? _control;
        private bool _under;
        /// <summary>Measures texts on one line, whatever they are wrapped to now; what it measured last for each.</summary>
        private TextBlock? _ruler;
        private Dictionary<(string Text, double Size), double>? _measured;

        /// <param name="words">What is between the icon and the control, <paramref name="name"/> first.</param>
        public SettingsRowPanel(FrameworkElement? lead, FrameworkElement words, TextBlock name)
        {
            _lead = lead;
            _words = words;
            _name = name;
            if (lead != null) Children.Add(lead);
            Children.Add(words);
        }

        /// <summary>The row's chips, and its description and note, shown now or only while it has the cursor.</summary>
        public FrameworkElement? Chips { get; set; }
        public TextBlock? Description { get; set; }
        public TextBlock? Note { get; set; }

        /// <summary>What is at the row's right (once, as the row is made).</summary>
        public void SetControl(FrameworkElement control)
        {
            _control = control;
            Children.Add(control);
        }

        protected override Size MeasureOverride(Size available)
        {
            var any = new Size(double.PositiveInfinity, double.PositiveInfinity);
            double row = Math.Max(0, available.Width - 2 * PadX);
            _lead?.Measure(any);
            double lead = _lead?.DesiredSize.Width ?? 0;
            _control?.Measure(any);
            double control = _control?.DesiredSize.Width ?? 0;
            double beside = SettingsRowFit.Beside(row, lead, control, Gap);
            _under = control > 0 && (beside < SettingsRowFit.Roomy || Chips != null) && SettingsRowFit.Under(beside, Wanted(beside));
            double words = _under ? Math.Max(0, row - lead - Gap) : beside;
            _words.Measure(new Size(words, double.PositiveInfinity));
            double height = Math.Max(_lead?.DesiredSize.Height ?? 0, _words.DesiredSize.Height);
            if (_under)
            {
                _control!.Measure(new Size(row, double.PositiveInfinity));
                height += LineGap + _control.DesiredSize.Height;
            }
            else if (_control != null) height = Math.Max(height, _control.DesiredSize.Height);
            double width = double.IsInfinity(available.Width)
                ? 2 * PadX + lead + _words.DesiredSize.Width + control + 2 * Gap
                : available.Width;
            return new Size(width, height + 2 * PadY);
        }

        /// <summary>What the words ask for on one line; the longest word and the description only where they can matter.</summary>
        private SettingsRowFit.Words Wanted(double beside)
        {
            double name = OneLine(_name, _name.Text), word = 0, chips = 0, description = 0;
            if (name > beside)
                foreach (string part in _name.Text.Split(' ')) word = Math.Max(word, OneLine(_name, part));
            if (Chips != null)
            {
                Chips.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                chips = Chips.DesiredSize.Width;
            }
            if (beside < SettingsRowFit.Narrow)
                foreach (var text in new[] { Description, Note })
                    if (text != null) description = Math.Max(description, OneLine(text, text.Text));
            return new(name, word, chips, description);
        }

        /// <summary>How wide <paramref name="text"/> is on one line, in the type of <paramref name="like"/>.</summary>
        private double OneLine(TextBlock like, string text)
        {
            if (text.Length == 0) return 0;
            _measured ??= new();
            if (_measured.TryGetValue((text, like.FontSize), out double width)) return width;
            _ruler ??= new TextBlock();
            (_ruler.Text, _ruler.FontSize, _ruler.FontWeight, _ruler.FontFamily) = (text, like.FontSize, like.FontWeight, like.FontFamily);
            _ruler.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (_measured.Count > 32) _measured.Clear(); // a note that keeps changing
            return _measured[(text, like.FontSize)] = _ruler.DesiredSize.Width;
        }

        protected override Size ArrangeOverride(Size final)
        {
            double row = Math.Max(0, final.Width - 2 * PadX), height = Math.Max(0, final.Height - 2 * PadY);
            double lead = _lead?.DesiredSize.Width ?? 0, x = lead + Gap;
            double control = Math.Min(row, _control?.DesiredSize.Width ?? 0);
            double top = _under ? Math.Max(0, height - LineGap - _control!.DesiredSize.Height) : height;
            _lead?.Arrange(new Rect(PadX, PadY, lead, top));
            _words.Arrange(new Rect(PadX + x, PadY, Math.Max(0, row - x - (_under ? 0 : control + Gap)), top));
            _control?.Arrange(_under
                ? new Rect(PadX + row - control, PadY + top + LineGap, control, height - top - LineGap)
                : new Rect(PadX + row - control, PadY, control, height));
            return final;
        }
    }

    /// <summary>Two choices beside each other, each as wide as its words, which wrap only where both don't fit (<see cref="SettingsRowFit.Choices"/>).</summary>
    internal sealed class ChoicePairPanel : Panel
    {
        private double _first, _second;

        protected override Size MeasureOverride(Size available)
        {
            foreach (var child in Children) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            (_first, _second) = (Children[0].DesiredSize.Width, Children[1].DesiredSize.Width);
            if (_first + _second > available.Width)
            {
                (_first, _second) = SettingsRowFit.Choices(_first, _second, available.Width);
                Children[0].Measure(new Size(_first, double.PositiveInfinity));
                Children[1].Measure(new Size(_second, double.PositiveInfinity));
            }
            return new Size(_first + _second, Math.Max(Children[0].DesiredSize.Height, Children[1].DesiredSize.Height));
        }

        protected override Size ArrangeOverride(Size final)
        {
            Children[0].Arrange(new Rect(0, 0, _first, final.Height));
            Children[1].Arrange(new Rect(_first, 0, _second, final.Height));
            return final;
        }
    }
}
