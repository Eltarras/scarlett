using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Services;
using Scarlett.Surfaces;
using Scarlett.Theming;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Pages
{
    // Controller focus outside the main content: header icons, Home's hero buttons and Quick Resume cards (HomeSurface
    // handles presses there) and the left-hand rails.
    // LB/RB still switch tabs; the tab names themselves are never focused.
    public sealed partial class ShellPage
    {
        private enum Zone { Content, Header, Hero, Rail, Strip }

        private Zone _zone = Zone.Content;
        private int _zoneIndex;

        private static SolidColorBrush RingBrush => Palette.FocusRingBrush;
        private static readonly SolidColorBrush NoRing = new(Colors.Transparent);

        private List<Border> HeaderItems() =>
            new[] { DownloadIndicator, HeaderSettings, HeaderPower }.Where(b => b.Visibility == Visibility.Visible).ToList();

        private void SetZone(Zone zone, int index = 0)
        {
            _zone = zone;
            _zoneIndex = index;
            RefreshFocusVisuals();
            _homeSurface.CursorMoved(zone == Zone.Strip, zone == Zone.Content);
            UpdateFooter();
            UiSound.Play(ElementSoundKind.Focus);
        }

        private void RefreshFocusVisuals()
        {
            var header = HeaderItems();
            if (_zone == Zone.Header) _zoneIndex = System.Math.Clamp(_zoneIndex, 0, header.Count - 1);
            foreach (var b in new[] { DownloadIndicator, HeaderSettings, HeaderPower })
                b.BorderBrush = _zone == Zone.Header && header.IndexOf(b) == _zoneIndex ? RingBrush : NoRing;

            foreach (var tab in _tabs) tab.Value.Surface.RefreshFocus();
        }

        /// <summary>Handles input while focus is outside the content. Returns true if used.</summary>
        private bool ZoneInput(PadButton b)
        {
            switch (_zone)
            {
                case Zone.Header:
                {
                    var items = HeaderItems();
                    switch (b)
                    {
                        case PadButton.Left when _zoneIndex > 0: SetZone(Zone.Header, _zoneIndex - 1); break;
                        case PadButton.Right when _zoneIndex < items.Count - 1: SetZone(Zone.Header, _zoneIndex + 1); break;
                        case PadButton.Down or PadButton.B: SetZone(ShowingTab == _homeSurface && _homeSurface.HeroGame != null ? Zone.Hero : Zone.Content); break;
                        case PadButton.A:
                            var target = items[_zoneIndex];
                            SetZone(Zone.Content);
                            if (target == DownloadIndicator) ShowDownloads();
                            else if (target == HeaderSettings) OpenSettings();
                            else OpenHomeMenu(MenuTab.System); // the header's power button
                            break;
                    }
                    return true;
                }
                case Zone.Rail:
                {
                    // Only a screen with a rail (the Library) has one: switching tabs puts the cursor back in the content.
                    if (ShowingTab is not IRailSurface rail) return false;
                    int index = rail.RailIndex;
                    switch (b)
                    {
                        case PadButton.Up when index > 0: SelectRail(rail, index - 1); break;
                        case PadButton.Up: SetZone(Zone.Header, HeaderItems().Count - 1); break;
                        case PadButton.Down when index < rail.RailCount - 1: SelectRail(rail, index + 1); break;
                        case PadButton.Right or PadButton.A: SetZone(Zone.Content); break;
                        case PadButton.B: SetZone(Zone.Content); ShowTab(_homeSurface); break;
                    }
                    return true;
                }
            }
            return false;
        }

        private void SelectRail(IRailSurface rail, int index)
        {
            rail.SelectRail(index);
            RefreshFocusVisuals();
            UiSound.Play(ElementSoundKind.Focus);
        }

        /// <summary>Called when content can't move further: hop to the rail (left, on a screen with one) or header (up).</summary>
        private void LeaveContent(PadButton b)
        {
            if (b == PadButton.Left && ShowingTab is IRailSurface) SetZone(Zone.Rail);
            else if (b == PadButton.Up) SetZone(Zone.Header, HeaderItems().Count - 1);
        }
    }
}
