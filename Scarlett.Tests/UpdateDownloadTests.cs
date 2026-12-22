using Scarlett.Services;
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>The setup an update downloads: it only runs when it is, byte for byte, the one the release names.</summary>
    public sealed class UpdateDownloadTests
    {
        // The SHA-256 of "abc", as FIPS 180-2 gives it.
        private const string AbcSha256 = "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD";

        private static Task<bool> IsSetup(string content, long size = 3) => UpdateCheck.IsSetupAsync(
            new UpdateCheck.Release(new Version(0, 2, 9), new Uri("https://github.com/Eltarras/scarlett/releases/download/v0.2.9/setup.exe"), Convert.FromHexString(AbcSha256), size),
            new MemoryStream(Encoding.ASCII.GetBytes(content)), CancellationToken.None);

        [Fact]
        public async Task TheReleasesOwnSetupMayRun() => Assert.True(await IsSetup("abc"));

        [Fact]
        public async Task AChangedOrUnfinishedDownloadMayNotRun()
        {
            Assert.False(await IsSetup("abd"), "a setup with a changed byte would run");
            Assert.False(await IsSetup("ab"), "a download that broke off would run");
            Assert.False(await IsSetup(""), "an empty file would run");
            Assert.False(await IsSetup("abc", size: 4), "a setup of another size than the release's would run");
        }

        [Fact]
        public async Task TheWholeDownloadIsSaved()
        {
            var setup = new byte[200_000]; // more than one read
            for (int i = 0; i < setup.Length; i++) setup[i] = (byte)(i % 251);
            using var file = new MemoryStream();
            Assert.True(await UpdateCheck.SaveAsync(new MemoryStream(setup), file, 200_000, CancellationToken.None));
            Assert.Equal(setup, file.ToArray());
        }

        [Fact]
        public async Task ADownloadLargerThanTheReleaseSaysIsStoppedBeforeItFillsTheDisk()
        {
            using var file = new MemoryStream();
            Assert.False(await UpdateCheck.SaveAsync(new MemoryStream(new byte[1_000_000]), file, 100_000, CancellationToken.None));
            Assert.True(file.Length <= 100_000, $"{file.Length} bytes were saved of a setup of 100000");
        }
    }
}
