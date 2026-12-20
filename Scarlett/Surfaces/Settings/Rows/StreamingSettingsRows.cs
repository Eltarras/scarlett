using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Services.Streaming;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Settings → Library → Streaming (Experimental: ExperimentalFeature.Streaming): Xbox Cloud Gaming and remote play from
    /// the Xbox consoles on the Xbox account (switches), PlayStation remote play (set up in chiaki-ng, which is downloaded
    /// then), and the PCs running Scarlett Host this handheld paired with, with Pair with a PC (a PIN the PC shows).
    /// </summary>
    internal sealed class StreamingSettingsRows : SettingsRowsBase
    {
        private readonly TextEntry _textEntry;
        private bool _busy;

        public StreamingSettingsRows(SettingsRowsContext context, TextEntry textEntry) : base(context) => _textEntry = textEntry;

        private static StreamingSettings S => StreamRoutes.Settings;

        public override void Register() =>
            AddRows("library.streaming", SettingsViewModel.LibraryId, 270, Rows);

        private PadRow[] Rows()
        {
            if (!StreamRoutes.On) return Array.Empty<PadRow>();
            StreamRoutes.RefreshSoon();
            var rows = new List<PadRow>
            {
                PadRow.Section(L10n.Get("Streaming")),
                new()
                {
                    Label = L10n.Get("XboxCloudGaming"), Glyph = "\uE753", Detail = L10n.Get("XboxCloudGamingDescription"),
                    IsOn = () => S.XboxCloud, Adjust = _ => { S.XboxCloud = !S.XboxCloud; Changed(nameof(S.XboxCloud)); },
                },
                new()
                {
                    Label = L10n.Get("XboxRemotePlay"), Glyph = "\uE7FC",
                    Detail = !XboxFriends.SignedIn ? L10n.Get("SignInToXboxForConsoles") : L10n.Get("XboxRemotePlayDescription"),
                    IsOn = () => S.XboxConsoles, Adjust = _ => { S.XboxConsoles = !S.XboxConsoles; Changed(nameof(S.XboxConsoles)); },
                    Note = () => S.XboxConsoles && XboxFriends.SignedIn ? ConsolesNote() : null,
                },
                new()
                {
                    Label = L10n.Get("PlayStationRemotePlay"), Glyph = "\uE7FC", OpensPage = true,
                    Detail = L10n.Get("PlayStationRemotePlayDescription"),
                    Value = () => S.PlayStationConsoles.Count == 0 ? L10n.Get("SetUp") : L10n.Format("0Consoles", S.PlayStationConsoles.Count),
                    Busy = () => _busy, Invoke = SetUpPlayStation,
                },
            };
            if (S.PlayStationConsoles.Count > 0)
            {
                rows.Add(new()
                {
                    Label = L10n.Get("PlayStationRemotePlay"), Indent = true,
                    IsOn = () => S.PlayStation, Adjust = _ => { S.PlayStation = !S.PlayStation; Changed(nameof(S.PlayStation)); },
                });
                rows.Add(new()
                {
                    Label = L10n.Get("DualSenseHaptics"), Indent = true, Detail = L10n.Get("DualSenseHapticsDescription"),
                    IsOn = () => S.DualSenseHaptics, Adjust = _ => { S.DualSenseHaptics = !S.DualSenseHaptics; Changed(nameof(S.DualSenseHaptics)); },
                });
            }
            foreach (var host in S.Hosts.ToArray())
                rows.Add(new()
                {
                    Label = host.Name, Glyph = "\uE7F4", OpensPage = true,
                    Value = () => StreamRoutes.PcHosts.IsOnline(host.Id) ? L10n.Format("Online0Games", host.Games.Count) : L10n.Get("Asleep"),
                    Invoke = () => Host.Confirm(PanelSide.Right, L10n.Format("Forget0", host.Name), L10n.Get("Forget"), () =>
                    {
                        StreamRoutes.PcHosts.Forget(host);
                        Changed(nameof(S.Hosts));
                    }),
                });
            rows.Add(new()
            {
                Label = L10n.Get("PairWithAPc"), Glyph = "\uE710", OpensPage = true, Detail = L10n.Get("PairWithAPcDescription"),
                Busy = () => _busy, Invoke = PairWithPc,
            });
            return rows.ToArray();
        }

        private static string? ConsolesNote()
        {
            var consoles = StreamRoutes.XboxConsoles.Consoles;
            if (StreamRoutes.XboxConsoles.Problem is string problem) return problem;
            if (consoles.Count == 0) return L10n.Get("NoXboxConsolesFound");
            var off = consoles.Where(c => !c.Streaming).Select(c => c.Name).ToArray();
            return off.Length == 0 ? string.Join(", ", consoles.Select(c => $"{c.Name} ({c.Model})"))
                : L10n.Format("TurnOnRemoteFeaturesOn0", string.Join(", ", off));
        }

        private void Changed(string setting)
        {
            Saved("Streaming." + setting);
            StreamRoutes.RefreshSoon(force: true);
            StreamRoutes.Announce();
            Settings.Refresh();
        }

        /// <summary>
        /// PlayStation set-up: downloads chiaki-ng when needed and opens its window, where the player registers a console
        /// with the PIN the console shows; once it closes, the consoles it registered are kept here.
        /// </summary>
        private async void SetUpPlayStation()
        {
            if (_busy) return;
            _busy = true;
            Settings.Refresh();
            try
            {
                if (!ChiakiNg.IsInstalled)
                {
                    Host.ShowToast(L10n.Format("DownloadingChiakiNg0", 0), NoticeKind.Working);
                    var ui = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                    await ChiakiNg.EnsureInstalledAsync(step => ui.TryEnqueue(() => Host.ShowToast(step, NoticeKind.Working)), CancellationToken.None);
                }
                Host.ShowToast(L10n.Get("RegisterYourConsoleInChiakiNg"), NoticeKind.Working);
                int count = await StreamRoutes.PlayStation.SetUpAsync(CancellationToken.None);
                Host.ShowToast(count == 0 ? L10n.Get("NoPlayStationRegistered") : L10n.Format("0PlayStationsSetUp", count));
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Stream] PlayStation set-up: {ex.GetType().Name} {ex.Message}");
                Host.ShowToast(ex is InvalidOperationException or System.IO.InvalidDataException ? ex.Message : L10n.Get("PlayStationSetUpFailed"), NoticeKind.Error);
            }
            finally
            {
                _busy = false;
                Changed(nameof(S.PlayStationConsoles));
            }
        }

        /// <summary>Pair with a PC: finds the hosts on the network, then asks for the PIN the one picked shows.</summary>
        private async void PairWithPc()
        {
            if (_busy) return;
            _busy = true;
            Settings.Refresh();
            try
            {
                Host.ShowToast(L10n.Get("LookingForPcs"), NoticeKind.Working);
                var found = (await PcHostStreams.SearchAsync(CancellationToken.None)).Where(f => S.Hosts.All(h => h.Id != f.Info.Id)).ToArray();
                if (found.Length == 0)
                {
                    Host.ShowToast(L10n.Get("NoScarlettHostFound"), NoticeKind.Error);
                    return;
                }
                if (found.Length == 1) { await PairAsync(found[0]); return; }
                var panel = new PadPanel(PanelSide.Right, L10n.Get("PairWithAPc"), L10n.Get("PickAPc"), 440);
                panel.List.SetRows(found.Select(f => new PadRow
                {
                    Label = f.Info.Name, Glyph = "\uE7F4", Value = () => f.Address,
                    Invoke = () => { Host.ClosePanel(); _ = PairAsync(f); },
                }).ToList(), 0);
                Host.OpenPanel(panel);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Stream] pairing: {ex.GetType().Name} {ex.Message}");
                Host.ShowToast(L10n.Get("PairingFailed"), NoticeKind.Error);
            }
            finally
            {
                _busy = false;
                Settings.Refresh();
            }
        }

        /// <summary>
        /// Right after pairing with a PC: Moonlight pairs with its Sunshine too (no PIN for the player), so the first stream
        /// starts at once. When it can't yet (Sunshine not set up on the PC), the first stream tries again.
        /// </summary>
        private async Task PairEngineAsync(string hostId)
        {
            if (S.Hosts.FirstOrDefault(h => h.Id == hostId) is not { } host) return;
            try
            {
                bool paired = await StreamRoutes.PcHosts.PairEngineAsync(host, step => Host.ShowToast(step, NoticeKind.Working), CancellationToken.None);
                Host.ShowToast(paired ? L10n.Format("ReadyToStreamFrom0", host.Name) : L10n.Format("SetUpStreamingOn0", host.Name),
                    paired ? NoticeKind.Info : NoticeKind.Error);
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Stream] Moonlight pairing with {host.Name}: {ex.GetType().Name} {ex.Message}");
                Host.ShowToast(L10n.Format("MoonlightDidntPairWith0", host.Name), NoticeKind.Error);
            }
        }

        private async Task PairAsync(FoundHost host)
        {
            HostPairing pairing;
            try { pairing = await StreamRoutes.PcHosts.StartPairingAsync(host, CancellationToken.None); }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Stream] pairing with {host.Info.Name}: {ex.GetType().Name} {ex.Message}");
                Host.ShowToast(L10n.Get("PairingFailed"), NoticeKind.Error);
                return;
            }
            Host.ShowToast(L10n.Format("EnterThePinShownOn0", host.Info.Name));
            _textEntry.Edit(L10n.Format("PinShownOn0", host.Info.Name), "000000", null, async pin =>
            {
                using (pairing)
                {
                    if (string.IsNullOrWhiteSpace(pin)) return;
                    try
                    {
                        bool paired = await StreamRoutes.PcHosts.FinishPairingAsync(pairing, pin, CancellationToken.None);
                        Host.ShowToast(paired ? L10n.Format("PairedWith0", host.Info.Name) : L10n.Get("WrongPin"), paired ? NoticeKind.Info : NoticeKind.Error);
                        if (paired)
                        {
                            Changed(nameof(S.Hosts));
                            _ = PairEngineAsync(host.Info.Id);
                        }
                    }
                    catch (Exception ex)
                    {
                        DebugLogger.Log($"[Stream] pairing with {host.Info.Name}: {ex.GetType().Name} {ex.Message}");
                        Host.ShowToast(L10n.Get("PairingFailed"), NoticeKind.Error);
                    }
                }
            });
        }
    }
}
