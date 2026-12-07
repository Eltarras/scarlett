using Microsoft.Win32.SafeHandles;
using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// The figures behind Settings → Storage: the drives (free space, size, whether one is a microSD card) and how much
    /// room each installed game takes. Sizes are kept in memory and in a small file in the local cache, so Storage shows
    /// the last figures at once; they are measured again in the background once per session, at most one folder per
    /// drive and two at a time, so a microSD card isn't hammered. Never throws: a figure it can't get is unknown.
    /// </summary>
    internal static class StorageService
    {
        private const int MaxParallel = 2;
        private static readonly TimeSpan DriveCacheTime = TimeSpan.FromSeconds(5);
        private static readonly string CachePath = Path.Combine(Windows.Storage.ApplicationData.Current.LocalCacheFolder.Path, "sizes.json");

        private static readonly object Gate = new();
        /// <summary>Known sizes by <see cref="StorageCatalog.SizeKey"/>; null until the cache file is read.</summary>
        private static Dictionary<string, long>? _sizes;
        /// <summary>Measured this session (with a size or without one), so they aren't measured again on every rebuild.</summary>
        private static readonly HashSet<string> _measured = new();
        /// <summary>Waiting or being measured.</summary>
        private static readonly HashSet<string> _pending = new();
        private static readonly List<(Game Game, string Key, string Drive)> _queue = new();
        /// <summary>The drives a folder is being measured on now (one at a time per drive).</summary>
        private static readonly List<string> _busy = new();
        private static bool _batch, _dirty;
        private static IReadOnlyList<StorageDrive> _drives = Array.Empty<StorageDrive>();
        private static DateTime _drivesAt = DateTime.MinValue;

        /// <summary>A game's size was measured (raised on a background thread).</summary>
        public static event Action? SizeMeasured;
        /// <summary>Every size asked for has been measured (raised on a background thread).</summary>
        public static event Action? MeasuringFinished;

        // ── Drives ──────────────────────────────────────────────────────

        /// <summary>
        /// The ready internal and removable drives, by letter. Kept for a few seconds: the Settings summary line asks on
        /// every refresh.
        /// </summary>
        public static IReadOnlyList<StorageDrive> Drives()
        {
            lock (Gate)
                if (DateTime.UtcNow - _drivesAt < DriveCacheTime) return _drives;
            var drives = ReadDrives();
            lock (Gate)
            {
                _drives = drives;
                _drivesAt = DateTime.UtcNow;
            }
            return drives;
        }

        /// <summary>Read the drives again next time (after an uninstall freed space).</summary>
        public static void ForgetDrives()
        {
            lock (Gate) _drivesAt = DateTime.MinValue;
        }

        private static List<StorageDrive> ReadDrives()
        {
            var result = new List<StorageDrive>();
            string? system = StorageCatalog.DriveOf(Environment.SystemDirectory);
            DriveInfo[] all;
            try { all = DriveInfo.GetDrives(); }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Storage] drives: {ex.Message}");
                return result;
            }
            foreach (var drive in all)
            {
                try
                {
                    if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady) continue;
                    if (StorageCatalog.DriveOf(drive.Name) is not { } letter) continue;
                    string? label = null;
                    try { label = drive.VolumeLabel; } catch { }
                    result.Add(new StorageDrive(letter, label,
                        System: string.Equals(letter, system, StringComparison.OrdinalIgnoreCase),
                        Removable: drive.DriveType == DriveType.Removable,
                        MicroSd: IsSdCard(letter),
                        Free: drive.AvailableFreeSpace, Total: drive.TotalSize));
                }
                catch (Exception ex) { DebugLogger.Log($"[Storage] drive {drive.Name}: {ex.Message}"); }
            }
            return result.OrderBy(d => d.Letter, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // IOCTL_STORAGE_QUERY_PROPERTY with StorageDeviceProperty answers a STORAGE_DEVICE_DESCRIPTOR, whose BusType
        // (a STORAGE_BUS_TYPE) is at byte 28: Version, Size, four bytes of device type and flags, four offsets.
        private const uint IoctlStorageQueryProperty = 0x002D1400;
        private const int BusTypeOffset = 28, BusTypeSd = 0x0C, BusTypeMmc = 0x0D;

        /// <summary>
        /// The volume sits on an SD or MMC bus: the microSD slot. Opened with no access rights, which the query needs
        /// and which doesn't need administrator rights. Any failure: not a card.
        /// </summary>
        private static bool IsSdCard(string letter)
        {
            try
            {
                using var handle = CreateFile($@"\\.\{letter}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (handle.IsInvalid) return false;
                // STORAGE_PROPERTY_QUERY: PropertyId = StorageDeviceProperty (0), QueryType = PropertyStandardQuery (0).
                var query = new byte[12];
                var output = new byte[1024];
                if (!DeviceIoControl(handle, IoctlStorageQueryProperty, query, (uint)query.Length, output, (uint)output.Length, out uint returned, IntPtr.Zero)
                    || returned < BusTypeOffset + 4) return false;
                return BitConverter.ToInt32(output, BusTypeOffset) is BusTypeSd or BusTypeMmc;
            }
            catch { return false; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] inBuffer, uint inLength, byte[] outBuffer, uint outLength, out uint returned, IntPtr overlapped);

        // ── Game sizes ──────────────────────────────────────────────────

        /// <summary>The game's size in bytes when known (from this session or the cache file), else null.</summary>
        public static long? SizeOf(Game game)
        {
            lock (Gate)
            {
                Load();
                return _sizes!.TryGetValue(StorageCatalog.SizeKey(game), out var bytes) && bytes > 0 ? bytes : null;
            }
        }

        /// <summary>Measured this session and nothing was found (no folder, nothing readable): the size is unknown.</summary>
        public static bool FoundNothing(Game game)
        {
            string key = StorageCatalog.SizeKey(game);
            lock (Gate)
            {
                Load();
                return _measured.Contains(key) && !_sizes!.ContainsKey(key);
            }
        }

        /// <summary>
        /// Measure these games in the background, in this order, unless they were measured this session or already are
        /// being measured. <see cref="SizeMeasured"/> follows each one, <see cref="MeasuringFinished"/> the last one;
        /// nothing is raised when there is nothing new to measure.
        /// </summary>
        public static void Measure(IEnumerable<Game> games)
        {
            lock (Gate)
            {
                Load();
                foreach (var game in games)
                {
                    string key = StorageCatalog.SizeKey(game);
                    if (_measured.Contains(key) || !_pending.Add(key)) continue;
                    _queue.Add((game, key, StorageCatalog.DriveOf(game) ?? ""));
                    _batch = true;
                }
            }
            Pump();
        }

        /// <summary>Drop the measurements not started yet (Settings closed). The ones running finish and are kept.</summary>
        public static void CancelPending()
        {
            lock (Gate)
            {
                foreach (var job in _queue) _pending.Remove(job.Key);
                _queue.Clear();
            }
            Pump();
        }

        /// <summary>Start what can start (one folder per drive, <see cref="MaxParallel"/> in all); report the end of a batch.</summary>
        private static void Pump()
        {
            bool finished = false;
            lock (Gate)
            {
                while (_busy.Count < MaxParallel)
                {
                    int next = _queue.FindIndex(job => !_busy.Contains(job.Drive, StringComparer.OrdinalIgnoreCase));
                    if (next < 0) break;
                    var job = _queue[next];
                    _queue.RemoveAt(next);
                    _busy.Add(job.Drive);
                    _ = Task.Run(() => Run(job.Game, job.Key, job.Drive));
                }
                if (_batch && _queue.Count == 0 && _busy.Count == 0)
                {
                    _batch = false;
                    finished = true;
                }
            }
            if (!finished) return;
            Save();
            try { MeasuringFinished?.Invoke(); }
            catch (Exception ex) { DebugLogger.Log($"[Storage] finished handler: {ex.Message}"); }
        }

        private static void Run(Game game, string key, string drive)
        {
            long size = 0;
            try { size = MeasureOne(game); }
            catch (Exception ex) { DebugLogger.Log($"[Storage] {game.Key} not measured: {ex.Message}"); }
            lock (Gate)
            {
                _measured.Add(key);
                _pending.Remove(key);
                _busy.Remove(drive);
                if (size > 0)
                {
                    if (!_sizes!.TryGetValue(key, out var old) || old != size)
                    {
                        _sizes[key] = size;
                        _dirty = true;
                    }
                }
                else if (_sizes!.Remove(key)) _dirty = true;
            }
            try { SizeMeasured?.Invoke(); }
            catch (Exception ex) { DebugLogger.Log($"[Storage] size handler: {ex.Message}"); }
            Pump();
        }

        /// <summary>Steam's own figure from the game's manifest when it has one, else the folder measured.</summary>
        private static long MeasureOne(Game game)
        {
            if (game.Source == GameSource.Steam && SteamSize(game) is long steam and > 0) return steam;
            return FolderSize(game.InstallDir);
        }

        /// <summary>SizeOnDisk from appmanifest_{appid}.acf, preferring the library folder the game is installed in.</summary>
        private static long? SteamSize(Game game)
        {
            string dir = game.InstallDir ?? "";
            var folders = GameSources.SteamAppsFolders()
                .OrderByDescending(folder => dir.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
            foreach (var folder in folders)
            {
                var manifest = Path.Combine(folder, $"appmanifest_{game.SourceId}.acf");
                if (!File.Exists(manifest)) continue;
                var state = VdfNode.Parse(File.ReadAllText(manifest)).Child("AppState");
                return long.TryParse(state?.Get("SizeOnDisk"), out var bytes) && bytes > 0 ? bytes : null;
            }
            return null;
        }

        /// <summary>
        /// The lengths of every file under <paramref name="dir"/>, skipping what can't be read and never following a
        /// junction or symbolic link (which could lead to another drive or back into the folder). 0 when there's nothing.
        /// </summary>
        private static long FolderSize(string? dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            };
            long total = 0;
            foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*", options))
            {
                try { total += file.Length; }
                catch { }
            }
            return total;
        }

        // ── Cache file ──────────────────────────────────────────────────

        /// <summary>Read the cache file once (under <see cref="Gate"/>).</summary>
        private static void Load()
        {
            if (_sizes != null) return;
            try
            {
                if (File.Exists(CachePath))
                    _sizes = JsonSerializer.Deserialize(File.ReadAllText(CachePath), ScarlettJsonContext.Default.DictionaryStringInt64);
            }
            catch (Exception ex) { DebugLogger.Log($"[Storage] size cache: {ex.Message}"); }
            _sizes ??= new();
        }

        private static void Save()
        {
            string json;
            lock (Gate)
            {
                if (!_dirty || _sizes == null) return;
                json = JsonSerializer.Serialize(_sizes, ScarlettJsonContext.Default.DictionaryStringInt64);
                _dirty = false;
            }
            try { File.WriteAllText(CachePath, json); }
            catch (Exception ex) { DebugLogger.Log($"[Storage] size cache save: {ex.Message}"); }
        }
    }
}
