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
using Windows.ApplicationModel.DataTransfer;

namespace Scarlett.Pages
{
    /// <summary>First-run choices. The manually selected profile never overrides physical hardware detection.</summary>
    public sealed partial class OnboardingPage : UserControl
    {
        private enum Step { Device, DeviceControl, QuickResume, Home, Theme, Pages, Updates, SteamGridDb, Accounts }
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
            KeyDown += (_, e) =>
            {
                if (e.Key != Windows.System.VirtualKey.Escape) return;
                Back();
                e.Handled = true;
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
            _homeTheme = settings.HomeTileStyle == "wide" ? "wide" : "square";
            _updates = settings.AutoUpdate ? "auto" : settings.UpdateNotify ? "notify" : "off";
            _showGamePass = !settings.HideGamePass;
            _showStore = !settings.HideStore;
            _showFriends = !settings.HideFriends;
            _showPlayStats = !settings.HidePlayStats;
            _steps = PowerService.Supported
                ? new[] { Step.Device, Step.DeviceControl, Step.QuickResume, Step.Home, Step.Theme, Step.Pages, Step.Updates, Step.SteamGridDb, Step.Accounts }
                : new[] { Step.Device, Step.QuickResume, Step.Home, Step.Theme, Step.Pages, Step.Updates, Step.SteamGridDb, Step.Accounts };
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
            ProgressText.Text = $"SETUP · {_stage + 1} OF {_steps.Length}";
            for (int i = 0; i < _steps.Length; i++)
                ProgressBars.Children.Add(new Border
                {
                    Width = 24, Height = 3, CornerRadius = new CornerRadius(2), Background = i <= _stage ? White : Outline,
                });

            var page = _steps[_stage] switch
            {
                Step.Device => RenderDevice(),
                Step.DeviceControl => RenderDeviceControl(),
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
            DispatcherQueue.TryEnqueue(() =>
            {
                if (ReferenceEquals(PageContent.Content, page)) first?.Focus(FocusState.Programmatic);
            });
        }

        private UIElement RenderDevice()
        {
            if (_devicePicker || _detected == null)
            {
                var layout = Heading(_detected == null ? "Which device is this?" : "Which one do you have?",
                    _detected == null ? "Choose how you play. Scarlett works with a handheld or with a controller on a TV."
                        : $"Windows detected {_detected.Name}. Choose the profile you want to use.");
                var grid = new Grid { RowSpacing = 10, ColumnSpacing = 10, Margin = new Thickness(0, 14, 0, 0) };
                for (int i = 0; i < 3; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
                for (int i = 0; i < 2; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                foreach (var (device, index) in DeviceProfile.All.Select((device, index) => (device, index)))
                {
                    var item = new Grid { ColumnSpacing = 9 };
                    item.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(78) });
                    item.ColumnDefinitions.Add(new ColumnDefinition());
                    var icon = new FontIcon { Glyph = device.Id == DeviceProfile.DesktopId ? "\uE7F4" : "\uE7FC", Height = 34, FontSize = 23 };
                    var picture = DeviceImage(device, 40, icon) ?? icon;
                    item.Children.Add(ShellPreview.Device(picture, padding: 4));
                    var labels = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
                    labels.Children.Add(Text(device.Name, 15, strong: true));
                    labels.Children.Add(Text(device.Detail, 12, Muted));
                    Grid.SetColumn(labels, 1);
                    item.Children.Add(labels);
                    var button = MakeButton(item, () => { _device = device; Next(); });
                    button.MinHeight = 75;
                    button.Padding = new Thickness(10, 6, 10, 6);
                    button.HorizontalAlignment = HorizontalAlignment.Stretch;
                    button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    button.VerticalAlignment = VerticalAlignment.Stretch;
                    if (device == _device) button.BorderBrush = White;
                    grid.Children.Add(button);
                    Grid.SetColumn(button, index % 3);
                    Grid.SetRow(button, index / 3);
                }
                layout.Children.Add(grid);
                if (_detected != null) AddBack();
                return layout;
            }

            var details = Heading(_detected.Name, _detected.Detail, "We recognized your handheld");
            details.Children.Add(Text("Scarlett uses your model to show the right controls and supported power limits.", 17, Muted));
            var buttons = new StackPanel { Spacing = 9, Margin = new Thickness(0, 14, 0, 0) };
            buttons.Children.Add(MakeButton("That’s my device", Next, primary: true));
            buttons.Children.Add(MakeButton("Pick another device", () => { _devicePicker = true; Render(); }));
            details.Children.Add(buttons);
            var bigIcon = new FontIcon { Glyph = "\uE7FC", FontSize = 120, Height = 220, Foreground = Muted };
            var detectedPicture = DeviceImage(_detected, 300, bigIcon) ?? bigIcon;
            return Split(details, ShellPreview.Device(detectedPicture));
        }

        private UIElement RenderDeviceControl()
        {
            var details = Heading("Device control",
                $"Choose what manages power on your {_detected?.Name}.");
            details.Children.Add(Benefit("In-game menu", "Press Command Center to resume, suspend, or adjust settings."));
            details.Children.Add(Benefit("Per-game TDP", "Set separate watt limits for battery and plugged-in play."));
            details.Children.Add(Benefit("Save power when you suspend", "Lower the power limit when games are suspended and none are active."));
            if (string.IsNullOrEmpty(Hint.Text))
                Hint.Text = "Windows may ask for administrator approval. Change this later in Settings → Performance.";

            bool active = PowerService.ScarlettControl;
            AddAction(active ? "Keep Scarlett control" : "Enable Scarlett control", () => SetDeviceControl(true), active);
            AddAction(active ? "Use Armoury Crate" : "Keep Armoury Crate", () => SetDeviceControl(false), !active);
            AddBack();
            return Split(details, ShellPreview.GameMenu(ShellPage.MenuTabs));
        }

        private async void SetDeviceControl(bool scarlett)
        {
            if (_busy) return;
            _requestedDeviceControl = scarlett;
            _busy = true;
            foreach (var button in _actions.Keys) button.IsEnabled = false;
            Hint.Text = "Waiting for Windows approval…";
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
            var page = Heading("How should Quick Resume work?",
                "Scarlett can suspend the current game when you switch, then resume it where you left off.");
            var choices = Split(
                Choice("Automatically suspend", "Keep your place and free memory for the game you play next.", _autoSuspend,
                    () => { _autoSuspend = true; Next(); }, ShellPreview.QuickResumeRow(suspended: true), badge: "Recommended"),
                Choice("Leave games running", "Switch games without automatically suspending them. You can still suspend manually.", !_autoSuspend,
                    () => { _autoSuspend = false; Next(); }, ShellPreview.QuickResumeRow(suspended: false)));
            choices.Margin = new Thickness(0, 8, 0, 0);
            page.Children.Add(choices);
            Hint.Text = "A  Confirm   ·   B  Back";
            return page;
        }

        private UIElement RenderUpdates()
        {
            var page = Heading("How should Scarlett update?",
                "New versions bring fixes and features. You can change this later in Settings → Updates.");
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
            Hint.Text = "A  Confirm   ·   B  Back";
            return page;
        }

        private UIElement RenderHome()
        {
            var page = Heading("Where should Quick Resume go?", "Move between the options to preview where your suspended games appear on Home.");
            var preview = new ContentControl
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            var layouts = new[]
            {
                (Id: "row", Title: "Row", Description: "Suspended and recent games together"),
                (Id: "strip", Title: "Strip", Description: "Quick Resume above your recent games"),
                (Id: "dock", Title: "Panel", Description: "Suspended games beside the spotlight"),
            };
            int previewed = -1;
            void ShowPreview(string layout, int index)
            {
                _layoutFocus = index;
                if (previewed == index) return;
                previewed = index;
                for (int i = 0; i < _layoutChoices.Count; i++)
                    _layoutChoices[i].Button.BorderBrush = i == index ? White : Outline;
                preview.Content = ShellPreview.Home(layout, gamePass: _showGamePass, store: _showStore, friends: _showFriends, square: _homeTheme == "square");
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
            Hint.Text = "A  Confirm   ·   B  Back";
            return Split(page, preview);
        }

        private UIElement RenderTheme()
        {
            var page = Heading("Pick a theme", "How the games on Home look. You can change it later in Settings → Home.");
            var preview = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center };
            var themes = new[]
            {
                (Id: "square", Title: "Square", Description: "Square tiles; the selected one opens into its wide art"),
                (Id: "wide", Title: "Wide", Description: "Every game in its wide art; the selected one grows"),
            };
            int previewed = -1;
            void ShowPreview(string theme, int index)
            {
                _layoutFocus = index;
                if (previewed == index) return;
                previewed = index;
                for (int i = 0; i < _layoutChoices.Count; i++)
                    _layoutChoices[i].Button.BorderBrush = i == index ? White : Outline;
                preview.Content = ShellPreview.Home(_homeLayout, gamePass: _showGamePass, store: _showStore, friends: _showFriends, square: theme == "square");
            }
            foreach (var theme in themes)
            {
                int index = _layoutChoices.Count;
                var button = Choice(theme.Title, theme.Description, false, () => { _homeTheme = theme.Id; Next(); });
                void Browse()
                {
                    if (index < _layoutChoices.Count && ReferenceEquals(_layoutChoices[index].Button, button))
                        ShowPreview(theme.Id, index);
                }
                button.GotFocus += (_, _) => Browse();
                button.PointerMoved += (_, _) => Browse();
                _layoutChoices.Add((button, Browse));
                page.Children.Add(button);
            }
            int start = _homeTheme == "wide" ? 1 : 0;
            _initialFocus = _layoutChoices[start].Button;
            _layoutChoices[start].ShowPreview();
            Hint.Text = "A  Confirm   ·   B  Back";
            return Split(page, preview);
        }

        private UIElement RenderPages()
        {
            var page = Heading("Choose what Scarlett shows", "Turn optional pages and Home details on or off. Use LB and RB to move between the pages you keep.");
            var tabs = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
            void RefreshTabs() => tabs.Content = ShellPreview.Navigation(_showGamePass, _showStore, _showFriends);
            RefreshTabs();

            var rows = new StackPanel { Spacing = 7 };
            rows.Children.Add(DetailRow("Home and Library", "Your recent games and full library", "\uE80F", Text("Always shown", 14, Muted)));
            var gamePass = Switch("Game Pass", _showGamePass, value => { _showGamePass = value; RefreshTabs(); });
            rows.Children.Add(DetailRow("Game Pass", "Browse and install Game Pass games", "\uE7FC", gamePass));
            rows.Children.Add(DetailRow("Store", "Browse deals and new releases", "\uE719",
                Switch("Store", _showStore, value => { _showStore = value; RefreshTabs(); })));
            rows.Children.Add(DetailRow("Friends", "See what your Steam, Epic and Xbox friends are playing", "\uE716",
                Switch("Friends", _showFriends, value => { _showFriends = value; RefreshTabs(); })));
            rows.Children.Add(DetailRow("Time played and achievements", "Under each game on Home and on its page, from Steam, Epic and Scarlett", "\uE734",
                Switch("Time played and achievements", _showPlayStats, value => _showPlayStats = value)));
            _initialFocus = gamePass;

            var preview = new StackPanel { Spacing = 9, VerticalAlignment = VerticalAlignment.Center };
            preview.Children.Add(Text("Visible tabs", 16, Muted, strong: true));
            preview.Children.Add(tabs);
            page.Children.Add(Split(rows, preview));
            AddAction("Continue", Next, primary: true);
            AddBack();
            Hint.Text = "A  Toggle page   ·   Settings → Home";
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
            var page = Heading("Community artwork", "SteamGridDB adds community-made covers, banners, and logos to your library.");
            Hint.Text = "You can change this later in Settings → Accounts.";

            if (ArtworkService.ApiKey != null)
            {
                page.Children.Add(Text("Your SteamGridDB key is already set.", 17, Muted));
                AddAction("Continue", Next, primary: true);
                AddBack();
                return Split(page, ShellPreview.Artwork());
            }

            page.Children.Add(Text("Sign in to SteamGridDB, create an API key in Preferences, then paste it here.", 17, Muted));
            var keyBox = new PasswordBox
            {
                Header = "SteamGridDB API key",
                PlaceholderText = "Paste your API key",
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
                if (keyBox.IsLoaded) Hint.Text = "Couldn’t open SteamGridDB. Visit steamgriddb.com and open Preferences → API.";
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
                if (keyBox.IsLoaded) Hint.Text = "Copy your API key from SteamGridDB, then try Paste key again.";
            }));
            page.Children.Add(buttons);
            page.Children.Add(keyBox);

            AddAction("Save key and continue", () =>
            {
                string key = keyBox.Password.Trim();
                if (key.Length == 0 || key.Any(char.IsWhiteSpace))
                {
                    Hint.Text = "Paste the API key from SteamGridDB, or select Skip for now.";
                    return;
                }
                if (!SecretStore.Set("SteamGridDB", key))
                {
                    Hint.Text = "Windows couldn’t save the key. Try again, or select Skip for now.";
                    return;
                }
                ArtworkService.ClearMisses();
                Next();
            }, primary: true);
            AddAction("Skip for now", Next);
            AddBack();
            page.Children.Add(Text("Scarlett can fetch artwork from stores without a SteamGridDB key.", 15, Muted));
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
            settings.OnboardingCompleted = true;
            SettingsStore.Save();
            DebugLogger.Log($"[Onboarding] completed for {_device.Id}");
            Completed?.Invoke();
        }

        private void Next()
        {
            _error = null;
            _requestedDeviceControl = null;
            _stage++;
            Render();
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
        /// The device's picture (ASUS's product image, downloaded the first time it's needed; see DevicePhotos). Until it
        /// has arrived, or if it can't be downloaded (offline), <paramref name="placeholder"/> shows instead.
        /// </summary>
        private static FrameworkElement? DeviceImage(DeviceProfile device, double height, FrameworkElement? placeholder = null)
        {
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
