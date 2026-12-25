using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// What Steam keeps for one account on this PC (userdata\&lt;account&gt;\config\localconfig.vdf): time played and when each
    /// app was last played, by that account alone. Reads text only: linked into the tests.
    /// </summary>
    internal static class SteamLocalConfig
    {
        public static string PathFor(string steam, uint account) =>
            Path.Combine(steam, "userdata", account.ToString(CultureInfo.InvariantCulture), "config", "localconfig.vdf");

        /// <summary>The account's apps, or null when the file has none (it is being written).</summary>
        public static VdfNode? Apps(string text) =>
            VdfNode.Parse(text).Child("UserLocalConfigStore")?.Child("Software")?.Child("Valve")?.Child("Steam")?.Child("apps");

        /// <summary>When the account last played each app (app id → Unix seconds), or null when the file has no apps.</summary>
        public static Dictionary<string, long>? LastPlayed(string text)
        {
            if (Apps(text) is not { } apps) return null;
            var times = new Dictionary<string, long>();
            foreach (var (id, app) in apps.Children)
                if (long.TryParse(app.Get("LastPlayed"), NumberStyles.None, CultureInfo.InvariantCulture, out long at) && at > 0) times[id] = at;
            return times;
        }
    }
}
