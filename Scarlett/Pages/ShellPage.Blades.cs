using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.Layout;
using Scarlett.Layout.Rendering;
using Scarlett.Services;
using Scarlett.Surfaces;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Pages
{
    // The tab strip as the frame draws it: the header's icons with their dot, or the tabs folded into blades along the
    // screen's edges with the open tab's panel between them (a tabStrip with style "blades", Controls/TabBlades.cs). The
    // frame says which each time it is drawn (at start-up, for the theme this start draws, and on a development switch);
    // LB and RB, the tabs' order and the tabs the player hides are the same either way.
    public sealed partial class ShellPage
    {
        /// <summary>The blades, made once the tabs are known; drawn only while the frame's tab strip asks for them.</summary>
        private TabBlades? _blades;

        /// <summary>The frame drawn now has a blades tab strip, and its tab panel (null when it has none).</summary>
        private bool _bladesFrame;
        private Grid? _bladesPanel;

        /// <summary>
        /// The frame has just been drawn (<paramref name="frame"/>; null when not even its last resort could be): the dot
        /// hangs where its tab strip says, and the blades are drawn and the open tab's panel moved while it asks for blades.
        /// </summary>
        private void FrameDrawn(RenderedLayout? frame)
        {
            HangTabDot(frame?.Plan);
            _bladesFrame = frame?.Plan is { } plan && ShellLayout.HasBlades(plan);
            _bladesPanel = _bladesFrame ? frame!.TabPanel : null;
            if (_blades == null) return;
            _blades.Attach(_bladesFrame, _bladesPanel);
            _blades.Show(VisibleTabs(), TabPlace(ShowingTab), animate: false);
        }

        /// <summary>The tabs' icons, as the header and the blades draw them: two lines of small capitals for a tab named that way, its glyph otherwise.</summary>
        private static FrameworkElement TabIcon(NavTab tab) => tab.Words is { } words
            ? new TextBlock
            {
                // Two lines of small capitals take the height of a glyph.
                Text = words, FontSize = TabWordSize, FontWeight = TypeRamp.SemiBold, CharacterSpacing = 70,
                TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight, LineHeight = TypeRamp.Title / 2,
                Foreground = Palette.Paint(Palette.Text), IsTextScaleFactorEnabled = false,
            }
            : new FontIcon { Glyph = tab.Glyph, FontSize = TypeRamp.Title };

        /// <summary>
        /// Makes the blades for the tabs, once they are registered: tapping one opens its tab. Their colours follow the
        /// theme's and the background the player picks. They are drawn only while the frame asks for them.
        /// </summary>
        private void MakeBlades()
        {
            _blades = new TabBlades(TabBladesHost, index => { if (index < _tabs.Count) ShowTab(_tabs[index].Value.Surface); });
            _blades.SetTabs(_tabs.Select(tab => new BladeTab(tab.Value.Label, () => TabIcon(tab.Value))).ToList());
            Action repaint = () => DispatcherQueue.TryEnqueue(() => _blades?.Repaint());
            Lifetime.On(() => Palette.Changed += repaint, () => Palette.Changed -= repaint, "Palette.Changed (blades)");
            _blades.Attach(_bladesFrame, _bladesPanel);
        }

        /// <summary>The tabs the player shows, by their place among all the tabs, in order.</summary>
        private List<int> VisibleTabs()
        {
            var visible = new List<int>(_tabs.Count);
            for (int i = 0; i < _tabs.Count; i++)
                if (_tabs[i].IsVisible(SettingsStore.Data)) visible.Add(i);
            return visible;
        }

        /// <summary>
        /// What the welcome tour points at when it shows the tabs: with blades, the blade RB opens (TabBlades.TourTarget),
        /// otherwise the header's icons.
        /// </summary>
        private FrameworkElement TourTabsTarget() => _blades?.TourTarget ?? TabStripHost;
    }
}
