using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// A PC the player paired with, as the settings keep it (its token is in Windows' Credential Locker, its games in files
    /// of their own). Never changed, only replaced: other threads read it.
    /// </summary>
    public sealed record PairedHost
    {
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        /// <summary>Where it answered last. It may have moved since: then it is searched for by its ID.</summary>
        public string Address { get; init; } = "";
        public int Port { get; init; } = HostProtocol.ApiPort;
        /// <summary>Its network adapters, to wake it.</summary>
        public List<string> Macs { get; init; } = [];
        /// <summary>Moonlight here is paired with Sunshine there.</summary>
        public bool EnginePaired { get; init; }
    }

    /// <summary>What is known of a paired PC now.</summary>
    internal enum HostState
    {
        /// <summary>It answered.</summary>
        On,
        /// <summary>It didn't, but it is on this network by its address and can be woken: asleep, or off.</summary>
        Asleep,
        /// <summary>It didn't, and it isn't on the network the device is on now, or can't be woken.</summary>
        Away,
        /// <summary>It answered and doesn't know this device any more.</summary>
        NotPaired,
    }

    internal static class HostRoutes
    {
        /// <summary>
        /// Whether a PC is asked again. One that is ready stays so for a while; one that was off, or wasn't set up yet, is what
        /// the player is just seeing to, and what Scarlett says of it has to keep up.
        /// </summary>
        public static bool IsOld(HostState state, HostAnnouncement? info, TimeSpan since) =>
            since > (state == HostState.On && info is { EngineReady: true, ControllerReady: true } ? TimeSpan.FromMinutes(2) : TimeSpan.FromSeconds(10));

        /// <summary>
        /// Each paired PC's route for a title it has installed: one press for a PC that is on or can be woken, in Play on…
        /// alone for one that is somewhere else. A PC without the game offers nothing for it.
        /// </summary>
        public static IEnumerable<StreamRoute> For(StreamTitle title, IReadOnlyList<PairedHost> hosts, Func<string, IReadOnlyList<HostGame>> games, Func<PairedHost, HostState> state)
        {
            if (!title.IsGame) yield break;
            foreach (var host in hosts)
                if (Find(games(host.Id), title) is { } game && state(host) is var now and not HostState.NotPaired)
                    yield return new StreamRoute(PlayRoute.PcHost, host.Id, host.Name, now == HostState.Away ? RouteReach.Attemptable : RouteReach.Detected, game.Key);
        }

        /// <summary>The PC's copy of a title: the same library key, an Xbox copy's product, or the same name.</summary>
        public static HostGame? Find(IReadOnlyList<HostGame> games, StreamTitle title) =>
            games.FirstOrDefault(g => title.HasKey(g.Key))
            ?? games.FirstOrDefault(g => g.StoreIds.Any(title.HasProduct))
            ?? games.FirstOrDefault(g => StreamNames.Same(g.Name, title.Name));

        /// <summary>
        /// What a PC that answered a search says it is, as it is shown and kept; null when it doesn't make sense. Anybody on the
        /// network can answer, so nothing in it is believed further than that.
        /// </summary>
        public static HostAnnouncement? Sensible(HostAnnouncement? said) =>
            said is { Protocol: HostProtocol.Version, Port: >= 1024 and <= 65535 } && HostProtocol.IsId(said.Id)
                ? new HostAnnouncement
                {
                    Id = said.Id, Port = said.Port, Name = CleanName(said.Name), Macs = (said.Macs ?? []).Where(m => HostProtocol.ParseMac(m) != null).Take(8).ToList(),
                    Engine = said.Engine, EngineReady = said.EngineReady, ControllerReady = said.ControllerReady, Scarlett = said.Scarlett,
                } : null;

        private static string CleanName(string? name)
        {
            var clean = new string((name ?? "").Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '\'' or '(' or ')' || char.IsSurrogate(c)).Take(40).ToArray()).Trim();
            return clean.Length == 0 ? "PC" : clean;
        }

        /// <summary>The games a PC says it has, without what can't be one.</summary>
        public static List<HostGame> Sensible(IReadOnlyList<HostGame>? games) => (games ?? [])
            .Where(g => g is { Key.Length: > 0 and <= 200, Name.Length: > 0 and <= 300 }).Take(5000)
            .Select(g => new HostGame { Key = g.Key, Name = g.Name, StoreIds = (g.StoreIds ?? []).Where(s => s is { Length: > 0 and <= 40 }).Take(8).ToList() }).ToList();
    }

    /// <summary>A network this device is on, by its own address there and the mask. IPv4: that is what Scarlett Host listens on.</summary>
    internal readonly record struct LocalNetwork(IPAddress Address, IPAddress Mask)
    {
        /// <summary>A home's own addresses, or those devices give themselves without a router; nothing is asked of any other network.</summary>
        public bool Private
        {
            get
            {
                var a = Address.GetAddressBytes();
                return a.Length == 4 && (a[0] == 10 || (a[0] == 172 && a[1] is >= 16 and <= 31) || (a[0] == 192 && a[1] == 168) || (a[0] == 169 && a[1] == 254));
            }
        }

        /// <summary>Where a packet for everybody on it goes.</summary>
        public IPAddress Broadcast => new(Address.GetAddressBytes().Zip(Mask.GetAddressBytes(), (a, m) => (byte)(a | ~m)).ToArray());

        public bool Has(string? address)
        {
            if (!IPAddress.TryParse(address, out var other)) return false;
            byte[] a = Address.GetAddressBytes(), m = Mask.GetAddressBytes(), o = other.GetAddressBytes();
            if (o.Length != a.Length || m.Length != a.Length || m[0] == 0) return false;
            for (int i = 0; i < a.Length; i++)
                if ((a[i] & m[i]) != (o[i] & m[i])) return false;
            return true;
        }
    }
}
