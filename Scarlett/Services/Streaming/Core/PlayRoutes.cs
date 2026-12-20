using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// A way to play a title: on this device, or streamed from somewhere else. Local is never a <see cref="StreamRoute"/>:
    /// it is the game page's own copies, and it always comes first.
    /// </summary>
    public enum PlayRoute
    {
        Local,
        /// <summary>Xbox Cloud Gaming: Microsoft's servers, through Xbox's own web player.</summary>
        XboxCloud,
        /// <summary>Remote play from the player's own Xbox console, through Xbox's own web player.</summary>
        XboxConsole,
        /// <summary>Remote play from the player's own PS4 or PS5, through chiaki-ng (a separate download).</summary>
        PlayStation,
        /// <summary>A gaming PC running Scarlett Host.</summary>
        PcHost,
    }

    /// <summary>How sure Scarlett is that a streaming route works for a title right now.</summary>
    public enum RouteReach
    {
        /// <summary>It may work: the player can try it (Play on… → Try anyway), and the attempt wakes or reaches the target.</summary>
        Attemptable,
        /// <summary>
        /// Confirmed: the target answers and has the game (installed on the console or the host, in the cloud catalog). The
        /// game page offers it with one press.
        /// </summary>
        Detected,
    }

    /// <summary>
    /// One streaming route for one title: where it streams from (<see cref="TargetId"/>, shown as <see cref="TargetName"/>),
    /// how sure Scarlett is, and what the provider needs to start the title there (<see cref="TitleRef"/>: a Microsoft
    /// Store product ID, a PlayStation title ID, a host's game key; null when the target only opens its home screen).
    /// </summary>
    public sealed record StreamRoute(PlayRoute Kind, string TargetId, string TargetName, RouteReach Reach, string? TitleRef = null)
    {
        /// <summary>The route's identity, kept per title as the one last used: "XboxConsole:F4000123".</summary>
        public string Id => $"{Kind}:{TargetId}";

        public bool Detected => Reach == RouteReach.Detected;
    }

    /// <summary>
    /// What the streaming providers know of a title, free of the library's and the store's types so the matching can be
    /// tested: its name, the library keys of its copies here ("steam:1030300"), the Microsoft Store product IDs of any
    /// Xbox copy or offer, and whether it is a game at all (apps and emulated games are never streamed).
    /// </summary>
    public sealed record StreamTitle(string Name, IReadOnlyList<string> GameKeys, IReadOnlyList<string> XboxProductIds, bool IsGame = true)
    {
        public string NameKey { get; } = StreamNames.Key(Name);

        /// <summary>The key a title's last-used route is kept under: its first library key, else its name.</summary>
        public string Key => GameKeys.Count > 0 ? GameKeys[0] : "name:" + NameKey;

        public bool HasProduct(string? productId) =>
            productId != null && XboxProductIds.Any(p => string.Equals(p, productId, StringComparison.OrdinalIgnoreCase));

        public bool HasKey(string? key) => key != null && GameKeys.Any(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Titles compared across stores and devices by name: "Hades II" and "HADES II™" are the same game.</summary>
    public static class StreamNames
    {
        public static string Key(string? title) => title == null ? "" :
            new string(title.ToLowerInvariant().Replace("™", "").Replace("®", "").Where(char.IsLetterOrDigit).ToArray());

        public static bool Same(string? a, string? b)
        {
            var ka = Key(a);
            return ka.Length > 0 && ka == Key(b);
        }
    }
}

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// scarlett://play/&lt;game key&gt;: how Scarlett Host has Scarlett start a library game on the PC it runs on, for a
    /// handheld streaming from it. The key is a library key ("steam:1030300"), written as is or escaped.
    /// </summary>
    public static class StreamLinks
    {
        public static string PlayLink(string key) => "scarlett://play/" + Uri.EscapeDataString(key);

        /// <summary>The game key a link asks to play, or null for any other link (or a key that can't be one).</summary>
        public static string? PlayKey(Uri? uri)
        {
            if (uri == null || !uri.Scheme.Equals("scarlett", StringComparison.OrdinalIgnoreCase)
                || !uri.Host.Equals("play", StringComparison.OrdinalIgnoreCase)) return null;
            var key = Uri.UnescapeDataString(uri.AbsolutePath.Trim('/'));
            return key.Length is > 0 and <= 200 && key.All(c => char.IsAsciiLetterOrDigit(c) || c is ':' or '.' or '_' or '-' or ' ')
                ? key : null;
        }
    }
}
