using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Streaming
{
    /// <summary>The connection was lost, or stopped, before all of a download had come.</summary>
    public sealed class DownloadStoppedException(string message) : IOException(message);

    /// <summary>One file from a release's address into a stream. What it is has to be checked by whoever asked for it.</summary>
    public static class ReleaseDownload
    {
        /// <summary>A connection that brings nothing for this long is given up, whatever is left of the file.</summary>
        internal static TimeSpan Stall { get; set; } = TimeSpan.FromSeconds(30);

        /// <param name="most">More bytes than the file can have: a download that goes on past them is given up (<see cref="InvalidDataException"/>).</param>
        /// <param name="say">Hears how far it is, in percent.</param>
        public static async Task FetchAsync(HttpClient http, string url, Stream to, long most, Action<int>? say, CancellationToken ct)
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            long? total = response.Content.Headers.ContentLength;
            await using var from = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[1 << 16];
            long read = 0;
            int said = -1;
            while (true)
            {
                using var stalled = CancellationTokenSource.CreateLinkedTokenSource(ct);
                stalled.CancelAfter(Stall);
                int got;
                try { got = await from.ReadAsync(buffer, stalled.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new DownloadStoppedException("the download stopped"); }
                catch (IOException ex) { throw new DownloadStoppedException("the connection was lost: " + ex.GetType().Name); }
                if (got == 0) return;
                read += got;
                if (read > most) throw new InvalidDataException("the download is too large");
                await to.WriteAsync(buffer.AsMemory(0, got), ct);
                if (total is > 0 and var all && (int)(read * 100 / all) is var percent && percent != said) say?.Invoke(said = Math.Min(percent, 100));
            }
        }
    }
}
