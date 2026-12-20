using Scarlett.Services.Downloads;
using System;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// A separate program Scarlett downloads when a feature needs it (chiaki-ng, Moonlight): a pinned release from its
    /// official GitHub page, checked against its hash, unpacked in a folder of its own under Scarlett's tools. The folder
    /// doesn't change with the version, and a newer release is unpacked over the old one, so what the program keeps beside
    /// itself (both are portable builds: a registered console, a paired PC) stays across updates.
    /// </summary>
    internal sealed class PinnedTool
    {
        private readonly string _name, _version, _exe;
        private readonly Func<bool, (string Url, string Sha256)> _release;
        private readonly SemaphoreSlim _lock = new(1, 1);

        /// <param name="name">Its folder and what the log calls it.</param>
        /// <param name="exe">Its program, inside the archive.</param>
        /// <param name="release">The archive and its hash, for ARM64 (true) or x64.</param>
        public PinnedTool(string name, string version, string exe, Func<bool, (string Url, string Sha256)> release)
        {
            _name = name;
            _version = version;
            _exe = exe;
            _release = release;
        }

        private static bool IsArm => RuntimeInformation.OSArchitecture == Architecture.Arm64;
        private string Folder => Path.Combine(ApplicationData.Current.LocalFolder.Path, "tools", _name);
        private string VersionFile => Path.Combine(Folder, "scarlett-version.txt");

        public string Exe => Path.Combine(Folder, _exe);

        /// <summary>The pinned version is unpacked and ready.</summary>
        public bool IsInstalled => File.Exists(Exe) && File.Exists(VersionFile) && File.ReadAllText(VersionFile).Trim() == _version;

        /// <summary>Downloads, checks and unpacks it when it isn't there or is older, telling <paramref name="say"/> the percentage.</summary>
        public async Task EnsureInstalledAsync(Action<int>? say, CancellationToken ct)
        {
            if (IsInstalled) return;
            await _lock.WaitAsync(ct);
            try
            {
                if (IsInstalled) return;
                var (url, sha256) = _release(IsArm);
                DebugLogger.Log($"[Stream] downloading {_name} {_version}");
                var zip = Path.Combine(Path.GetTempPath(), $"scarlett-{_name}-{_version}.zip");
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("Scarlett-Launcher/1.0");
                    using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                    response.EnsureSuccessStatusCode();
                    long total = response.Content.Headers.ContentLength ?? 0;
                    await using var source = await response.Content.ReadAsStreamAsync(ct);
                    await using var file = File.Create(zip);
                    var buffer = new byte[1 << 16];
                    long read = 0;
                    int last = -1, n;
                    while ((n = await source.ReadAsync(buffer, ct)) > 0)
                    {
                        await file.WriteAsync(buffer.AsMemory(0, n), ct);
                        read += n;
                        int percent = total > 0 ? (int)(read * 100 / total) : -1;
                        if (percent >= 0 && percent != last && percent % 5 == 0) say?.Invoke(last = percent);
                    }
                }
                string hash;
                await using (var check = File.OpenRead(zip)) hash = Convert.ToHexString(await SHA256.HashDataAsync(check, ct));
                if (!hash.Equals(sha256, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(zip);
                    DebugLogger.Log($"[Stream] {_name}: the download's hash didn't match ({hash})");
                    throw new InvalidDataException(L10n.Format("0CouldntBeVerified", _name));
                }
                var staging = Folder + ".new";
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
                // ExtractToDirectory refuses entries that would land outside the folder.
                ZipFile.ExtractToDirectory(zip, staging);
                File.Delete(zip);
                CopyOver(staging, Folder);
                Directory.Delete(staging, recursive: true);
                File.WriteAllText(VersionFile, _version);
                if (!File.Exists(Exe)) throw new InvalidDataException(L10n.Format("0CouldntBeVerified", _name));
                DebugLogger.Log($"[Stream] {_name} {_version} installed");
            }
            finally { _lock.Release(); }
        }

        /// <summary>The release's files over the folder's: what the program wrote there itself (its settings) is kept.</summary>
        private static void CopyOver(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
                File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: true);
        }
    }

    /// <summary>
    /// Moonlight (github.com/moonlight-stream/moonlight-qt, GPL-3.0), which shows a PC's picture streamed by Sunshine.
    /// Downloaded the first time a PC stream needs it and run as a separate program: not linked into or shipped with
    /// Scarlett (THIRD-PARTY-NOTICES.md). It pairs with the host's Sunshine by itself (<see cref="PcHostStreams"/>).
    /// </summary>
    internal static class Moonlight
    {
        public const string Version = "6.2.0";

        public static readonly PinnedTool Tool = new("moonlight", Version, "Moonlight.exe", arm => arm
            ? ($"https://github.com/moonlight-stream/moonlight-qt/releases/download/v{Version}/MoonlightPortable-arm64-{Version}.zip",
                "8f7f24fc0bc54871c01484387c3e480d6f21c599a86632b14dc65a8439182c6a")
            : ($"https://github.com/moonlight-stream/moonlight-qt/releases/download/v{Version}/MoonlightPortable-x64-{Version}.zip",
                "6f91d268b41ed5ca8066d9d7578dc403b8db190991ff48f00b1700465f8f7ebf"));
    }
}
