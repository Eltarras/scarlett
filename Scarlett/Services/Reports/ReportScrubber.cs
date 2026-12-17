using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Scarlett.Services.Reports
{
    /// <summary>
    /// Takes what could point at a person or open an account out of a problem report before it is shown or sent
    /// (Settings → Updates and about → Report a problem): profile paths and the Windows user name become &lt;user&gt;, the
    /// PC's name &lt;pc&gt;, the name on Home &lt;name&gt;, email addresses &lt;email&gt;, Steam and Xbox account numbers
    /// &lt;steam-id&gt; and &lt;xbox-id&gt;, and anything that looks like a token, key, password or sign-in code
    /// &lt;secret&gt;. It errs on the side of taking too much: a long random-looking word in the log is hidden even when
    /// it was harmless.
    /// </summary>
    internal sealed class ReportScrubber
    {
        /// <summary>A word of the player's own (their Windows user name, their PC's name) and what it becomes.</summary>
        internal readonly record struct Personal(string? Word, string Mark);

        /// <summary>Words shorter than this are left alone: "Al" would take every "al" in the log with it.</summary>
        internal const int ShortestWord = 3;

        private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Compiled;
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

        // C:\Users\<name>\…, with / or doubled \\ (paths written into JSON), and C:\Documents and Settings\<name>. The shared
        // folders keep their names: they say nothing about the player.
        private static readonly Regex ProfilePath = new(
            @"(?<head>\b[A-Za-z]:(?:\\{1,2}|/)+(?:Users|Documents and Settings)(?:\\{1,2}|/)+)(?!(?:Public|Default|Default User|All Users)(?:[\\/""'\s]|$))(?<name>[^\\/\r\n:*?""<>|]+)",
            Options | RegexOptions.IgnoreCase, Limit);

        private static readonly Regex Email = new(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}", Options, Limit);

        // "Authorization: Bearer …", "Bot …", "Basic …": the scheme as headers write it (so "the bot answered" stays), and a
        // value with a digit in it or a long one.
        private static readonly Regex AuthScheme = new(
            @"(?<head>\b(?:Bearer|Basic|Bot|XBL3\.0)\s+)(?:(?=[^\s""',;]*[0-9])[^\s""',;]{8,}|[^\s""',;]{16,})", Options, Limit);

        // A JSON web token: three base64url parts, the first a JSON header.
        private static readonly Regex Jwt = new(@"\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}(?:\.[A-Za-z0-9_-]*)?", Options, Limit);

        // The secret half of a Discord webhook address.
        private static readonly Regex Webhook = new(@"(?<head>discord(?:app)?\.com/api/(?:v\d+/)?webhooks/)[^\s""'<>]+", Options | RegexOptions.IgnoreCase, Limit);

        // name=value and "name": "value" where the name says it holds a secret.
        private static readonly Regex NamedSecret = new(
            @"(?<head>[""']?\b[\w.-]*(?:token|secret|password|passwd|pwd|passphrase|cookie|session[_-]?id|sessionkey|signature|credential|(?:api|access|private|secret|license|product|client|subscription)[_-]?key|authorization|auth[_-]?code)[""']?\s*[:=]\s*[""']?)(?<value>[^\s""'&,;}\])]+)",
            Options | RegexOptions.IgnoreCase, Limit);

        // In an address: ?code=…, &key=…, &sig=… (sign-in codes, signed links).
        private static readonly Regex QuerySecret = new(
            @"(?<head>[?&#](?:code|token|access_token|refresh_token|id_token|key|sig|signature|state|auth|session|client_secret|password|se|st)=)[^&#\s""'<>]+",
            Options | RegexOptions.IgnoreCase, Limit);

        private static readonly Regex SteamId = new(@"(?<![0-9])7656119[0-9]{10}(?![0-9])", Options, Limit);
        private static readonly Regex XboxId = new(@"(?<![0-9])2535[0-9]{12}(?![0-9])", Options, Limit);

        // A long run of letters and digits with both in it: keys, tokens, account IDs. Dots, slashes and colons end a run,
        // so addresses and file paths are taken apart into short pieces first.
        private static readonly Regex LongRun = new(@"(?<![A-Za-z0-9_+=-])[A-Za-z0-9_+=-]{32,}(?![A-Za-z0-9_+=-])", Options, Limit);
        private static readonly Regex Guid = new(@"^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}$", Options, Limit);

        private readonly (Regex Pattern, string Mark)[] _personal;

        /// <param name="personal">The player's own words: the Windows user name and profile folder (&lt;user&gt;), the PC's
        /// name (&lt;pc&gt;), the name on Home (&lt;name&gt;), a gamertag. Empty and short ones are skipped.</param>
        internal ReportScrubber(IEnumerable<Personal> personal)
        {
            _personal = personal
                .Where(p => p.Word is { } word && word.Trim().Length >= ShortestWord)
                .Select(p => (Word: p.Word!.Trim(), p.Mark))
                .DistinctBy(p => p.Word.ToUpperInvariant())
                // The longest first, so "Sam Smith" goes whole before "Sam". A word is never taken out of a mark already
                // made ("user" out of <user>).
                .OrderByDescending(p => p.Word.Length)
                .Select(p => (new Regex(@"(?<![\p{L}\p{N}<])" + Regex.Escape(p.Word) + @"(?![\p{L}\p{N}>])",
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, Limit), p.Mark))
                .ToArray();
        }

        /// <summary>The text with everything this knows to be personal or secret taken out.</summary>
        internal string Scrub(string? text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string s = text;
            s = ProfilePath.Replace(s, m => m.Groups["head"].Value + "<user>");
            s = Webhook.Replace(s, m => m.Groups["head"].Value + "<secret>");
            // Before the player's own words, so an address made of their name goes whole.
            s = Email.Replace(s, "<email>");
            foreach (var (pattern, mark) in _personal) s = pattern.Replace(s, mark);
            s = Jwt.Replace(s, "<secret>");
            s = AuthScheme.Replace(s, m => m.Groups["head"].Value + "<secret>");
            s = QuerySecret.Replace(s, m => m.Groups["head"].Value + "<secret>");
            s = NamedSecret.Replace(s, m => IsMark(m.Groups["value"].Value) || IsScheme(m.Groups["value"].Value) ? m.Value : m.Groups["head"].Value + "<secret>");
            s = SteamId.Replace(s, "<steam-id>");
            s = XboxId.Replace(s, "<xbox-id>");
            s = LongRun.Replace(s, m => LooksSecret(m.Value) ? "<secret>" : m.Value);
            return s;
        }

        /// <summary>A value that is already one of the marks (&lt;secret&gt;, &lt;user&gt;): left as it is.</summary>
        private static bool IsMark(string value) => value.StartsWith('<');

        /// <summary>"Authorization: Bearer &lt;secret&gt;": the scheme before a value already taken out stays.</summary>
        private static bool IsScheme(string value) => value is "Bearer" or "Basic" or "Bot" or "XBL3.0";

        private static bool LooksSecret(string run) =>
            run.Any(char.IsAsciiDigit) && run.Any(char.IsAsciiLetter) && !Guid.IsMatch(run);
    }
}
