namespace Scarlett.Models
{
    /// <summary>A game Scarlett saw a friend playing, kept for "Recently played by friends".</summary>
    public sealed class FriendPlay
    {
        public string Friend { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Avatar { get; set; }
        public string Game { get; set; } = "";
        public long At { get; set; }
    }
}
