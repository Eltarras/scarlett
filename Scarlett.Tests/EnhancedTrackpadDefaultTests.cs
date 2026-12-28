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

        [Theory]
        [InlineData("{}")]
        [InlineData("{ \"TrackpadPalmRejection\": true }")] // on by itself up to 0.2.9.1
        public void PalmRejectionIsOffUntilThePlayerTurnsItOn(string json) => Assert.False(Read(json).TrackpadPalmTrial);

        [Fact]
        public void TurnedOnItStaysOn() => Assert.True(Read("{ \"TrackpadPalmTrial\": true }").TrackpadPalmTrial);

        [Fact]
        public void ItsSpeedAndAccelerationAreWindowsOwnUntilThePlayerChangesThem()
        {
            Assert.Null(Read("{}").TrackpadSpeed);
            Assert.True(Read("{}").TrackpadAcceleration);
        }

        [Fact]
        public void TheOldSettingsLeaveTheFileAndTheRestStays()
        {
            var read = Read("{ \"QuickerTrackpad\": true, \"Clock24h\": true, \"TrackpadPalmRejection\": true }");
            Assert.True(read.Clock24h);
            string saved = JsonSerializer.Serialize(read, ScarlettJsonContext.Default.ScarlettSettingsData);
            Assert.DoesNotContain("QuickerTrackpad", saved);
            Assert.DoesNotContain("TrackpadPalmRejection", saved);
        }
    }
}
