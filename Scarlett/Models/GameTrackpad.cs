namespace Scarlett.Models
{
    /// <summary>
    /// What the trackpad of a Legion Go 2 does in one library game (ScarlettSettingsData.GameTrackpads), all off at first.
    /// Replaced, never changed in place: change a <see cref="Copy"/>.
    /// </summary>
    public sealed class GameTrackpad
    {
        /// <summary>Enhanced trackpad works in this game too. A game with Mouse controls has it without this.</summary>
        public bool Enhanced { get; set; }
        /// <summary>How far the view or the pointer glides on after a flick: "off", "short", "medium" or "long". Unknown = off.</summary>
        public string Trackball { get; set; } = "off";

        public GameTrackpad Copy() => new() { Enhanced = Enhanced, Trackball = Trackball };
    }
}
