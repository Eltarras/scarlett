using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Streaming;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// The PCs that run Scarlett Host: each one paired with a page of its own, and Pair with a PC, which looks for them on the
    /// network and takes the PIN the one picked then shows.
    /// </summary>
    internal sealed partial class StreamingSettingsRows
    {
        private const string PcGlyph = "\uE977";

        private IEnumerable<PadRow> PcRows() => PcHostStreams.Paired.Select(PcRow).Append(new PadRow
        {
            Label = L10n.Get("PairWithAPc"), Glyph = "\uE710", Detail = L10n.Get("PairWithAPcDescription"), OpensPage = true, Invoke = OpenPairPage,
        });

        private PadRow PcRow(PairedHost pc) => new()
        {
            Label = pc.Name, Glyph = PcGlyph, OpensPage = true, Detail = L10n.Get("PcRowDescription"),
            Value = () => PcState(pc), Note = () => PcNote(pc), Invoke = () => OpenPcPage(pc),
        };

        private static string PcState(PairedHost pc) => StreamRoutes.Pcs.Looked(pc.Id) ? StreamRoutes.Describe(StreamRoutes.Pcs.StateOf(pc)) : "";

        /// <summary>What has to be done on the PC before a game can be played from it; null with nothing.</summary>
        private static string? PcNote(PairedHost pc) =>
            StreamRoutes.Pcs.StateOf(pc) == HostState.NotPaired && StreamRoutes.Pcs.Looked(pc.Id) ? L10n.Format("PairWith0Again", pc.Name)
            : StreamRoutes.Pcs.InfoOf(pc.Id) is not { } info ? null
            : HostRelease.IsTooOld(info.Version) ? L10n.Format("UpdateScarlettHostOn0", pc.Name)
            : !info.EngineReady ? L10n.Format("Pc0NotSetUp", pc.Name)
            : !info.ControllerReady ? L10n.Format("Pc0HasNoControllerDriver", pc.Name) : null;

        private void OpenPcPage(PairedHost pc)
        {
            var panel = new PadPanel(PanelSide.Full, L10n.Get("Streaming"), pc.Name, settingsRows: true);
            panel.List.SetRows(new PadRow[]
            {
                new() { Label = L10n.Get("GamingPc"), Glyph = PcGlyph, Fact = true, Value = () => PcState(pc), Note = () => PcNote(pc) },
                new() { Label = L10n.Get("GamesInstalledThere"), Glyph = "\uE7FC", Fact = true, Value = () => StreamRoutes.Pcs.GamesOf(pc.Id).Count.ToString() },
                new()
                {
                    Label = L10n.Get("ForgetThisPc"), Glyph = "\uE74D", Detail = L10n.Get("ForgetThisPcDescription"),
                    Invoke = () => Host.Confirm(PanelSide.Full, L10n.Format("Forget0Question", pc.Name), L10n.Get("ForgetPc"), async () =>
                    {
                        if (Host.IsPanelOpen(panel)) panel.Back?.Invoke();
                        await StreamRoutes.Pcs.ForgetAsync(pc);
                        Changed();
                        Settings.Rebuild(); // the PC's row goes
                    }),
                },
            });
            Settings.OpenPage(panel, pc.Name);
            StreamRoutes.RefreshSoon();
        }

        // ── Pairing ─────────────────────────────────────────────────────

        /// <summary>The PCs on the network that run Scarlett Host; A on one has it show its PIN.</summary>
        private void OpenPairPage()
        {
            var panel = new PadPanel(PanelSide.Full, L10n.Get("Streaming"), L10n.Get("PairWithAPc"), settingsRows: true);
            var closed = new CancellationTokenSource();
            panel.Closed += closed.Cancel;
            Settings.OpenPage(panel, L10n.Get("PairWithAPc"), L10n.Get("PairWithAPcHelp"));
            Look();

            async void Look()
            {
                panel.List.SetRows(new[] { PadRow.Section(L10n.Get("LookingForPcs")) });
                IReadOnlyList<FoundHost> found = [];
                try { found = await System.Threading.Tasks.Task.Run(() => PcHostStreams.SearchAsync(closed.Token), closed.Token); }
                catch (OperationCanceledException) { return; }
                catch (System.Net.Sockets.SocketException ex) { DebugLogger.Log($"[Stream] looking for PCs: {ex.SocketErrorCode}"); }
                if (!Host.IsPanelOpen(panel)) return;
                var rows = found.OrderBy(f => f.Info.Name, StringComparer.CurrentCultureIgnoreCase).Select(pc => new PadRow
                {
                    // The address tells two of one name apart, and says which one it is to someone who wants to be sure.
                    Label = pc.Info.Name, Glyph = PcGlyph, Detail = pc.Address,
                    Value = () => PcHostStreams.Find(pc.Info.Id) is { } known && StreamRoutes.Pcs.StateOf(known) != HostState.NotPaired ? L10n.Get("Paired") : "",
                    Invoke = () => AskForPin(panel, pc),
                }).ToList();
                if (rows.Count == 0) rows.Add(PadRow.Section(L10n.Get("NoPcsFound")));
                rows.Add(new PadRow { Label = L10n.Get("SearchAgain"), Glyph = "\uE72C", Detail = L10n.Get("PairWithAPcHelp"), Invoke = Look });
                bool hostToGet = HostRelease.Known != null;
                if (hostToGet) rows.Add(GetHostRow());
                // With none found, the way to get Scarlett Host is what the page shows.
                panel.List.SetRows(rows, found.Count > 0 ? 0 : hostToGet ? rows.Count - 1 : 1);
            }
        }

        private bool _askingForPin;

        /// <summary>Has the PC show its PIN, and opens the page that takes it.</summary>
        private async void AskForPin(PadPanel list, FoundHost pc)
        {
            if (_askingForPin) return;
            _askingForPin = true;
            try
            {
                Host.ShowToast(L10n.Format("ConnectingTo0", pc.Info.Name), NoticeKind.Working);
                var (outcome, pairing) = await PcHostStreams.StartPairingAsync(pc, CancellationToken.None);
                Host.HideToast();
                if (!Host.IsPanelOpen(list)) return;
                if (pairing != null) OpenPinPage(list, pairing);
                else Host.ShowToast(L10n.Format(outcome switch
                {
                    HostPairStart.Busy => "Pc0IsPairingAnother", HostPairStart.TooMany => "Pc0TakesNoPairing", _ => "Pc0DidntAnswer",
                }, pc.Info.Name), NoticeKind.Error);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Stream] pairing: {ex.GetType().Name} {ex.Message}");
                Host.ShowToast(L10n.Format("Pc0DidntAnswer", pc.Info.Name), NoticeKind.Error);
            }
            finally { _askingForPin = false; }
        }

        private void OpenPinPage(PadPanel list, HostPairing pairing)
        {
            string name = pairing.Host.Info.Name;
            var panel = new PadPanel(PanelSide.Full, L10n.Get("PairWithAPc"), name, settingsRows: true)
            {
                SettingsHints = [("A", L10n.Get("Select")), ("X", L10n.Get("DeleteDigit")), ("B", L10n.Get("Cancel"))],
            };
            panel.SetHints(panel.SettingsHints);
            var pad = new PinPadView { Touched = panel.RequestFocus };
            var body = new Grid();
            body.Children.Add(pad);
            panel.SetBody(body);
            panel.FocusChanged = pad.SetActive;
            panel.ExtraInput = pad.Handle;
            var closed = new CancellationTokenSource();
            panel.Closed += closed.Cancel;
            pad.Say(L10n.Format("TypeThePinOn0", name), busy: false);
            pad.Entered = Try;
            Settings.OpenPage(panel, name, wide: true);

            async void Try(string pin)
            {
                pad.Say(L10n.Get("CheckingPin"), busy: true);
                try
                {
                    var (result, left) = await StreamRoutes.Pcs.FinishPairingAsync(pairing, pin, closed.Token);
                    if (result == HostPairResult.Paired)
                    {
                        Host.ShowToast(L10n.Format("0IsPaired", name));
                        Changed(); // and what it has installed is read
                        if (Host.IsPanelOpen(panel)) panel.Back?.Invoke();
                        if (Host.IsPanelOpen(list)) list.Back?.Invoke();
                        Settings.Rebuild(); // the PC gets its row
                        return;
                    }
                    if (!Host.IsPanelOpen(panel)) return;
                    if (result == HostPairResult.WrongPin && left > 0) { pad.Again(left == 1 ? L10n.Get("WrongPinOneTryLeft") : L10n.Format("WrongPin0TriesLeft", left)); return; }
                    if (result == HostPairResult.NoAnswer) { pad.Again(L10n.Format("Pc0DidntAnswer", name)); return; }
                    Leave(result == HostPairResult.WrongPin ? "WrongPinOver" : result == HostPairResult.Over ? "PairingOver0" : "NotThePc0");
                }
                catch (OperationCanceledException) { }
                catch (IOException ex)
                {
                    DebugLogger.Log($"[Stream] pairing: {ex.Message}");
                    Leave("PairingNotKept");
                }
            }

            void Leave(string why)
            {
                Host.ShowToast(L10n.Format(why, name), NoticeKind.Error);
                if (Host.IsPanelOpen(panel)) panel.Back?.Invoke();
            }
        }
    }
}
