using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// Xbox's own web player, which streams both Xbox Cloud Gaming and remote play from the player's console. Scarlett opens
    /// it in a Microsoft Edge window of its own: a separate profile (so the Xbox sign-in in it stays, apart from the player's
    /// browser), as an app window (no tabs or address bar), full screen.
    /// </summary>
    public static class XboxWebPlayer
    {
        /// <summary>Remote play from the player's own console, in the browser: the address Xbox gives for it, in the player's language.</summary>
        public static string RemotePlayUrl(string? language) => $"https://www.xbox.com/{Locale(language)}remoteplay";

        private const string ProfileSwitch = "--user-data-dir=";

        /// <summary>
        /// A cloud game's page that starts it: xbox.com/play/launch/&lt;slug&gt;/&lt;product ID&gt;. The product ID picks the
        /// game; the slug is only for people, so one made from the title does.
        /// </summary>
        public static string CloudLaunchUrl(string productId, string? title, string? language) =>
            $"https://www.xbox.com/{Locale(language)}play/launch/{Slug(title)}/{Uri.EscapeDataString(productId.Trim().ToUpperInvariant())}";

        /// <summary>
        /// The language as Xbox's addresses have it, "en-US/". Without one Xbox goes by where the network is, not by the
        /// language of Windows; one it doesn't have counts as none, and so does one with no country.
        /// </summary>
        private static string Locale(string? language) =>
            language?.Split('-') is { Length: > 1 } parts && parts[0].Length == 2 && parts[^1].Length == 2 && parts.All(p => p.All(char.IsAsciiLetter))
                ? $"{parts[0].ToLowerInvariant()}-{parts[^1].ToUpperInvariant()}/" : "";

        /// <summary>"Forza Horizon 5: Premium" → "forza-horizon-5-premium"; "game" when nothing is left.</summary>
        public static string Slug(string? title)
        {
            var sb = new StringBuilder();
            foreach (var c in (title ?? "").ToLowerInvariant())
            {
                if (c is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(c);
                else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
            }
            var slug = sb.ToString().TrimEnd('-');
            return slug.Length > 0 ? slug : "game";
        }

        /// <summary>
        /// Edge's arguments for the player: its own profile folder, an app window on the URL, full screen, and gone once that
        /// window is closed (Edge can otherwise go on in the background). No offer to translate the page: it covers the
        /// player and can't be closed with a controller.
        /// </summary>
        public static string EdgeArguments(string url, string profileDir) =>
            $"{ProfileSwitch}{Quote(profileDir)} --app={Quote(url)} --start-fullscreen --no-first-run --no-default-browser-check "
            + "--disable-background-mode --disable-features=Translate,msEdgeTranslate --autoplay-policy=no-user-gesture-required";

        /// <summary>
        /// Whether a program with this command line runs on Scarlett's own profile: what tells the stream's Edge from the
        /// player's, which is the same program. Edge hands the profile on to its helper processes in the same way.
        /// </summary>
        public static bool UsesProfile(string? commandLine, string profileDir)
        {
            if (commandLine == null || profileDir.Length == 0) return false;
            var argument = Arguments(commandLine).FirstOrDefault(a => a.StartsWith(ProfileSwitch, StringComparison.OrdinalIgnoreCase));
            return argument != null && string.Equals(Folder(argument[ProfileSwitch.Length..]), Folder(profileDir), StringComparison.OrdinalIgnoreCase);
        }

        private static string Folder(string path) => path.Replace('/', '\\').TrimEnd('\\');

        /// <summary>A command line's arguments as Windows' parser reads them (<see cref="Quote"/> backwards).</summary>
        private static List<string> Arguments(string commandLine)
        {
            var list = new List<string>();
            var sb = new StringBuilder();
            bool quoted = false, any = false;
            for (int i = 0; i < commandLine.Length; i++)
            {
                char c = commandLine[i];
                if (c == '\\')
                {
                    int slashes = 1;
                    while (i + 1 < commandLine.Length && commandLine[i + 1] == '\\') { slashes++; i++; }
                    any = true;
                    if (i + 1 >= commandLine.Length || commandLine[i + 1] != '"') { sb.Append('\\', slashes); continue; }
                    sb.Append('\\', slashes / 2);
                    if (slashes % 2 == 1) { sb.Append('"'); i++; }
                }
                else if (c == '"') { quoted = !quoted; any = true; }
                else if (!quoted && c is ' ' or '\t')
                {
                    if (any) list.Add(sb.ToString());
                    sb.Clear();
                    any = false;
                }
                else { sb.Append(c); any = true; }
            }
            if (any) list.Add(sb.ToString());
            return list;
        }

        /// <summary>A command-line argument in double quotes, as Windows' parser reads it (backslashes before a quote doubled).</summary>
        public static string Quote(string value)
        {
            var sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (var c in value)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') { sb.Append('\\', slashes * 2 + 1).Append('"'); slashes = 0; continue; }
                sb.Append('\\', slashes).Append(c);
                slashes = 0;
            }
            return sb.Append('\\', slashes * 2).Append('"').ToString();
        }
    }

    /// <summary>
    /// Xbox Cloud Gaming: which games stream from Microsoft's servers. The cloud catalog is one of Game Pass's lists on
    /// catalog.gamepass.com; a game is in it by its Microsoft Store product ID. It is per country, and empty where cloud
    /// gaming isn't offered.
    /// </summary>
    public static class XboxCloudCatalog
    {
        /// <summary>Game Pass's list of the games that stream.</summary>
        public const string CloudListId = "29a81209-df6f-41fd-a528-2ae6b91f719c";

        public const string TargetId = "cloud";

        /// <summary>
        /// The product IDs in a catalog.gamepass.com list ("sigl"): an array whose first entry describes the list and whose
        /// others are {"id": "9N..."}. Null for anything that isn't one, so an error page doesn't pass for an empty list.
        /// </summary>
        public static HashSet<string>? ParseList(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
                var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in doc.RootElement.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                        && id.GetString() is { Length: > 0 } s)
                        ids.Add(s.Trim().ToUpperInvariant());
                return ids;
            }
            catch (JsonException) { return null; }
        }

        /// <summary>
        /// The cloud route for a title: detected when one of its product IDs is in the cloud catalog; worth trying when it has
        /// an Xbox product that isn't (some games stream when you own them, without being in Game Pass); none without one.
        /// </summary>
        /// <param name="cloud">
        /// Null while the catalog isn't known: worth trying. Empty is an answer: cloud gaming isn't offered in the player's
        /// country, so there is no route.
        /// </param>
        public static IEnumerable<StreamRoute> Routes(StreamTitle title, IReadOnlySet<string>? cloud, string targetName)
        {
            if (!title.IsGame || title.XboxProductIds.Count == 0 || cloud is { Count: 0 }) yield break;
            var listed = cloud == null ? null : title.XboxProductIds.FirstOrDefault(cloud.Contains);
            yield return new StreamRoute(PlayRoute.XboxCloud, TargetId, targetName,
                listed != null ? RouteReach.Detected : RouteReach.Attemptable, listed ?? title.XboxProductIds[0]);
        }
    }

    /// <summary>What remote play can do with a console now.</summary>
    public enum XboxConsoleState
    {
        On,
        /// <summary>In Sleep mode with remote features on: Scarlett can wake it.</summary>
        Asleep,
        /// <summary>Shut down (or updating): it can't be woken.</summary>
        Off,
        /// <summary>Remote features are off in its settings.</summary>
        RemoteFeaturesOff,
    }

    /// <summary>A console on the player's Xbox account, as xccs.xboxlive.com lists it.</summary>
    public sealed record XboxConsole(string Id, string Name, string ConsoleType, string PowerState, bool RemoteManagement, bool Streaming)
    {
        public XboxConsoleState State => !Streaming ? XboxConsoleState.RemoteFeaturesOff
            : PowerState.Equals("On", StringComparison.OrdinalIgnoreCase) ? XboxConsoleState.On
            : PowerState.Equals("ConnectedStandby", StringComparison.OrdinalIgnoreCase) && RemoteManagement ? XboxConsoleState.Asleep
            : XboxConsoleState.Off;

        /// <summary>Remote play can reach it now: it is on, or can be woken.</summary>
        public bool Reachable => State is XboxConsoleState.On or XboxConsoleState.Asleep;

        /// <summary>"Xbox Series X" from "XboxSeriesX".</summary>
        public string Model => ConsoleType switch
        {
            "XboxSeriesX" => "Xbox Series X",
            "XboxSeriesS" => "Xbox Series S",
            "XboxOneX" => "Xbox One X",
            "XboxOneS" or "XboxOneSDigital" => "Xbox One S",
            "XboxOne" => "Xbox One",
            _ => "Xbox",
        };
    }

    /// <summary>A game or app installed on a console.</summary>
    public sealed record XboxInstalledApp(string? ProductId, string? Name, bool IsGame);

    /// <summary>The consoles on the player's account and what each has installed, by console ID.</summary>
    public sealed record XboxConsoles(IReadOnlyList<XboxConsole> List, IReadOnlyDictionary<string, IReadOnlyList<XboxInstalledApp>> Installed);

    /// <summary>
    /// Remote play from the player's own Xbox: the consoles on their account and what each has installed, from the Xbox
    /// remote-management service (xccs.xboxlive.com, which the Xbox app uses), read with the Xbox sign-in Scarlett already
    /// has. The same service wakes a console and starts a game on it. It isn't a documented service and may stop answering:
    /// remote play then still opens in the browser (<see cref="WebTargetId"/>), which Microsoft supports.
    /// </summary>
    public static class XboxConsoleRemote
    {
        public const string Service = "https://xccs.xboxlive.com";
        public const string DevicesPath = "/lists/devices?queryCurrentDevice=false&includeStorageDevices=false";
        public const string CommandsPath = "/commands";
        public static string InstalledPath(string consoleId) => "/lists/installedApps?deviceId=" + Uri.EscapeDataString(consoleId);

        /// <summary>The target of the route that only opens Xbox's remote play page, where the player picks the console.</summary>
        public const string WebTargetId = "web";

        /// <summary>The service's headers besides the authorization.</summary>
        public static readonly (string Name, string Value)[] Headers = { ("x-xbl-contract-version", "4"), ("skillplatform", "RemoteManagement") };

        /// <summary>The consoles in the service's answer; null when it isn't one, so a failure doesn't pass for "no consoles".</summary>
        public static IReadOnlyList<XboxConsole>? ParseConsoles(string json) => Results(json)?
            .Where(c => !string.IsNullOrEmpty(Str(c, "id")))
            .Select(c => new XboxConsole(Str(c, "id")!, Str(c, "name") ?? "Xbox", Str(c, "consoleType") ?? "", Str(c, "powerState") ?? "Unknown",
                Bool(c, "remoteManagementEnabled"), Bool(c, "consoleStreamingEnabled")))
            .ToArray();

        /// <summary>What a console has installed; null when the answer isn't a list, so a failure doesn't pass for an empty console.</summary>
        public static IReadOnlyList<XboxInstalledApp>? ParseInstalled(string json) => Results(json)?
            .Select(a => new XboxInstalledApp(Str(a, "oneStoreProductId")?.ToUpperInvariant(), Str(a, "name"),
                Bool(a, "isGame") || string.Equals(Str(a, "contentType"), "Game", StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        /// <summary>
        /// Whether a console's list of what it has installed counts: an empty one from a console that isn't on is taken as no
        /// answer, so its games aren't dropped from the Library for it.
        /// </summary>
        public static bool Tells(XboxConsole console, IReadOnlyList<XboxInstalledApp>? installed) =>
            installed != null && (installed.Count > 0 || console.State == XboxConsoleState.On);

        public static string Wake(string consoleId, string sessionId) => Command(consoleId, "Power", "WakeUp", sessionId, new());

        public static string StartGame(string consoleId, string productId, string sessionId) =>
            Command(consoleId, "Shell", "ActivateApplicationWithOneStoreProductId", sessionId, new() { ["oneStoreProductId"] = productId });

        /// <summary>A one-shot command to a console, as the service takes it.</summary>
        private static string Command(string consoleId, string type, string command, string sessionId, Dictionary<string, string> parameters) =>
            JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["destination"] = "Xbox",
                ["type"] = type,
                ["command"] = command,
                ["sessionId"] = sessionId,
                ["sourceId"] = "com.microsoft.smartglass",
                ["parameters"] = new[] { parameters },
                ["linkedXboxId"] = consoleId,
            });

        /// <summary>
        /// The routes from the player's consoles for a title. Installed there (by product ID, or by name for a game whose copy
        /// here is from another store): detected when the console can be reached now, worth trying when it can't. Not
        /// installed, but an Xbox game: worth trying (remote play opens the console's Home). Neither: none.
        /// </summary>
        /// <param name="consoles">Null when the consoles aren't known (signed out, or the service didn't answer): an Xbox game then has the one route that opens the remote play page.</param>
        /// <param name="webName">That route's name.</param>
        public static IEnumerable<StreamRoute> Routes(StreamTitle title, XboxConsoles? consoles, string webName)
        {
            if (!title.IsGame) yield break;
            if (consoles == null)
            {
                // The Library may know from last time which consoles have it: they are asked again as the stream starts.
                if (title.OnConsole is { Consoles.Count: > 0 } kept)
                    foreach (var console in kept.Consoles)
                        yield return new StreamRoute(PlayRoute.XboxConsole, console.Id, console.Name, RouteReach.Attemptable, kept.Item.Id.Length > 0 ? kept.Item.Id : null);
                else if (title.XboxProductIds.Count > 0) yield return new StreamRoute(PlayRoute.XboxConsole, WebTargetId, webName, RouteReach.Attemptable);
                yield break;
            }
            foreach (var console in consoles.List)
            {
                var apps = consoles.Installed.GetValueOrDefault(console.Id) ?? [];
                var app = apps.FirstOrDefault(x => title.HasProduct(x.ProductId))
                          ?? apps.FirstOrDefault(x => x.IsGame && StreamNames.Same(x.Name, title.Name))
                          ?? OnConsole(title.OnConsole, console.Id, consoles.Installed.ContainsKey(console.Id) ? apps : null);
                if (app != null || title.XboxProductIds.Count > 0)
                    yield return new StreamRoute(PlayRoute.XboxConsole, console.Id, console.Name,
                        app != null && console.Reachable ? RouteReach.Detected : RouteReach.Attemptable, app?.ProductId);
            }
        }

        /// <summary>
        /// The title's copy on a console as the Library has it, where neither its product nor its name here finds it: the
        /// console calls it something else. From the kept list while the console's own (<paramref name="apps"/>) wasn't answered.
        /// </summary>
        private static XboxInstalledApp? OnConsole(ConsoleGame? game, string consoleId, IReadOnlyList<XboxInstalledApp>? apps)
        {
            if (game == null || !game.Consoles.Any(c => c.Id == consoleId)) return null;
            string? product = game.Item.Id.Length > 0 ? game.Item.Id : null;
            if (apps == null) return new XboxInstalledApp(product, game.ConsoleName, true);
            return apps.FirstOrDefault(x => x.IsGame && (product != null
                ? string.Equals(x.ProductId, product, StringComparison.OrdinalIgnoreCase) : StreamNames.Same(x.Name, game.ConsoleName)));
        }

        private static IReadOnlyList<JsonElement>? Results(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("result", out var result)
                    || result.ValueKind != JsonValueKind.Array) return null;
                return result.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Select(e => e.Clone()).ToArray();
            }
            catch (JsonException) { return null; }
        }

        private static string? Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    }
}
