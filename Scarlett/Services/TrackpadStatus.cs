using System;

namespace Scarlett.Services
{
    /// <summary>
    /// What is said about where Enhanced trackpad works right now, and why not (<see cref="TrackpadStartGate"/>): a line for the
    /// log, and texts by their key in the resources. No Windows calls.
    /// </summary>
    internal static class TrackpadStatus
    {
        /// <summary>For the log.</summary>
        /// <param name="where">"over explorer.exe", "in a game's name".</param>
        internal static string Line(TrackpadStartFacts facts, string where)
        {
            var off = TrackpadStartGate.Why(facts);
            string near = facts.Near switch
            {
                { AntiCheat: true, Suspended: true, Name: var name } => $"{name} is suspended",
                { AntiCheat: true, Unchecked: true, Name: var name } => $"{name} runs, which can't be checked for anti-cheat",
                { AntiCheat: true, Name: var name } => $"{name} runs, which has anti-cheat",
                { AntiCheat: null } => "what runs isn't known yet",
                _ => "",
            };
            return off switch
            {
                TrackpadOff.No => $"on {where}, {(TrackpadStartGate.WayOf(facts) == TrackpadWay.Send ? "movement is sent" : "the pointer is placed")}{(near.Length > 0 ? $" ({near})" : "")}",
                TrackpadOff.SwitchedOff or TrackpadOff.NotOffered => $"off ({Reason(off)})",
                TrackpadOff.NearAntiCheat or TrackpadOff.NearUnchecked => $"off {where} ({near})",
                _ => $"off {where} ({Reason(off)})",
            };
        }

        private static string Reason(TrackpadOff off) => off switch
        {
            TrackpadOff.SwitchedOff => "switched off",
            TrackpadOff.NotOffered => "not on this device or channel",
            TrackpadOff.Unreadable => "a window Scarlett can't look at",
            TrackpadOff.Looking => "not known yet",
            TrackpadOff.Administrator => "it runs as administrator",
            TrackpadOff.TurnedOffInGame => "turned off for this game",
            TrackpadOff.Stream => "a stream",
            TrackpadOff.GameAntiCheat => "it has anti-cheat",
            TrackpadOff.GameUnchecked => "it can't be checked for anti-cheat",
            _ => off.ToString(),
        };

        /// <summary>Under the setting: a game that runs or is suspended keeps it to fewer places. Null: none does.</summary>
        internal static (string Key, string Name)? Near(TrackpadNear near) =>
            near is not { AntiCheat: true, Name: { } name } ? null
            : (near.Suspended ? "EnhancedTrackpadNearSuspended0" : near.Unchecked ? "EnhancedTrackpadNearUnchecked0" : "EnhancedTrackpadNearAntiCheat0", name);

        /// <summary>In Quick access, about the game or program behind it. Null: nothing to say.</summary>
        internal static (string Key, object[] Names)? Behind(TrackpadStartFacts facts, string name)
        {
            string near = facts.Near.Name ?? "";
            return TrackpadStartGate.Why(facts) switch
            {
                // What hides the pointer gets nothing while nothing is sent.
                TrackpadOff.No when facts.Front == TrackpadFront.Game && TrackpadStartGate.WayOf(facts) == TrackpadWay.Place => ("EnhancedTrackpadBehindPointer01", [name, near]),
                TrackpadOff.No => ("EnhancedTrackpadBehindOn0", [name]),
                TrackpadOff.Administrator => ("EnhancedTrackpadBehindAdministrator0", [name]),
                TrackpadOff.TurnedOffInGame => ("EnhancedTrackpadBehindTurnedOff0", [name]),
                TrackpadOff.Stream => ("EnhancedTrackpadBehindStream0", [name]),
                TrackpadOff.GameAntiCheat => ("EnhancedTrackpadBehindAntiCheat0", [name]),
                TrackpadOff.GameUnchecked => ("EnhancedTrackpadBehindUnchecked0", [name]),
                TrackpadOff.NearAntiCheat => ("EnhancedTrackpadBehindNearAntiCheat01", [name, near]),
                TrackpadOff.NearUnchecked => ("EnhancedTrackpadBehindNearUnchecked01", [name, near]),
                _ => null,
            };
        }
    }
}
