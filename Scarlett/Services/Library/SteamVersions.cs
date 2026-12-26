using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Scarlett.Services.Library
{
    /// <summary>One entry of a Steam app's launch list for Windows, as Steam's cache keeps it.</summary>
    /// <param name="Index">Its place in the whole list, entries for other systems included: what Steam's link counts by.</param>
    /// <param name="Branches">The beta branches it is for, null for every branch.</param>
    /// <param name="Unsure">It has a condition Scarlett can't check (a DLC the player must own).</param>
    internal sealed record SteamLaunchEntry(int Index, string? Type, string Program, string Arguments, string? Description,
        IReadOnlyDictionary<string, string>? Localized, string? Branches, bool Unsure);

    /// <summary>A version of a game the player can choose ("Single-Player", "Batman: Arkham Origins Online").</summary>
    /// <param name="Id">What the choice is kept as: the program and its arguments, as places in the list change.</param>
    internal sealed record SteamVersion(string Id, string Label, int Index, string? Type);

    /// <summary>What starting a Steam game asks.</summary>
    /// <param name="Choices">The versions Scarlett can ask about itself; none when there is one, or when Steam has to ask.</param>
    /// <param name="SteamAsks">There is more than one, but Scarlett can't tell them apart or can't say which apply: Steam's own window asks.</param>
    internal sealed record SteamVersionQuestion(IReadOnlyList<SteamVersion> Choices, bool SteamAsks)
    {
        public static readonly SteamVersionQuestion None = new(Array.Empty<SteamVersion>(), false);
        public bool Asks => Choices.Count > 1;
    }

    /// <summary>
    /// Some Steam games come in more than one version (single-player and online, DirectX 11 and 12, with or without mods),
    /// and Steam asks which in a window of its own at every start. Scarlett asks instead, from the list in Steam's cache
    /// (config → launch in appinfo.vdf), and starts the one picked with a link that names it.
    /// </summary>
    internal static class SteamVersions
    {
        /// <summary>The conditions of an entry this knows; any other makes the entry <see cref="SteamLaunchEntry.Unsure"/>.</summary>
        private static readonly HashSet<string> KnownConditions = new(StringComparer.OrdinalIgnoreCase) { "oslist", "osarch", "betakey", "realm" };

        /// <summary>
        /// The app's entries that could start on this PC, whatever its branch; null when there is no more than one, which is
        /// most apps, so nothing is kept for them.
        /// </summary>
        public static IReadOnlyList<SteamLaunchEntry>? FromAppInfo(Dictionary<string, object>? appInfo)
        {
            if ((appInfo?.GetValueOrDefault("config") as Dictionary<string, object>)?.GetValueOrDefault("launch") is not Dictionary<string, object> launch
                || launch.Count < 2) return null;
            var entries = new List<SteamLaunchEntry>();
            int index = -1;
            foreach (var value in launch.Values)
            {
                index++;
                if (value is not Dictionary<string, object> entry || Text(entry, "executable") is not { } program) continue;
                var conditions = entry.GetValueOrDefault("config") as Dictionary<string, object>;
                if (Text(conditions, "oslist") is { } systems && !Words(systems).Contains("windows", StringComparer.OrdinalIgnoreCase)) continue;
                if (Text(conditions, "osarch") == "32") continue; // for 32-bit Windows only
                if (Text(conditions, "realm") is { } realms && !Words(realms).Contains("steamglobal", StringComparer.OrdinalIgnoreCase)) continue;
                entries.Add(new SteamLaunchEntry(index, Text(entry, "type"), program, Text(entry, "arguments") ?? "", Text(entry, "description"),
                    Texts(entry.GetValueOrDefault("description_loc")), Text(conditions, "betakey"),
                    conditions?.Keys.Any(k => !KnownConditions.Contains(k)) == true));
            }
            return entries.Count > 1 ? entries : null;
        }

        /// <summary>What to ask before the game starts.</summary>
        /// <param name="branch">The beta branch the game is on, null or empty for none.</param>
        /// <param name="language">Steam's code for the language in use.</param>
        public static SteamVersionQuestion Ask(IReadOnlyList<SteamLaunchEntry>? entries, string? branch, string? language, string gameName)
        {
            var here = entries?.Where(e => ForBranch(e.Branches, branch)).ToList();
            if (here == null || here.Count < 2) return SteamVersionQuestion.None;
            var choices = new List<SteamVersion>();
            foreach (var e in here)
            {
                // Only what the player can tell apart, and Scarlett can be sure Steam would offer.
                if (e.Unsure || Label(e, language, gameName) is not { } label
                    || choices.Any(c => c.Label.Equals(label, StringComparison.CurrentCultureIgnoreCase)))
                    return new SteamVersionQuestion(Array.Empty<SteamVersion>(), SteamAsks: true);
                choices.Add(new SteamVersion($"{e.Program}|{e.Arguments}", label, e.Index, e.Type));
            }
            return new SteamVersionQuestion(choices, SteamAsks: false);
        }

        /// <summary>
        /// Steam's link that starts one version: the entry by its place in the list. Valve doesn't describe this form (it is
        /// known from players, who report that any word can stand before the place); an entry of the types option1, option2…
        /// also has a link by its type, so its type is the word used, and the link means the same either way.
        /// </summary>
        public static string Link(uint appId, SteamVersion version)
        {
            string word = version.Type is { } type && type.StartsWith("option", StringComparison.OrdinalIgnoreCase) && type.All(char.IsAsciiLetterOrDigit)
                ? type.ToLowerInvariant() : "version";
            return string.Create(CultureInfo.InvariantCulture, $"steam://launch/{appId}/{word}/{version.Index}");
        }

        /// <summary>The beta branch an appmanifest says the game is on, null for none.</summary>
        public static string? Branch(VdfNode? manifest) =>
            manifest?.Child("UserConfig")?.Get("BetaKey") is { Length: > 0 } branch && !IsPublic(branch) ? branch : null;

        private static bool IsPublic(string branch) =>
            branch.Equals("public", StringComparison.OrdinalIgnoreCase) || branch.Equals("default", StringComparison.OrdinalIgnoreCase);

        private static bool ForBranch(string? branches, string? branch)
        {
            if (branches == null) return true;
            return Words(branches).Any(b => string.IsNullOrEmpty(branch) ? IsPublic(b) : b.Equals(branch, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The game's own entry often has no words, or only "Launch": it goes by the game's name. Any other without words has none.</summary>
        private static string? Label(SteamLaunchEntry e, string? language, string gameName)
        {
            var label = (language != null ? e.Localized?.GetValueOrDefault(language) : null) ?? e.Description ?? e.Localized?.GetValueOrDefault("english");
            if (!string.IsNullOrWhiteSpace(label) && !label.Trim().Equals("Launch", StringComparison.OrdinalIgnoreCase)) return label.Trim();
            return e.Type is null or "none" or "default" ? gameName : null;
        }

        private static string[] Words(string text) => text.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);

        private static string? Text(Dictionary<string, object>? node, string key) =>
            node?.GetValueOrDefault(key) is { } value and not Dictionary<string, object>
            && Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() is { Length: > 0 } text ? text : null;

        private static IReadOnlyDictionary<string, string>? Texts(object? node)
        {
            if (node is not Dictionary<string, object> raw) return null;
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (language, value) in raw)
                if (value is string text && !string.IsNullOrWhiteSpace(text)) map[language] = text;
            return map.Count > 0 ? map : null;
        }
    }
}
