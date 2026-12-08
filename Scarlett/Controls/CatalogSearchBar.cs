using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Scarlett.Theming;
using Windows.System;

namespace Scarlett.Controls
{
    public sealed class CatalogSearchBar : UserControl
    {
        private readonly TextBox _box = new()
        {
            FontSize = TypeRamp.Subtitle,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        private readonly Border _frame = new()
        {
            Height = 44,
            CornerRadius = Shape.PillCorner(44),
            BorderThickness = Shape.FocusRingThickness,
            Background = new SolidColorBrush(Palette.LightAt(Theming.Opacity.Fill)),
        };

        public string Placeholder { get => _box.PlaceholderText; set { _box.PlaceholderText = value; AutomationProperties.SetName(_box, value); } }
        public string Query => _box.Text.Trim();
        public bool IsEditing => _box.FocusState != FocusState.Unfocused;
        public event System.Action? QueryChanged;
        public event System.Action<bool>? ExitRequested;
        /// <summary>The box gained or lost focus (so the page can hide its own cursor while you type).</summary>
        public event System.Action? FocusChanged;

        public CatalogSearchBar()
        {
            var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(14, 0, 6, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new FontIcon { Glyph = "\uE721", FontSize = TypeRamp.BodyLarge, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(_box, 1);
            row.Children.Add(_box);
            var hint = PadPanel.Glyph("Y");
            Grid.SetColumn(hint, 2);
            row.Children.Add(hint);
            _frame.Child = row;
            Content = _frame;
            _box.GotFocus += (_, _) => { Highlight(); FocusChanged?.Invoke(); };
            _box.LostFocus += (_, _) => { Highlight(); FocusChanged?.Invoke(); };
            _box.TextChanged += (_, _) => QueryChanged?.Invoke();
            _box.KeyDown += OnKeyDown;
        }

        public void Begin()
        {
            _box.Focus(FocusState.Keyboard);
            _box.SelectAll();
            Scarlett.Services.OnScreenKeyboard.Show();
        }

        public void Clear() => _box.Text = "";

        private bool _selected;

        /// <summary>The page's cursor is on the bar (not typing yet): ringed like a focused tile.</summary>
        public bool Selected
        {
            get => _selected;
            set { if (_selected == value) return; _selected = value; Highlight(); }
        }

        private void Highlight() => _frame.BorderBrush = _selected || IsEditing ? Palette.FocusRingBrush : new SolidColorBrush(Colors.Transparent);

        private void OnKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key is not (VirtualKey.Up or VirtualKey.Down or VirtualKey.Enter or VirtualKey.Escape)) return;
            e.Handled = true;
            ExitRequested?.Invoke(e.Key == VirtualKey.Up);
        }
    }
}
