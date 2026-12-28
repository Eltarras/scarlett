using Scarlett.Models;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Enhanced trackpad is off until the player turns it on, also for those whose settings have Quicker trackpad on, which it replaces.</summary>
    public sealed class EnhancedTrackpadDefaultTests
    {
        private static ScarlettSettingsData Read(string json) =>
            JsonSerializer.Deserialize(json, ScarlettJsonContext.Default.ScarlettSettingsData)!;

        [Theory]
        [InlineData("{}")]
        [InlineData("{ \"QuickerTrackpad\": true }")]
        public void OffUntilThePlayerTurnsItOn(string json) => Assert.False(Read(json).EnhancedTrackpad);

        [Fact]
        public void ItsSpeedAndAccelerationAreWindowsOwnUntilThePlayerChangesThem()
        {
            Assert.Null(Read("{}").TrackpadSpeed);
            Assert.True(Read("{}").TrackpadAcceleration);
        }

        [Fact]
        public void TheOldSettingLeavesTheFileAndTheRestStays()
        {
            var read = Read("{ \"QuickerTrackpad\": true, \"Clock24h\": true, \"TrackpadPalmRejection\": false }");
            Assert.True(read.Clock24h);
            Assert.False(read.TrackpadPalmRejection);
            Assert.DoesNotContain("QuickerTrackpad", JsonSerializer.Serialize(read, ScarlettJsonContext.Default.ScarlettSettingsData));
        }
    }
}
