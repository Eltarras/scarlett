using Scarlett.Services.Downloads;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Scarlett.Services.SaveBackups
{
    /// <summary>
    /// Runs Ludusavi (github.com/mtkennerly/ludusavi, MIT), an open-source program that knows where games keep their
    /// saves. Scarlett downloads a verified release of it and runs its command line, with settings of its own.
    /// </summary>
    /// <remarks>
    /// Everything about saves is written by Ludusavi, never by Scarlett's own code: the copies, the folder they are in and
    /// a restore. Scarlett is a packaged app, so Windows quietly puts a folder it makes in AppData into the package's own
    /// data instead: a restored save would be where the game never looks, and copies would go when Scarlett is
    /// uninstalled. A program Scarlett starts has no package and writes to the real folders.
    /// SaveBackupWritesTests keeps it so.
    /// </remarks>
    internal static class Ludusavi
    {
        private const string Version = "0.32.1";
        private const string Archive = $"https://github.com/mtkennerly/ludusavi/releases/download/v{Version}/ludusavi-v{Version}-win64.zip";
        private const string ArchiveSha256 = "54d7f2d086f42cb6713d5910f7596e57c26f7276d74efe5580fc1445f9c7998c";

        private static readonly string ToolsDir = Path.Combine(ApplicationData.Current.LocalFolder.Path, "tools");

        /// <summary>
        /// The same program on ARM: there is no build for it, and Windows on ARM runs this one emulated.
        /// </summary>
        private static readonly string Exe = Path.Combine(ToolsDir, $"ludusavi-{Version}.exe");

        /// <summary>Ludusavi's settings, list and log, apart from the player's own Ludusavi (%APPDATA%\ludusavi).</summary>
        private static readonly string ConfigDir = Path.Combine(ApplicationData.Current.LocalFolder.Path, "ludusavi");

        /// <summary>Its list of games and where they keep their saves; there once it was downloaded.</summary>
        public static string ListFile => Path.Combine(ConfigDir, "manifest.yaml");

        public static bool IsInstalled => File.Exists(Exe);

        private static readonly SemaphoreSlim DownloadLock = new(1, 1);

        /// <summary>Downloads Ludusavi unless it is there. Throws when it can't be downloaded or isn't the release it should be.</summary>
        public static async Task EnsureInstalledAsync()
        {
            if (IsInstalled) return;
            await DownloadLock.WaitAsync();
            try
            {
                if (IsInstalled) return;
                Directory.CreateDirectory(ToolsDir);
                DebugLogger.Log($"[Saves] downloading Ludusavi {Version}");
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Scarlett-Launcher/1.0");
                var bytes = await http.GetByteArrayAsync(Archive);
                if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(ArchiveSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The Ludusavi download could not be verified.");
                await Task.Run(() =>
                {
                    using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
                    var program = zip.GetEntry("ludusavi.exe") ?? throw new InvalidDataException("There is no ludusavi.exe in the download.");
                    program.ExtractToFile(Exe + ".tmp", overwrite: true);
                    File.Move(Exe + ".tmp", Exe, overwrite: true);
                });
            }
            finally { DownloadLock.Release(); }
        }

        /// <summary>
        /// Runs it for one game (<paramref name="source"/>; null when it isn't about one). One run at a time: they share the
        /// settings file, which is written for each. It ends with Scarlett, at any moment: a copy is only entered in the
        /// game's list of copies once it is whole, so one that is cut off leaves the others as they were.
        /// </summary>
        /// <returns>Its exit code, its answer and what it said went wrong.</returns>
        public static async Task<(int Code, string Answer, string Error)> RunAsync(SaveSource? source, IEnumerable<string> arguments, CancellationToken ct = default)
        {
            await EnsureInstalledAsync();
            await OneAtATime.WaitAsync(ct);
            try
            {
                // Scarlett's own data, inside the package's folder: the one place its own code writes to here.
                Directory.CreateDirectory(ConfigDir);
                await File.WriteAllTextAsync(Path.Combine(ConfigDir, "config.yaml"),
                    source == null ? "manifest:\n  enable: true\nrelease:\n  check: false\nroots: []\n" : LudusaviConfig.Write(source), ct);
                var psi = new ProcessStartInfo(Exe)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = ConfigDir,
                    RedirectStandardInput = true, // closed below: with no names given it would wait for them there
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                };
                foreach (var argument in new[] { "--config", ConfigDir }.Concat(arguments)) psi.ArgumentList.Add(argument);
                using var p = new Process { StartInfo = psi };
                p.Start();
                ChildProcessJob.Add(p, "ludusavi");
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception ex) { DebugLogger.Log($"[Saves] priority: {ex.Message}"); }
                p.StandardInput.Close();
                var answer = p.StandardOutput.ReadToEndAsync(CancellationToken.None);
                var error = p.StandardError.ReadToEndAsync(CancellationToken.None);
                using (ct.Register(() => { try { p.Kill(); } catch { } }))
                    await p.WaitForExitAsync(CancellationToken.None);
                ct.ThrowIfCancellationRequested();
                return (p.ExitCode, await answer, (await error).Trim());
            }
            finally { OneAtATime.Release(); }
        }

        private static readonly SemaphoreSlim OneAtATime = new(1, 1);
    }
}
