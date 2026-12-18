using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Reports
{
    /// <summary>How a send ended, beyond "sent": what the player is told.</summary>
    internal enum ReportRefusal
    {
        None,
        /// <summary>The service's one-a-minute limit (this install or this network).</summary>
        Minute,
        /// <summary>The service's daily limit for this install or this network.</summary>
        Day,
        /// <summary>The service has taken as many reports from everyone as it takes today.</summary>
        Full,
        /// <summary>The report was refused as it is (too large, a field it doesn't take): a bug, not the player's doing.</summary>
        Refused,
        /// <summary>No answer, or the service or Discord is down or not set up: try again later.</summary>
        Unreachable,
    }

    /// <summary>The service's answer: the report's ID when it was sent, else why not.</summary>
    internal sealed record ReportAnswer(string? Id, ReportRefusal Refusal)
    {
        public bool Sent => Id != null;
    }

    /// <summary>
    /// Sends a problem report to the upload service (POST /report on scarlett-upload, the Worker in the
    /// Eltarras/scarlett-catalogue repository), which posts it to the team's private Discord channel and keeps nothing.
    /// </summary>
    internal static class ReportSender
    {
        internal static readonly Uri Service = new("https://scarlett-upload.scarlett-catalogue.workers.dev/report");

        private static readonly Regex IdShape = new(@"^SR-[2-9A-HJ-NP-Z]{5}$", RegexOptions.CultureInvariant);

        /// <summary>Sends the request body (<see cref="ProblemReport.ToJson"/>) and reads the answer. Never throws but for cancellation.</summary>
        internal static async Task<ReportAnswer> SendAsync(HttpClient http, Uri service, string json, CancellationToken stop)
        {
            HttpResponseMessage response;
            string body;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, service)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
                response = await http.SendAsync(request, stop).ConfigureAwait(false);
                body = await response.Content.ReadAsStringAsync(stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
            catch (Exception) { return new(null, ReportRefusal.Unreachable); }
            using (response) return Read(response.StatusCode, body);
        }

        /// <summary>The answer for this status and body.</summary>
        internal static ReportAnswer Read(HttpStatusCode status, string? body)
        {
            string? id = null, error = null;
            try
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (doc.RootElement.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String) id = i.GetString();
                    if (doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String) error = e.GetString();
                }
            }
            catch (JsonException) { }

            if ((int)status is >= 200 and < 300)
                return id != null && IdShape.IsMatch(id) ? new(id, ReportRefusal.None) : new(null, ReportRefusal.Unreachable);
            if (status == HttpStatusCode.TooManyRequests)
                return new(null, error switch
                {
                    "limit-minute" => ReportRefusal.Minute,
                    "limit-total" => ReportRefusal.Full,
                    _ => ReportRefusal.Day,
                });
            if ((int)status is >= 400 and < 500 && status != HttpStatusCode.RequestTimeout && status != HttpStatusCode.NotFound)
                return new(null, ReportRefusal.Refused);
            return new(null, ReportRefusal.Unreachable);
        }
    }
}
