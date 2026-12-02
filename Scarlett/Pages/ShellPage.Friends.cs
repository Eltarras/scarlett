using Microsoft.UI.Xaml;
using Scarlett.Controls;
using Scarlett.Services;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Scarlett.Pages
{
    public sealed partial class ShellPage
    {
        private static readonly TimeSpan FriendActivityWindow = TimeSpan.FromHours(24);
        private readonly Dictionary<(string Friend, string Game), DateTimeOffset> _friendActivity = new();
        private IReadOnlyList<SteamCommunity.Friend>? _steamFriends;
        private string? _steamFriendsUser;
        private DateTimeOffset _nextFriendsRefresh;
        private bool _refreshingFriends;
        private string _friendsStatus = "Checking Steam…";
        private PadPanel? _friendsPanel;

        private async Task RefreshFriendsAsync()
        {
            var now = DateTimeOffset.UtcNow;
            if (_refreshingFriends || now < _nextFriendsRefresh) return;
            _refreshingFriends = true;
            _nextFriendsRefresh = now.AddMinutes(2);
            try
            {
                string? user = SettingsStore.Data.LinkedSteamId ?? SteamCommunity.LocalUserId();
                if (user != _steamFriendsUser)
                {
                    _steamFriendsUser = user;
                    _steamFriends = null;
                    _friendActivity.Clear();
                }
                _steamFriends = user == null ? null : await SteamCommunity.FriendsAsync(user);
                _friendsStatus = user == null ? "Sign in through the Steam app first."
                    : _steamFriends == null ? "Steam friends aren’t available publicly for this account."
                    : "No Steam friends to show.";

                foreach (var key in _friendActivity.Where(entry => now - entry.Value > FriendActivityWindow).Select(entry => entry.Key).ToList())
                    _friendActivity.Remove(key);
                if (_steamFriends != null)
                    foreach (var friend in _steamFriends)
                        if (friend.Game != null)
                            _friendActivity[(friend.Id, UnifiedStore.Key(friend.Game))] = now;
            }
            catch (Exception ex)
            {
                _steamFriends = null;
                _friendsStatus = "Couldn’t load Steam friends right now.";
                DebugLogger.Log($"[Friends] Steam refresh failed: {ex.GetType().Name}");
            }
            finally { _refreshingFriends = false; }
            if (_tab == Tab.Home) UpdateHeroMeta();
            UpdateFriendsPanel();
        }

        private void OpenFriends()
        {
            var panel = new PadPanel(PanelSide.Right, "Friends", "Steam", 430);
            _friendsPanel = panel;
            panel.Closed += () => { if (_friendsPanel == panel) _friendsPanel = null; };
            UpdateFriendsPanel();
            Push(panel);
            _ = RefreshFriendsAsync();
        }

        private void UpdateFriendsPanel()
        {
            if (_friendsPanel is not { } panel) return;
            if (_steamFriends is not { Count: > 0 } friends)
            {
                panel.List.SetRows(new[] { new PadRow { Label = "Steam friends", Detail = _friendsStatus, Enabled = false } });
                return;
            }
            panel.List.SetRows(friends.Select(friend => new PadRow
            {
                Label = friend.Name,
                Detail = friend.Status,
                Glyph = "\uE77B",
                Invoke = async () => await Windows.System.Launcher.LaunchUriAsync(
                    new Uri($"https://steamcommunity.com/profiles/{friend.Id}/")),
            }), Math.Max(0, panel.List.Index));
        }

        private string? FriendActivity(string title)
        {
            if (_steamFriends == null) return null;
            string key = UnifiedStore.Key(title);
            var current = _steamFriends.FirstOrDefault(friend => friend.Game != null && UnifiedStore.Key(friend.Game) == key);
            if (current != null) return current.Name + " is playing";
            var now = DateTimeOffset.UtcNow;
            var recent = _steamFriends.FirstOrDefault(friend => _friendActivity.TryGetValue((friend.Id, key), out var seen)
                && now - seen <= FriendActivityWindow);
            return recent == null ? null : recent.Name + " played recently";
        }
    }
}
