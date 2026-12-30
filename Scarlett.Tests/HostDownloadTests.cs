using Scarlett.Services.Drivers;
using Scarlett.Services.Streaming;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Scarlett Host's download, from a server of the test's own: nothing is opened that isn't the known, signed file.</summary>
    public sealed class HostDownloadTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "scarlett-host-" + Guid.NewGuid().ToString("N"));
        private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };
        private static readonly byte[] Right = RandomNumberGenerator.GetBytes(300_000);
        private readonly List<string> _checked = [], _opened = [];

        public void Dispose()
        {
            _http.Dispose();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }

        private HostProgramFile Kept(bool signed = true, long? free = null) => new(_folder, path => { _checked.Add(Path.GetFileName(path)); return signed; }, () => free);
        private static HostFile File_(Server server, byte[]? content = null) => new(server.Url, Convert.ToHexString(SHA256.HashData(content ?? Right)).ToLowerInvariant(), (content ?? Right).Length);
        private string[] There => Directory.Exists(_folder) ? Directory.EnumerateFiles(_folder).Select(f => Path.GetFileName(f)!).Order().ToArray() : [];

        private static async Task<HostFileProblem> ProblemOf(Task work) => (await Assert.ThrowsAsync<HostFileException>(() => work)).Problem;

        // ── The download ────────────────────────────────────────────────

        [Fact]
        public async Task The_right_file_is_kept_and_opened()
        {
            using var server = new Server(Right);
            var kept = Kept();
            var said = new List<int>();
            await kept.DownloadAsync(_http, File_(server), said.Add, default);
            Assert.Equal(["ScarlettHost.exe"], There);
            Assert.Equal(Right, File.ReadAllBytes(kept.Program));
            Assert.Equal(said.Order(), said);
            Assert.Equal(100, said[^1]);
            await kept.OpenAsync(File_(server), _opened.Add, default);
            Assert.Equal([kept.Program], _opened);
            Assert.Equal(["ScarlettHost.download", "ScarlettHost.exe"], _checked); // before it is kept, and before it is opened
        }

        [Fact]
        public async Task Another_file_is_deleted_and_its_signature_not_even_asked_for()
        {
            using var server = new Server(RandomNumberGenerator.GetBytes(Right.Length));
            Assert.Equal(HostFileProblem.WrongFile, await ProblemOf(Kept().DownloadAsync(_http, File_(server), null, default)));
            Assert.Empty(There);
            Assert.Empty(_checked);
        }

        [Fact]
        public async Task A_file_that_goes_on_past_its_size_is_given_up()
        {
            using var server = new Server([.. Right, .. Right]);
            Assert.Equal(HostFileProblem.WrongFile, await ProblemOf(Kept().DownloadAsync(_http, File_(server), null, default)));
            Assert.Empty(There);
        }

        [Fact]
        public async Task The_known_file_without_the_signature_is_deleted()
        {
            using var server = new Server(Right);
            Assert.Equal(HostFileProblem.NotSigned, await ProblemOf(Kept(signed: false).DownloadAsync(_http, File_(server), null, default)));
            Assert.Empty(There);
        }

        [Fact]
        public async Task A_lost_connection_leaves_nothing()
        {
            using var server = new Server(Right) { Sends = 100_000 };
            Assert.Equal(HostFileProblem.NoConnection, await ProblemOf(Kept().DownloadAsync(_http, File_(server), null, default)));
            Assert.Empty(There);
        }

        [Fact]
        public async Task No_server_and_no_file_there_are_a_missing_connection()
        {
            var gone = new Server(Right);
            var file = File_(gone);
            gone.Dispose();
            Assert.Equal(HostFileProblem.NoConnection, await ProblemOf(Kept().DownloadAsync(_http, file, null, default)));
            using var empty = new Server(Right) { Status = "404 Not Found" };
            Assert.Equal(HostFileProblem.NoConnection, await ProblemOf(Kept().DownloadAsync(_http, File_(empty), null, default)));
            Assert.Empty(There);
        }

        [Fact]
        public async Task A_stopped_download_leaves_nothing_and_what_was_there_stays()
        {
            using var server = new Server(Right) { Sends = 100_000, Hangs = true };
            var kept = Kept();
            Directory.CreateDirectory(_folder);
            File.WriteAllText(kept.Program, "older");
            using var stop = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => kept.DownloadAsync(_http, File_(server), percent => { if (percent > 5) stop.Cancel(); }, stop.Token));
            Assert.Equal(["ScarlettHost.exe"], There);
            Assert.Equal("older", File.ReadAllText(kept.Program));
        }

        [Fact]
        public async Task Without_room_nothing_is_asked_for()
        {
            using var server = new Server(Right);
            Assert.Equal(HostFileProblem.NoSpace, await ProblemOf(Kept(free: Right.Length).DownloadAsync(_http, File_(server), null, default)));
            Assert.Equal(0, server.Asked);
            await Kept(free: 1L << 40).DownloadAsync(_http, File_(server), null, default);
        }

        [Fact]
        public async Task An_older_one_is_replaced_even_while_it_runs()
        {
            using var server = new Server(Right);
            var kept = Kept();
            Directory.CreateDirectory(_folder);
            File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), kept.Program);
            using var older = Process.Start(new ProcessStartInfo(kept.Program, "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            try
            {
                await kept.DownloadAsync(_http, File_(server), null, default);
                Assert.Equal(Right, File.ReadAllBytes(kept.Program));
                Assert.Equal(["ScarlettHost.exe", "ScarlettHost.old"], There); // Windows keeps the file of a program that runs
                kept.Tidy();
                Assert.True(File.Exists(Path.Combine(_folder, "ScarlettHost.old")));
                Assert.False(older.HasExited);
            }
            finally
            {
                older.Kill();
                older.WaitForExit();
            }
            kept.Tidy();
            Assert.Equal(["ScarlettHost.exe"], There);
        }

        [Fact]
        public void An_older_one_stays_when_there_is_nothing_newer()
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllBytes(Path.Combine(_folder, "ScarlettHost.old"), Right);
            Kept().Tidy();
            Assert.Equal(["ScarlettHost.old"], There);
        }

        // ── Opening ─────────────────────────────────────────────────────

        [Fact]
        public async Task One_changed_since_is_not_opened_and_stays_where_it_is()
        {
            using var server = new Server(Right);
            var kept = Kept();
            await kept.DownloadAsync(_http, File_(server), null, default);
            using (var change = File.OpenWrite(kept.Program)) change.WriteByte((byte)(Right[0] ^ 1));
            Assert.Equal(HostFileProblem.Changed, await ProblemOf(kept.OpenAsync(File_(server), _opened.Add, default)));
            Assert.Empty(_opened);
            Assert.Equal(["ScarlettHost.exe"], There); // perhaps a newer one the player put there
        }

        [Fact]
        public async Task Nobody_can_change_it_between_the_check_and_the_start()
        {
            using var server = new Server(Right);
            var kept = Kept();
            await kept.DownloadAsync(_http, File_(server), null, default);
            await kept.OpenAsync(File_(server), path =>
            {
                Assert.Throws<IOException>(() => File.OpenWrite(path));
                Assert.Throws<IOException>(() => File.Delete(path));
            }, default);
        }

        [Fact]
        public async Task One_that_is_gone_or_refused_by_Windows_is_said_so()
        {
            using var server = new Server(Right);
            Assert.Equal(HostFileProblem.NotOpened, await ProblemOf(Kept().OpenAsync(File_(server), _opened.Add, default)));
            await Kept().DownloadAsync(_http, File_(server), null, default);
            Assert.Equal(HostFileProblem.NotOpened, await ProblemOf(Kept().OpenAsync(File_(server), _ => throw new System.ComponentModel.Win32Exception(5), default)));
        }

        // ── The signature ───────────────────────────────────────────────

        [Fact]
        public void Only_an_unchanged_file_of_the_very_certificate_counts()
        {
            // Any file here with a signature inside it will do: .NET's own host is Microsoft's.
            string signed = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "coreclr.dll");
#pragma warning disable SYSLIB0057
            string certificate = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(signed).GetCertHashString(HashAlgorithmName.SHA256);
#pragma warning restore SYSLIB0057
            Assert.True(Authenticode.SignedWith(signed, certificate));
            Assert.False(Authenticode.SignedWith(signed, HostRelease.Certificate));

            Directory.CreateDirectory(_folder);
            string changed = Path.Combine(_folder, "changed.dll");
            var bytes = File.ReadAllBytes(signed);
            bytes[bytes.Length / 2] ^= 1;
            File.WriteAllBytes(changed, bytes);
            Assert.False(Authenticode.SignedWith(changed, certificate));
            File.WriteAllBytes(changed, Right);
            Assert.False(Authenticode.SignedWith(changed, certificate));
        }

        // ── What is offered ─────────────────────────────────────────────

        private static readonly HostRelease Release = new("0.1.3", new("https://x/a.exe", "", 1), new("https://x/b.exe", "", 2));

        [Theory]
        [InlineData(null, null, HostOnPc.Download)]
        [InlineData(null, "0.1.3+4f", HostOnPc.Open)]
        [InlineData(null, "0.1.2", HostOnPc.Update)]
        [InlineData("0.1.3", null, HostOnPc.Running)]
        [InlineData("0.1.2+4f", null, HostOnPc.Update)] // one from somewhere else: its place is taken by its own question
        [InlineData("0.1.2", "0.1.3", HostOnPc.Update)]
        [InlineData("0.2.0", "0.1.2", HostOnPc.Running)]
        [InlineData("?", null, HostOnPc.Running)]
        public void What_this_PC_offers(string? running, string? kept, HostOnPc offered)
        {
            Assert.Equal(offered, HostRelease.OnThisPc(Release, running, kept));
            Assert.Equal(HostOnPc.Nothing, HostRelease.OnThisPc(null, running, kept)); // no release, no download
        }

        [Fact]
        public void The_release_is_whole_or_missing()
        {
            Assert.Same(HostRelease.Released, HostRelease.Known);
            Assert.Equal(64, HostRelease.Certificate.Length);
            if (HostRelease.Released is not { } release) return;
            Assert.False(HostRelease.IsTooOld(release.Version));
            foreach (var file in new[] { release.X64, release.Arm64 })
            {
                Assert.StartsWith($"https://github.com/Eltarras/scarlett-host/releases/download/v{release.Version}/", file.Url);
                Assert.Matches("^[0-9a-fA-F]{64}$", file.Sha256);
                Assert.InRange(file.Size, 1_000_000, 200_000_000);
            }
            Assert.NotEqual(release.X64, release.Arm64);
        }

        [Theory]
        [InlineData("0.1.0", true)]
        [InlineData("0.1.1+ab12", true)]
        [InlineData("0.1.2", false)]
        [InlineData("1.0", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void A_PC_with_an_old_one_is_to_update_it(string? version, bool old) => Assert.Equal(old, HostRelease.IsTooOld(version));

        /// <summary>Answers each request with a file, or with less of it.</summary>
        private sealed class Server : IDisposable
        {
            private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
            private readonly byte[] _content;
            private readonly CancellationTokenSource _closed = new();
            public string Status { get; init; } = "200 OK";
            /// <summary>Only so many bytes, and then the connection is cut, or left silent (<see cref="Hangs"/>).</summary>
            public int? Sends { get; init; }
            public bool Hangs { get; init; }
            public int Asked { get; private set; }
            public string Url { get; }

            public Server(byte[] content)
            {
                _content = content;
                _listener.Start();
                Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/ScarlettHost.exe";
                _ = ServeAsync();
            }

            private async Task ServeAsync()
            {
                try
                {
                    while (true)
                    {
                        using var client = await _listener.AcceptTcpClientAsync(_closed.Token);
                        Asked++;
                        var stream = client.GetStream();
                        await stream.ReadAtLeastAsync(new byte[8192], 16, throwOnEndOfStream: false, _closed.Token);
                        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {Status}\r\nContent-Length: {_content.Length}\r\nConnection: close\r\n\r\n"), _closed.Token);
                        await stream.WriteAsync(_content.AsMemory(0, Sends ?? _content.Length), _closed.Token);
                        if (Hangs) await Task.Delay(Timeout.Infinite, _closed.Token);
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or ObjectDisposedException) { }
            }

            public void Dispose()
            {
                _closed.Cancel();
                _listener.Stop();
            }
        }
    }
}
