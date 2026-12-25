using System.Collections.Generic;

namespace Scarlett.Models
{
    /// <summary>
    /// What a person who plays here has of their own (Services.ProfileRules). While their profile is in use, the settings'
    /// own fields hold it (ProfileName, LinkedSteamId, HiddenGames…) and what is here is what it was when they last switched
    /// to it; <see cref="Id"/> and <see cref="SteamAccount"/> are only ever kept here.
    /// </summary>
    public sealed class PlayerProfile
    {
        /// <summary>"main" for the first one, whose files are where Scarlett always had them; otherwise its folder's name.</summary>
        public string Id { get; set; } = "";
        /// <summary>Null: the Windows account name.</summary>
        public string? Name { get; set; }
        /// <summary>The account (64-bit Steam ID) Steam is signed in to as this profile is switched to. Null: Steam is left as it is.</summary>
        public string? SteamAccount { get; set; }
        /// <summary>As ScarlettSettingsData.LinkedSteamId: Scarlett's own Steam sign-in, for friends and the games owned.</summary>
        public string? LinkedSteamId { get; set; }
        public string? SteamChatAccount { get; set; }
        public bool SteamChatKeepStatus { get; set; }
        public List<string> HiddenGames { get; set; } = new();
    }

    /// <summary>The profiles on this device, two or more, and the one in use.</summary>
    public sealed class PlayerProfiles
    {
        public string Active { get; set; } = "";
        public List<PlayerProfile> List { get; set; } = new();
    }
}
