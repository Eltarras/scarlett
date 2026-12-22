using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>Saving a downloaded setup and checking it is the release's before it runs, apart so it can be tested.</summary>
    public static partial class UpdateCheck
    {
        /// <summary>Writes a download to a file. False as soon as it is larger than the release says: it isn't the setup.</summary>
        internal static async Task<bool> SaveAsync(Stream download, Stream file, long size, CancellationToken token)
        {
            var buffer = new byte[81920];
            long total = 0;
            int count;
            while ((count = await download.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
            {
                total += count;
                if (total > size) return false;
                await file.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            }
            return true;
        }

        /// <summary>Whether a downloaded file is the release's setup, by its size and SHA-256.</summary>
        internal static async Task<bool> IsSetupAsync(Release release, Stream file, CancellationToken token) =>
            file.Length == release.Size && (await SHA256.HashDataAsync(file, token)).AsSpan().SequenceEqual(release.Sha256);
    }
}
