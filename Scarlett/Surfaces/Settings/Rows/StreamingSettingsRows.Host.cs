using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Streaming;
using Scarlett.Theming;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Getting Scarlett Host: on a PC others play from, the row and page that download, check and open it here
    /// (<see cref="HostOnThisPc"/>); on Pair with a PC, the address and code of the page to open on that PC.
    /// </summary>
    internal sealed partial class StreamingSettingsRows
    {
        private const string HostGlyph = "\uE7F4", LinkGlyph = "\uE71B";

        // ── On the PC itself ────────────────────────────────────────────

        private IEnumerable<PadRow> HostRows()
        {
            if (!HostOnThisPc.Offered) yield break;
            _ = HostOnThisPc.LookAsync();
            var state = HostOnThisPc.State;
            yield return new PadRow
            {
                Label = L10n.Get(state switch
                {
                    HostOnPc.Running => "ScarlettHostIsRunning", HostOnPc.Open => "OpenScarlettHost", HostOnPc.Update => "UpdateScarlettHost", _ => "SetUpThisPcForStreaming",
                }),
                Glyph = HostGlyph, OpensPage = true, Invoke = OpenHostPage,
                Detail = state == HostOnPc.Update ? L10n.Format("UpdateScarlettHostFrom0To1", HostRelease.Shown(HostOnThisPc.Version) ?? "?", HostOnThisPc.Release!.Version)
                    : L10n.Get("SetUpThisPcForStreamingDescription"),
                Value = HostProgress, Busy = () => HostOnThisPc.Percent != null, Note = HostProblem,
            };
        }

        private static string HostProgress() => HostOnThisPc.Percent switch
        {
            null => "", 100 => L10n.Get("DriverStateChecking"), int percent => L10n.Format("DriverStateDownloading0", percent),
        };

        private static string? HostProblem() => HostOnThisPc.Problem switch
        {
            HostFileProblem.None => null,
            HostFileProblem.NoConnection => L10n.Get("HostDownloadStopped"),
            HostFileProblem.NoSpace => L10n.Get("HostDownloadNoSpace"),
            HostFileProblem.WrongFile => L10n.Get("HostDownloadWrongFile"),
            HostFileProblem.NotSigned => L10n.Get("HostDownloadNotSigned"),
            HostFileProblem.NotSaved => L10n.Get("HostDownloadNotSaved"),
            HostFileProblem.Changed => L10n.Get("HostFileChanged"),
            _ => L10n.Get("HostDidntOpen"),
        };

        /// <summary>What it is and where it comes from, and the one thing there is to do about it.</summary>
        private void OpenHostPage()
        {
            if (HostOnThisPc.Release is not { } release || HostOnThisPc.File is not { } file) return;
            var panel = new PadPanel(PanelSide.Full, L10n.Get("Streaming"), L10n.Get("SetUpThisPcForStreaming"), settingsRows: true);
            var ui = DispatcherQueue.GetForCurrentThread();
            (HostOnPc State, bool Busy)? shown = null;
            Action changed = () => ui.TryEnqueue(Show);
            HostOnThisPc.Changed += changed;
            panel.Closed += () =>
            {
                HostOnThisPc.Changed -= changed;
                ui.TryEnqueue(Settings.Rebuild); // the row says what there is now
            };
            Show();
            Settings.OpenPage(panel, L10n.Get("SetUpThisPcForStreaming"), L10n.Get("AboutScarlettHost"));
            _ = HostOnThisPc.LookAsync();

            void Show()
            {
                var now = (HostOnThisPc.State, HostOnThisPc.Percent != null);
                if (shown == now) { panel.List.RefreshValues(); return; }
                shown = now;
                panel.List.SetRows(
                [
                    now.Item2 ? Working() : Action(now.State),
                    new PadRow { Label = L10n.Get("Version"), Glyph = "\uE946", Fact = true, Value = () => L10n.Format("Version0Size1Mb", release.Version, Math.Round(file.Size / 1048576.0)) },
                    new PadRow { Label = L10n.Get("Source"), Glyph = LinkGlyph, Fact = true, Value = () => "github.com/Eltarras/scarlett-host" },
                ]);
            }

            PadRow Action(HostOnPc state) => new()
            {
                Label = L10n.Get(state switch
                {
                    HostOnPc.Running or HostOnPc.Open => "OpenScarlettHost", HostOnPc.Update => "UpdateScarlettHost", _ => "DownloadAndOpen",
                }),
                Glyph = state is HostOnPc.Running or HostOnPc.Open ? "\uE8A7" : "\uE896",
                Detail = L10n.Get("AboutScarlettHost"), Note = HostProblem,
                Value = () => state == HostOnPc.Running ? L10n.Get("Running") : "",
                Invoke = () =>
                {
                    if (state == HostOnPc.Running) HostOnThisPc.ShowWindow();
                    else _ = state == HostOnPc.Open ? HostOnThisPc.OpenAsync() : HostOnThisPc.DownloadAsync();
                },
            };

            PadRow Working() => new()
            {
                Label = L10n.Get("CancelDownload"), Glyph = "\uE711", Detail = L10n.Get("AboutScarlettHost"),
                Value = HostProgress, Busy = () => HostOnThisPc.Percent != null, Invoke = HostOnThisPc.Cancel,
            };
        }

        // ── For the PC, from here ───────────────────────────────────────

        /// <summary>The page to open on the PC: its address to type there, and its code for a phone.</summary>
        private PadRow GetHostRow() => new()
        {
            Label = L10n.Get("GetScarlettHostForYourPc"), Glyph = LinkGlyph, ValueUnderLabel = true, Value = () => HostRelease.PageShown,
            Detail = L10n.Get("GetScarlettHostForYourPcDescription"), Preview = PageCode, Invoke = () => Host.OpenUri(HostRelease.Page),
        };

        private static UIElement PageCode()
        {
            var code = new Image { Width = 180, Height = 180, HorizontalAlignment = HorizontalAlignment.Left };
            _ = ShowAsync();
            return new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    code,
                    new TextBlock { Text = L10n.Get("ScanWithYourPhone"), FontSize = TypeRamp.Body, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Palette.Text) },
                },
            };

            async Task ShowAsync()
            {
                try { await PhoneCode.ShowAsync(code, new Uri(HostRelease.Page)); }
                catch (Exception ex) { DebugLogger.Log($"[Settings] QR code: {ex.GetType().Name}"); }
            }
        }
    }
}
