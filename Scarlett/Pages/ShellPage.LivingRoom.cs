using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using QRCoder;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;
using Windows.Security.Credentials;

namespace Scarlett.Pages
{
    public sealed partial class ShellPage
    {
        /// <summary>The living-room menu button as hints name it (Settings → In game → Menu button).</summary>
        private static string MenuButtonName => SettingsStore.Data.XboxButtonMenu ? L10n.Get("TheXboxButton") : L10n.Get("MenuButtonViewAndMenu");

        private void OpenRunningGames()
        {
            var panel = new PadPanel(PanelSide.Left, L10n.Get("RunningGames"), L10n.Get("SwitchGamesOrCloseOneThatIsStuck"), 440);
            var games = PowerService.RunningGames();
            panel.List.SetRows(games.Length == 0 ? new[] { PadRow.Section(L10n.Get("NoLibraryGamesAreRunning")) }
                : games.Select(game => new PadRow { Label = game.Name, OpensPage = true, Invoke = () => OpenRunningGame(game) }));
            PushSettingsPage(panel, L10n.Get("RunningGames"));
        }

        private void OpenRunningGame(Game game)
        {
            var panel = new PadPanel(PanelSide.Left, L10n.Get("RunningGame"), game.Name, 440);
            panel.List.SetRows(new PadRow[]
            {
                new() { Label = L10n.Get("ReturnToGame"), Invoke = () => { CloseAllPanels(); _homeFeed.ReturnToRunning(game); } },
                new() { Label = L10n.Get("AskGameToClose"), Invoke = () => { GameSession.RequestClose(game); ShowToast(L10n.Get("SentACloseRequest")); } },
                new() { Label = L10n.Get("ForceCloseGame"), Invoke = () => Confirm(PanelSide.Left,
                    L10n.Format("Close0ImmediatelyUnsavedProgressLost", game.Name), L10n.Get("ForceClose"),
                    () => { GameSession.ForceClose(game); CloseAllPanels(); }) },
            });
            PushSettingsPage(panel, game.Name);
        }

        private void RepairScarlett() => Confirm(PanelSide.Full,
            L10n.Get("DownloadTheLatestVerifiedScarlettInstall"),
            L10n.Get("DownloadRepairInstaller"), async () =>
            {
                if (_updating) return;
                _updating = true;
                UpdateCheck.Release? release = null;
                try
                {
                    ShowToast(L10n.Get("CheckingForARepairInstaller"), spinner: true, ms: 15000);
                    release = await UpdateCheck.RepairReleaseAsync();
                    if (release == null) ShowToast(L10n.Get("NoVerifiedRepairInstaller"));
                }
                catch (Exception ex) { DebugLogger.Log($"[Update] repair check failed: {ex.Message}"); ShowToast(L10n.Get("CouldnTCheckForARepairInstaller")); }
                finally { _updating = false; }
                if (release != null) InstallUpdate(release);
            });

        private void OpenStoreSetup()
        {
            const string xboxStore = "ms-windows-store://pdp/?productid=9MV0B5HZVK9Z";
            const string gamingServices = "ms-windows-store://pdp/?productid=9MWPM2CQNLHN";
            var panel = new PadPanel(PanelSide.Full, L10n.Get("StoreSetup"), L10n.Format("Press0OrCtrlShiftHToGetBackToScarlett", MenuButtonName), settingsRows: true);
            panel.List.SetRows(new PadRow[]
            {
                new() { Label = L10n.Get("Steam"), Detail = L10n.Get("SignInToTheSteamClient"),
                    Invoke = () => _ = OpenUriAsync(GameSources.SteamAppsFolders().Count > 0
                        ? "steam://open/main" : "https://store.steampowered.com/about/") },
                new() { Label = L10n.Get("EpicGames"), Detail = L10n.Get("LinkAnAccountToSeeAndInstallYourGames"), Invoke = () => OpenEpicSignIn(null) },
                new() { Label = L10n.Get("XboxAndGamePass"), Detail = L10n.Get("SignInToTheXboxAppForGameInstalls"),
                    Invoke = () => _ = OpenUriAsync(IsStorePackageInstalled("Microsoft.GamingApp") ? "xbox://" : xboxStore) },
                new() { Label = L10n.Get("GamingServices"), Detail = L10n.Get("OpenTheMicrosoftStoreEntryForInstallation"),
                    Value = () => L10n.Get(IsStorePackageInstalled("Microsoft.GamingServices") ? "Installed" : "Missing"),
                    Invoke = () => _ = OpenUriAsync(gamingServices) },
                new() { Label = L10n.Get("GOGGalaxy"), Detail = L10n.Get("InstallOrSignInToGOGGalaxy"),
                    Invoke = () => _ = OpenUriAsync("https://www.gog.com/galaxy") },
                new() { Label = L10n.Get("RefreshLibrary"), Invoke = async () => { await LibraryService.ForceRefreshAsync(); ShowToast(L10n.Get("LibraryRefreshed")); } },
            });
            PushSettingsPage(panel, L10n.Get("StoreSetup"));
        }

        private static bool IsStorePackageInstalled(string packageName)
        {
            try
            {
                return new Windows.Management.Deployment.PackageManager().FindPackagesForUser(string.Empty)
                    .Any(package => package.Id.Name == packageName);
            }
            catch { return false; }
        }

        private async void OpenPhoneCheckout(string checkout)
        {
            if (!Uri.TryCreate(checkout, UriKind.Absolute, out var original)) return;
            Uri? phone = original.Scheme switch
            {
                "https" => original,
                "steam" when original.Host == "store" => new Uri("https://store.steampowered.com/app/" + original.AbsolutePath.Trim('/')),
                "ms-windows-store" when original.Query.StartsWith("?productid=", StringComparison.OrdinalIgnoreCase)
                    => new Uri("https://apps.microsoft.com/detail/" + Uri.EscapeDataString(original.Query[11..])),
                _ => null,
            };
            if (phone == null) { await OpenUriAsync(original.AbsoluteUri); return; }
            var panel = new PadPanel(PanelSide.Right, L10n.Get("OpenOnYourPhone"), phone.Host, 440);
            var code = new Image { Width = 210, Height = 210, HorizontalAlignment = HorizontalAlignment.Center };
            panel.Extra = code;
            panel.List.SetRows(new PadRow[]
            {
                new() { Label = L10n.Get("RefreshOwnedGames"), Detail = L10n.Get("UseThisAfterCompletingCheckout"), Invoke = async () =>
                    {
                        await _libraryFeed.LoadOwnedAsync(force: true);
                        await LibraryService.ForceRefreshAsync();
                        panel.Back?.Invoke();
                        if (_pageOpen) RefreshGamePage();
                    } },
                new() { Label = L10n.Get("OpenOnThisPC"), Detail = L10n.Format("PressCtrlShiftHOr0ToReturn", MenuButtonName), Invoke = () => _ = OpenUriAsync(original.AbsoluteUri) },
            });
            PushSettingsPage(panel, L10n.Get("Checkout"));
            try { await ShowPhoneCodeAsync(code, phone); }
            catch (Exception ex) { DebugLogger.Log($"[Store] QR code: {ex.GetType().Name}"); ShowToast(L10n.Get("CouldnTCreateAPhoneLink")); }
        }

        internal static async Task ShowPhoneCodeAsync(Image image, Uri uri)
        {
            byte[] png = PngByteQRCodeHelper.GetQRCode(uri.AbsoluteUri, QRCodeGenerator.ECCLevel.M, 6);
            using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            using var writer = new Windows.Storage.Streams.DataWriter(stream);
            writer.WriteBytes(png);
            await writer.StoreAsync();
            writer.DetachStream();
            stream.Seek(0);
            var picture = new BitmapImage();
            await picture.SetSourceAsync(stream);
            image.Source = picture;
        }

        /// <summary>Settings → About → Join the Discord: the invitation as a code for a phone, or opened on this device.</summary>
        private async void OpenDiscordInvite()
        {
            var panel = new PadPanel(PanelSide.Right, L10n.Get("JoinTheDiscord"), DiscordInvite.ShortLink, 440);
            var code = new Image { Width = 210, Height = 210, HorizontalAlignment = HorizontalAlignment.Center };
            panel.Extra = code;
            panel.List.SetRows(new PadRow[]
            {
                new() { Label = L10n.Get("OpenOnThisPC"), Detail = L10n.Format("PressCtrlShiftHOr0ToReturn", MenuButtonName), Invoke = async () =>
                    {
                        if (!await DiscordInvite.OpenAsync()) ShowToast(L10n.Format("DiscordCouldntOpen", DiscordInvite.ShortLink));
                    } },
            });
            PushSettingsPage(panel, L10n.Get("JoinTheDiscord"));
            try { await ShowPhoneCodeAsync(code, new Uri(DiscordInvite.Link)); }
            catch (Exception ex) { DebugLogger.Log($"[Discord] QR code: {ex.GetType().Name}"); ShowToast(L10n.Get("CouldnTCreateAPhoneLink")); }
        }

        private void OpenDiagnosticLog()
        {
            string[] lines;
            try { lines = DebugLogger.RecentLines(); }
            catch (IOException) { ShowToast(L10n.Get("CouldnTReadTheLatestLog")); return; }
            var panel = new PadPanel(PanelSide.Full, L10n.Get("RecentLog"), L10n.Get("LatestEntriesFirst"), settingsRows: true);
            var rows = new List<PadRow>
            {
                new() { Label = L10n.Get("CopyRecentLog"), Enabled = lines.Length > 0, Invoke = () =>
                    {
                        var data = new DataPackage();
                        data.SetText(string.Join(Environment.NewLine, lines));
                        Clipboard.SetContent(data);
                        ShowToast(L10n.Get("LogCopied"));
                    } }
            };
            if (lines.Length == 0) rows.Add(PadRow.Section(L10n.Get("NoLogEntriesYet")));
            rows.AddRange(lines.Reverse().Select(line => new PadRow { Label = line, PreviewDetail = line }));
            panel.List.SetRows(rows);
            PushSettingsPage(panel, L10n.Get("RecentLog"), wide: true);
        }

        private void OpenLivingRoomQuickSettings()
        {
            var panel = new PadPanel(PanelSide.Left, L10n.Get("QuickSettings"), L10n.Get("LivingRoomPC"), 440);
            panel.List.SetRows(new PadRow[]
            {
                new() { Label = L10n.Get("AudioOutput"), Detail = L10n.Get("SwitchBetweenTheTvSpeakersAndHeadphones"), Invoke = OpenAudioOutputs },
                new() { Label = L10n.Get("LauncherDisplay"), Detail = L10n.Get("ChooseWhichDisplayScarlettOpensOn"), Invoke = OpenLauncherDisplays },
                new() { Label = L10n.Get("WiFi"), Value = NetworkStatus, Invoke = OpenWiFi },
                new() { Label = L10n.Get("Bluetooth"), Detail = L10n.Get("PairAControllerOrHeadset"), Invoke = OpenBluetooth },
                new() { Label = L10n.Get("Controllers"), Detail = L10n.Get("CheckThatWindowsSeesYourGamepads"), Invoke = OpenConnectedPads },
            });
            PushSettingsPage(panel, L10n.Get("QuickSettings"));
        }

        private static string NetworkStatus()
        {
            try
            {
                var profile = NetworkInformation.GetInternetConnectionProfile();
                return profile?.WlanConnectionProfileDetails?.GetConnectedSsid()
                    ?? (profile == null ? L10n.Get("Offline") : L10n.Get("Connected"));
            }
            catch { return L10n.Get("Unavailable"); }
        }

        /// <summary>The display Scarlett opens on, named as the Launcher display page names it.</summary>
        private static string LauncherDisplayName()
        {
            ulong chosen = SettingsStore.Data.LivingRoomDisplay;
            if (chosen != 0)
                foreach (var (display, index) in DisplayArea.FindAll().Select((area, index) => (area, index)))
                    if (display.DisplayId.Value == chosen) return L10n.Format("Display0", index + 1);
            return L10n.Get("WindowsMainDisplay");
        }

        private void OpenLauncherDisplays()
        {
            var panel = new PadPanel(PanelSide.Left, L10n.Get("QuickSettings"), L10n.Get("LauncherDisplay"), 440);
            var rows = new List<PadRow>
            {
                new() { Label = L10n.Get("WindowsMainDisplay"), Value = () => SettingsStore.Data.LivingRoomDisplay == 0 ? L10n.Get("Selected") : "",
                    Invoke = () => SelectDisplay(0) },
            };
            foreach (var (display, index) in DisplayArea.FindAll().Select((area, index) => (area, index)))
            {
                ulong id = display.DisplayId.Value;
                var size = display.OuterBounds;
                rows.Add(new PadRow
                {
                    Label = L10n.Format("Display0", index + 1),
                    Detail = $"{size.Width} × {size.Height}" + (display.IsPrimary ? L10n.Get("MainDisplay") : ""),
                    Value = () => SettingsStore.Data.LivingRoomDisplay == id ? L10n.Get("Selected") : "",
                    Invoke = () => SelectDisplay(id),
                });
            }
            panel.List.SetRows(rows);
            PushSettingsPage(panel, L10n.Get("LauncherDisplay"));

            void SelectDisplay(ulong id)
            {
                SettingsStore.Data.LivingRoomDisplay = id;
                SettingsStore.Save();
                panel.List.RefreshValues();
            }
        }

        private async void OpenAudioOutputs()
        {
            var panel = ManagedPanel(L10n.Get("AudioOutput"));
            var rows = new List<PadRow>();
            try
            {
                var outputs = await Task.Run(AudioOutput.List);
                rows.AddRange(outputs.Select(output => new PadRow
                {
                    Label = output.Name,
                    Value = () => CurrentOutput() == output.Id ? L10n.Get("CurrentOutput") : "",
                    Invoke = () =>
                    {
                        try { AudioOutput.Select(output.Id); panel.List.RefreshValues(); }
                        catch (Exception ex) { DebugLogger.Log($"[Audio] {ex.Message}"); ShowToast(L10n.Get("CouldnTSwitchAudioTrySoundSettings")); }
                    },
                }));
            }
            catch (Exception ex) { DebugLogger.Log($"[Audio] {ex.Message}"); }
            rows.Add(WindowsSettingsRow(L10n.Get("WindowsSoundSettings"), "ms-settings:sound"));
            panel.List.SetRows(rows);

            static string? CurrentOutput()
            {
                try { return AudioOutput.Current; }
                catch { return null; }
            }
        }

        private async void OpenWiFi()
        {
            var panel = ManagedPanel(L10n.Get("WiFi"));
            var rows = new List<PadRow>();
            try
            {
                var adapters = await DeviceInformation.FindAllAsync(WiFiAdapter.GetDeviceSelector());
                if (adapters.Count == 0) rows.Add(PadRow.Section(L10n.Get("WindowsHasNoWiFiAdapter")));
                else if (await WiFiAdapter.RequestAccessAsync() != WiFiAccessStatus.Allowed)
                    rows.Add(WindowsSettingsRow(L10n.Get("AllowWiFiScanningInLocationSettings"), "ms-settings:privacy-location"));
                else
                {
                    var adapter = await WiFiAdapter.FromIdAsync(adapters[0].Id);
                    await adapter.ScanAsync();
                    foreach (var network in adapter.NetworkReport.AvailableNetworks
                        .Where(network => !string.IsNullOrWhiteSpace(network.Ssid))
                        .OrderByDescending(network => network.SignalBars)
                        .DistinctBy(network => (network.Ssid, network.SecuritySettings.NetworkAuthenticationType)))
                    {
                        rows.Add(new PadRow
                        {
                            Label = network.Ssid, Detail = L10n.Format("Signal0Of5", network.SignalBars),
                            Value = () => NetworkStatus() == network.Ssid ? L10n.Get("Connected") : "",
                            Invoke = () => ConnectWiFi(panel, adapter, network),
                        });
                    }
                    if (rows.Count == 0) rows.Add(PadRow.Section(L10n.Get("NoNetworksFound")));
                }
            }
            catch (Exception ex) { DebugLogger.Log($"[WiFi] {ex.GetType().Name}"); rows.Add(PadRow.Section(L10n.Get("CouldnTScanForNetworks"))); }
            rows.Add(new PadRow { Label = L10n.Get("ScanAgain"), Invoke = () => { panel.Back?.Invoke(); OpenWiFi(); } });
            rows.Add(WindowsSettingsRow(L10n.Get("WindowsNetworkSettings"), "ms-settings:network-wifi"));
            panel.List.SetRows(rows);
        }

        private void ConnectWiFi(PadPanel list, WiFiAdapter adapter, WiFiAvailableNetwork network)
        {
            if (NetworkStatus() == network.Ssid) return;
            if (network.SecuritySettings.NetworkAuthenticationType == NetworkAuthenticationType.Open80211)
            {
                _ = Connect(null);
                return;
            }

            var password = new PasswordBox { PlaceholderText = L10n.Get("NetworkPassword"), Margin = new Thickness(12, 4, 12, 12) };
            var panel = new PadPanel(PanelSide.Full, network.Ssid, L10n.Get("WiFiPassword"), settingsRows: true) { Extra = password };
            void Submit()
            {
                if (password.Password.Length == 0) return;
                var credential = new PasswordCredential { Password = password.Password };
                password.Password = "";
                panel.Back?.Invoke();
                _ = Connect(credential);
            }
            password.KeyDown += (_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; Submit(); }
            };
            panel.Closed += OnScreenKeyboard.Hide;
            panel.List.SetRows(new PadRow[]
            {
                new() { Label = L10n.Get("EnterPassword"), Invoke = () => { password.Focus(FocusState.Programmatic); OnScreenKeyboard.Show(); } },
                new() { Label = L10n.Get("Connect"), Invoke = Submit },
            });
            PushSettingsPage(panel, L10n.Get("WiFiPassword"));

            async Task Connect(PasswordCredential? credential)
            {
                try
                {
                    ShowToast(L10n.Format("ConnectingTo0", network.Ssid), spinner: true);
                    var result = credential == null
                        ? await adapter.ConnectAsync(network, WiFiReconnectionKind.Automatic)
                        : await adapter.ConnectAsync(network, WiFiReconnectionKind.Automatic, credential);
                    ShowToast(result.ConnectionStatus == WiFiConnectionStatus.Success
                        ? L10n.Format("ConnectedTo0", network.Ssid) : L10n.Get("CouldnTConnectCheckPasswordOrWindowsSettings"));
                    list.List.RefreshValues();
                }
                catch (Exception ex) { DebugLogger.Log($"[WiFi] {ex.GetType().Name}"); ShowToast(L10n.Get("WiFiConnectionFailed")); }
            }
        }

        private async void OpenBluetooth()
        {
            var panel = ManagedPanel(L10n.Get("Bluetooth"), L10n.Get("PutYourControllerOrHeadsetInPairingMode"));
            var rows = new List<PadRow>
            {
                new() { Label = L10n.Get("ScanAgain"), Invoke = () => { panel.Back?.Invoke(); OpenBluetooth(); } },
                WindowsSettingsRow(L10n.Get("WindowsBluetoothSettings"), "ms-settings:bluetooth"),
            };
            try
            {
                var selectors = new[] { BluetoothDevice.GetDeviceSelectorFromPairingState(false),
                    BluetoothLEDevice.GetDeviceSelectorFromPairingState(false) };
                var nearby = await Task.WhenAll(selectors.Select(async selector =>
                    await DeviceInformation.FindAllAsync(selector, null, DeviceInformationKind.AssociationEndpoint)));
                rows.InsertRange(0, nearby.SelectMany(devices => devices)
                    .Where(device => device.Pairing.CanPair && !string.IsNullOrWhiteSpace(device.Name))
                    .DistinctBy(device => device.Id).OrderBy(device => device.Name).Select(device => new PadRow
                    {
                        Label = device.Name, Value = () => device.Pairing.IsPaired ? L10n.Get("Paired") : "",
                        Invoke = async () =>
                        {
                            if (device.Pairing.IsPaired) return;
                            try
                            {
                                var result = await device.Pairing.PairAsync();
                                ShowToast(result.Status is DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired
                                    ? L10n.Format("0IsPaired", device.Name) : L10n.Format("PairingEnded0TryScanningAgain", result.Status));
                                panel.List.RefreshValues();
                            }
                            catch (Exception ex) { DebugLogger.Log($"[Bluetooth] {ex.GetType().Name}"); ShowToast(L10n.Get("BluetoothPairingFailed")); }
                        },
                    }));
                if (rows.Count == 2) rows.Insert(0, PadRow.Section(L10n.Get("NoDevicesInPairingMode")));
            }
            catch (Exception ex) { DebugLogger.Log($"[Bluetooth] {ex.GetType().Name}"); rows.Insert(0, PadRow.Section(L10n.Get("BluetoothScanningUnavailable"))); }
            panel.List.SetRows(rows);
        }

        private void OpenConnectedPads()
        {
            var panel = new PadPanel(PanelSide.Left, L10n.Get("Controllers"),
                L10n.Get("TurnYourControllerOnToReconnectUseBluetooth"), 440);
            void Refresh()
            {
                var pads = Windows.Gaming.Input.RawGameController.RawGameControllers
                    .Where(pad => Windows.Gaming.Input.Gamepad.FromGameController(pad) != null)
                    .Select(pad => new PadRow { Label = pad.DisplayName, Value = () => L10n.Get("Connected"), Enabled = false }).ToList();
                if (pads.Count == 0) pads.Add(PadRow.Section(L10n.Get("NoCompatibleControllerConnected")));
                pads.Add(new PadRow { Label = L10n.Get("Refresh"), Invoke = Refresh });
                pads.Add(new PadRow { Label = L10n.Get("PairViaBluetooth"), Invoke = OpenBluetooth });
                panel.List.SetRows(pads, Math.Max(0, panel.List.Index));
            }
            Refresh();
            PushSettingsPage(panel, L10n.Get("Controllers"));
        }

        private PadPanel ManagedPanel(string title, string? detail = null)
        {
            var panel = new PadPanel(PanelSide.Left, title, detail ?? "", 460);
            panel.List.SetRows(new[] { PadRow.Section(L10n.Get("Checking")) });
            PushSettingsPage(panel, title);
            return panel;
        }

        private PadRow WindowsSettingsRow(string label, string uri) => new()
        {
            Label = label, Detail = L10n.Format("Press0OrCtrlShiftHToReturn", MenuButtonName),
            Invoke = () => _ = OpenUriAsync(uri),
        };
    }
}
