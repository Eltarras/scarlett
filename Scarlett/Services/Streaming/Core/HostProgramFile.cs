using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Streaming
{
    /// <summary>Why Scarlett Host wasn't downloaded or opened.</summary>
    public enum HostFileProblem
    {
        None, NoConnection, NoSpace,
        /// <summary>What was downloaded isn't the known file, or isn't signed by Scarlett.</summary>
        WrongFile, NotSigned,
        NotSaved, NotOpened,
        /// <summary>The program kept here isn't the known file any more.</summary>
        Changed,
    }

    public sealed class HostFileException(HostFileProblem problem, string detail) : Exception(detail)
    {
        public HostFileProblem Problem { get; } = problem;
    }

    /// <summary>
    /// Scarlett Host's program in a folder of its own on this PC: downloaded beside its place, put there only when it is
    /// exactly the known file with Scarlett's signature, and checked again each time it is opened. A download that isn't is
    /// deleted; nothing that isn't is opened. Free of WinUI; the signature check and the free space are given.
    /// </summary>
    /// <param name="folder">Its whole path. Only files named here are written or deleted in it.</param>
    /// <param name="signed">Whether the file at a path is intact and signed with Scarlett's certificate.</param>
    /// <param name="free">The free bytes where the folder is; null when that can't be told.</param>
    public sealed class HostProgramFile(string folder, Func<string, bool> signed, Func<long?> free)
    {
        private const long Spare = 50 * 1024 * 1024;

        public string Program => Path.Combine(folder, "ScarlettHost.exe");
        private string Part => Path.Combine(folder, "ScarlettHost.download");
        /// <summary>The older program while it still runs: Windows lets its file be renamed, not replaced.</summary>
        private string Older => Path.Combine(folder, "ScarlettHost.old");

        /// <summary>Downloads and checks it, and puts it in its place. <paramref name="say"/> hears how far it is, in percent.</summary>
        /// <exception cref="HostFileException">It isn't there, and nothing of it was kept; an older one still is.</exception>
        /// <exception cref="OperationCanceledException">The player stopped it; the same.</exception>
        public async Task DownloadAsync(HttpClient http, HostFile file, Action<int>? say, CancellationToken ct)
        {
            if (free() is { } there && there < file.Size + Spare) throw new HostFileException(HostFileProblem.NoSpace, $"{there} bytes are free");
            try
            {
                Directory.CreateDirectory(folder);
                DeleteQuietly(Older);
                await using (var part = new FileStream(Part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous))
                    await ReleaseDownload.FetchAsync(http, file.Url, part, file.Size, say, ct);
                using (await CheckedAsync(Part, file, ct)) { }
                ct.ThrowIfCancellationRequested();
                if (File.Exists(Program)) File.Move(Program, Older, overwrite: true);
                File.Move(Part, Program);
                DeleteQuietly(Older); // stays while that one runs: Tidy
            }
            catch (HttpRequestException ex) { throw new HostFileException(HostFileProblem.NoConnection, $"{ex.HttpRequestError} {(int?)ex.StatusCode}"); }
            catch (DownloadStoppedException ex) { throw new HostFileException(HostFileProblem.NoConnection, ex.Message); }
            catch (InvalidDataException ex) { throw new HostFileException(HostFileProblem.WrongFile, ex.Message); }
            catch (IOException ex) when ((ex.HResult & 0xFFFF) is 0x70 or 0x27) { throw new HostFileException(HostFileProblem.NoSpace, "the disk is full"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new HostFileException(HostFileProblem.NotSaved, $"{ex.GetType().Name} 0x{ex.HResult:X8}"); }
            finally
            {
                DeleteQuietly(Part);
                if (!File.Exists(Program) && File.Exists(Older)) MoveQuietly(Older, Program); // stopped between the two moves
            }
        }

        /// <summary>Removes the older program an update left, once it no longer runs and the newer one is in its place.</summary>
        public void Tidy()
        {
            if (File.Exists(Program) && File.Exists(Older)) DeleteQuietly(Older);
        }

        /// <summary>Checks the program in its place and has <paramref name="start"/> open it, while nobody can change it in between.</summary>
        /// <exception cref="HostFileException">It wasn't opened.</exception>
        public async Task OpenAsync(HostFile file, Action<string> start, CancellationToken ct)
        {
            FileStream held;
            try { held = await CheckedAsync(Program, file, ct); }
            catch (HostFileException ex) { throw new HostFileException(HostFileProblem.Changed, ex.Message); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new HostFileException(HostFileProblem.NotOpened, ex.GetType().Name); }
            using (held)
                try { start(Program); }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { throw new HostFileException(HostFileProblem.NotOpened, ex.Message); }
        }

        /// <summary>The file, open so that others can read it and nobody can write it: its hash is right, and then its signature is.</summary>
        private async Task<FileStream> CheckedAsync(string path, HostFile file, CancellationToken ct)
        {
            var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.Asynchronous);
            try
            {
                string hash = Convert.ToHexString(await SHA256.HashDataAsync(held, ct));
                if (!hash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) throw new HostFileException(HostFileProblem.WrongFile, $"its hash is {hash}");
                if (!await Task.Run(() => signed(path), ct)) throw new HostFileException(HostFileProblem.NotSigned, "its signature isn't Scarlett's");
                return held;
            }
            catch
            {
                held.Dispose();
                throw;
            }
        }

        private static void DeleteQuietly(string path)
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        private static void MoveQuietly(string from, string to)
        {
            try { File.Move(from, to); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
