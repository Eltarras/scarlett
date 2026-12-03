using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Scarlett.Models
{
    public enum GameSource { Steam, Xbox, Epic, Gog, Manual }

    public enum LaunchKind { Uri, Aumid, Exe }

    /// <summary>One installed game, from any store. Serialized to the library cache.</summary>
    public sealed class Game
    {
        /// <summary>Stable unique key, e.g. "steam:1030300".</summary>
        public string Key { get; set; } = "";
        public GameSource Source { get; set; }
        /// <summary>Store-specific id: Steam appid, Xbox package family name, Epic AppName, GOG id.</summary>
        public string SourceId { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>The store's own name when you renamed the game (see GameNames); null when not renamed.</summary>
        public string? StoreName { get; set; }
        /// <summary>
        /// The name used to find art and store data. Store games keep their store name, so renaming only changes what's shown.
        /// Games you added yourself have no store record, so their (new) name is the best match.
        /// </summary>
        [JsonIgnore]
        public string MatchName => Source == GameSource.Manual ? Name : StoreName ?? Name;
        /// <summary>True for manually added apps (shown under Library → Apps instead of games).</summary>
        public bool IsApp { get; set; }
        /// <summary>Microsoft Store product id (Xbox games), used to match Game Pass entries.</summary>
        public string? StoreId { get; set; }
        public string? InstallDir { get; set; }

        public LaunchKind LaunchKind { get; set; }
        public string LaunchTarget { get; set; } = "";
        public string? LaunchArgs { get; set; }
        public string? WorkingDir { get; set; }

        /// <summary>Last played (unix seconds): the store's record or our own launch, whichever is newer.</summary>
        public long LastPlayed { get; set; }
        /// <summary>When the game was installed (unix seconds), best effort.</summary>
        public long Added { get; set; }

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
            _ => Source.ToString()
        };
    }

    [JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
    [JsonSerializable(typeof(List<Game>))]
    [JsonSerializable(typeof(Dictionary<string, long>))]
    [JsonSerializable(typeof(ScarlettSettingsData))]
    [JsonSerializable(typeof(List<StoreItem>))]
    [JsonSerializable(typeof(Dictionary<string, string>))]
    [JsonSerializable(typeof(string))]
    [JsonSerializable(typeof(List<FriendPlay>))]
    internal partial class ScarlettJsonContext : JsonSerializerContext { }

    /// <summary>A game Scarlett saw a friend playing, kept for "Recently played by friends".</summary>
    public sealed class FriendPlay
    {
        public string Friend { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Avatar { get; set; }
        public string Game { get; set; } = "";
        public long At { get; set; }
    }

    public sealed class ScarlettSettingsData
    {
        public bool OnboardingCompleted { get; set; }
        public bool WelcomeTourCompleted { get; set; }
        public string? DeviceProfile { get; set; }
        public bool AutoSuspendOnSwitch { get; set; } = true;
        public bool HideGamePass { get; set; }
        public bool HideStore { get; set; }
        public bool HideFriends { get; set; }
        /// <summary>Hide time played and achievements on Home and game pages.</summary>
        public bool HidePlayStats { get; set; }
        /// <summary>Kept in the Credential Locker (SecretStore), not in the settings file.</summary>
        [JsonIgnore] public string? SteamGridDbApiKey { get => Scarlett.Services.SecretStore.Get("SteamGridDB"); set => Scarlett.Services.SecretStore.Set("SteamGridDB", value); }
        public string? LinkedSteamId { get; set; }
        public Dictionary<GamepadInputId, int> DefaultControllerMap { get; set; } = new();
        public Dictionary<string, Dictionary<GamepadInputId, int>> GameControllerMaps { get; set; } = new();
        /// <summary>Controller output for a button (written to the Ally's controller chip). Missing = the button itself.</summary>
        public Dictionary<GamepadInputId, GamepadInputId> DefaultPadRemap { get; set; } = new();
        public Dictionary<string, Dictionary<GamepadInputId, GamepadInputId>> GamePadRemaps { get; set; } = new();
        /// <summary>Trigger ranges written to the Ally's controller chip: the default, and games with their own.</summary>
        public TriggerRange DefaultTriggers { get; set; } = new();
        public Dictionary<string, TriggerRange> GameTriggers { get; set; } = new();
        /// <summary>The back buttons start as D-pad left / right, as Armoury Crate had them.</summary>
        public bool BackButtonsSeeded { get; set; }
        /// <summary>Optional: local-currency prices for Epic / GOG in the unified store.</summary>
        [JsonIgnore] public string? IsThereAnyDealKey { get => Scarlett.Services.SecretStore.Get("IsThereAnyDeal"); set => Scarlett.Services.SecretStore.Set("IsThereAnyDeal", value); }
        /// <summary>Keys saved in plain text by older versions; moved to the Credential Locker on load.</summary>
        [JsonPropertyName("SteamGridDbApiKey"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? LegacySteamGridDbApiKey { get; set; }
        [JsonPropertyName("IsThereAnyDealKey"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? LegacyIsThereAnyDealKey { get; set; }
        public bool Clock24h { get; set; }
        /// <summary>Name shown at the top of Home. Null = the Windows account name.</summary>
        public string? ProfileName { get; set; }
        /// <summary>Names you gave games (by game key), kept across library refreshes.</summary>
        public Dictionary<string, string> GameNames { get; set; } = new();
        /// <summary>Games and apps you hid (by game key): not on Home or in the Library, only under Library → Hidden.</summary>
        public List<string> HiddenGames { get; set; } = new();
        /// <summary>Show a message and a dot on Settings when a new version is out.</summary>
        public bool UpdateNotify { get; set; } = true;
        /// <summary>Opt-in: install new versions without asking, once you're back on Home with no game running.</summary>
        public bool AutoUpdate { get; set; }
        public bool Sounds { get; set; } = true;
        public int RecentCount { get; set; } = 10;
        public List<string> DisabledSources { get; set; } = new();
        /// <summary>Power limit (W) when no game with its own limit is in front. 0 = leave to Armoury Crate.</summary>
        public int DefaultWatts { get; set; }
        /// <summary>Where Epic games are installed by Scarlett (Legendary). Null = C:\Games\Epic.</summary>
        public string? EpicInstallPath { get; set; }
        /// <summary>Battery charge limit (%) set from the Command Center widget.</summary>
        public int? ChargeLimit { get; set; }
        /// <summary>Per-game power limits (W) by game key. 0 = Armoury Crate; missing = use DefaultWatts.</summary>
        public Dictionary<string, int> GameWatts { get; set; } = new();
        /// <summary>
        /// Who controls performance: false = Armoury Crate (Scarlett only switches its modes, always in sync);
        /// true = Scarlett (custom watts; Armoury Crate's services are stopped so nothing fights it).
        /// </summary>
        public bool ScarlettPowerControl { get; set; }
        /// <summary>Default limits (W) per power source. 0 = Armoury Crate.</summary>
        public int DefaultWattsBattery { get; set; }
        public int DefaultWattsPlugged { get; set; }
        /// <summary>Per-game limits (W) per power source. 0 = Armoury Crate; missing = use the default.</summary>
        public Dictionary<string, int> GameWattsBattery { get; set; } = new();
        public Dictionary<string, int> GameWattsPlugged { get; set; } = new();
        /// <summary>Performance overlay drawn over games: off / minimal / row / compact / full.</summary>
        public string OverlayStyle { get; set; } = "off";
        /// <summary>top-left / top / top-right / bottom-left / bottom-right.</summary>
        public string OverlayPos { get; set; } = "top-right";
        /// <summary>S / M / L.</summary>
        public string OverlaySize { get; set; } = "M";
        /// <summary>What the row and compact styles show (cpu, gpu, temp, apu, draw, ram, bat, fan).</summary>
        /// <summary>Older single item list (row and compact). New lists per style are in OverlayStyleItems.</summary>
        public List<string> OverlayItems { get; set; } = new() { "fps", "cpu", "gpu", "temp", "apu", "draw", "ram", "bat" };
        /// <summary>What each overlay style shows (minimal, row, compact, full), in order. Filled on first use.</summary>
        public Dictionary<string, List<string>> OverlayStyleItems { get; set; } = new();
        /// <summary>Set once "fps" has been added to an older OverlayItems list.</summary>
        public bool OverlayFpsAdded { get; set; }
        /// <summary>The frame counter's one-time admin setup has run (it applies after the next sign-in).</summary>
        public bool FpsSetupDone { get; set; }
        /// <summary>The Command Center button opens Scarlett's full-screen menu while a game is running.</summary>
        public bool InGameMenu { get; set; } = true;
        /// <summary>Press Esc when the menu opens (pauses most games) and again on Resume.</summary>
        public bool InGameMenuPause { get; set; } = true;
        /// <summary>Games frozen by Quick Resume (kept so a restarted Scarlett can still resume them).</summary>
        public List<SuspendedGame> Suspended { get; set; } = new();
        /// <summary>Games the user marked as "can't suspend" (online / anti-cheat).</summary>
        public List<string> NoSuspend { get; set; } = new();
        /// <summary>Profiles set to Manual mode ("default|battery", "&lt;game key&gt;|plugged"…), so 13 W manual stays Manual.</summary>
        public List<string> ManualPower { get; set; } = new();
        /// <summary>The last Manual watts per profile (same keys as ManualPower): choosing Manual again goes back to it.</summary>
        public Dictionary<string, int> LastManualWatts { get; set; } = new();
        /// <summary>How Home shows Quick Resume: "strip" (above the row), "row" (grouped at the start of the row) or "dock" (panel beside the hero).</summary>
        public string HomeQuickResume { get; set; } = "row";
        /// <summary>Home row tiles: "wide" (16:9 art at every size) or "square" (square art that turns into the wide art as a tile grows).</summary>
        public string HomeTileStyle { get; set; } = "square";
        /// <summary>Record the last seconds of play so Quick Resume cards can show a short clip.</summary>
        public bool QuickResumeClips { get; set; } = true;
        /// <summary>Where clips play: both / home / menu / off (off also stops recording).</summary>
        public string QuickResumeClipsWhere { get; set; } = "both";
        [System.Text.Json.Serialization.JsonIgnore] public bool ClipsRecord => QuickResumeClipsWhere != "off";
        [System.Text.Json.Serialization.JsonIgnore] public bool ClipsOnHome => QuickResumeClipsWhere is "both" or "home";
        [System.Text.Json.Serialization.JsonIgnore] public bool ClipsInMenu => QuickResumeClipsWhere is "both" or "menu";
        /// <summary>The clip ends this many seconds before you left the game.</summary>
        public int QuickResumeClipOffset { get; set; } = 10;
        /// <summary>Home's hero shows a suspended game's frozen frame (blurred) instead of its art.</summary>
        public bool QuickResumeFrameHero { get; set; }
    }

    /// <summary>
    /// Each trigger's actuation point: how far you pull (in percent of its travel) before it counts as fully pressed.
    /// 0 = instant (the lightest touch is a full press), 100 = the whole pull (the trigger's normal behaviour).
    /// </summary>
    public sealed class TriggerRange
    {
        public int Left { get; set; } = 100;
        public int Right { get; set; } = 100;

        [JsonIgnore] public bool IsDefault => Left == 100 && Right == 100;
        public TriggerRange Copy() => new() { Left = Left, Right = Right };
        public TriggerRange Clamped() => new() { Left = System.Math.Clamp(Left, 0, 100), Right = System.Math.Clamp(Right, 0, 100) };
        public override bool Equals(object? o) => o is TriggerRange t && t.Left == Left && t.Right == Right;
        public override int GetHashCode() => System.HashCode.Combine(Left, Right);

        /// <summary>
        /// Where the chip actually actuates. Instant is 5%: a trigger at rest reads a little above zero, so anything lower
        /// would count as pressed all the time.
        /// </summary>
        public const int InstantPoint = 5;
        public static int Effective(int point) => System.Math.Max(InstantPoint, point);

        /// <summary>"Instant", "35%", "Full press".</summary>
        public static string Describe(int point) => point <= 0 ? "Instant" : point >= 100 ? "Full press" : $"{point}%";
    }

    /// <summary>A game frozen by Quick Resume.</summary>
    public sealed class SuspendedGame
    {
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>Process ids with their start times (so a reused id isn't mistaken for the game).</summary>
        public List<int> Pids { get; set; } = new();
        public List<long> Starts { get; set; } = new();
        public System.DateTime At { get; set; }
        /// <summary>Scarlett pressed Esc before suspending: press it again after resuming.</summary>
        public bool Paused { get; set; }
        public long FreedBytes { get; set; }
        /// <summary>Memory the game still holds while frozen (its commit), which counts against Windows' limit.</summary>
        public long CommitBytes { get; set; }
        /// <summary>A still of the game as it was left (shown on the "Switch to" cards).</summary>
        public string? Thumb { get; set; }
        /// <summary>A softly blurred copy of that still, used as Home's hero background.</summary>
        public string? HeroFrame { get; set; }
        /// <summary>Folder of numbered JPEGs: a few seconds of play from just before the game was left.</summary>
        public string? Clip { get; set; }
    }

    /// <summary>A game you can get from a store (Game Pass catalog or owned-but-not-installed).</summary>
    public sealed class StoreItem
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public GameSource Source { get; set; }
        public string? CoverUrl { get; set; }
        public string? HeroUrl { get; set; }
        /// <summary>URI that opens the store's install/download page for this game.</summary>
        public string InstallUri { get; set; } = "";
        /// <summary>Wide (roughly 16:9) art for store shelves.</summary>
        public string? WideUrl { get; set; }
        public string? Price { get; set; }
        public decimal? PriceAmount { get; set; }
        public bool IncludedWithGamePass { get; set; }
        public string? OriginalPrice { get; set; }
        public string? Description { get; set; }
        /// <summary>Where to buy it (opens the store at checkout).</summary>
        public string? CheckoutUri { get; set; }
        /// <summary>Genres (e.g. "Shooter", "Role playing"), where the store provides them.</summary>
        public List<string>? Categories { get; set; }
    }
}
