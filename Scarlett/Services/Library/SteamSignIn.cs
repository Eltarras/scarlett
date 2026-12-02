using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;

namespace Scarlett.Services.Library
{
    internal static class SteamSignIn
    {
        private const string Endpoint = "https://steamcommunity.com/openid/login";
        private const string Namespace = "http://specs.openid.net/auth/2.0";
        private const string Realm = "http://127.0.0.1:53697/";
        private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(20) };

        public static Uri CreateReturnUri() => new(Realm + "scarlett-steam/" + Guid.NewGuid().ToString("N"));

        public static Uri AuthorizeUri(Uri returnUri)
        {
            const string select = Namespace + "/identifier_select";
            var parameters = new Dictionary<string, string>
            {
                ["openid.ns"] = Namespace,
                ["openid.mode"] = "checkid_setup",
                ["openid.identity"] = select,
                ["openid.claimed_id"] = select,
                ["openid.realm"] = Realm,
                ["openid.return_to"] = returnUri.AbsoluteUri,
            };
            return new Uri(Endpoint + "?" + string.Join("&", parameters.Select(pair =>
                Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(pair.Value))));
        }

        public static async Task<string?> VerifyAsync(Uri returnUri, Uri response, CancellationToken cancellationToken)
        {
            var fields = new WwwFormUrlDecoder(response.Query).ToDictionary(pair => pair.Name, pair => pair.Value);
            string? Field(string key) => fields.GetValueOrDefault("openid." + key);
            if (Field("mode") != "id_res" || Field("ns") != Namespace ||
                Field("return_to") != returnUri.AbsoluteUri || Field("op_endpoint") != Endpoint ||
                Field("claimed_id") is not string claimed || Field("identity") != claimed ||
                Field("signed") is not string signed || Field("response_nonce") is not string nonce)
                return null;

            var identity = Regex.Match(claimed, @"\Ahttps?://steamcommunity\.com/openid/id/([0-9]{17})\z");
            string[] signedFields = signed.Split(',');
            if (!identity.Success ||
                !new[] { "op_endpoint", "return_to", "response_nonce", "assoc_handle", "claimed_id", "identity" }.All(signedFields.Contains) ||
                nonce.Length < 20 || !DateTimeOffset.TryParseExact(nonce[..20], "yyyy-MM-dd'T'HH:mm:ss'Z'",
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var issued) ||
                (DateTimeOffset.UtcNow - issued).Duration() > TimeSpan.FromMinutes(5))
                return null;

            fields["openid.mode"] = "check_authentication";
            using var form = new FormUrlEncodedContent(fields.Where(pair => pair.Key.StartsWith("openid.", StringComparison.Ordinal)));
            using var result = await Http.PostAsync(Endpoint, form, cancellationToken);
            if (!result.IsSuccessStatusCode) return null;
            string answer = await result.Content.ReadAsStringAsync(cancellationToken);
            return answer.Split('\n').Any(line => line.TrimEnd('\r') == "is_valid:true") ? identity.Groups[1].Value : null;
        }
    }
}
