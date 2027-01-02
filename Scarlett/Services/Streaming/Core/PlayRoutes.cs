using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.Services.Streaming
{
    /// <summary>Where a title is streamed from. Playing on this device isn't one: that is the game page's own copies, and comes first.</summary>
    public enum PlayRoute
    {
        /// <summary>Xbox Cloud Gaming: Microsoft's servers, through Xbox's own web player.</summary>
        XboxCloud,
        /// <summary>Remote play from the player's own Xbox console, through Xbox's own web player.</summary>
        XboxConsole,
    }

    /// <summary>How sure Scarlett is that a streaming route works for a title right now.</summary>
    public enum RouteReach
    {
        /// <summary>It may work: the player can try it (Play on… → Try anyway).</summary>
        Attemptable,
        /// <summary>
        /// Confirmed: the game is in the cloud catalog, or installed on a console that is on or can be woken. The game page
        /// offers it with one press.
        /// </summary>
        Detected,
    }

    /// <summary>
    /// One streaming route for one title: where it streams from (<see cref="TargetId"/>, shown as <see cref="TargetName"/>),
    /// how sure Scarlett is, and the Microsoft Store product to start there (<see cref="Product"/>; null when the route only
    /// opens the console).
    /// </summary>
    public sealed record StreamRoute(PlayRoute Kind, string TargetId, string TargetName, RouteReach Reach, string? Product = null)
    {
        /// <summary>The route's identity, kept per title as the one last used: "XboxConsole:F4000123".</summary>
        public string Id => $"{Kind}:{TargetId}";

        public bool Detected => Reach == RouteReach.Detected;
    }

    /// <summary>
    /// What streaming knows of a title, free of the library's and the Store's types: its name, the library keys of its copies
    /// ("steam:1030300"), the Microsoft Store product IDs of any Xbox copy or offer, and whether it is a game at all (apps
    /// and emulated games are never streamed).
    /// </summary>
    public sealed record StreamTitle(string Name, IReadOnlyList<string> GameKeys, IReadOnlyList<string> XboxProductIds, bool IsGame = true)
    {
        /// <summary>The game as the player's own consoles had it when last read (ConsoleGames); null when it isn't on one.</summary>
        public ConsoleGame? OnConsole { get; init; }

        /// <summary>The key a title's last-used route is kept under: its first library key, else its name.</summary>
        public string Key => GameKeys.Count > 0 ? GameKeys[0] : "name:" + StreamNames.Key(Name);

        public bool HasProduct(string? productId) =>
            productId != null && XboxProductIds.Contains(productId, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Titles compared across stores and devices by name: "Hades II" and "HADES II™" are the same game.</summary>
    public static class StreamNames
    {
        public static string Key(string? title) => title == null ? "" :
            new string(title.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

        public static bool Same(string? a, string? b)
        {
            var key = Key(a);
            return key.Length > 0 && key == Key(b);
        }
    }
}
