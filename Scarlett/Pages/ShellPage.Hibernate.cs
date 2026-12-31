using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Sleep;
using Scarlett.Surfaces;
using Scarlett.Theming;
using System;
using System.Threading.Tasks;

namespace Scarlett.Pages
{
    // The device got stuck hibernating or couldn't come back from it: said once, at the next start (Hibernation, HibernateWatch).
    public sealed partial class ShellPage
    {
        private bool _tellingFailedHibernate;

        /// <summary>
        /// When Scarlett comes to the front after a hibernate that failed: why the suspended games are gone, and that Hibernate is
        /// off now if it was on, with a way to turn it on again as it was. With something else open it waits for the next time.
        /// </summary>
        private async Task TellFailedHibernateAsync()
        {
            if (_tellingFailedHibernate || !SettingsStore.Data.OnboardingCompleted) return;
            _tellingFailedHibernate = true;
            try
            {
                if (!await Hibernation.FailureToTellAsync()) return;
                IShellHost host = this;
                if (!_shellActive || _tour.TourActive || host.TopPanel != null || _gameMenu.IsOpen || _gamePage.IsOpen || LaunchUnderWay || _controlSwitch.Window != null) return;
                var (mode, stuck) = Hibernation.FailureTold();
                // It came from the Hibernate tile alone: there is no setting that went off, and none to turn on again.
                bool wasOff = mode == HibernatePlanner.Off;
                bool canTurnOn = mode != HibernatePlanner.Off && Hibernation.Available;

                var p = new PadPanel(PanelSide.Right, L10n.Get("Sleep"), L10n.Get(wasOff ? "HibernateFailedOnceTitle" : "HibernateFailedTitle"), 480)
                {
                    // Not a row's detail: a row that can't be chosen shows only its first line.
                    Extra = new TextBlock
                    {
                        Text = L10n.Get(stuck ? "HibernateStuckDescription" : "HibernateFailedDescription"), FontSize = TypeRamp.BodyLarge, TextWrapping = TextWrapping.WrapWholeWords,
                        Foreground = new SolidColorBrush(Palette.Text), Margin = new Thickness(16, 0, 16, 16),
                    },
                };
                var rows = new System.Collections.Generic.List<PadRow>
                {
                    new() { Label = L10n.Get(wasOff ? "Close" : "HibernateFailedKeepOff"), Glyph = "\uE711", Invoke = host.ClosePanel },
                };
                if (canTurnOn)
                    rows.Add(new PadRow
                    {
                        Label = L10n.Get("HibernateFailedTurnOn"), Glyph = "\uE708", Detail = L10n.Get("HibernateFailedTurnOnDescription"),
                        Invoke = () =>
                        {
                            SettingsStore.Data.Hibernate = mode;
                            SettingsStore.Save();
                            Hibernation.Apply();
                            host.ClosePanel();
                        },
                    });
                p.List.SetRows(rows, 0);
                p.SetHints(("A", L10n.Get("Select")), ("B", L10n.Get(wasOff ? "Close" : "HibernateFailedKeepOff")));
                host.OpenPanel(p);
            }
            catch (Exception ex) { DebugLogger.Log($"[Sleep] hibernate: telling about the failed hibernate failed: {ex.Message}"); }
            finally { _tellingFailedHibernate = false; }
        }
    }
}
