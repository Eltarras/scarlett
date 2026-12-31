using Scarlett.Services.Updates;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Downloads
{
    /// <summary>
    /// Xbox / Game Pass / Microsoft Store games through Microsoft's own Store tool (<see cref="XboxStoreTool"/>), with the
    /// progress it passes on. It can't pause or cancel: ending it only ends the following, and Windows goes on with the game.
    /// </summary>
    /// <param name="updateFamily">Set for an update: the installed game's package family.</param>
    internal sealed class StoreToolInstaller(string? updateFamily = null) : IInstaller
    {
        /// <summary>
        /// How long an install may stand still before a first byte: the tool can wait there for good. Windows itself was seen
        /// to take over a minute to get that far.
        /// </summary>
        private static readonly TimeSpan InstallWaits = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan UpdateWaits = TimeSpan.FromMinutes(10);

        /// <summary>How long the last speed is shown while no new figure comes.</summary>
        private static readonly TimeSpan SpeedHolds = TimeSpan.FromMinutes(1);

        public bool CanPause => false;
        public void Pause(DownloadJob job) { }
        public void Resume(DownloadJob job) { }
        public void Cancel(DownloadJob job) { } // its token ends the tool

        public async Task RunAsync(DownloadJob job, Action report, CancellationToken ct)
        {
            job.State = DownloadState.Starting;
            job.Message = L10n.Get("ContactingTheMicrosoftStore");
            report();
            try
            {
                if (updateFamily != null) await UpdateAsync(updateFamily, job, report, ct);
                else await XboxInstaller.InstallPartsAsync(job, (id, label, index, count, skipIfRefused) => InstallAsync(id, label, index, count, job, report, ct, skipIfRefused));
            }
            catch (StoreToolMissingException) when (!job.Automatic)
            {
                // The player chose not to have Scarlett ask Windows itself, so the Store's own page is what is left.
                OpenStore(updateFamily == null ? "pdp/?productid=" + Uri.EscapeDataString(job.Item.Id) : "downloadsandupdates");
                throw;
            }
        }

        /// <summary>
        /// Updates an installed game. The tool may be through before Windows is, so "updated" is only said when the version
        /// has changed, or when there was nothing to update.
        /// </summary>
        private async Task UpdateAsync(string family, DownloadJob job, Action report, CancellationToken ct)
        {
            string? before = await Task.Run(() => XboxUpdates.InstalledVersion(family), ct);
            var reading = await FollowAsync(family, ["update", family, "--apply"], null, 0, 1, job, report, ct);
            if (reading is not { UpToDate: false } || before == null) return;
            if (before != await Task.Run(() => XboxUpdates.InstalledVersion(family), ct)) return;
            DebugLogger.Log($"[StoreTool] {family}: said to be updated, but it is still {before}");
            throw new InvalidOperationException(L10n.Get("WindowsHasntBegunTheUpdate"));
        }

        /// <summary>Installs one product. Returns false if the Store won't and <paramref name="skipIfRefused"/> is set.</summary>
        private async Task<bool> InstallAsync(string productId, string? label, int index, int count, DownloadJob job, Action report,
            CancellationToken ct, bool skipIfRefused)
        {
            var reading = await FollowAsync(productId, ["install", productId], label, index, count, job, report, ct, skipIfRefused);
            if (reading == null) return false;
            if (await MissingAsync(productId)) throw new InvalidOperationException(L10n.Get("TheStoreDidnTStartTheInstall"));
            return true;
        }

        /// <summary>Runs the tool and shows how far it is, until it ends. Throws when it failed; null when that is to be passed over.</summary>
        private async Task<StoreToolReading?> FollowAsync(string what, string[] arguments, string? label, int index, int count, DownloadJob job,
            Action report, CancellationToken ct, bool skipIfRefused = false)
        {
            var reading = new StoreToolReading();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            DebugLogger.Log($"[StoreTool] {string.Join(' ', arguments)}");
            var tool = XboxStoreTool.RunAsync(arguments, line =>
            {
                DebugLogger.Log($"[StoreTool] {line}");
                lock (reading) reading.Read(line);
            }, stop.Token);

            var limit = updateFamily != null ? UpdateWaits : InstallWaits;
            (StoreToolStage Stage, double Percent, long Bytes) last = default;
            long lastBytes = 0;
            DateTime lastTime = DateTime.UtcNow, changedAt = DateTime.UtcNow;
            bool stuck = false;
            while (await Task.WhenAny(tool, Task.Delay(1000, CancellationToken.None)) != tool)
            {
                if (stop.IsCancellationRequested) continue; // the tool is ending
                var now = DateTime.UtcNow;
                lock (reading)
                {
                    var at = (reading.Stage, reading.Percent, reading.BytesDone);
                    if (at != last) (last, changedAt) = (at, now);
                    Show(reading, label, index, count, job);
                    // The tool says how far it is every half minute at times: the speed is taken from one figure to the next.
                    if (reading.BytesDone != lastBytes)
                    {
                        job.BytesPerSecond = Math.Max(0, reading.BytesDone - lastBytes) / Math.Max(1, (now - lastTime).TotalSeconds);
                        (lastBytes, lastTime) = (reading.BytesDone, now);
                    }
                    else if (now - lastTime > SpeedHolds) job.BytesPerSecond = 0;
                    stuck = XboxRoute.Stuck(reading.Stage, reading.BytesDone, reading.Percent, now - changedAt, limit);
                }
                report();
                if (stuck) stop.Cancel();
            }

            int code;
            try { code = await tool; }
            catch (OperationCanceledException) when (stuck && !ct.IsCancellationRequested)
            {
                DebugLogger.Log($"[StoreTool] {what}: nothing in {limit.TotalMinutes:0} minutes, no longer followed");
                throw new InvalidOperationException(L10n.Get(updateFamily != null ? "WindowsHasntBegunTheUpdate" : "WindowsHasntBegunTheDownload"));
            }
            catch (OperationCanceledException)
            {
                // Windows goes on with what it has begun, so the player gets the page where it can be stopped. Not for one
                // that Scarlett drops by itself to give way: nobody asked for a window then.
                if (reading.Begun && !job.LeftForLater) OpenStore("downloadsandupdates");
                throw;
            }

            DebugLogger.Log($"[StoreTool] {what}: exit {code}, {(reading.Succeeded is { } ended ? ended ? "succeeded" : "failed" : "no verdict")} {reading.ErrorCode} 0x{reading.HResult:X8} {reading.ErrorMessage}");
            if (!reading.Understood) throw new StoreToolMissingException();
            if (reading.Canceled) throw new OperationCanceledException();
            if (code == 0 && reading.Succeeded == true) return reading;
            if (skipIfRefused && !reading.Begun) return null;
            if (DownloadFailures.IsDiskFull(reading.HResult))
                throw new InstallFailedException(DownloadFailure.DiskSpace, DownloadFailures.DiskSpace(reading.BytesTotal > 0 ? reading.BytesTotal : null, null));
            // The tool's own sentence is English and often technical: it is in the log.
            throw new InvalidOperationException(reading.HResult != null || reading.Begun ? XboxInstaller.StoreError(reading.HResult) : L10n.Get("StoreWonTInstallThisGame"));
        }

        private static void Show(StoreToolReading reading, string? label, int index, int count, DownloadJob job)
        {
            job.BytesDone = reading.BytesDone;
            job.BytesTotal = reading.BytesTotal;
            job.BytesKind = "xbox download bytes";
            job.Progress = (index + reading.Percent / 100.0) / count;
            // Paused elsewhere it keeps its turn: as "paused" the Downloads page would offer a Resume that can't do anything.
            job.State = reading.Stage switch
            {
                StoreToolStage.Downloading => DownloadState.Downloading,
                StoreToolStage.Installing => DownloadState.Installing,
                _ => DownloadState.Starting,
            };
            job.Message = reading.Stage switch
            {
                StoreToolStage.License => L10n.Get("GettingTheLicense"),
                StoreToolStage.Paused => L10n.Get("PausedInTheStoreOrXboxApp"),
                _ when !reading.Begun => L10n.Get("ContactingTheMicrosoftStore"),
                _ => label != null ? L10n.Format("Starting0", label) : L10n.Get("StartingEllipsis"),
            };
        }

        /// <summary>
        /// The tool said it is installed, but none of the product's packages is there. False when that can't be told: the
        /// tool doesn't name them, or they couldn't be looked up.
        /// </summary>
        private static async Task<bool> MissingAsync(string productId)
        {
            var families = StoreToolAnswers.Families(await XboxStoreTool.AskAsync(TimeSpan.FromSeconds(30), "show", productId));
            if (families.Count == 0) return false;
            try
            {
                bool there = await Task.Run(() =>
                {
                    var packages = new Windows.Management.Deployment.PackageManager();
                    return families.Any(family => packages.FindPackagesForUser(string.Empty, family).Any());
                });
                if (!there) DebugLogger.Log($"[StoreTool] {productId}: said to be installed, but {string.Join(", ", families)} isn't there");
                return !there;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[StoreTool] {productId}: packages couldn't be looked up: {ex.Message}");
                return false;
            }
        }

        private static async void OpenStore(string page)
        {
            try { await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-windows-store://" + page)); }
            catch (Exception ex) { DebugLogger.Log($"[StoreTool] the Store's page didn't open: {ex.Message}"); }
        }
    }
}
