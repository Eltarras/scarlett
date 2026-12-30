using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// A program Scarlett runs beside itself and doesn't ship: one release of it, downloaded from its maker's own GitHub
    /// releases the first time it is needed, checked against the hash written down here, and unpacked into Scarlett's own
    /// tools folder. Nothing of it is looked at, let alone run, before the hash matches.
    /// </summary>
    internal sealed class PinnedTool(string folder, string version, string program, Func<bool, (string Url, string Sha256)> release)
    {
        /// <summary>More than the release can be: a download that goes on past it is given up.</summary>
        private const long MostBytes = 200 * 1024 * 1024;

        private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
        private readonly SemaphoreSlim _one = new(1, 1);

        private ToolFolder Kept => _kept ??= new ToolFolder(Path.Combine(ApplicationData.Current.LocalFolder.Path, "tools"), folder, program);
        private ToolFolder? _kept;

        public string Folder => Kept.Folder;
        public string Exe => Kept.Program;
        public bool Installed => Kept.Has(version);

        /// <summary>
        /// Downloads and unpacks it unless this release is there; <paramref name="say"/> hears how far it is, in percent.
        /// Throws <see cref="HttpRequestException"/> or <see cref="IOException"/> when it can't be had, and
        /// <see cref="InvalidDataException"/> when what came isn't the release.
        /// </summary>
        public async Task InstallAsync(Action<int>? say, CancellationToken ct)
        {
            if (Installed) return;
            await _one.WaitAsync(ct);
            try
            {
                if (Installed) return;
                var (url, sha256) = release(RuntimeInformation.OSArchitecture == Architecture.Arm64);
                Directory.CreateDirectory(Path.GetDirectoryName(Folder)!);
                // One handle from the download to the unpacking, which nobody else may open: what was checked is what is unpacked.
                await using var zip = new FileStream(Kept.Download, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
                await DownloadAsync(url, zip, say, ct);
                zip.Position = 0;
                string hash = Convert.ToHexString(await SHA256.HashDataAsync(zip, ct));
                if (!hash.Equals(sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"{folder}: the download's hash is {hash}");
                zip.Position = 0;
                await Task.Run(() => Kept.Unpack(zip, version), ct);
                DebugLogger.Log($"[Stream] {folder} {version} installed");
            }
            finally { _one.Release(); }
        }

        private static async Task DownloadAsync(string url, Stream to, Action<int>? say, CancellationToken ct)
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            long? total = response.Content.Headers.ContentLength;
            await using var from = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[1 << 16];
            long read = 0;
            int said = -1;
            while (true)
            {
                // A connection that stopped is given up, whatever is left of it.
                using var stalled = CancellationTokenSource.CreateLinkedTokenSource(ct);
                stalled.CancelAfter(TimeSpan.FromSeconds(30));
                int got;
                try { got = await from.ReadAsync(buffer, stalled.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("the download stopped"); }
                if (got == 0) return;
                read += got;
                if (read > MostBytes) throw new InvalidDataException("the download is too large");
                await to.WriteAsync(buffer.AsMemory(0, got), ct);
                if (total is > 0 and var all && (int)(read * 100 / all) is var percent && percent != said) say?.Invoke(said = Math.Min(percent, 100));
            }
        }

        /// <summary>Takes it away again, with everything it kept.</summary>
        public async Task RemoveAsync()
        {
            await _one.WaitAsync();
            try { await Task.Run(Kept.Remove); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { DebugLogger.Log($"[Stream] {folder} not removed: {ex.GetType().Name}"); }
            finally { _one.Release(); }
        }
    }

    /// <summary>
    /// Moonlight (github.com/moonlight-stream/moonlight-qt, GPL-3.0), which shows what Sunshine streams from the player's PC.
    /// A program of its own that Scarlett downloads and runs, not part of it (THIRD-PARTY-NOTICES.md). Its portable build: it
    /// keeps its settings and keys in its own folder here, apart from a Moonlight the player has.
    /// </summary>
    internal static class Moonlight
    {
        private const string Version = "6.2.0", Releases = "https://github.com/moonlight-stream/moonlight-qt/releases/download/v" + Version + "/MoonlightPortable-";

        public static readonly PinnedTool Tool = new("moonlight", Version, "Moonlight.exe", arm => arm
            ? (Releases + "arm64-" + Version + ".zip", "8f7f24fc0bc54871c01484387c3e480d6f21c599a86632b14dc65a8439182c6a")
            : (Releases + "x64-" + Version + ".zip", "6f91d268b41ed5ca8066d9d7578dc403b8db190991ff48f00b1700465f8f7ebf"));

        /// <summary>Starts it in its own folder, where it looks for its settings.</summary>
        public static Process Start(IReadOnlyList<string> arguments)
        {
            string settings = Path.Combine(Tool.Folder, "Moonlight Game Streaming Project", "Moonlight.ini");
            if (!File.Exists(settings))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
                File.WriteAllText(settings, MoonlightCommands.FirstSettings);
            }
            return Process.Start(new ProcessStartInfo(Tool.Exe, arguments) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Tool.Folder })
                ?? throw new InvalidOperationException("Moonlight didn't start");
        }

        /// <summary>Ends one started here, asked to first, and sees that it is gone: one left behind keeps every other from the PC (<see cref="ToolProcess"/>).</summary>
        public static async Task EndAsync(Process moonlight)
        {
            if (await ToolProcess.EndAsync(moonlight, () => GameSession.RequestClose(new HashSet<int> { moonlight.Id }) > 0, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1)))
                DebugLogger.Log("[Stream] a Moonlight didn't go by itself and was ended");
        }

        /// <summary>What it wrote about a stream that failed (<see cref="MoonlightLog"/>); it keeps its log in the folder it is started in. Off the UI thread.</summary>
        public static string Problems()
        {
            try
            {
                var last = new DirectoryInfo(Tool.Folder).EnumerateFiles("Moonlight-*.log").MaxBy(f => f.LastWriteTimeUtc);
                if (last == null) return "it kept no log";
                using var reader = new StreamReader(new FileStream(last.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                var lines = new List<string>();
                while (lines.Count < 20000 && reader.ReadLine() is { } line) lines.Add(line);
                return MoonlightLog.Problems(lines) is { Length: > 0 } problems ? problems : "its log names no error";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return $"its log can't be read: {ex.GetType().Name}"; }
        }
    }
}
