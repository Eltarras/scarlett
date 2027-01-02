using System.Collections.Generic;

namespace Scarlett.Models
{
    /// <summary>A game frozen by Quick Resume.</summary>
    public sealed class SuspendedGame
    {
        public System.Guid JournalId { get; set; }
        [System.Text.Json.Serialization.JsonIgnore] public bool CheckAfterWake { get; set; }
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>Process ids with their start times (so a reused id isn't mistaken for the game).</summary>
        public List<int> Pids { get; set; } = new();
        public List<long> Starts { get; set; } = new();
        /// <summary>
        /// The process that had the game's window when it was frozen, with its start time; 0 when there was none (or the
        /// entry is from an older build). With that process gone the game is gone, whatever helper of it is still there.
        /// </summary>
        public int WindowPid { get; set; }
        public long WindowStart { get; set; }
        /// <summary>Threads that ran on after the freeze and were stopped one by one: each has to be let go by itself.</summary>
        public List<int> Threads { get; set; } = new();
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
        /// <summary>Frozen because the device went to sleep (Enhanced sleep): its memory was left in RAM, not paged out.</summary>
        public bool FrozenForSleep { get; set; }
    }
}
