using Scarlett.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// A game found on this device for an emulator.
    /// </summary>
    /// <param name="Path">What the emulator is given: the ROM or disc image, or a PS3 or Wii U game's program file.</param>
    /// <param name="Origin">Where it was found, for the add list: "EmuDeck", "RetroBat", "RetroArch", "Dolphin"…</param>
    /// <param name="Emulator">The emulator it would start with ("dolphin", "retroarch:snes9x"), or null when none is installed.</param>
    /// <param name="LocalCover">Box art already on disk (scraped by ES-DE, RetroBat or RetroArch), or null.</param>
    internal sealed record FoundRom(
        string Name, EmuPlatform Platform, string Path, string Origin, string? Emulator, EmulatorCommand? Command, string? LocalCover)
    {
        public bool Playable => Command != null;
    }

    /// <summary>Where to look. The app fills this in from Windows; tests point it at a folder they made.</summary>
    internal sealed class EmulationPlaces
    {
        /// <summary>Folders that may hold an emulator themselves.</summary>
        public List<string> EmulatorDirs { get; } = new();
        /// <summary>Folders whose subfolders may hold emulators (Program Files, EmuDeck's Emulators folder).</summary>
        public List<string> EmulatorParents { get; } = new();
        /// <summary>Places EmuDeck may have written its settings.ps1.</summary>
        public List<string> EmuDeckSettings { get; } = new();
        /// <summary>Folders that may be, or hold, a RetroBat folder (each drive, and its Games folder).</summary>
        public List<string> RetroBatParents { get; } = new();
        /// <summary>Folders with one subfolder per system ("roms\psx", "roms\gba").</summary>
        public List<string> RomRoots { get; } = new();
        /// <summary>ES-DE "downloaded_media" folders (box art it scraped).</summary>
        public List<string> MediaRoots { get; } = new();
        /// <summary>ES-DE "gamelists" folders (the names it scraped).</summary>
        public List<string> GamelistRoots { get; } = new();
        public string? Documents { get; set; }
        public string? AppData { get; set; }
    }

    /// <summary>A RetroArch core ("snes9x") and the copy of RetroArch it belongs to.</summary>
    internal sealed record FoundCore(string Name, string Path, InstalledEmulator RetroArch);

    internal sealed record EmulationScanResult(List<InstalledEmulator> Emulators, List<FoundRom> Games, List<FoundCore> Cores);

    /// <summary>
    /// Finds emulators and their games: EmuDeck's and RetroBat's ROM folders, the game folders each emulator was set up with, and
    /// RetroArch's playlists. Only reads; nothing is written, moved or downloaded.
    /// </summary>
    internal sealed class EmulationScan
    {
        private const int MaxFilesPerFolder = 20000;
        private static readonly string[] CoverTypes = { ".png", ".jpg", ".jpeg", ".webp" };

        private readonly EmulationPlaces _places;
        private readonly Dictionary<string, InstalledEmulator> _emulators = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, FoundRom> _games = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>A copy of RetroArch. Each has its own settings, cores and playlists.</summary>
        private sealed record RetroArchCopy(InstalledEmulator Program, string Cfg, Dictionary<string, string> Cores);

        private readonly List<RetroArchCopy> _retroArchs = new();
        /// <summary>Every RetroArch core by name, with the copy it belongs to. The first copy that has a core wins.</summary>
        private readonly Dictionary<string, (InstalledEmulator RetroArch, string Path)> _cores = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>
        /// A RetroBat folder: roms\&lt;system&gt; beside emulators\&lt;emulator&gt;, on any drive. Its emulators are kept apart
        /// from the others: its games start with them, and any other game only when nothing else can run it, so a RetroBat
        /// on the device never changes what a game already in the library starts with.
        /// </summary>
        private sealed record RetroBatCopy(string Dir, List<InstalledEmulator> Emulators, RetroArchCopy? RetroArch);

        private readonly List<RetroBatCopy> _retroBats = new();
        private readonly Dictionary<string, Dictionary<string, string>> _gamelists = new(StringComparer.OrdinalIgnoreCase);

        private EmulationScan(EmulationPlaces places) => _places = places;

        public static EmulationScanResult Run(EmulationPlaces places)
        {
            var scan = new EmulationScan(places);
            scan.ReadEmuDeck();
            var every = Emulators.FindEvery(places.EmulatorDirs, places.EmulatorParents);
            foreach (var e in every) scan._emulators.TryAdd(e.Def.Id, e);
            foreach (var copy in every.Where(e => e.Def.Id == Emulators.RetroArch)) scan.UseRetroArch(copy);
            foreach (var parent in places.RetroBatParents.Distinct(StringComparer.OrdinalIgnoreCase)) scan.Try(() => scan.FindRetroBat(parent));
            foreach (var root in places.RomRoots.Distinct(StringComparer.OrdinalIgnoreCase)) scan.Try(() => scan.ScanRomRoot(root));
            scan.Try(scan.ScanDolphin);
            scan.Try(() => scan.ScanGameList("pcsx2", "ps2", "PCSX2", "inis\\PCSX2.ini"));
            scan.Try(() => scan.ScanGameList("duckstation", "psx", "DuckStation", "settings.ini"));
            scan.Try(scan.ScanPpsspp);
            scan.Try(scan.ScanCemu);
            scan.Try(scan.ScanRpcs3);
            scan.Try(scan.ScanRyujinx);
            scan.Try(scan.ScanXemu);
            scan.Try(scan.ScanRetroArchPlaylists);
            // Last, so a game that was found another way keeps the emulator it has there.
            scan.Try(scan.ScanRetroBats);
            foreach (var bat in scan._retroBats)
            {
                foreach (var e in bat.Emulators) scan._emulators.TryAdd(e.Def.Id, e);
                if (bat.RetroArch is { } ra)
                    foreach (var (name, path) in ra.Cores) scan._cores.TryAdd(name, (ra.Program, path));
            }
            var games = scan._games.Values
                .OrderBy(g => g.Platform.Name, StringComparer.OrdinalIgnoreCase).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            var cores = scan._cores.Select(c => new FoundCore(c.Key, c.Value.Path, c.Value.RetroArch))
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
            return new EmulationScanResult(scan._emulators.Values.ToList(), games, cores);
        }

        /// <summary>A stable library key for a ROM, so removing and adding a game again keeps its artwork and play time.</summary>
        public static string KeyFor(string romPath)
        {
            var hash = SHA1.HashData(Encoding.UTF8.GetBytes(romPath.ToLowerInvariant()));
            return "emu:" + Convert.ToHexString(hash, 0, 6).ToLowerInvariant();
        }

        /// <summary>The library entry for a found game. It must be playable.</summary>
        public static Game ToGame(FoundRom rom, long added) => new()
        {
            Key = KeyFor(rom.Path),
            Source = GameSource.Emulated,
            SourceId = rom.Path,
            Name = rom.Name,
            Platform = rom.Platform.Id,
            Emulator = rom.Emulator,
            LaunchKind = LaunchKind.Exe,
            LaunchTarget = rom.Command!.Exe,
            LaunchArgs = rom.Command.Arguments,
            WorkingDir = Path.GetDirectoryName(rom.Command.Exe),
            LocalCover = rom.LocalCover,
            Added = added,
        };

        /// <summary>
        /// Brings an added game up to date with a fresh scan: the emulator may have moved or been replaced, and box art may
        /// have been scraped since. Returns true if anything changed.
        /// </summary>
        public static bool Update(Game game, FoundRom rom)
        {
            if (rom.Command == null) return false;
            bool changed = game.LaunchTarget != rom.Command.Exe || game.LaunchArgs != rom.Command.Arguments
                           || game.Emulator != rom.Emulator || (game.LocalCover == null && rom.LocalCover != null);
            if (!changed) return false;
            game.LaunchTarget = rom.Command.Exe;
            game.LaunchArgs = rom.Command.Arguments;
            game.WorkingDir = Path.GetDirectoryName(rom.Command.Exe);
            game.Emulator = rom.Emulator;
            game.LocalCover ??= rom.LocalCover;
            return true;
        }

        private void Try(Action step)
        {
            try { step(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                DebugLogger.Log($"[Emulation] a scan step failed: {ex.Message}");
            }
        }

        // ── EmuDeck ─────────────────────────────────────────────────────

        private void ReadEmuDeck()
        {
            foreach (var file in _places.EmuDeckSettings.Where(File.Exists))
            {
                Dictionary<string, string> settings;
                try { settings = EmulatorConfigs.EmuDeckSettings(File.ReadAllText(file)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                string? emulation = settings.GetValueOrDefault("emulationPath");
                if (settings.GetValueOrDefault("romsPath") is { Length: > 0 } roms) _places.RomRoots.Add(roms);
                else if (!string.IsNullOrEmpty(emulation)) _places.RomRoots.Add(Path.Combine(emulation, "roms"));
                if (!string.IsNullOrEmpty(emulation))
                {
                    _places.MediaRoots.Add(Path.Combine(emulation, "storage", "downloaded_media"));
                    _places.MediaRoots.Add(Path.Combine(emulation, "tools", "downloaded_media"));
                    _places.GamelistRoots.Add(Path.Combine(emulation, "storage", "es-de", "gamelists"));
                }
                if (settings.GetValueOrDefault("emusPath") is { Length: > 0 } emus) _places.EmulatorParents.Insert(0, emus);
                if (settings.GetValueOrDefault("esdePath") is { Length: > 0 } esde) _places.EmulatorParents.Add(Path.Combine(esde, "Emulators"));
            }
        }

        private void ScanRomRoot(string root)
        {
            if (!Directory.Exists(root)) return;
            foreach (var folder in Directory.EnumerateDirectories(root))
            {
                string system = Path.GetFileName(folder);
                if (EmuPlatforms.FromFolder(system) is not EmuPlatform platform) continue;
                Try(() => AddFolder(folder, platform, "EmuDeck", recursive: true, system));
            }
        }

        // ── RetroBat ────────────────────────────────────────────────────

        /// <summary>
        /// The RetroBat folders in <paramref name="parent"/>, or the folder itself: whatever holds retrobat.exe, and a folder
        /// named RetroBat with only the games (moved to a memory card, say).
        /// </summary>
        private void FindRetroBat(string parent)
        {
            if (!Directory.Exists(parent)) return;
            foreach (var dir in Directory.EnumerateDirectories(parent).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).Prepend(parent))
            {
                bool named = Path.GetFileName(dir).Equals("RetroBat", StringComparison.OrdinalIgnoreCase);
                if (!File.Exists(Path.Combine(dir, "retrobat.exe")) && !(named && Directory.Exists(Path.Combine(dir, "roms")))) continue;
                var emulators = Emulators.Find(Array.Empty<string>(), new[] { Path.Combine(dir, "emulators") });
                var retroArch = emulators.FirstOrDefault(e => e.Def.Id == Emulators.RetroArch);
                _retroBats.Add(new RetroBatCopy(dir, emulators, retroArch == null ? null : ReadRetroArch(retroArch)));
            }
        }

        private void ScanRetroBats()
        {
            // RetroBat's guide to keeping games on another drive links roms, or one system's folder in it, to the real one:
            // the real folder is used, once, so its games aren't listed under both paths.
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var bat in _retroBats)
                Try(() =>
                {
                    var roms = RealFolder(Path.Combine(bat.Dir, "roms"));
                    if (!Directory.Exists(roms)) return;
                    foreach (var folder in Directory.EnumerateDirectories(roms))
                    {
                        if (EmuPlatforms.FromFolder(Path.GetFileName(folder)) is not EmuPlatform platform) continue;
                        Try(() =>
                        {
                            var real = RealFolder(folder);
                            if (done.Add(real)) AddFolder(real, platform, "RetroBat", recursive: true, bat: bat);
                        });
                    }
                });
        }

        /// <summary>Where a linked folder (a junction or symbolic link) leads, or the folder itself.</summary>
        private static string RealFolder(string folder)
        {
            try { return Directory.ResolveLinkTarget(folder, returnFinalTarget: true)?.FullName ?? folder; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return folder; }
        }

        /// <summary>
        /// What RetroBat's gamelist.xml, in the system's own ROM folder, says about its games, by path in that folder. Box art
        /// is "thumbnail" there; "image" is usually a screenshot, so it isn't used.
        /// </summary>
        private static Dictionary<string, (string? Name, string? Cover)> RetroBatGamelist(string folder)
        {
            var games = new Dictionary<string, (string?, string?)>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, game) in GamelistGames(Path.Combine(folder, "gamelist.xml")))
            {
                string? name = game.Element("name")?.Value.Trim();
                string? cover = new[] { "thumbnail", "boxart" }
                    .Select(tag => game.Element(tag)?.Value.Trim())
                    .Where(file => !string.IsNullOrEmpty(file) && CoverTypes.Contains(Path.GetExtension(file).ToLowerInvariant()))
                    .Select(file => Path.GetFullPath(Path.Combine(folder, InFolder(file!))))
                    .FirstOrDefault(File.Exists);
                games.TryAdd(path, (string.IsNullOrEmpty(name) ? null : name, cover));
            }
            return games;
        }

        // ── A folder of games for one system ────────────────────────────

        private void AddFolder(string folder, EmuPlatform platform, string origin, bool recursive, string? system = null, RetroBatCopy? bat = null)
        {
            if (!Directory.Exists(folder)) return;
            var listing = bat == null ? null : RetroBatGamelist(folder);
            if (platform.Id == "ps3") { AddPs3Folder(folder, origin, bat, listing); return; }
            var files = Files(folder, recursive ? 4 : 0);
            foreach (var file in RomNames.Launchable(files, platform, File.ReadLines))
            {
                string name = RomNames.Clean(file);
                string leaf = Path.GetFileName(file);
                var scraped = listing?.GetValueOrDefault(Relative(folder, file)) ?? default;
                if (leaf.EndsWith(".rpx", StringComparison.OrdinalIgnoreCase))
                {
                    // An unpacked Wii U game: <Game>\code\game.rpx, with its title in <Game>\meta\meta.xml.
                    var code = Path.GetDirectoryName(file);
                    var game = Path.GetDirectoryName(code);
                    if (game == null || !Path.GetFileName(code)!.Equals("code", StringComparison.OrdinalIgnoreCase)) continue;
                    name = ReadText(Path.Combine(game, "meta", "meta.xml"), 256 * 1024) is string meta && EmulatorConfigs.WiiUTitle(meta) is string title
                        ? title : RomNames.Clean(Path.GetFileName(game) + ".x");
                }
                else if (leaf.Equals("default.xex", StringComparison.OrdinalIgnoreCase))
                    name = RomNames.Clean(Path.GetFileName(Path.GetDirectoryName(file) ?? "") + ".x");
                else if (system != null && GamelistName(system, folder, file) is string listed)
                    name = listed;
                Add(scraped.Name ?? name, platform, file, origin, cover: system == null ? scraped.Cover : MediaCover(system, file), bat: bat);
            }
        }

        /// <summary>
        /// PS3 games are folders: a disc dump has PS3_GAME\USRDIR\EBOOT.BIN, a downloaded game USRDIR\EBOOT.BIN, and the
        /// title is in PARAM.SFO beside USRDIR.
        /// </summary>
        private void AddPs3Folder(string folder, string origin, RetroBatCopy? bat = null, Dictionary<string, (string? Name, string? Cover)>? listing = null)
        {
            foreach (var dir in Directory.EnumerateDirectories(folder).Prepend(folder).Take(2000))
                AddPs3Game(dir, origin, bat, listing?.GetValueOrDefault(Relative(folder, dir)).Cover);
        }

        private bool AddPs3Game(string dir, string origin, RetroBatCopy? bat = null, string? cover = null)
        {
            foreach (var inner in new[] { Path.Combine(dir, "PS3_GAME"), dir })
            {
                var eboot = Path.Combine(inner, "USRDIR", "EBOOT.BIN");
                if (!File.Exists(eboot)) continue;
                string? title = null;
                try
                {
                    var sfo = Path.Combine(inner, "PARAM.SFO");
                    if (File.Exists(sfo) && new FileInfo(sfo).Length < 64 * 1024) title = EmulatorConfigs.SfoTitle(File.ReadAllBytes(sfo));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                var folderName = Path.GetFileName(dir.TrimEnd('\\'));
                if (folderName.EndsWith(".ps3", StringComparison.OrdinalIgnoreCase)) folderName = folderName[..^4];
                Add(title ?? RomNames.Clean(folderName + ".x"), EmuPlatforms.Get("ps3"), eboot, origin, cover, bat: bat);
                return true;
            }
            return false;
        }

        private void Add(string name, EmuPlatform platform, string path, string origin, string? cover, string? core = null, RetroArchCopy? playlistOf = null, RetroBatCopy? bat = null)
        {
            if (_games.TryGetValue(path, out var known))
            {
                if (known.LocalCover == null && cover != null) _games[path] = known with { LocalCover = cover };
                return;
            }
            var (emulator, command) = Resolve(platform, path, core, playlistOf, bat);
            _games[path] = new FoundRom(name, platform, path, origin, emulator, command, cover);
        }

        // ── Which emulator ──────────────────────────────────────────────

        /// <summary>
        /// The emulator for a game: the RetroArch core its playlist names, else the platform's standalone emulator, else a
        /// RetroArch core that runs the platform. A game from a playlist starts with the copy of RetroArch the playlist is
        /// in when that copy can run it. A game in a RetroBat folder starts with that RetroBat's emulators, then another
        /// RetroBat's; for any other game RetroBat's come last.
        /// </summary>
        private (string? Emulator, EmulatorCommand? Command) Resolve(EmuPlatform platform, string rom, string? core, RetroArchCopy? playlistOf, RetroBatCopy? bat)
        {
            if (bat != null)
                foreach (var own in _retroBats.OrderByDescending(b => b == bat))
                    if (ResolveIn(own, platform, rom) is { } start) return start;
            if (core != null && playlistOf != null && PlaylistCore(core, playlistOf) is { } chosen)
                return ($"{Emulators.RetroArch}:{Emulators.CoreName(chosen.Path)}", Emulators.Command(chosen.RetroArch, rom, chosen.Path));
            foreach (var id in platform.Emulators)
                if (_emulators.TryGetValue(id, out var emulator))
                    return (id, Emulators.Command(emulator, rom));
            foreach (var name in platform.Cores)
                if (playlistOf != null && playlistOf.Cores.TryGetValue(name, out var own))
                    return ($"{Emulators.RetroArch}:{name}", Emulators.Command(playlistOf.Program, rom, own));
            foreach (var name in platform.Cores)
                if (_cores.TryGetValue(name, out var any))
                    return ($"{Emulators.RetroArch}:{name}", Emulators.Command(any.RetroArch, rom, any.Path));
            foreach (var other in _retroBats)
                if (ResolveIn(other, platform, rom) is { } start) return start;
            return (null, null);
        }

        /// <summary>The emulator in one RetroBat folder that runs a game, or null.</summary>
        private static (string? Emulator, EmulatorCommand? Command)? ResolveIn(RetroBatCopy bat, EmuPlatform platform, string rom)
        {
            foreach (var id in platform.Emulators)
                if (bat.Emulators.FirstOrDefault(e => e.Def.Id == id) is { } emulator)
                    return (id, Emulators.Command(emulator, rom));
            if (bat.RetroArch is { } ra)
                foreach (var name in platform.Cores)
                    if (ra.Cores.TryGetValue(name, out var core))
                        return ($"{Emulators.RetroArch}:{name}", Emulators.Command(ra.Program, rom, core));
            return null;
        }

        /// <summary>
        /// A playlist's core as a file that exists, and the RetroArch to start it with: the core of that name in the
        /// playlist's own copy, else in another copy, else the path the playlist gives.
        /// </summary>
        private (InstalledEmulator RetroArch, string Path)? PlaylistCore(string core, RetroArchCopy playlistOf)
        {
            string name = Emulators.CoreName(core);
            if (playlistOf.Cores.TryGetValue(name, out var own)) return (playlistOf.Program, own);
            if (_cores.TryGetValue(name, out var other)) return other;
            return Path.IsPathFullyQualified(core) && File.Exists(core) ? (playlistOf.Program, core) : null;
        }

        /// <summary>Read a copy of RetroArch and offer its cores to every game.</summary>
        private void UseRetroArch(InstalledEmulator ra)
        {
            var copy = ReadRetroArch(ra);
            foreach (var (name, path) in copy.Cores) _cores.TryAdd(name, (ra, path));
            _retroArchs.Add(copy);
        }

        private RetroArchCopy ReadRetroArch(InstalledEmulator ra)
        {
            string cfg = ReadText(Path.Combine(ra.Dir, "retroarch.cfg"), 2 * 1024 * 1024) ?? "";
            var cores = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var dir = EmulatorConfigs.RetroArchFolder(cfg, "libretro_directory", ra.Dir) ?? Path.Combine(ra.Dir, "cores");
            if (Directory.Exists(dir))
                Try(() =>
                {
                    foreach (var dll in Directory.EnumerateFiles(dir, "*_libretro.dll"))
                        cores.TryAdd(Emulators.CoreName(dll), dll);
                });
            return new RetroArchCopy(ra, cfg, cores);
        }

        // ── Emulators' own game folders ─────────────────────────────────

        /// <summary>
        /// An emulator's settings file: beside the program for a portable copy (a "portable.txt" or "portable.ini"
        /// marker, or the file simply being there), else in the per-user folders it uses.
        /// </summary>
        private string? ConfigText(string emulatorId, string portable, params string?[] perUser)
        {
            if (!_emulators.TryGetValue(emulatorId, out var emulator)) return null;
            foreach (var file in perUser.Prepend(Path.Combine(emulator.Dir, portable)))
                if (file != null && ReadText(file, 4 * 1024 * 1024) is string text) return text;
            return null;
        }

        private static string? In(string? folder, params string[] parts) => folder == null ? null : Path.Combine(parts.Prepend(folder).ToArray());

        private void ScanDolphin()
        {
            var text = ConfigText("dolphin", "User\\Config\\Dolphin.ini",
                In(_places.Documents, "Dolphin Emulator", "Config", "Dolphin.ini"), In(_places.AppData, "Dolphin Emulator", "Config", "Dolphin.ini"));
            if (text == null) return;
            var gc = EmuPlatforms.Get("gc");
            var wii = EmuPlatforms.Get("wii");
            foreach (var folder in EmulatorConfigs.DolphinGameFolders(text))
            {
                if (!Directory.Exists(folder.Path)) continue;
                var files = Files(folder.Path, folder.Recursive ? 4 : 0).Where(f => gc.Accepts(f) || wii.Accepts(f)).ToList();
                foreach (var file in RomNames.Launchable(files, wii, File.ReadLines).Union(RomNames.Launchable(files, gc, File.ReadLines), StringComparer.OrdinalIgnoreCase))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    string? id = ext == ".m3u" ? "gc" : EmulatorConfigs.DolphinPlatform(ext, Head(file, ext == ".ciso" ? 0x8020 : 0x60), Length(file));
                    if (id != null) Add(RomNames.Clean(file), EmuPlatforms.Get(id), file, "Dolphin", cover: null);
                }
            }
        }

        private void ScanGameList(string emulatorId, string platformId, string name, string portable)
        {
            var text = ConfigText(emulatorId, portable, In(_places.Documents, name, portable));
            if (text == null) return;
            foreach (var folder in EmulatorConfigs.GameListFolders(text))
                AddFolder(folder.Path, EmuPlatforms.Get(platformId), name, folder.Recursive);
        }

        private void ScanPpsspp()
        {
            var text = ConfigText("ppsspp", "memstick\\PSP\\SYSTEM\\ppsspp.ini", In(_places.Documents, "PPSSPP", "PSP", "SYSTEM", "ppsspp.ini"));
            if (text == null) return;
            var psp = EmuPlatforms.Get("psp");
            foreach (var folder in EmulatorConfigs.PpssppGameFolders(text)) AddFolder(folder.Path, psp, "PPSSPP", folder.Recursive);
            foreach (var file in EmulatorConfigs.PpssppRecent(text))
                if (psp.Accepts(file) && File.Exists(file)) Add(RomNames.Clean(file), psp, file, "PPSSPP", cover: null);
        }

        private void ScanCemu()
        {
            var text = ConfigText("cemu", "settings.xml", In(_places.AppData, "Cemu", "settings.xml"));
            if (text == null) return;
            foreach (var folder in EmulatorConfigs.CemuGameFolders(text)) AddFolder(folder.Path, EmuPlatforms.Get("wiiu"), "Cemu", recursive: true);
        }

        private void ScanRpcs3()
        {
            var text = ConfigText("rpcs3", "config\\games.yml") ?? ConfigText("rpcs3", "games.yml");
            if (text == null) return;
            foreach (var dir in EmulatorConfigs.Rpcs3GameFolders(text))
                if (Directory.Exists(dir)) AddPs3Game(dir, "RPCS3");
        }

        private void ScanRyujinx()
        {
            var text = ConfigText("ryujinx", "portable\\Config.json", In(_places.AppData, "Ryujinx", "Config.json"));
            if (text == null) return;
            foreach (var folder in EmulatorConfigs.RyujinxGameFolders(text)) AddFolder(folder.Path, EmuPlatforms.Get("switch"), "Ryujinx", folder.Recursive);
        }

        private void ScanXemu()
        {
            var text = ConfigText("xemu", "xemu.toml", In(_places.AppData, "xemu", "xemu", "xemu.toml"));
            if (text == null) return;
            foreach (var folder in EmulatorConfigs.XemuGameFolders(text)) AddFolder(folder.Path, EmuPlatforms.Get("xbox"), "xemu", folder.Recursive);
        }

        // ── RetroArch playlists ─────────────────────────────────────────

        private void ScanRetroArchPlaylists()
        {
            foreach (var copy in _retroArchs) Try(() => ScanRetroArchPlaylists(copy));
        }

        private void ScanRetroArchPlaylists(RetroArchCopy copy)
        {
            var ra = copy.Program;
            var playlists = EmulatorConfigs.RetroArchFolder(copy.Cfg, "playlist_directory", ra.Dir) ?? Path.Combine(ra.Dir, "playlists");
            var thumbnails = EmulatorConfigs.RetroArchFolder(copy.Cfg, "thumbnails_directory", ra.Dir) ?? Path.Combine(ra.Dir, "thumbnails");
            if (!Directory.Exists(playlists)) return;
            foreach (var file in Directory.EnumerateFiles(playlists, "*.lpl"))
            {
                string playlist = Path.GetFileNameWithoutExtension(file);
                // History and favourites repeat games from the system playlists, without saying which system.
                if (playlist.StartsWith("content_", StringComparison.OrdinalIgnoreCase)) continue;
                if (ReadText(file, 16 * 1024 * 1024) is not string text) continue;
                foreach (var item in EmulatorConfigs.RetroArchPlaylist(text, out var defaultCore))
                {
                    string onDisk = item.Path.Split('#')[0];
                    if (!Path.IsPathFullyQualified(onDisk) || !File.Exists(onDisk)) continue;
                    var platform = EmuPlatforms.FromLibretro(item.Database) ?? EmuPlatforms.FromLibretro(playlist) ?? EmuPlatforms.Other;
                    string label = item.Label.Length > 0 ? item.Label : Path.GetFileNameWithoutExtension(onDisk);
                    string? cover = CoverTypes.Select(t => Path.Combine(thumbnails, playlist, "Named_Boxarts", RomNames.ThumbnailName(label) + t)).FirstOrDefault(File.Exists);
                    Add(RomNames.Clean(label + ".x"), platform, item.Path, "RetroArch", cover, core: item.CorePath ?? defaultCore, playlistOf: copy);
                }
            }
        }

        // ── ES-DE's scraped names and box art ───────────────────────────

        private string? MediaCover(string system, string rom)
        {
            string name = Path.GetFileNameWithoutExtension(rom);
            foreach (var root in _places.MediaRoots)
                foreach (var kind in new[] { "covers", "3dboxes" })
                    foreach (var type in CoverTypes)
                    {
                        var file = Path.Combine(root, system, kind, name + type);
                        if (File.Exists(file)) return file;
                    }
            return null;
        }

        /// <summary>The name ES-DE scraped for a ROM (its gamelist.xml), which matters most for arcade sets ("sf2.zip").</summary>
        private string? GamelistName(string system, string systemFolder, string rom)
        {
            if (!_gamelists.TryGetValue(system, out var names))
            {
                names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var root in _places.GamelistRoots)
                    foreach (var (path, game) in GamelistGames(Path.Combine(root, system, "gamelist.xml")))
                        if (game.Element("name")?.Value.Trim() is { Length: > 0 } name) names.TryAdd(path, name);
                _gamelists[system] = names;
            }
            if (names.Count == 0) return null;
            return names.GetValueOrDefault(Relative(systemFolder, rom));
        }

        /// <summary>The games in an EmulationStation gamelist.xml, each with its path in the system's ROM folder; none when it can't be read.</summary>
        private static List<(string Path, XElement Game)> GamelistGames(string file)
        {
            var games = new List<(string, XElement)>();
            if (ReadText(file, 32 * 1024 * 1024) is not string xml) return games;
            try
            {
                foreach (var game in XDocument.Parse(xml).Descendants("game"))
                    if (game.Element("path")?.Value.Trim() is { Length: > 0 } path) games.Add((InFolder(path), game));
            }
            catch (System.Xml.XmlException) { }
            return games;
        }

        /// <summary>"./images/Game.png" → "images/Game.png". Only the "./" goes: ".hack" is a game's name.</summary>
        private static string InFolder(string path)
        {
            path = path.Replace('\\', '/');
            return path.StartsWith("./", StringComparison.Ordinal) ? path[2..] : path;
        }

        private static string Relative(string folder, string path) => Path.GetRelativePath(folder, path).Replace('\\', '/');

        // ── Files ───────────────────────────────────────────────────────

        private static List<string> Files(string folder, int depth)
        {
            try
            {
                return Directory.EnumerateFiles(folder, "*", new EnumerationOptions
                {
                    RecurseSubdirectories = depth > 0, MaxRecursionDepth = depth, IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
                }).Take(MaxFilesPerFolder).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(); }
        }

        private static string? ReadText(string file, long maxBytes)
        {
            try
            {
                var info = new FileInfo(file);
                return info.Exists && info.Length <= maxBytes ? File.ReadAllText(file) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }

        private static byte[] Head(string file, int count)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var buffer = new byte[count];
                int read = stream.ReadAtLeast(buffer, count, throwOnEndOfStream: false);
                return read == count ? buffer : buffer[..read];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Array.Empty<byte>(); }
        }

        private static long Length(string file)
        {
            try { return new FileInfo(file).Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
        }
    }
}
