using Scarlett.Models;
using Scarlett.Services;
using Scarlett.Services.Downloads;
using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.Storage;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Friends from every linked service, refreshed at most every 2 minutes, with what each played last. Shared: the
    /// Friends page shows it, and Home's hero line says who is playing the focused game. Lives on the UI thread.
    /// </summary>
    internal sealed class FriendsFeed
    {
        private static readonly TimeSpan ActivityWindow = TimeSpan.FromHours(24);
        private static readonly TimeSpan RecentWindow = TimeSpan.FromDays(30);
        private static readonly string PlayedFile = Path.Combine(ApplicationData.Current.LocalFolder.Path, "friends-played.json");
        private static readonly string SeenFile = Path.Combine(ApplicationData.Current.LocalFolder.Path, "friends-seen.json");

        private readonly Func<Task> _loadSteamSession;
        private List<Person> _people = new();
        private List<FriendPlay>? _played;
        private Dictionary<string, long>? _seen;
        private readonly FriendsLastKnown _lastKnown = new();
        private bool _steamLinked, _epicLinked, _xboxLinked;
        private DateTimeOffset _nextRefresh;
        private bool _refreshing;

        /// <summary>Steam's friends page answered in this refresh, with a list or without one (a private list).</summary>
        private bool _steamAnswered;

        private DateTimeOffset _nextSteamSession, _nextSteamRecent;
        private readonly Dictionary<string, (string Game, DateTimeOffset? When)> _steamRecent = new();

        /// <param name="loadSteamSession">Reads Steam's sign-in from Scarlett's browser (every 6 hours while linked).</param>
        public FriendsFeed(Func<Task> loadSteamSession) => _loadSteamSession = loadSteamSession;

        public IReadOnlyList<Person> People => _people;

        /// <summary>A refresh has finished at least once.</summary>
        public bool Loaded { get; private set; }

        /// <summary>At least one service answered with a friends list.</summary>
        public bool AnyLinked => _steamLinked || _epicLinked || _xboxLinked;

        /// <summary>No service gave a list, and at least one the player is signed in to couldn't be read (the connection, or the service).</summary>
        public bool Unreachable { get; private set; }

        /// <summary>A refresh finished (or failed): the list may have changed.</summary>
        public event Action? Changed;

        /// <summary>The next <see cref="RefreshAsync"/> asks the services even if the last was under 2 minutes ago.</summary>
        public void RefreshSoon() => _nextRefresh = DateTimeOffset.MinValue;

        /// <summary>The player signed in to Steam again: the next refresh reads the new sign-in, and friends' games with it.</summary>
        public void SteamSignedInAgain()
        {
            _nextSteamSession = _nextSteamRecent = DateTimeOffset.MinValue;
            RefreshSoon();
        }

        public async Task RefreshAsync()
        {
            var now = DateTimeOffset.UtcNow;
            if (_refreshing || now < _nextRefresh) return;
#if DEBUG
            if (DevPreview.FriendsFile is string preview)
            {
                (var linked, _people) = FriendsPreview.Read(preview);
                (_steamLinked, _epicLinked, _xboxLinked) = (linked.Contains(FriendService.Steam), linked.Contains(FriendService.Epic), linked.Contains(FriendService.Xbox));
                Loaded = true;
                Changed?.Invoke();
                return;
            }
#endif
            _refreshing = true;
            _nextRefresh = now.AddMinutes(2);
            try
            {
                LoadHistory();
                string? user = SettingsStore.Data.LinkedSteamId ?? SteamCommunity.LocalUserId();
                _steamAnswered = false;
                var steamTask = user == null ? Task.FromResult<(IReadOnlyList<SteamCommunity.Friend>?, bool)>((null, false)) : SafeAsync(SteamFriendsAsync(user), "Steam");
                var epicTask = SafeAsync(EpicFriends.FriendsAsync(), "Epic");
                var xboxTask = SafeAsync(XboxFriends.FriendsAsync(), "Xbox");
                var (steam, steamFailed) = await steamTask;
                await ReadSteamSessionAsync(now);
                if (steam != null) await RefreshSteamRecentAsync(steam);
                var (epic, epicFailed) = await epicTask;
                var (xbox, xboxFailed) = await xboxTask;
                _steamLinked = steam != null;
                _epicLinked = epic != null;
                _xboxLinked = xbox != null;

                // Xbox and Epic say "no list" for a sign-in that couldn't be renewed too: signed out only once it is gone.
                xboxFailed |= xbox == null && XboxFriends.SignedIn;
                epicFailed |= epic == null && Legendary.IsInstalled && File.Exists(Path.Combine(Legendary.ConfigDir, "user.json"));
                Unreachable = !AnyLinked && (steamFailed || epicFailed || xboxFailed);

                var steamPeople = steam?.Select(f => _steamRecent.TryGetValue(f.Id, out var recent)
                    ? new Person(FriendService.Steam, f.Id, f.Name, f.Avatar, f.Online, f.Game, recent.Game, recent.When)
                    : new Person(FriendService.Steam, f.Id, f.Name, f.Avatar, f.Online, f.Game, null, null)).ToList();
                // Epic doesn't say who's online or what they play, only when they were last online.
                var epicPeople = epic?.Select(f => new Person(FriendService.Epic, f.Id, f.Name, null, false, null, null, f.LastOnline)).ToList();
                var xboxPeople = xbox?.Select(f => new Person(FriendService.Xbox, f.Xuid, f.Gamertag, f.Picture, f.Online, f.Playing, f.LastGame, f.LastSeen)).ToList();
                var answered = new[] { steamPeople, epicPeople, xboxPeople }.OfType<List<Person>>().SelectMany(p => p).ToList();
                var people = new List<Person>();
                people.AddRange(_lastKnown.Take(FriendService.Steam, user, steamPeople, steamFailed, now));
                people.AddRange(_lastKnown.Take(FriendService.Epic, null, epicPeople, epicFailed, now));
                people.AddRange(_lastKnown.Take(FriendService.Xbox, null, xboxPeople, xboxFailed, now));

                // Remember who was online and what they played, for friends whose service doesn't keep that.
                long stamp = now.ToUnixTimeSeconds();
                foreach (var p in answered.Where(p => p.Online)) _seen![p.Key] = stamp;
                foreach (var p in answered.Where(p => p.Game != null))
                {
                    var key = UnifiedStore.Key(p.Game!);
                    var entry = _played!.FirstOrDefault(e => e.Friend == p.Key && UnifiedStore.Key(e.Game) == key);
                    if (entry == null) _played!.Add(entry = new FriendPlay { Friend = p.Key, Game = p.Game! });
                    entry.Name = p.Name;
                    entry.Avatar = p.Avatar;
                    entry.At = stamp;
                }
                long cutoff = now.Subtract(RecentWindow).ToUnixTimeSeconds();
                _played!.RemoveAll(e => e.At < cutoff);
                SaveHistory();

                _people = people.Select(p =>
                {
                    if (p.Online) return p;
                    var seen = p.LastSeen ?? (_seen!.TryGetValue(p.Key, out var s) ? DateTimeOffset.FromUnixTimeSeconds(s) : null);
                    var last = p.LastGame ?? _played!.Where(e => e.Friend == p.Key).OrderByDescending(e => e.At).FirstOrDefault()?.Game;
                    return p with { LastSeen = seen, LastGame = last };
                }).ToList();
                Loaded = true;
            }
            catch (Exception ex) { DebugLogger.Log($"[Friends] refresh failed: {ex.GetType().Name}"); }
            finally { _refreshing = false; }
            Changed?.Invoke();
        }

        /// <summary>Home's hero line: "Kestrel is playing on Steam" / "Kestrel played recently on Xbox".</summary>
        public string? Activity(string title)
        {
            string key = UnifiedStore.Key(title);
            var current = _people.FirstOrDefault(p => p.Game != null && UnifiedStore.Key(p.Game) == key);
            if (current != null) return L10n.Format("0IsPlayingOn1", current.Name, current.ServiceName);
            var cutoff = DateTimeOffset.UtcNow - ActivityWindow;
            var recent = _people.Where(p => p.LastGame != null && UnifiedStore.Key(p.LastGame) == key && p.LastSeen >= cutoff)
                .OrderByDescending(p => p.LastSeen).FirstOrDefault();
            return recent == null ? null : L10n.Format("0PlayedRecentlyOn1", recent.Name, recent.ServiceName);
        }

        private async Task<IReadOnlyList<SteamCommunity.Friend>?> SteamFriendsAsync(string user)
        {
            var friends = await SteamCommunity.FriendsAsync(user);
            _steamAnswered = true;
            return friends;
        }

        /// <summary>
        /// Every 6 hours while linked, once Steam can be reached: Steam's sign-in from Scarlett's browser. The Library's
        /// owned games need it too, so it is read even when the friends list is private and gave nothing.
        /// </summary>
        private async Task ReadSteamSessionAsync(DateTimeOffset now)
        {
            if (!_steamAnswered || now < _nextSteamSession || SettingsStore.Data.LinkedSteamId == null) return;
            _nextSteamSession = now.AddHours(6);
            await _loadSteamSession();
        }

        /// <summary>
        /// Each Steam friend's most recent game from their profile, every 30 minutes. Uses the steamcommunity.com
        /// sign-in left in Scarlett's browser by the Steam link: Steam shows friends' games to friends only by default.
        /// </summary>
        private async Task RefreshSteamRecentAsync(IReadOnlyList<SteamCommunity.Friend> friends)
        {
            var now = DateTimeOffset.UtcNow;
            if (now < _nextSteamRecent) return;
            _nextSteamRecent = now.AddMinutes(30);
            int found = 0;
            foreach (var friend in friends)
            {
                try
                {
                    if (await SteamCommunity.RecentGameAsync(friend.Id) is { } recent) { _steamRecent[friend.Id] = recent; found++; }
                }
                catch (Exception ex) { DebugLogger.Log($"[Friends] Steam profile read failed: {ex.GetType().Name}"); }
            }
            DebugLogger.Log($"[Friends] Steam recent games: {found} of {friends.Count} (signed in: {SteamCommunity.HasSession})");
        }

        /// <summary>The service's list, or null; Failed when it couldn't be read (and not merely signed out or private).</summary>
        private static async Task<(T? List, bool Failed)> SafeAsync<T>(Task<T?> task, string service) where T : class
        {
            try { return (await task, false); }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Friends] {service} friends failed: {ex.GetType().Name} {ex.Message}");
                return (null, true);
            }
        }

        private void LoadHistory()
        {
            if (_played != null) return;
            _played = new();
            _seen = new();
            try
            {
                if (File.Exists(PlayedFile))
                    _played = JsonSerializer.Deserialize(File.ReadAllText(PlayedFile), ScarlettJsonContext.Default.ListFriendPlay) ?? new();
                if (File.Exists(SeenFile))
                    _seen = JsonSerializer.Deserialize(File.ReadAllText(SeenFile), ScarlettJsonContext.Default.DictionaryStringInt64) ?? new();
            }
            catch (Exception ex) { DebugLogger.Log($"[Friends] history unreadable: {ex.GetType().Name}"); }
        }

        private void SaveHistory()
        {
            try
            {
                File.WriteAllText(PlayedFile, JsonSerializer.Serialize(_played!, ScarlettJsonContext.Default.ListFriendPlay));
                File.WriteAllText(SeenFile, JsonSerializer.Serialize(_seen!, ScarlettJsonContext.Default.DictionaryStringInt64));
            }
            catch (Exception ex) { DebugLogger.Log($"[Friends] history not saved: {ex.GetType().Name}"); }
        }
    }
}
