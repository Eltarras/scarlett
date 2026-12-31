namespace Scarlett.Models
{
    /// <summary>
    /// What the trackpad of a Legion Go 2 does in one library game (ScarlettSettingsData.GameTrackpads).
    /// Replaced, never changed in place: change a <see cref="Copy"/>.
    /// </summary>
    public sealed class GameTrackpad
    {
        /// <summary>Whether Enhanced trackpad works in this game. Null: the player didn't choose, which is yes. A game with Mouse controls has it either way.</summary>
        public bool? Enhanced { get; set; }
        /// <summary>How far the view or the pointer glides on after a flick: "off", "short", "medium" or "long". Unknown = off.</summary>
        public string Trackball { get; set; } = "off";

        public GameTrackpad Copy() => new() { Enhanced = Enhanced, Trackball = Trackball };
    }
}
