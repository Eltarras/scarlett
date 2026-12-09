using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Scarlett.Models
{
    /// <summary>
    /// What one slot of a device button does (see <see cref="Scarlett.Services.DeviceButtons"/>). Exactly one of the two
    /// is set: a keyboard key or combination (a KeyCombo value), or an action id ("none", "menu", "widget", "library",
    /// or a HoldShortcuts action such as "taskview"). A value this version doesn't know counts as not set.
    /// </summary>
    public sealed class DeviceButtonFunction
    {
        /// <summary>KeyCombo value, 0 = none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int Key { get; set; }
        /// <summary>Action id, null = none ("none" = the slot does nothing).</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Action { get; set; }
    }

    /// <summary>One device button's press and hold in one map. Null: not set in this map (the base map, or the default, applies).</summary>
    public sealed class DeviceButtonSlots
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DeviceButtonFunction? Press { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DeviceButtonFunction? Hold { get; set; }
    }

    /// <summary>
    /// The device buttons' maps (the Ally's Command Center / Armoury Crate / Library buttons, the Legion Go's Legion L
    /// and R), keyed by button ("library", "commandCenter": the HoldShortcuts slot ids; "xbox": the Xbox Allys' Xbox
    /// button). Two base maps, In games (a game or app from the library is in front) and Outside games; a game's or
    /// app's own map (by its key) overrides either per button and per slot; one global secondary per button, performed
    /// while a back paddle set to Secondary function is held. Only what differs from the defaults is kept. Replaced as a whole, never changed in place.
    /// </summary>
    public sealed class DeviceButtonSettings
    {
        public Dictionary<string, DeviceButtonSlots> InGames { get; set; } = new();
        public Dictionary<string, DeviceButtonSlots> OutsideGames { get; set; } = new();
        public Dictionary<string, Dictionary<string, DeviceButtonSlots>> Games { get; set; } = new();
        public Dictionary<string, DeviceButtonFunction> Secondary { get; set; } = new();
    }
}
