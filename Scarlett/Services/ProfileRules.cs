using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>
    /// The profiles (the name at the top of Home, Settings → Accounts → Profiles): who there is, what changes hands on a
    /// switch and which files are whose. Changes only the settings it is given; saving, Steam and the restart are
    /// <see cref="ProfileStore"/>'s and Surfaces.ProfilePanels'. No WinUI: linked into the tests.
    /// </summary>
    internal static class ProfileRules
    {
        /// <summary>The first profile: everything Scarlett had before there were profiles, in the files it had it in.</summary>
        public const string MainId = "main";

        public const int NameLength = 40;

        /// <summary>
        /// A profile's id names its folder, so one that isn't as <see cref="NewId"/> makes them (a settings file changed by
        /// hand) is never used: 32 lower-case hex digits.
        /// </summary>
        private static bool IsAdded(string? id) => id is { Length: 32 } && id.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');

        public static string NewId() => Guid.NewGuid().ToString("N");

        /// <summary>The profile in use. The first one while there are no others, or when the one named isn't there.</summary>
        public static string ActiveId(ScarlettSettingsData d) =>
            d.Profiles is { } p && IsAdded(p.Active) && p.List?.Any(x => x?.Id == p.Active) == true ? p.Active : MainId;

        /// <summary>The profiles in the order they were made; none while there is only the one Scarlett always had.</summary>
        public static IReadOnlyList<PlayerProfile> All(ScarlettSettingsData d) =>
            d.Profiles?.List?.Where(p => p?.Id == MainId || IsAdded(p?.Id)).ToList() ?? new List<PlayerProfile>();

        public static PlayerProfile? Find(ScarlettSettingsData d, string id) => All(d).FirstOrDefault(p => p.Id == id);

        /// <summary>The name to show: the one in use has its in the settings, where Your name changes it.</summary>
        public static string NameOf(ScarlettSettingsData d, PlayerProfile p, string windowsName) =>
            (p.Id == ActiveId(d) ? d.ProfileName : p.Name) ?? windowsName;

        public static string? CleanName(string? name)
        {
            name = name?.Trim();
            if (string.IsNullOrEmpty(name)) return null;
            return name.Length <= NameLength ? name : name[..NameLength].TrimEnd();
        }

        /// <summary>
        /// Adds a profile; it isn't switched to. The first time, what Scarlett has now becomes the first profile, with
        /// <paramref name="steamNow"/> (the account Steam is signed in to) as its own, so switching back finds Steam as it was.
        /// </summary>
        public static PlayerProfile Add(ScarlettSettingsData d, string id, string? name, string? steamAccount, string? steamNow)
        {
            var now = d.Profiles ?? new() { Active = MainId, List = { new() { Id = MainId, SteamAccount = steamNow } } };
            var added = new PlayerProfile { Id = id, Name = CleanName(name), SteamAccount = steamAccount };
            // A new list, here and in Remove: a library scan may be reading the old one on its own thread.
            d.Profiles = new() { Active = now.Active, List = [.. now.List, added] };
            return added;
        }

        /// <summary>Renames a profile, the one in use too. Null is the Windows account name, as Your name cleared is.</summary>
        public static bool Rename(ScarlettSettingsData d, string id, string? name)
        {
            name = CleanName(name);
            if (Find(d, id) is not { } p) return false;
            p.Name = name;
            if (id == ActiveId(d)) d.ProfileName = name;
            return true;
        }

        /// <summary>
        /// What the settings hold for the profile in use is put away with it, and <paramref name="id"/>'s takes its place.
        /// False, with nothing changed, when that one isn't there or is in use already.
        /// </summary>
        public static bool Switch(ScarlettSettingsData d, string id)
        {
            string active = ActiveId(d);
            if (id == active || Find(d, id) is not { } next || Find(d, active) is not { } now) return false;
            now.Name = d.ProfileName;
            now.LinkedSteamId = d.LinkedSteamId;
            now.SteamChatAccount = d.SteamChatAccount;
            now.SteamChatKeepStatus = d.SteamChatKeepStatus;
            now.HiddenGames = d.HiddenGames;

            d.ProfileName = next.Name;
            d.LinkedSteamId = next.LinkedSteamId;
            d.SteamChatAccount = next.SteamChatAccount;
            d.SteamChatKeepStatus = next.SteamChatKeepStatus;
            d.HiddenGames = new(next.HiddenGames ?? new()); // its own list: the settings' one changes from here on
            d.Profiles!.Active = id;
            return true;
        }

        /// <summary>The Steam account a profile is switched to with (null: Steam is left as it is).</summary>
        public static bool SetSteamAccount(ScarlettSettingsData d, string id, string? steamAccount)
        {
            if (Find(d, id) is not { } p) return false;
            p.SteamAccount = steamAccount;
            return true;
        }

        /// <summary>Neither the one in use, nor the first: its files are Scarlett's own.</summary>
        public static bool CanRemove(ScarlettSettingsData d, string id) => id != MainId && id != ActiveId(d) && Find(d, id) != null;

        /// <summary>
        /// Takes a profile out and notes its folder as one to delete (<see cref="ScarlettSettingsData.RemovedProfiles"/>).
        /// With only the first one left there are no profiles any more, and everything is as it was before them.
        /// </summary>
        public static bool Remove(ScarlettSettingsData d, string id)
        {
            if (!CanRemove(d, id)) return false;
            var left = d.Profiles!.List.Where(p => p.Id != id).ToList();
            (d.RemovedProfiles ??= new()).Add(id);
            d.Profiles = left.All(p => p.Id == MainId) ? null : new() { Active = d.Profiles.Active, List = left };
            return true;
        }

        /// <summary>Where a profile's files are: the first one's where Scarlett always had them, the others' in a folder each.</summary>
        public static string Folder(string root, string id) => IsAdded(id) ? Path.Combine(root, "profiles", id) : root;

        /// <summary>The removed profiles whose folders are still to delete. Never the first one, nor one that is there.</summary>
        public static IReadOnlyList<string> ToDelete(ScarlettSettingsData d) =>
            d.RemovedProfiles?.Where(id => IsAdded(id) && Find(d, id) == null).Distinct().ToList() ?? new List<string>();

        /// <summary>
        /// Deletes the folder an added profile had, with everything in it. An id that isn't one Scarlett made names no folder,
        /// so nothing is deleted for it. Throws as Directory.Delete does; a folder already gone is fine.
        /// </summary>
        public static void DeleteFolder(string root, string id)
        {
            if (!IsAdded(id)) return;
            string folder = Path.Combine(root, "profiles", id);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }

        /// <summary>
        /// When this profile last played each game, in a scan's games. A Steam manifest says when anyone on the PC did, so
        /// with profiles it doesn't count: Steam's own record of the profile's account does (<paramref name="steam"/>, by app
        /// id; null when it can't be read now, and what was known <paramref name="before"/> stays), and Scarlett's launches.
        /// </summary>
        public static void TakeOwnTimes(IEnumerable<Game> scanned, IReadOnlyDictionary<string, long> launched,
            IReadOnlyDictionary<string, long>? steam, IReadOnlyDictionary<string, long> before)
        {
            foreach (var g in scanned)
            {
                long at = g.Source != GameSource.Steam ? 0 : steam != null ? steam.GetValueOrDefault(g.SourceId) : before.GetValueOrDefault(g.Key);
                g.LastPlayed = Math.Max(at, launched.GetValueOrDefault(g.Key));
            }
        }

        /// <summary>
        /// Before the first profile is one of several, the times its games were last played go into its own record, as the
        /// manifests they came from won't count any more (<see cref="TakeOwnTimes"/>).
        /// </summary>
        public static void KeepTimes(IEnumerable<Game> games, IDictionary<string, long> launched)
        {
            foreach (var g in games)
                if (g.LastPlayed > 0 && (!launched.TryGetValue(g.Key, out long at) || at < g.LastPlayed)) launched[g.Key] = g.LastPlayed;
        }
    }
}
