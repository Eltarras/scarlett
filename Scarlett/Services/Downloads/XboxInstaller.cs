using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.Store.Preview.InstallControl;

namespace Scarlett.Services.Downloads
{
    /// <summary>
    /// Xbox / Game Pass / Microsoft Store games, installed through Windows' own Store install API
    /// (the same service the Xbox app uses), with progress reported back to Scarlett.
    /// </summary>
    internal sealed class XboxInstaller : IInstaller
    {
        private AppInstallItem? _item;
        public bool CanPause => true;

        public async Task RunAsync(DownloadJob job, Action report, CancellationToken ct)
        {
            job.State = DownloadState.Starting;
            job.Message = "Contacting the Microsoft Store…";
            report();

            var manager = new AppInstallManager();
            if (!await manager.GetIsAppAllowedToInstallAsync(job.Item.Id))
                throw new InvalidOperationException("This game can't be installed on this account or device");

            var options = new AppInstallOptions { CompletedInstallToastNotificationMode = AppInstallationToastNotificationMode.NoToast };
            var items = await manager.StartProductInstallAsync(job.Item.Id, "", "Scarlett", "", options);
            _item = items.FirstOrDefault() ?? throw new InvalidOperationException("The Store didn't start the install");
            DebugLogger.Log($"[Xbox] install started: {_item.ProductId} {_item.PackageFamilyName} ({items.Count} items)");

            var lastBytes = 0UL;
            var lastTime = DateTime.UtcNow;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var s = _item.GetCurrentStatus();
                job.BytesDone = (long)s.BytesDownloaded;
                job.BytesTotal = (long)s.DownloadSizeInBytes;
                job.Progress = s.PercentComplete / 100.0;
                var now = DateTime.UtcNow;
                if ((now - lastTime).TotalSeconds >= 1)
                {
                    job.BytesPerSecond = (s.BytesDownloaded - lastBytes) / (now - lastTime).TotalSeconds;
                    lastBytes = s.BytesDownloaded;
                    lastTime = now;
                }
                switch (s.InstallState)
                {
                    case AppInstallState.Completed:
                        return;
                    case AppInstallState.Canceled:
                        throw new OperationCanceledException();
                    case AppInstallState.Error:
                        throw new InvalidOperationException($"Store error 0x{s.ErrorCode?.HResult:X8}");
                    case AppInstallState.Paused or AppInstallState.PausedLowBattery or AppInstallState.PausedWiFiRequired or AppInstallState.PausedWiFiRecommended:
                        job.State = DownloadState.Paused;
                        break;
                    case AppInstallState.Installing or AppInstallState.RestoringData:
                        job.State = DownloadState.Installing;
                        break;
                    case AppInstallState.Downloading:
                        job.State = DownloadState.Downloading;
                        break;
                    default:
                        job.State = DownloadState.Starting;
                        job.Message = s.InstallState == AppInstallState.AcquiringLicense ? "Getting the license…" : "Starting…";
                        break;
                }
                report();
                await Task.Delay(1000, ct);
            }
        }

        public void Pause(DownloadJob job) => _item?.Pause();
        public void Resume(DownloadJob job) => _item?.Restart();
        public void Cancel(DownloadJob job) => _item?.Cancel();
    }
}
