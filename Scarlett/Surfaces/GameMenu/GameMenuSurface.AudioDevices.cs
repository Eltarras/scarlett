using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Surfaces.Themes;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The sound devices on a handheld: a button under the volume slider, its icon what the sound plays through now
    /// (speakers, headphones, a TV), which opens one list over the menu with the outputs, the inputs and Windows' sound
    /// settings. A pick switches at once and leaves the list open. While the menu is open both sides follow Windows: a
    /// headset that connects or a dock that goes shows in the list, and the cursor stays on its row. The switching is
    /// <see cref="AudioDeviceChoice"/>'s, as in the living room's Quick settings, which has the same devices in two rows.
    /// </summary>
    internal sealed partial class GameMenuSurface
    {
        private AudioDeviceChoice? _audioOutputs, _audioInputs;
        private AudioDeviceWatch? _audioWatch;
        private Border? _audioButton;
        private FontIcon? _audioIcon;
        // The list's rows while it is open, and the picker's own copy of them it was drawn from.
        private List<AudioRow>? _audioRows;
        private List<(string Label, bool Current, Action Pick)>? _audioPicker;

        /// <summary>The button at the column's foot, for FillLevels.</summary>
        private Border NewAudioButton()
        {
            _audioIcon = new FontIcon { FontSize = TypeRamp.Subtitle, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var button = _audioButton = new Border
            {
                Child = _audioIcon, MinHeight = 40, CornerRadius = Shape.CornerXL, Background = Paint(Palette.LightAt(Theming.Opacity.Subtle)),
                BorderThickness = Shape.FocusRingThicknessLarge, BorderBrush = _menuNoEdge,
            };
            ShowAudioOutput();
            if (!_tourMenuShowing)
                button.Tapped += (_, e) =>
                {
                    e.Handled = true;
                    if (_model.Editing) return;
                    _levels.LetGo();
                    OpenAudioDevices();
                };
            return button;
        }

        /// <summary>The button's icon and name for the output in use.</summary>
        private void ShowAudioOutput()
        {
            if (_audioIcon is not { } icon || _audioButton is not { } button) return;
            var output = _audioOutputs?.Current;
            icon.Glyph = output?.Kind switch { AudioDeviceKind.Headphones => "\uE7F6", AudioDeviceKind.Screen => "\uE7F4", _ => "\uE7F5" };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, output == null ? L10n.Get("AudioOutput") : $"{L10n.Get("AudioOutput")}, {output.Name}");
        }

        /// <summary>The menu's focus ring round the button while the cursor is on it (MarkLevels).</summary>
        private void MarkAudioButton()
        {
            if (_audioIcon is not { } icon || _audioButton is not { } button) return;
            bool on = _levels.At == LevelSlider.AudioDevices;
            var text = on ? LevelBrush(ref _levelLitBrush, Palette.Text) : LevelBrush(ref _levelMutedBrush, Palette.TextSecondary);
            var edge = on ? Palette.FocusRingBrush : _menuNoEdge;
            if (!ReferenceEquals(icon.Foreground, text)) icon.Foreground = text;
            if (!ReferenceEquals(button.BorderBrush, edge)) button.BorderBrush = edge;
        }

        /// <summary>The menu has opened: read the devices, and again whenever one comes, goes or becomes the default, until it closes.</summary>
        private void FollowAudioDevices()
        {
            if (!_levels.Shown.Contains(LevelSlider.AudioDevices)) return;
            if (_audioOutputs == null || _audioInputs == null)
            {
                _audioOutputs = NewAudioChoice(AudioOutput.Read, AudioOutput.Select);
                _audioInputs = NewAudioChoice(AudioInput.Read, AudioInput.Select);
            }
            _audioWatch ??= new AudioDeviceWatch(ReadAudioDevices);
            ReadAudioDevices();
        }

        private void ReadAudioDevices()
        {
            _audioOutputs?.Refresh();
            _audioInputs?.Refresh();
        }

        private void LeaveAudioDevices()
        {
            _audioWatch?.Dispose();
            _audioWatch = null;
        }

        private AudioDeviceChoice NewAudioChoice(Func<(IReadOnlyList<AudioDevice> Devices, string? Current)> read, Action<string> select)
        {
            var choice = new AudioDeviceChoice(read, select);
            choice.Changed += () => DispatcherQueue.TryEnqueue(AudioDevicesChanged);
            choice.Failed += ex => DispatcherQueue.TryEnqueue(() =>
            {
                DebugLogger.Log($"[Audio] {ex.Message}");
                if (_menuOpen) ShowToast(L10n.Get("CouldnTSwitchAudioTrySoundSettings"), NoticeKind.Error);
            });
            return choice;
        }

        /// <summary>The list of outputs and inputs over the menu.</summary>
        private void OpenAudioDevices()
        {
            if (!LevelsTakeInput || _audioOutputs == null || _audioInputs == null || ThemePreview.Holds(PreviewGate.QuickAccessChange)) return;
            _audioRows = AudioRows.For(_audioOutputs, _audioInputs, L10n.Get);
            _audioPicker = AudioPicks(_audioRows);
            OpenPicker(L10n.Get("Sound"), _audioPicker, stays: true);
        }

        private List<(string Label, bool Current, Action Pick)> AudioPicks(List<AudioRow> rows) => rows.Select(row => (row.Label, row.Current, row.Kind switch
        {
            AudioRowKind.Heading => PickerHeading,
            AudioRowKind.Line => PickerLine,
            AudioRowKind.Gap => PickerGap,
            AudioRowKind.Output => () => _audioOutputs!.Choose(row.Key),
            AudioRowKind.Input => () => _audioInputs!.Choose(row.Key),
            _ => () =>
            {
                ClosePicker(dismissed: false);
                MenuOpenWindowsSettings("ms-settings:sound");
            },
        })).ToList();

        /// <summary>The devices or the one in use changed: the button's icon, the open list with the cursor on the row it was on, and the volume, which is each device's own.</summary>
        private void AudioDevicesChanged()
        {
            if (!_menuOpen || _audioOutputs == null || _audioInputs == null) return;
            ShowAudioOutput();
            if (_audioPicker == null || !ReferenceEquals(_picker, _audioPicker) || _audioRows == null) return;
            var rows = AudioRows.For(_audioOutputs, _audioInputs, L10n.Get);
            if (rows.SequenceEqual(_audioRows)) return; // nothing to draw: a finger may be on a row
            // Opened before the devices were read: the cursor goes to the output in use now that they are.
            bool had = _audioRows.Any(row => row.Kind is AudioRowKind.Output or AudioRowKind.Input);
            _pickerIndex = AudioRows.Place(rows, had ? _audioRows[_pickerIndex].Key : null, _pickerIndex);
            _audioRows = rows;
            _picker = _audioPicker = AudioPicks(rows);
            DrawPicker();
            RefreshMenuState();
        }
    }
}
