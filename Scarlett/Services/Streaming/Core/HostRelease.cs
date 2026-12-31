using System;

namespace Scarlett.Services.Streaming
{
    /// <summary>One file of a release: where it is, what it has to be, and how many bytes that is.</summary>
    public sealed record HostFile(string Url, string Sha256, long Size);

    /// <summary>
    /// The one release of Scarlett Host this Scarlett knows and downloads on a gaming PC (<see cref="Known"/>): its version,
    /// addresses, sizes and hashes are written down here and nowhere else.
    /// </summary>
    public sealed record HostRelease(string Version, HostFile X64, HostFile Arm64)
    {
        /// <summary>A new release is entered here. With null, nothing offers a download.</summary>
        public static readonly HostRelease? Released = new("0.1.2",
            new HostFile("https://github.com/Eltarras/scarlett-host/releases/download/v0.1.2/ScarlettHost-x64.exe", "6a550acb621daacbf7082e19b1ad8d67bdd42f8f8d52e33649538a2899d90200", 50_777_736),
            new HostFile("https://github.com/Eltarras/scarlett-host/releases/download/v0.1.2/ScarlettHost-arm64.exe", "bb8b5c3dde8438b20de9948eaf8bf3d1b83d8d8b31c59385940829be42dc4a3e", 49_922_432));

        /// <summary>What <see cref="Released"/> says, unless a Debug build was given a stand-in to try the download with.</summary>
        public static HostRelease? Known { get; internal set; } = Released;

        /// <summary>SHA-256 of the certificate Scarlett's own programs are signed with (CN=ScarlettDev, until 15 December 2031).</summary>
        public const string Certificate = "C49C28081B1943AEBDA272E766E8F4519EBCA864E074B98A89C55394C6605A72";

        /// <summary>The oldest Scarlett Host this Scarlett can play from. An older one on a paired PC is to be updated there.</summary>
        public const string Oldest = "0.1.2";

        /// <summary>The page for a PC without Scarlett: short enough to type there.</summary>
        public const string Page = "https://eltarras.github.io/scarlett/pc/", PageShown = "eltarras.github.io/scarlett/pc";

        public HostFile For(bool arm64) => arm64 ? Arm64 : X64;

        /// <summary>What this PC offers, by the release known, and the versions running and kept in Scarlett Host's folder.</summary>
        public static HostOnPc OnThisPc(HostRelease? known, string? running, string? kept) =>
            known == null ? HostOnPc.Nothing
            : running != null ? (IsOlder(running, known.Version) ? HostOnPc.Update : HostOnPc.Running)
            : kept == null ? HostOnPc.Download
            : IsOlder(kept, known.Version) ? HostOnPc.Update : HostOnPc.Open;

        /// <summary>A paired PC's Scarlett Host is too old to play from. Not when its version can't be read.</summary>
        public static bool IsTooOld(string? version) => IsOlder(version, Oldest);

        /// <summary>Whether <paramref name="version"/> is older; each may have "+commit" after it. False when either can't be read.</summary>
        public static bool IsOlder(string? version, string? than) => Read(version) is { } a && Read(than) is { } b && a < b;

        /// <summary>The version as it is shown: three numbers.</summary>
        public static string? Shown(string? version) => Read(version)?.ToString(3);

        private static Version? Read(string? version)
        {
            if (!System.Version.TryParse(version?.Split('+', '-')[0].Trim(), out var v)) return null;
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    /// <summary>What there is to do about Scarlett Host on the PC Scarlett itself runs on.</summary>
    public enum HostOnPc
    {
        /// <summary>No release is known: nothing is offered.</summary>
        Nothing,
        Download,
        Update,
        Open,
        Running,
    }
}
