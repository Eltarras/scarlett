using Scarlett.Models;
using Scarlett.Services.Library;
using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;

namespace Scarlett.Services
{
    /// <summary>
    /// The profile this run of Scarlett is for, and its files. A switch (<see cref="Surfaces.ProfilePanels"/>) starts Scarlett
    /// again, so nothing of one person's (their Steam sign-in, friends, times) is left in memory for the next, and what is
    /// here never changes while Scarlett runs.
    /// </summary>
    internal static class ProfileStore
    {
        private static string Root => ApplicationData.Current.LocalFolder.Path;

        /// <summary>Read once, before anything can switch: files opened later in this run are still this profile's.</summary>
        public static readonly string Id = ProfileRules.ActiveId(SettingsStore.Data);

        private static readonly string Folder = MakeFolder();

        public static bool IsMain => Id == ProfileRules.MainId;

        /// <summary>There are several profiles: what the PC keeps for everyone doesn't count as one person's.</summary>
        public static bool Several => SettingsStore.Data.Profiles != null;

        /// <summary>Offered on the Experimental channel, and wherever there are profiles already: on Stable nobody is stuck in one.</summary>
        public static bool Offered => ExperimentalFeatures.IsOn(ExperimentalFeature.Profiles) || Several;

        /// <summary>The profile's own file of this name (time played, friends seen…).</summary>
        public static string FileOf(string name) => Path.Combine(Folder, name);

        /// <summary>The first profile's file of this name.</summary>
        public static string MainFileOf(string name) => Path.Combine(Root, name);

        /// <summary>A name for a cached list that is this profile's alone.</summary>
        public static string CacheName(string name) => IsMain ? name : $"{name}-{Id}";

        /// <summary>
        /// Where Scarlett's browser keeps this profile's sign-ins; null for the first one, which has the browser's usual place.
        /// A folder of its own: the cookies can't mix, and removing the profile removes them.
        /// </summary>
        public static string? BrowserFolder => IsMain ? null : Path.Combine(Folder, "browser");

        /// <summary>The profile's Steam account as Steam numbers its folders (userdata\&lt;n&gt;); null when it has none of its own.</summary>
        public static uint? SteamAccountId => SteamId is string steam && SteamAccounts.AccountIdOf(steam) is var id && id != 0 ? id : null;

        /// <summary>The same account's 64-bit Steam ID; null when the profile has none of its own.</summary>
        public static string? SteamId => ProfileRules.Find(SettingsStore.Data, Id)?.SteamAccount;

        private static string MakeFolder()
        {
            string folder = ProfileRules.Folder(Root, Id);
            try { Directory.CreateDirectory(folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { DebugLogger.Log($"[Profiles] no folder: {ex.GetType().Name}"); }
            return folder;
        }

        private static bool _deleting;

        /// <summary>
        /// Deletes what removed profiles left (their Steam sign-in among it), as they are removed and at each start until it
        /// worked. UI thread.
        /// </summary>
        public static async Task DeleteRemovedAsync()
        {
            if (_deleting || ProfileRules.ToDelete(SettingsStore.Data).Count == 0) return;
            _deleting = true;
            try
            {
                foreach (var id in ProfileRules.ToDelete(SettingsStore.Data))
                {
                    try { await Task.Run(() => ProfileRules.DeleteFolder(Root, id)); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        DebugLogger.Log($"[Profiles] a removed profile's files stay until the next start: {ex.GetType().Name}");
                        continue;
                    }
                    SettingsStore.Data.RemovedProfiles?.RemoveAll(x => x == id);
                }
                if (SettingsStore.Data.RemovedProfiles is { Count: 0 }) SettingsStore.Data.RemovedProfiles = null;
                SettingsStore.Save();
            }
            finally { _deleting = false; }
        }
    }
}
