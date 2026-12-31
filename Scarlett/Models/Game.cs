using System.Text.Json.Serialization;

namespace Scarlett.Models
{
    public enum GameSource { Steam, Xbox, Epic, Gog, Manual, Emulated, Ubisoft, Ea, BattleNet, RecompLauncher }

    public enum LaunchKind { Uri, Aumid, Exe }

    /// <summary>One installed game, from any store. Serialized to the library cache.</summary>
    public sealed class Game
    {
        /// <summary>Stable unique key, e.g. "steam:1030300".</summary>
        public string Key { get; set; } = "";
        public GameSource Source { get; set; }
        /// <summary>Store-specific id: Steam appid, Xbox package family name, Epic AppName, GOG id, Ubisoft's number, EA's content ID, Battle.net's launch code, RecompLauncher's id; an emulated game's ROM path.</summary>
        public string SourceId { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>The store's own name when you renamed the game (see GameNames); null when not renamed.</summary>
        public string? StoreName { get; set; }
        /// <summary>
        /// The name used to find art and store data. Store games keep their store name, so renaming only changes what's shown.
        /// Games you added yourself (emulated ones too) have no store record, so their (new) name is the best match.
        /// </summary>
        [JsonIgnore]
        public string MatchName => Source is GameSource.Manual or GameSource.Emulated ? Name : StoreName ?? Name;
        /// <summary>The original game this one is a version of (RecompLauncher's), when it goes by another name; else null.</summary>
        public string? OriginalName { get; set; }
        /// <summary><see cref="Name"/> is one the player gave the game (see GameNames), not just the store's in another language.</summary>
        [JsonIgnore]
        public bool Renamed { get; set; }
        /// <summary>
        /// What art and details are looked up by: the name the player gave the game, else <see cref="FoundName"/>. Never what
        /// puts copies on one tile (<see cref="MatchName"/>): two versions of a game are two games.
        /// </summary>
        [JsonIgnore]
        public string LookupName => Renamed ? Name : FoundName;
        /// <summary>
        /// What art and details are looked up by without the player's name for the game: the original game's name where there
        /// is one, which is the one stores and databases know.
        /// </summary>
        [JsonIgnore]
        public string FoundName => OriginalName ?? MatchName;
        /// <summary>The names to look the game up by, in turn: one the player made up may be known nowhere.</summary>
        [JsonIgnore]
        public string[] LookupNames => LookupName == FoundName ? new[] { FoundName } : new[] { LookupName, FoundName };
        /// <summary>Listed under Library → Apps instead of games: Steam's software, apps you added, and titles you moved there (see TitleKinds).</summary>
        public bool IsApp { get; set; }
        /// <summary>What Scarlett found the title to be when you moved it between Games and Apps yourself (see TitleKinds); null when you didn't.</summary>
        public bool? FoundAsApp { get; set; }
        /// <summary>Microsoft Store product id (Xbox games), used to match Game Pass entries.</summary>
        public string? StoreId { get; set; }
        /// <summary>An Xbox game in the Store's older form (UWP): Windows shows it in a frame of its own (see StoreAppKinds).</summary>
        public bool OlderStoreGame { get; set; }
        public string? InstallDir { get; set; }
        /// <summary>An emulated game's system, e.g. "ps2" (see EmuPlatforms); null for everything else.</summary>
        public string? Platform { get; set; }
        /// <summary>The emulator an emulated game starts with: "dolphin", or "retroarch:snes9x" for a RetroArch core.</summary>
        public string? Emulator { get; set; }
        /// <summary>An emulated game you added yourself, with an emulator you picked: a search for emulators doesn't change it.</summary>
        public bool ByHand { get; set; }

        public LaunchKind LaunchKind { get; set; }
        public string LaunchTarget { get; set; } = "";
        public string? LaunchArgs { get; set; }
        public string? WorkingDir { get; set; }
        /// <summary>
        /// The program the title turned out to run as, when that isn't what starts it (the game behind a launcher or a
        /// shortcut). Scarlett notes it when it starts the title and sees its window — for any source, and kept for
        /// store games too (Settings → GameRunsAs): a game a launcher installed in its own folder or outside its
        /// store's is then known by this alone, so a launcher left running isn't taken for the game.
        /// </summary>
        public string? RunsAs { get; set; }

        /// <summary>Last played (unix seconds): the store's record or our own launch, whichever is newer.</summary>
        public long LastPlayed { get; set; }
        /// <summary>When the game was installed (unix seconds), best effort.</summary>
        public long Added { get; set; }
        /// <summary>
        /// When the game first came into the library (unix seconds), from Scarlett's own record (see AddedDates): it stays when
        /// the game is updated, moved or installed again, which can change <see cref="Added"/>. 0 for games you added yourself,
        /// emulated ones too, whose Added is that day.
        /// </summary>
        [JsonIgnore]
        public long FirstAdded { get; set; }

        /// <summary>Art the store already keeps on disk; used when SteamGridDB has nothing.</summary>
        public string? LocalCover { get; set; }
        public string? LocalLandscape { get; set; }
        public string? LocalHero { get; set; }
        public string? LocalLogo { get; set; }

        [JsonIgnore]
        public string SourceLabel => Source switch
        {
            GameSource.Steam => "Steam",
            GameSource.Xbox => "Xbox",
            GameSource.Epic => "Epic",
            GameSource.Gog => "GOG",
            GameSource.Manual => IsApp ? "App" : "Added by you",
            GameSource.Emulated => "Emulated",
            GameSource.BattleNet => "Battle.net",
            GameSource.Ea => "EA app",
            GameSource.Ubisoft => "Ubisoft Connect",
            GameSource.RecompLauncher => "RecompLauncher",
            _ => Source.ToString()
        };
    }
}
