using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// Checks GitHub for a newer Scarlett release (tags like "v0.2.0"). Read-only: it only tells the user,
    /// who downloads and installs the update themselves. Checks at most every 6 hours unless asked.
    /// </summary>
    public static class UpdateCheck
    {
        public const string Repository = "Eltarras/scarlett";
        public const string ReleasesPage = "https://github.com/" + Repository + "/releases/latest";

        private static readonly TimeSpan Interval = TimeSpan.FromHours(6);
        private static readonly HttpClient Http = CreateClient();
        private static readonly SemaphoreSlim OneAtATime = new(1, 1);
        private static DateTime _lastCheck = DateTime.MinValue;

        public enum State { NotChecked, UpToDate, Available, Failed }

        public static State Status { get; private set; } = State.NotChecked;

        /// <summary>The newer version, when Status is Available.</summary>
        public static Version? Latest { get; private set; }

        /// <summary>The release page for the newer version.</summary>
        public static string ReleaseUrl { get; private set; } = ReleasesPage;

        public static Version Installed
        {
            get
            {
                var v = Windows.ApplicationModel.Package.Current.Id.Version;
                return new Version(v.Major, v.Minor, v.Build);
            }
        }

        public static string StatusText => Status switch
        {
            State.Available => $"{Latest} available",
            State.UpToDate => "Up to date",
            State.Failed => "Couldn't check",
            _ => "Not checked yet",
        };

        /// <summary>Returns the current status, asking GitHub first if the last check is old (or force is set).</summary>
        public static async Task<State> CheckAsync(bool force = false)
        {
            if (!force && DateTime.UtcNow - _lastCheck < Interval) return Status;
            await OneAtATime.WaitAsync();
            try
            {
                if (!force && DateTime.UtcNow - _lastCheck < Interval) return Status;
                _lastCheck = DateTime.UtcNow;

                using var response = await Http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest");
                if (!response.IsSuccessStatusCode)
                {
                    DebugLogger.Log($"[Update] GitHub answered {(int)response.StatusCode}");
                    return Status = State.Failed;
                }

                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                string tag = json.RootElement.GetProperty("tag_name").GetString() ?? "";
                if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest))
                {
                    DebugLogger.Log($"[Update] unrecognized release tag '{tag}'");
                    return Status = State.Failed;
                }

                if (json.RootElement.TryGetProperty("html_url", out var url) && url.GetString() is { } page) ReleaseUrl = page;
                Latest = latest;
                Status = Normalize(latest) > Installed ? State.Available : State.UpToDate;
                DebugLogger.Log($"[Update] installed {Installed}, latest {latest}: {Status}");
                return Status;
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Update] check failed: {ex.Message}");
                return Status = State.Failed;
            }
            finally { OneAtATime.Release(); }
        }

        private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

        private static HttpClient CreateClient()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Scarlett", "1.0"));
            http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            return http;
        }
    }
}
