using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Drivers
{
    /// <summary>
    /// Settings → Drivers → Repair the graphics driver (asked for by the user 2026-12-22): deletes the graphics driver and
    /// installs the maker's again (<see cref="DriverScripts.Repair"/>), for a damaged one. The player presses and agrees
    /// first; it never runs by itself.
    /// </summary>
    internal static partial class DriverUpdates
    {
        /// <summary>The repair's state is under this key (<see cref="StateOf"/>).</summary>
        public const string RepairKey = "repair:graphics";

        /// <summary>
        /// Only on a Legion Go 2, whose package was read to have one graphics driver and a switch that only unpacks it. An
        /// Ally's comes from ASUS in another installer, which hasn't been.
        /// </summary>
        public static bool CanRepair => Device.Value is { Source: DriverSource.Lenovo, Model: "83N0" or "83N1" }
            && Graphics is { } gpu && DriverChecks.Makers(gpu.InfName) && GraphicsListed is { Url: not null, Sha256: not null };

        /// <summary>
        /// Repairs in the background, with one admin prompt. False when an install is running, or there is nothing to do it
        /// with. Call on the UI thread.
        /// </summary>
        public static bool Repair()
        {
#if DEBUG
            if (_pretend != null) return false;
#endif
            if (!CanRepair || RestartPending || Interlocked.Exchange(ref _installing, 1) == 1) return false;
            _ = RepairAsync(GraphicsListed!, Graphics!);
            return true;
        }

        private static async Task RepairAsync(DriverPackage package, InstalledDevice gpu)
        {
            var run = Guid.NewGuid();
            var result = DriverScriptResult.Failed;
            string? now = null;
            bool restorePoint = true;
            using var awake = Sleep.StayAwakeRequest.Create("Scarlett is repairing the graphics driver");
            string holdFile = Path.Combine(Windows.Storage.ApplicationData.Current.TemporaryFolder.Path, "Drivers", $"hold-{run:N}.txt");
            SetState(RepairKey, new(InstallStep.Waiting));
            Changed?.Invoke();
            try
            {
                await StopFetchAsync();
                DebugLogger.Log($"[Drivers] repairing the graphics driver: {gpu.Version} ({gpu.InfName}, problem {gpu.Problem}), with {package.Source} {package.Title} {package.Version}");
                result = await PrepareRepairAsync(package) is { } early ? early : await RunRepairAsync();
            }
            catch (Exception ex) { DebugLogger.Log($"[Drivers] repair: {ex}"); }
            finally { TryDelete(holdFile); }

            bool put = result is DriverScriptResult.Installed or DriverScriptResult.InstalledNeedsRestart or DriverScriptResult.EarlierPutBack or DriverScriptResult.EarlierPutBackNeedsRestart;
            bool restart = result is DriverScriptResult.InstalledNeedsRestart or DriverScriptResult.EarlierPutBackNeedsRestart or DriverScriptResult.LeftBroken;
            if (restart) AwaitRestart(new() { Title = package.Title, InstanceId = gpu.InstanceId, Offered = DriverMatching.ShownVersion(package), Judged = true, HadMakersDriver = true });
            else if (put) Forget(gpu.InstanceId);
            if (put || restart) SettingsStore.Save();
            if (put && now != null) Graphics = gpu with { Version = now, Made = now == gpu.Version ? gpu.Made : null };
            lock (Gate)
            {
                if (result is DriverScriptResult.Installed or DriverScriptResult.Declined) States.Remove(RepairKey);
                else States[RepairKey] = new(result == DriverScriptResult.InstalledNeedsRestart ? InstallStep.NeedsRestart : InstallStep.Failed, Result: result, Now: now);
            }
            RestartPending |= restart;
            Volatile.Write(ref _installing, 0);
            Changed?.Invoke();
            Progress?.Invoke();
            InstallEnded?.Invoke(new DriverBatchOutcome(new[] { (package.Title, result, now) }, 0, DriverInstallBlock.None, restart, PutBack: false, Repair: true, RestorePoint: restorePoint));
            if (put && !restart) _ = CheckAsync(force: true);

            async Task<DriverScriptResult> RunRepairAsync()
            {
                if (DriverScripts.Repair(package, gpu, DownloadPath(package.Sha256!), run, holdFile) is not { } script) return DriverScriptResult.CouldNotStart;
                SetState(RepairKey, new(InstallStep.Approve));
                bool removing = false;
                var (ended, lines) = await RunAsync(script, run, "repair the graphics driver", () => SetState(RepairKey, new(InstallStep.Checking)), () =>
                {
                    if (removing) return;
                    if (removing = ReadResultFile(run).ContainsKey("installing"))
                    {
                        SetState(RepairKey, new(InstallStep.Installing));
                        GraphicsInstalling?.Invoke();
                    }
                    // Until something is removed, a game or the charger can still stop it.
                    else if (Block(ignoreBusy: true) is var block and not DriverInstallBlock.None && !File.Exists(holdFile))
                        try { File.WriteAllText(holdFile, block.ToString()); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { DebugLogger.Log($"[Drivers] hold file: {ex.Message}"); }
                });
                now = lines.TryGetValue("now", out var read) && read.Length > 0 ? read : null;
                restorePoint = !lines.TryGetValue("restore", out var made) || made == "made";
                // Ended in the middle by something else: the device may have no driver.
                return DriverChecks.RepairResult(ended, lines.ContainsKey("installing"));
            }
        }

        /// <summary>The maker's package here and checked, before the admin prompt; what went wrong otherwise.</summary>
        private static async Task<DriverScriptResult?> PrepareRepairAsync(DriverPackage package)
        {
            if (!RoomFor(package)) return DriverScriptResult.NoRoom;
            SetState(RepairKey, new(InstallStep.Downloading));
            var (file, wrong) = await DownloadAsync(package, f => SetState(RepairKey, new(InstallStep.Downloading, f)), CancellationToken.None);
            if (file == null) return wrong ? DriverScriptResult.HashMismatch : DriverScriptResult.DownloadFailed;
            SetState(RepairKey, new(InstallStep.Checking));
            string? signer = await Task.Run(() => Authenticode.ValidSigner(file));
            if (signer == null || !DriverScripts.SignerAllowed(signer, package.Source, package.Kind))
            {
                TryDelete(file);
                return signer == null ? DriverScriptResult.BadSignature : DriverScriptResult.WrongSigner;
            }
            return Block(ignoreBusy: true) != DriverInstallBlock.None ? DriverScriptResult.HeldBack : null;
        }
    }
}
