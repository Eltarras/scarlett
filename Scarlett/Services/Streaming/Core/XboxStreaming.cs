using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// Xbox's own web player (xbox.com/play), which streams both Xbox Cloud Gaming and remote play from the player's
    /// console. Scarlett opens it in a Microsoft Edge window of its own: a separate profile (so the Xbox sign-in in it
    /// stays, apart from the player's browser), as an app window (no tabs or address bar), full screen. Edge's process
    /// owns that window, so Scarlett's launch, in-game menu and return to Home treat it as they treat a game.
    /// </summary>
    public static class XboxWebPlayer
    {
        /// <summary>Remote play from the player's own console, in the browser (Xbox's announced address for it).</summary>
        public const string RemotePlayUrl = "https://www.xbox.com/remoteplay";

        /// <summary>
        /// A cloud game's page that starts it: xbox.com/play/launch/&lt;slug&gt;/&lt;product ID&gt;. The product ID picks the
        /// game; the slug is only for people, so one made from the title does.
        /// </summary>
        public static string CloudLaunchUrl(string productId, string? title) =>
            $"https://www.xbox.com/play/launch/{Slug(title)}/{Uri.EscapeDataString(productId.Trim().ToUpperInvariant())}";

        /// <summary>"Forza Horizon 5: Premium" → "forza-horizon-5-premium"; "game" when nothing is left.</summary>
        public static string Slug(string? title)
        {
            var sb = new StringBuilder();
            bool dash = false;
            foreach (var c in (title ?? "").ToLowerInvariant())
            {
                if (c is >= 'a' and <= 'z' or >= '0' and <= '9') { sb.Append(c); dash = false; }
                else if (!dash && sb.Length > 0) { sb.Append('-'); dash = true; }
            }
            var slug = sb.ToString().TrimEnd('-');
            return slug.Length > 0 ? slug : "game";
        }

        /// <summary>Edge's arguments for the player: its own profile folder, an app window on the URL, full screen.</summary>
        public static string EdgeArguments(string url, string profileDir) =>
            $"--user-data-dir={Quote(profileDir)} --app={Quote(url)} --start-fullscreen --no-first-run --no-default-browser-check "
            + "--autoplay-policy=no-user-gesture-required";

        /// <summary>A command-line argument in double quotes, as Windows' parser reads it (backslashes before a quote doubled).</summary>
        public static string Quote(string value)
        {
            var sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (var c in value)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') { sb.Append('\\', slashes * 2 + 1); sb.Append('"'); slashes = 0; continue; }
                sb.Append('\\', slashes);
                slashes = 0;
                sb.Append(c);
            }
            sb.Append('\\', slashes * 2);
            return sb.Append('"').ToString();
        }
    }

    /// <summary>
    /// Xbox Cloud Gaming: which games stream from Microsoft's servers. The cloud catalog is one of Game Pass's lists on
    /// catalog.gamepass.com, read as StoreCatalog reads the PC list; a game is in it by its Microsoft Store product ID.
    /// </summary>
    public static class XboxCloudCatalog
    {
        /// <summary>Game Pass's "cloud games" list. To check on a device: the log says how many games it lists.</summary>
        public const string CloudListId = "29a81209-df6f-41fd-a528-2ae6b91f719c";

        public const string TargetId = "cloud";

        /// <summary>
        /// The product IDs in a catalog.gamepass.com list ("sigl"): an array whose first entry describes the list and whose
        /// others are {"id": "9N..."}. Upper case, as the Microsoft Store writes them. Anything else gives none.
        /// </summary>
        public static HashSet<string> ParseList(string json)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return ids;
                foreach (var e in doc.RootElement.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                        && id.GetString() is { Length: > 0 } s)
                        ids.Add(s.Trim().ToUpperInvariant());
            }
            catch (JsonException) { }
            return ids;
        }

        /// <summary>
        /// The cloud route for a title: detected when one of its product IDs is in the cloud catalog; worth trying when it has
        /// an Xbox product that isn't (Game Pass Ultimate streams some games you own that aren't in Game Pass); none for a
        /// title with no Xbox product, or when cloud gaming is turned off.
        /// </summary>
        public static IEnumerable<StreamRoute> Routes(StreamTitle title, IReadOnlySet<string> cloud, bool enabled, string targetName)
        {
            if (!enabled || !title.IsGame || title.XboxProductIds.Count == 0) yield break;
            var inCloud = title.XboxProductIds.FirstOrDefault(cloud.Contains);
            yield return inCloud != null
                ? new StreamRoute(PlayRoute.XboxCloud, TargetId, targetName, RouteReach.Detected, inCloud.ToUpperInvariant())
                : new StreamRoute(PlayRoute.XboxCloud, TargetId, targetName, RouteReach.Attemptable, title.XboxProductIds[0].ToUpperInvariant());
        }
    }

    /// <summary>A console on the player's Xbox account, as xccs.xboxlive.com lists it.</summary>
    public sealed record XboxConsole(string Id, string Name, string ConsoleType, string PowerState, bool RemoteManagement, bool Streaming)
    {
        /// <summary>On, or asleep in Sleep mode (which a remote wake can wake); not shut down or updating.</summary>
        public bool Awake => PowerState.Equals("On", StringComparison.OrdinalIgnoreCase);

        public bool Wakeable => PowerState.Equals("ConnectedStandby", StringComparison.OrdinalIgnoreCase) && RemoteManagement;

        /// <summary>Remote play can reach it now: streaming is on, and it is on or can be woken.</summary>
        public bool Reachable => Streaming && (Awake || Wakeable);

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

    /// <summary>
    /// Remote play from the player's own Xbox: the consoles on their account and what each has installed, from the Xbox
    /// remote-management service (xccs.xboxlive.com, which the Xbox app uses to manage consoles), read with the Xbox sign-in
    /// Scarlett already has for friends and achievements. The same service wakes a console and starts a game on it.
    /// </summary>
    public static class XboxConsoleRemote
    {
        public const string Service = "https://xccs.xboxlive.com";
        public const string DevicesPath = "/lists/devices?queryCurrentDevice=false&includeStorageDevices=false";
        public static string InstalledPath(string consoleId) => "/lists/installedApps?deviceId=" + Uri.EscapeDataString(consoleId);
        public const string CommandsPath = "/commands";

        /// <summary>The service's headers besides the authorization.</summary>
        public static readonly (string Name, string Value)[] Headers = { ("x-xbl-contract-version", "4"), ("skillplatform", "RemoteManagement") };

        public static IReadOnlyList<XboxConsole> ParseConsoles(string json)
        {
            var list = new List<XboxConsole>();
            foreach (var c in Results(json))
            {
                string? id = Str(c, "id");
                if (string.IsNullOrEmpty(id)) continue;
                list.Add(new XboxConsole(id, Str(c, "name") ?? "Xbox", Str(c, "consoleType") ?? "", Str(c, "powerState") ?? "Unknown",
                    Bool(c, "remoteManagementEnabled"), Bool(c, "consoleStreamingEnabled")));
            }
            return list;
        }

        public static IReadOnlyList<XboxInstalledApp> ParseInstalled(string json) => Results(json)
            .Select(a => new XboxInstalledApp(Str(a, "oneStoreProductId")?.ToUpperInvariant(), Str(a, "name"),
                Bool(a, "isGame") || string.Equals(Str(a, "contentType"), "Game", StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        /// <summary>A one-shot command to a console ("Power"/"WakeUp", "Shell"/"ActivateApplicationWithOneStoreProductId").</summary>
        public static string Command(string consoleId, string type, string command, string sessionId, IReadOnlyDictionary<string, string>? parameter = null)
        {
            var body = new Dictionary<string, object?>
            {
                ["destination"] = "Xbox",
                ["type"] = type,
                ["command"] = command,
                ["sessionId"] = sessionId,
                ["sourceId"] = "com.microsoft.smartglass",
                ["parameters"] = new[] { parameter ?? new Dictionary<string, string>() },
                ["linkedXboxId"] = consoleId,
            };
            return JsonSerializer.Serialize(body);
        }

        public static string Wake(string consoleId, string sessionId) => Command(consoleId, "Power", "WakeUp", sessionId);

        public static string StartGame(string consoleId, string productId, string sessionId) =>
            Command(consoleId, "Shell", "ActivateApplicationWithOneStoreProductId", sessionId,
                new Dictionary<string, string> { ["oneStoreProductId"] = productId });

        /// <summary>
        /// A console's route for a title. Installed there (by product ID, or by name for a game whose copy here is from
        /// another store): detected when the console can be reached now, worth trying when it can't. Not installed, but an
        /// Xbox game: worth trying (remote play opens the console's Home). Neither: none. Consoles without remote play on
        /// are left out.
        /// </summary>
        public static IEnumerable<StreamRoute> Routes(StreamTitle title, IReadOnlyList<XboxConsole> consoles,
            IReadOnlyDictionary<string, IReadOnlyList<XboxInstalledApp>> installed, bool enabled)
        {
            if (!enabled || !title.IsGame) yield break;
            foreach (var console in consoles)
            {
                if (!console.Streaming) continue;
                var apps = installed.TryGetValue(console.Id, out var a) ? a : Array.Empty<XboxInstalledApp>();
                var app = apps.FirstOrDefault(x => title.HasProduct(x.ProductId))
                          ?? apps.FirstOrDefault(x => x.IsGame && StreamNames.Same(x.Name, title.Name));
                if (app != null)
                    yield return new StreamRoute(PlayRoute.XboxConsole, console.Id, console.Name,
                        console.Reachable ? RouteReach.Detected : RouteReach.Attemptable, app.ProductId);
                else if (title.XboxProductIds.Count > 0)
                    yield return new StreamRoute(PlayRoute.XboxConsole, console.Id, console.Name, RouteReach.Attemptable, null);
            }
        }

        private static IEnumerable<JsonElement> Results(string json)
        {
            JsonDocument doc;
            try { doc = JsonDocument.Parse(json); }
            catch (JsonException) { yield break; }
            using (doc)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("result", out var result)
                    || result.ValueKind != JsonValueKind.Array) yield break;
                foreach (var e in result.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.Object) yield return e.Clone();
            }
        }

        private static string? Str(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    }
}
