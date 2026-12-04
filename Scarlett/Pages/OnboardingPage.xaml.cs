using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scarlett.Controls;
using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Library;
using Scarlett.Services.Power;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.ApplicationModel;
using Windows.ApplicationModel.DataTransfer;

namespace Scarlett.Pages
{
    /// <summary>First-run choices. The manually selected profile never overrides physical hardware detection.</summary>
    public sealed partial class OnboardingPage : UserControl
    {
        private enum Step { Device, DeviceControl, LivingRoom, QuickResume, Home, Theme, Pages, Updates, SteamGridDb, Accounts }
        private static readonly Uri SteamGridDbPreferences = new("https://www.steamgriddb.com/profile/preferences/api");
        private static readonly SolidColorBrush Muted = Paint(0xFF, 0xC0, 0xC9, 0xC3);
        private static readonly SolidColorBrush White = Paint(0xFF, 0xF5, 0xF7, 0xF5);
        private static readonly SolidColorBrush SurfaceBrush = Paint(0x24, 0xDE, 0xF5, 0xE7);
        private static readonly SolidColorBrush Outline = Paint(0x47, 0xDE, 0xF5, 0xE7);
        private readonly Dictionary<Button, Action> _actions = new();
        private readonly List<(Button Button, Action ShowPreview)> _layoutChoices = new();

        private ControllerInput? _input;
        private Step[] _steps = Array.Empty<Step>();
        private int _stage;
        private DeviceProfile? _detected;
        private DeviceProfile _device = DeviceProfile.OtherHandheld;
        private bool _devicePicker;
        private bool _autoSuspend;
        private bool _showGamePass;
        private bool _showStore;
        private bool _showFriends;
        private bool _showPlayStats = true;
        private string _homeLayout = "row";
        private string _homeTheme = "square";
        private string _updates = "notify"; // "auto", "notify" or "off"
        private bool _busy;
        private string? _error;
        private Control? _initialFocus;
        private int _layoutFocus;
        private bool? _requestedDeviceControl;

        public event Action? Completed;

        public OnboardingPage()
        {
            InitializeComponent();
            PowerService.ControlChanged += OnDeviceControlChanged;
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Windows.System.VirtualKey.Escape
                    && XamlRoot is { } root
                    && FocusManager.GetFocusedElement(root) is TextBox or PasswordBox or WebView2) return;
                if (PadKeyboard.ButtonFor(e.Key) is not { } button) return;
                e.Handled = true;
                if (!e.KeyStatus.WasKeyDown || button is PadButton.Left or PadButton.Right or PadButton.Up or PadButton.Down)
                    OnPad(button);
            };
            Surface.SizeChanged += (_, e) => Surface.Padding = e.NewSize.Width < 840
                ? new Thickness(24, 20, 24, 20) : new Thickness(56, 28, 56, 28);
        }

        public void Show()
        {
            if (Visibility == Visibility.Visible) return;
            var settings = SettingsStore.Data;
            _detected = DeviceProfile.Detected;
            _device = DeviceProfile.Get(settings.DeviceProfile);
            _devicePicker = _detected == null || _device != _detected;
            _autoSuspend = settings.AutoSuspendOnSwitch;
            _homeLayout = settings.HomeQuickResume is "strip" or "dock" ? settings.HomeQuickResume : "row";
            _homeTheme = HomeTheme.FromId(settings.HomeTileStyle).Id;
            _updates = settings.AutoUpdate ? "auto" : settings.UpdateNotify ? "notify" : "off";
            _showGamePass = !settings.HideGamePass;
            _showStore = !settings.HideStore;
            _showFriends = !settings.HideFriends;
            _showPlayStats = !settings.HidePlayStats;
            SetSteps();
            _stage = 0;
            _accountPage = AccountPage.List;
            DevicePhotos.Prefetch(_detected?.Ally?.BoardPrefix); // every view of this device, for Controller settings later
            Visibility = Visibility.Visible;
            Render();
            if (_input == null)
            {
                _input = new ControllerInput(DispatcherQueue);
                _input.Pressed += OnPad;
            }
            _input.Start();
            DebugLogger.Log("[Onboarding] started");
        }

        public void Hide()
        {
            _requestedDeviceControl = null;
            _input?.Stop();
            Visibility = Visibility.Collapsed;
        }

        private void Render()
        {
            _actions.Clear();
            _layoutChoices.Clear();
            _layoutFocus = 0;
            _initialFocus = null;
            Actions.Children.Clear();
            Hint.Text = _error ?? "";
            ProgressBars.Children.Clear();
            ProgressText.Text = L10n.Format("SETUP0OF1", _stage + 1, _steps.Length);
            for (int i = 0; i < _steps.Length; i++)
                ProgressBars.Children.Add(new Border
                {
                    Width = 24, Height = 3, CornerRadius = new CornerRadius(2), Background = i <= _stage ? White : Outline,
                });

            var page = _steps[_stage] switch
            {
                Step.Device => RenderDevice(),
                Step.DeviceControl => RenderDeviceControl(),
                Step.LivingRoom => RenderLivingRoom(),
                Step.QuickResume => RenderQuickResume(),
                Step.Home => RenderHome(),
                Step.Theme => RenderTheme(),
                Step.Pages => RenderPages(),
                Step.Updates => RenderUpdates(),
                Step.SteamGridDb => RenderSteamGridDb(),
                _ => RenderAccounts(),
            };
            PageContent.Content = page;
            PageScroll.ChangeView(null, 0, null);

            // Focus after the new page enters the visual tree.
            var first = _initialFocus ??= _actions.Keys.FirstOrDefault(button => button.Visibility == Visibility.Visible);
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (ReferenceEquals(PageContent.Content, page)) first?.Focus(FocusState.Keyboard);
            });
        }

        private UIElement RenderDevice()
        {
            if (_devicePicker || _detected == null)
            {
                var layout = Heading(_detected == null ? "Which device is this?" : "Which one do you have?",
                    _detected == null ? "Choose how you play. Scarlett works with a handheld or with a controller on a TV."
                        : $"Windows detected {_detected.DisplayName}. Choose the profile you want to use.");
                // The two choices that aren't a model sit side by side on top, then every handheld Scarlett knows by name.
                var general = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 14, 0, 0) };
                general.ColumnDefinitions.Add(new ColumnDefinition());
                general.ColumnDefinitions.Add(new ColumnDefinition());
                var grid = new Grid { RowSpacing = 10, ColumnSpacing = 10, Margin = new Thickness(0, 3, 0, 0) };
                const int columns = 3;
                for (int i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
                static bool IsModel(DeviceProfile device) => device.Id != DeviceProfile.DesktopId && device != DeviceProfile.OtherHandheld;
                var choices = DeviceProfile.All.Where(device => !IsModel(device)).OrderByDescending(device => device.Id == DeviceProfile.DesktopId)
                    .Concat(DeviceProfile.All.Where(IsModel));
                for (int i = 0; i < DeviceProfile.All.Count(IsModel); i += columns) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                foreach (var (device, index) in choices.Select((device, index) => (device, index)))
                {
                    var item = new Grid { ColumnSpacing = 9 };
                    item.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
                    item.ColumnDefinitions.Add(new ColumnDefinition());
                    var icon = new FontIcon { Glyph = device.Id == DeviceProfile.DesktopId ? "\uE7F4" : "\uE7FC", Height = 34, FontSize = 23 };
                    var picture = DeviceImage(device, 40, icon) ?? icon;
                    item.Children.Add(ShellPreview.Device(picture, padding: 4));
                    var labels = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
                    labels.Children.Add(Text(device.Name, 15, strong: true));
                    labels.Children.Add(Text(device.IsExperimental ? L10n.Get("ExperimentalDeviceSupport") : device.Detail, 12, Muted));
                    Grid.SetColumn(labels, 1);
                    item.Children.Add(labels);
                    var button = MakeButton(item, () => { _device = device; Next(); });
                    button.MinHeight = 75;
                    button.Padding = new Thickness(10, 6, 10, 6);
                    button.HorizontalAlignment = HorizontalAlignment.Stretch;
                    button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    button.VerticalAlignment = VerticalAlignment.Stretch;
                    if (device == _device) button.BorderBrush = White;
                    bool onTop = !IsModel(device);
                    int place = onTop ? index : index - general.ColumnDefinitions.Count;
                    (onTop ? general : grid).Children.Add(button);
                    Grid.SetColumn(button, onTop ? place : place % columns);
                    Grid.SetRow(button, onTop ? 0 : place / columns);
                }
                layout.Children.Add(general);
                layout.Children.Add(grid);
                if (_detected != null) AddBack();
                return layout;
            }

            var details = Heading(_detected.Name,
                _detected.IsExperimental ? L10n.Get("ExperimentalDeviceSupport") : _detected.Detail,
                "We recognized your handheld");
            details.Children.Add(Text(LegionModel.Current != null ? L10n.Get("ExperimentalLegionDescription")
                : _detected.IsExperimental ? L10n.Get("ExperimentalDeviceDescription")
                : L10n.Get("ScarlettUsesModelShowRightControls"), 17, Muted));
            var buttons = new StackPanel { Spacing = 9, Margin = new Thickness(0, 14, 0, 0) };
            buttons.Children.Add(MakeButton("That’s my device", Next, primary: true));
            buttons.Children.Add(MakeButton("Pick another device", () => { _devicePicker = true; Render(); }));
            details.Children.Add(buttons);
            var bigIcon = new FontIcon { Glyph = "\uE7FC", FontSize = 120, Height = 220, Foreground = Muted };
            var detectedPicture = DeviceImage(_detected, 300, bigIcon) ?? bigIcon;
            return Split(details, ShellPreview.Device(detectedPicture));
        }

        private UIElement RenderLivingRoom()
        {
            var page = Heading("Play from the couch", "Use an Xbox-compatible controller or a keyboard to get around.");
            page.Children.Add(Benefit("Move and select", "D-pad or left stick · Arrow keys\nA to select · Enter or Space\nB to go back · Esc"));
            page.Children.Add(Benefit("Pages and options", "LB / RB · Q / E\nLT / RT · Page Up / Page Down\nX / Y · X / Y\nMenu · M    View · V"));
            page.Children.Add(Benefit("Get back to Scarlett",
                "Press View + Menu together, or Ctrl + Shift + M. In a recognized game this opens the in-game menu. Ctrl + Shift + H goes straight to Home. Settings → In game → Menu button switches to the Xbox button."));
            AddAction("Continue", Next, primary: true);
            AddAction("Start Scarlett at sign-in", EnableLivingRoomStartup);
            AddBack();
            return Split(page, ControllerMapPreview.Create(null));
        }

        private async void EnableLivingRoomStartup()
        {
            _busy = true;
            try
            {
                var task = await StartupTask.GetAsync("ScarlettStartup");
                var result = task.State;
                if (result == StartupTaskState.Disabled) result = await task.RequestEnableAsync();
                Hint.Text = result is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy
                    ? "Scarlett will start when you sign in to Windows." : L10n.Get("EnableScarlettInStartupApps");
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Startup] {ex.Message}");
                Hint.Text = L10n.Get("EnableScarlettInStartupApps");
            }
            finally { _busy = false; }
        }

        private UIElement RenderDeviceControl()
        {
            var details = Heading(L10n.Get("DeviceControl"),
                $"Choose what manages power on your {_detected?.Name}.");
            details.Children.Add(Benefit("In-game menu", LegionModel.Current != null
                ? "Press Legion R to resume, suspend, or adjust settings."
                : "Press Command Center to resume, suspend, or adjust settings."));
            details.Children.Add(Benefit("Per-game TDP", "Set separate watt limits for battery and plugged-in play."));
            details.Children.Add(Benefit("Save power when you suspend", "Lower the power limit when games are suspended and none are active."));
            if (_detected?.IsExperimental == true)
                details.Children.Add(Text(PowerService.Oem(L10n.Get("ExperimentalPowerControlNote")), 14, Muted));
            if (string.IsNullOrEmpty(Hint.Text))
                Hint.Text = L10n.Get("WindowsMayAskAdministratorApprovalChange");

            bool active = PowerService.ScarlettControl;
            AddAction(active ? "Keep Scarlett control" : "Enable Scarlett control", () => SetDeviceControl(true), active);
            AddAction(PowerService.Oem(active ? "Use Armoury Crate" : "Keep Armoury Crate"), () => SetDeviceControl(false), !active);
            AddBack();
            return Split(details, ShellPreview.GameMenu(ShellPage.MenuTabs));
        }

        private async void SetDeviceControl(bool scarlett)
        {
            if (_busy) return;
            _requestedDeviceControl = scarlett;
            _busy = true;
            foreach (var button in _actions.Keys) button.IsEnabled = false;
            Hint.Text = L10n.Get("WaitingForWindowsApproval");
            try
            {
                if (await PowerService.SetScarlettControlAsync(scarlett))
                {
                    Next();
                    return;
                }
                _error = "Device control stayed as it was. Choose again to retry or keep the current setting.";
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Onboarding] device control failed: {ex.Message}");
                _error = "Couldn’t change device control. Choose again to retry or keep the current setting.";
            }
            finally
            {
                _busy = false;
                foreach (var button in _actions.Keys) button.IsEnabled = true;
            }
            Render();
        }

        private void OnDeviceControlChanged(bool scarlett)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (Visibility == Visibility.Visible && !_busy && _steps[_stage] == Step.DeviceControl
                    && _requestedDeviceControl == scarlett) Next();
            });
        }

        private UIElement RenderQuickResume()
        {
            var page = Heading(L10n.Get("HowShouldQuickResumeWork"),
                L10n.Get("ScarlettCanSuspendCurrentGameWhen"));
            var choices = Split(
                Choice(L10n.Get("AutomaticallySuspend"), L10n.Get("KeepPlaceFreeMemoryGamePlay"), _autoSuspend,
                    () => { _autoSuspend = true; Next(); }, ShellPreview.QuickResumeRow(suspended: true), badge: "Recommended"),
                Choice(L10n.Get("LeaveGamesRunning"), L10n.Get("SwitchGamesWithoutAutomaticallySuspendingThem"), !_autoSuspend,
                    () => { _autoSuspend = false; Next(); }, ShellPreview.QuickResumeRow(suspended: false)));
            choices.Margin = new Thickness(0, 8, 0, 0);
            page.Children.Add(choices);
            Hint.Text = L10n.Get("AConfirmBBack");
            return page;
        }

        private UIElement RenderUpdates()
        {
            var page = Heading(L10n.Get("HowShouldScarlettUpdate"),
                L10n.Get("NewVersionsBringFixesFeaturesCan"));
            var choices = new StackPanel { Spacing = 10, Margin = new Thickness(0, 8, 0, 0), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var (id, title, description) in new[]
            {
                ("auto", "Install updates automatically", "Scarlett updates itself when you're on Home and no game is running. Windows may ask you to approve it."),
                ("notify", "Tell me when there's an update", "You get a message and a dot on the Settings icon, then install it from Settings → Updates."),
                ("off", "Don't tell me", "No messages and no automatic installs. You can still check for updates in Settings → Updates."),
            })
            {
                var choice = Choice(title, description, _updates == id, () => { _updates = id; Next(); });
                choices.Children.Add(choice);
                if (_updates == id) _initialFocus = choice;
            }
            page.Children.Add(choices);
            Hint.Text = L10n.Get("AConfirmBBack");
            return page;
        }

        private UIElement RenderHome()
        {
            var page = Heading(L10n.Get("WhereShouldQuickResumeGo"), L10n.Get("MoveBetweenOptionsPreviewWhereSuspended"));
            var preview = new ContentControl
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            var layouts = new[]
            {
                (Id: "row", Title: L10n.Get("Row"), Description: L10n.Get("SuspendedAndRecentGamesTogether")),
                (Id: "strip", Title: L10n.Get("Strip"), Description: L10n.Get("QuickResumeAboveYourRecentGames")),
                (Id: "dock", Title: L10n.Get("Panel"), Description: L10n.Get("SuspendedGamesBesideTheSpotlight")),
            };
            int previewed = -1;
            void ShowPreview(string layout, int index)
            {
                _layoutFocus = index;
                if (previewed == index) return;
                previewed = index;
                for (int i = 0; i < _layoutChoices.Count; i++)
                    _layoutChoices[i].Button.BorderBrush = i == index ? White : Outline;
                preview.Content = ShellPreview.Home(layout, HomeTheme.FromId(_homeTheme), gamePass: _showGamePass, store: _showStore, friends: _showFriends);
            }

            foreach (var layout in layouts)
            {
                int index = _layoutChoices.Count;
                var button = Choice(layout.Title, layout.Description, false, () => { _homeLayout = layout.Id; Next(); });
                void Browse()
                {
                    if (index < _layoutChoices.Count && ReferenceEquals(_layoutChoices[index].Button, button))
                        ShowPreview(layout.Id, index);
                }
                button.GotFocus += (_, _) => Browse();
                button.PointerMoved += (_, _) => Browse();
                _layoutChoices.Add((button, Browse));
                page.Children.Add(button);
            }
            _initialFocus = _layoutChoices[0].Button;
            _layoutChoices[0].ShowPreview();
            Hint.Text = L10n.Get("AConfirmBBack");
            return Split(page, preview);
        }

        private UIElement RenderTheme()
        {
            var page = Heading(L10n.Get("PickATheme"), L10n.Get("HowGamesOnHomeLookCan"));
            var preview = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center };
            var themes = HomeTheme.All;
            int previewed = -1;
            void ShowPreview(HomeTheme theme, int index)
            {
                _layoutFocus = index;
                if (previewed == index) return;
                previewed = index;
                for (int i = 0; i < _layoutChoices.Count; i++)
                    _layoutChoices[i].Button.BorderBrush = i == index ? White : Outline;
                preview.Content = ShellPreview.Home(_homeLayout, theme, gamePass: _showGamePass, store: _showStore, friends: _showFriends);
            }
            foreach (var theme in themes)
            {
                int index = _layoutChoices.Count;
                var button = Choice(theme.Title, theme.Description, false, () => { _homeTheme = theme.Id; Next(); });
                void Browse()
                {
                    if (index < _layoutChoices.Count && ReferenceEquals(_layoutChoices[index].Button, button))
                        ShowPreview(theme, index);
                }
                button.GotFocus += (_, _) => Browse();
                button.PointerMoved += (_, _) => Browse();
                _layoutChoices.Add((button, Browse));
                page.Children.Add(button);
            }
            int start = Math.Max(0, Array.FindIndex(themes, theme => theme.Id == _homeTheme));
            _initialFocus = _layoutChoices[start].Button;
            _layoutChoices[start].ShowPreview();
            Hint.Text = L10n.Get("AConfirmBBack");
            return Split(page, preview);
        }

        private UIElement RenderPages()
        {
            var page = Heading(L10n.Get("ChooseWhatScarlettShows"), L10n.Get("TurnOptionalPagesHomeDetailsOn"));
            var tabs = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
            void RefreshTabs() => tabs.Content = ShellPreview.Navigation(_showGamePass, _showStore, _showFriends);
            RefreshTabs();

            var rows = new StackPanel { Spacing = 7 };
            rows.Children.Add(DetailRow(L10n.Get("HomeAndLibrary"), L10n.Get("YourRecentGamesAndFullLibrary"), "\uE80F", Text(L10n.Get("AlwaysShown"), 14, Muted)));
            var gamePass = Switch(L10n.Get("GamePass"), _showGamePass, value => { _showGamePass = value; RefreshTabs(); });
            rows.Children.Add(DetailRow(L10n.Get("GamePass"), L10n.Get("BrowseAndInstallGamePassGames"), "\uE7FC", gamePass));
            rows.Children.Add(DetailRow(L10n.Get("Store"), L10n.Get("BrowseDealsAndNewReleases"), "\uE719",
                Switch(L10n.Get("Store"), _showStore, value => { _showStore = value; RefreshTabs(); })));
            rows.Children.Add(DetailRow(L10n.Get("Friends"), L10n.Get("SeeWhatSteamEpicXboxFriends"), "\uE716",
                Switch(L10n.Get("Friends"), _showFriends, value => { _showFriends = value; RefreshTabs(); })));
            rows.Children.Add(DetailRow(L10n.Get("TimePlayedAndAchievements"), L10n.Get("UnderEachGameOnHomeOn"), "\uE734",
                Switch(L10n.Get("TimePlayedAndAchievements"), _showPlayStats, value => _showPlayStats = value)));
            _initialFocus = gamePass;

            var preview = new StackPanel { Spacing = 9, VerticalAlignment = VerticalAlignment.Center };
            preview.Children.Add(Text(L10n.Get("VisibleTabs"), 16, Muted, strong: true));
            preview.Children.Add(tabs);
            page.Children.Add(Split(rows, preview));
            AddAction("Continue", Next, primary: true);
            AddBack();
            Hint.Text = L10n.Get("ATogglePageSettingsHome");
            return page;
        }

        private static ToggleSwitch Switch(string name, bool enabled, Action<bool> update)
        {
            var toggle = new ToggleSwitch { IsOn = enabled, OnContent = "On", OffContent = "Off", MinWidth = 94 };
            AutomationProperties.SetName(toggle, name + " page");
            toggle.Toggled += (_, _) => update(toggle.IsOn);
            return toggle;
        }

        private static Border DetailRow(string title, string detail, string glyph, FrameworkElement right)
        {
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 19, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center });
            var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Text(title, 16, strong: true));
            text.Children.Add(Text(detail, 13, Muted));
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            right.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(right, 2);
            row.Children.Add(right);
            return new Border { Background = SurfaceBrush, Child = row, Padding = new Thickness(15, 7, 12, 7), CornerRadius = new CornerRadius(10) };
        }

        private UIElement RenderSteamGridDb()
        {
            var page = Heading(L10n.Get("CommunityArtwork"), L10n.Get("SteamGridDBAddsCommunityMadeCoversBanners"));
            Hint.Text = L10n.Get("YouCanChangeThisLaterInSettingsAccounts");

            if (ArtworkService.ApiKey != null)
            {
                page.Children.Add(Text(L10n.Get("YourSteamGridDBKeyIsAlreadySet"), 17, Muted));
                AddAction("Continue", Next, primary: true);
                AddBack();
                return Split(page, ShellPreview.Artwork());
            }

            page.Children.Add(Text(L10n.Get("SignSteamGridDBCreateAPIKeyPreferences"), 17, Muted));
            var keyBox = new PasswordBox
            {
                Header = "SteamGridDB API key",
                PlaceholderText = L10n.Get("PasteYourAPIKey"),
                PasswordRevealMode = PasswordRevealMode.Hidden,
                MaxWidth = 540,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            keyBox.Unloaded += (_, _) => keyBox.Password = "";
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            buttons.Children.Add(MakeButton("Open SteamGridDB", async () =>
            {
                try
                {
                    if (await Windows.System.Launcher.LaunchUriAsync(SteamGridDbPreferences)) return;
                }
                catch { }
                if (keyBox.IsLoaded) Hint.Text = L10n.Get("CouldnOpenSteamGridDBVisitSteamgriddbCom");
            }));
            buttons.Children.Add(MakeButton("Paste key", async () =>
            {
                try
                {
                    var clipboard = Clipboard.GetContent();
                    if (clipboard.Contains(StandardDataFormats.Text))
                    {
                        string value = (await clipboard.GetTextAsync()).Trim();
                        if (!keyBox.IsLoaded) return;
                        if (value.Length > 0) { keyBox.Password = value; return; }
                    }
                }
                catch { }
                if (keyBox.IsLoaded) Hint.Text = L10n.Get("CopyAPIKeyFromSteamGridDBThen");
            }));
            page.Children.Add(buttons);
            page.Children.Add(keyBox);

            AddAction("Save key and continue", () =>
            {
                string key = keyBox.Password.Trim();
                if (key.Length == 0 || key.Any(char.IsWhiteSpace))
                {
                    Hint.Text = L10n.Get("PasteAPIKeyFromSteamGridDBSelect");
                    return;
                }
                if (!SecretStore.Set("SteamGridDB", key))
                {
                    Hint.Text = L10n.Get("WindowsCouldnSaveKeyTryAgain");
                    return;
                }
                ArtworkService.ClearMisses();
                Next();
            }, primary: true);
            AddAction("Skip for now", Next);
            AddBack();
            page.Children.Add(Text(L10n.Get("ScarlettCanFetchArtworkFromStores"), 15, Muted));
            return Split(page, ShellPreview.Artwork());
        }

        private void Finish()
        {
            var settings = SettingsStore.Data;
            settings.DeviceProfile = _device.Id;
            settings.AutoSuspendOnSwitch = _autoSuspend;
            settings.HomeQuickResume = _homeLayout;
            settings.HomeTileStyle = _homeTheme;
            settings.HideGamePass = !_showGamePass;
            settings.HideStore = !_showStore;
            settings.HideFriends = !_showFriends;
            settings.HidePlayStats = !_showPlayStats;
            settings.AutoUpdate = _updates == "auto";
            settings.UpdateNotify = _updates != "off";
            settings.XboxArtworkUpdateSeen = true;
            settings.OnboardingCompleted = true;
            SettingsStore.Save();
            DebugLogger.Log($"[Onboarding] completed for {_device.Id}");
            Completed?.Invoke();
        }

        private void Next()
        {
            _error = null;
            _requestedDeviceControl = null;
            if (_stage == 0) SetSteps();
            _stage++;
            Render();
        }

        private void SetSteps()
        {
            var steps = new List<Step> { Step.Device };
            if (_device.Id == DeviceProfile.DesktopId) steps.Add(Step.LivingRoom);
            else if (PowerService.HardwareSupported) steps.Add(Step.DeviceControl);
            steps.AddRange(new[] { Step.QuickResume, Step.Home, Step.Theme, Step.Pages, Step.Updates, Step.SteamGridDb, Step.Accounts });
            _steps = steps.ToArray();
        }

        private void Back()
        {
            if (_busy) return;
            _error = null;
            _requestedDeviceControl = null;
            if (IsShowingAccount(AccountPage.EpicWeb) || IsShowingAccount(AccountPage.EpicCode))
            {
                ShowAccount(AccountPage.Epic);
                return;
            }
            if (IsShowingAccount(AccountPage.Steam) || IsShowingAccount(AccountPage.Epic))
            {
                ShowAccount(AccountPage.List);
                return;
            }
            if (_stage > 0) _stage--;
            else if (_devicePicker && _detected != null) { _device = _detected; _devicePicker = false; }
            Render();
        }

        private void AddBack() => AddAction("Back", Back);

        private void AddAction(string label, Action action, bool primary = false)
            => Actions.Children.Add(MakeButton(label, action, primary));

        private Button Choice(string label, string description, bool selected, Action action, FrameworkElement? preview = null, string? badge = null)
        {
            var column = new StackPanel { Spacing = 4 };
            if (badge == null) column.Children.Add(Text(label, 17, strong: true));
            else
            {
                var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                title.Children.Add(Text(label, 17, strong: true));
                title.Children.Add(new Border
                {
                    Background = White, CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2, 8, 3), VerticalAlignment = VerticalAlignment.Center,
                    Child = Text(badge, 12, Paint(0xFF, 0x15, 0x1B, 0x17), strong: true),
                });
                column.Children.Add(title);
            }
            column.Children.Add(Text(description, 14, Muted));
            if (preview != null)
            {
                preview.MaxHeight = 126;
                preview.Margin = new Thickness(0, 5, 0, 0);
                column.Children.Add(preview);
            }
            var button = MakeButton(column, action);
            button.Padding = new Thickness(13, 7, 13, 7);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            if (selected) button.BorderBrush = White;
            AutomationProperties.SetName(button, label);
            return button;
        }

        private Button MakeButton(object content, Action action, bool primary = false)
        {
            var button = new Button
            {
                Content = content, MinHeight = 46, Padding = new Thickness(16, 10, 16, 10),
                CornerRadius = new CornerRadius(10), Background = primary ? White : SurfaceBrush,
                Foreground = primary ? Paint(0xFF, 0x15, 0x1B, 0x17) : White, BorderBrush = Outline,
                BorderThickness = new Thickness(1), FontSize = 16, FontWeight = FontWeights.SemiBold,
                UseSystemFocusVisuals = true,
            };
            _actions.Add(button, action);
            button.Click += (_, _) => { if (!_busy) action(); };
            return button;
        }

        private void OnPad(PadButton button)
        {
            if (_busy || Visibility != Visibility.Visible) return;
            if (button == PadButton.B) { Back(); return; }
            if (_layoutChoices.Count > 0 && (button is PadButton.Up or PadButton.Down))
            {
                int next = Math.Clamp(_layoutFocus + (button == PadButton.Up ? -1 : 1), 0, _layoutChoices.Count - 1);
                if (next != _layoutFocus)
                {
                    var choice = _layoutChoices[next];
                    choice.ShowPreview();
                    choice.Button.Focus(FocusState.Programmatic);
                    UiSound.Play(ElementSoundKind.Focus);
                }
                return;
            }

            var focused = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as Control ?? _initialFocus : _initialFocus;
            if (button == PadButton.A && _layoutChoices.Count > 0)
                focused = _layoutChoices[_layoutFocus].Button;
            if (button == PadButton.A && focused is ToggleSwitch toggle)
            {
                toggle.IsOn = !toggle.IsOn;
                UiSound.Play(ElementSoundKind.Invoke);
                return;
            }
            if (button == PadButton.A && focused is Button selected && _actions.TryGetValue(selected, out var action))
            {
                UiSound.Play(ElementSoundKind.Invoke);
                action();
                return;
            }

            var direction = button switch
            {
                PadButton.Left => FocusNavigationDirection.Left,
                PadButton.Right => FocusNavigationDirection.Right,
                PadButton.Up => FocusNavigationDirection.Up,
                PadButton.Down => FocusNavigationDirection.Down,
                _ => FocusNavigationDirection.None,
            };
            if (direction != FocusNavigationDirection.None
                && FocusManager.TryMoveFocus(direction, new FindNextElementOptions { SearchRoot = Surface }))
                UiSound.Play(ElementSoundKind.Focus);
        }

        private static StackPanel Heading(string title, string body, string? context = null)
        {
            var column = new StackPanel { Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
            if (context != null) column.Children.Add(Text(context, 15, Muted));
            column.Children.Add(Text(title, 34, strong: true));
            column.Children.Add(Text(body, 16, Muted));
            return column;
        }

        private static Grid Split(FrameworkElement first, FrameworkElement second)
        {
            var grid = new Grid { ColumnSpacing = 26, VerticalAlignment = VerticalAlignment.Center };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(first);
            grid.Children.Add(second);
            Grid.SetColumn(second, 1);
            return grid;
        }

        private static StackPanel Benefit(string title, string description)
        {
            var panel = new StackPanel { Spacing = 2, Margin = new Thickness(0, 2, 0, 0) };
            panel.Children.Add(Text(title, 16, strong: true));
            panel.Children.Add(Text(description, 14, Muted));
            return panel;
        }

        internal static TextBlock Text(string text, double size, Brush? foreground = null, bool strong = false) => new()
        {
            Text = text, FontSize = size, FontWeight = strong ? FontWeights.Bold : FontWeights.Normal,
            Foreground = foreground ?? White, TextWrapping = TextWrapping.Wrap,
        };

        internal static SolidColorBrush Paint(byte a, byte r, byte g, byte b) => new(ColorHelper.FromArgb(a, r, g, b));

        /// <summary>
        /// The device's picture. For an Ally, ASUS's product image, downloaded the first time it's needed (see
        /// DevicePhotos): until it has arrived, or if it can't be downloaded (offline), <paramref name="placeholder"/>
        /// shows instead. For a Legion Go, Scarlett's own drawing of it.
        /// </summary>
        private static FrameworkElement? DeviceImage(DeviceProfile device, double height, FrameworkElement? placeholder = null)
        {
            if (LegionDrawing.Front(device.Id, thumbnail: height < 100) is { } drawing)
                return new Viewbox { Child = drawing, MaxHeight = height, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
            if (device.Ally is not { } ally || DevicePhotos.Info(ally.BoardPrefix, "front") == null) return null;
            var image = new Image
            {
                MaxHeight = height, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0, OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(250) },
            };
            image.ImageOpened += (_, _) =>
            {
                image.Opacity = 1;
                if (placeholder != null) placeholder.Visibility = Visibility.Collapsed;
            };
            image.ImageFailed += (_, e) => DebugLogger.Log($"[Onboarding] device picture failed: {e.ErrorMessage}");
            var holder = new Grid { VerticalAlignment = VerticalAlignment.Center };
            if (placeholder != null) holder.Children.Add(placeholder);
            holder.Children.Add(image);
            Show();
            return holder;

            async void Show()
            {
                if (!await DevicePhotos.EnsureAsync(ally.BoardPrefix, "front")) return;
                image.Source = new BitmapImage(DevicePhotos.Uri(ally.BoardPrefix, "front")) { DecodePixelHeight = (int)Math.Max(80, height * 2) };
            }
        }
    }
}
