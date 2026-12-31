using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Scarlett.Models
{
    [JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
    [JsonSerializable(typeof(List<Game>))]
    [JsonSerializable(typeof(Dictionary<string, long>))]
    [JsonSerializable(typeof(ScarlettSettingsData))]
    [JsonSerializable(typeof(List<StoreItem>))]
    [JsonSerializable(typeof(Dictionary<string, string>))]
    [JsonSerializable(typeof(string))]
    [JsonSerializable(typeof(List<FriendPlay>))]
    [JsonSerializable(typeof(Scarlett.Services.Library.AchievementLedgerData))]
    [JsonSerializable(typeof(Scarlett.Services.SaveBackups.SaveBackupState))]
    [JsonSerializable(typeof(Dictionary<string, Scarlett.Services.Library.XboxTitleLookup>))]
    [JsonSerializable(typeof(Dictionary<string, Scarlett.Services.Library.StoreAppAnswer>))]
    [JsonSerializable(typeof(Scarlett.Services.Streaming.KeptConsoles))]
    internal partial class ScarlettJsonContext : JsonSerializerContext { }
}
