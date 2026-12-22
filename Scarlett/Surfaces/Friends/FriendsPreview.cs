#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Scarlett.Surfaces
{
    /// <summary>
    /// Development only, Debug builds: invented friends for looking at the Friends tab, from the file dev-friends in
    /// LocalState (DevPreview.FriendsFile): <c>{ "linked": ["steam", "xbox"], "people": [{ "service": "steam", "name": "…",
    /// "online": true, "game": "…", "lastGame": "…", "hoursAgo": 3, "avatar": "…" }] }</c>. A service in "linked" counts
    /// as signed in; "people" may be empty. Read again at every refresh.
    /// </summary>
    internal static class FriendsPreview
    {
        public static (HashSet<FriendService> Linked, List<Person> People) Read(string file)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var linked = new HashSet<FriendService>();
            var people = new List<Person>();
            if (doc.RootElement.TryGetProperty("linked", out var services))
                foreach (var s in services.EnumerateArray())
                    if (Enum.TryParse<FriendService>(s.GetString(), ignoreCase: true, out var service)) linked.Add(service);
            if (doc.RootElement.TryGetProperty("people", out var list))
                foreach (var p in list.EnumerateArray())
                {
                    string? Text(string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                    if (!Enum.TryParse<FriendService>(Text("service"), ignoreCase: true, out var service) || Text("name") is not string person) continue;
                    people.Add(new Person(service, "demo-" + people.Count, person, Text("avatar"),
                        p.TryGetProperty("online", out var on) && on.ValueKind == JsonValueKind.True, Text("game"), Text("lastGame"),
                        p.TryGetProperty("hoursAgo", out var h) && h.TryGetDouble(out double hours) ? DateTimeOffset.UtcNow.AddHours(-hours) : null));
                }
            return (linked, people);
        }
    }
}
#endif
