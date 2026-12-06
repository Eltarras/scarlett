using Scarlett.Services;
using System;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class UpdateFlowTests
    {
        [Fact]
        public void TheBaselineIs019() => Assert.Equal(new Version(0, 1, 9), UpdateFlow.Baseline);

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("garbage")]
        [InlineData("1")]
        [InlineData("0.1.x")]
        public void NothingReadableSavedMeansTheBaseline(string? saved) =>
            Assert.Equal(UpdateFlow.Baseline, UpdateFlow.LastSeen(saved));

        [Theory]
        [InlineData("0.1.10", 0, 1, 10)]
        [InlineData("0.1.10.0", 0, 1, 10)]
        [InlineData("0.2", 0, 2, 0)]
        [InlineData(" 1.0.3 ", 1, 0, 3)]
        public void SavedVersionsAreReadAsThreeParts(string saved, int major, int minor, int build)
        {
            var seen = UpdateFlow.LastSeen(saved);
            Assert.Equal(new Version(major, minor, build), seen);
            Assert.Equal(-1, seen.Revision);
        }

        [Theory]
        [InlineData(null, "0.1.10", true)]
        [InlineData(null, "0.1.9", false)]
        [InlineData(null, "0.1.8", false)]
        [InlineData("garbage", "0.1.10", true)]
        [InlineData("0.1.9", "0.1.10", true)]
        [InlineData("0.1.9", "0.2.0", true)]
        [InlineData("0.1.10", "0.1.10", false)]
        [InlineData("0.1.10.0", "0.1.10", false)]
        [InlineData("0.1.10", "0.1.10.0", false)]
        [InlineData("0.1.11", "0.1.10", false)]
        [InlineData("1.0.0", "0.9.9", false)]
        public void AnUpdateIsANewerInstalledVersion(string? saved, string installed, bool update) =>
            Assert.Equal(update, UpdateFlow.IsUpdate(saved, Version.Parse(installed)));

        [Theory]
        [InlineData("0.1.10", "0.1.10")]
        [InlineData("0.1.10.0", "0.1.10")]
        [InlineData("0.1.10.7", "0.1.10")]
        [InlineData("0.2", "0.2.0")]
        [InlineData("1.0.0", "1.0.0")]
        public void VersionsAreFormattedWithThreeParts(string version, string text) =>
            Assert.Equal(text, UpdateFlow.Format(Version.Parse(version)));

        [Fact]
        public void AFormattedVersionReadsBackAsTheSameVersion()
        {
            var version = new Version(0, 1, 10, 0);
            Assert.Equal(new Version(0, 1, 10), UpdateFlow.LastSeen(UpdateFlow.Format(version)));
            Assert.False(UpdateFlow.IsUpdate(UpdateFlow.Format(version), version));
        }

        [Fact]
        public void PendingKeepsCatalogueOrderAndLeavesOutSeenIds()
        {
            var catalogue = new[] { "sleep", "download-mode", "hold-shortcuts", "emulated" };
            Assert.Equal(new[] { "download-mode", "emulated" }, UpdateFlow.Pending(catalogue, new[] { "emulated-x", "hold-shortcuts", "sleep" }));
        }

        [Fact]
        public void NothingSeenLeavesTheWholeCataloguePending()
        {
            var catalogue = new[] { "sleep", "emulated" };
            Assert.Equal(catalogue, UpdateFlow.Pending(catalogue, null));
            Assert.Equal(catalogue, UpdateFlow.Pending(catalogue, Array.Empty<string>()));
        }

        [Fact]
        public void EverythingSeenLeavesNothingPending()
        {
            Assert.Empty(UpdateFlow.Pending(new[] { "sleep" }, new[] { "sleep", "old" }));
            Assert.Empty(UpdateFlow.Pending(Array.Empty<string>(), null));
        }
    }
}
