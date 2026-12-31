using Scarlett.Services.Reports;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Scarlett.Tests
{
    /// <summary>Report a problem: the scrubber, the log's size cap, the send limit, the request and the service's answers.</summary>
    public class ProblemReportTests
    {
        private static ReportScrubber Scrubber(params (string Word, string Mark)[] words) =>
            new(words.Select(w => new ReportScrubber.Personal(w.Word, w.Mark)));

        private static readonly ReportScrubber Plain = Scrubber(("samwise", "<user>"), ("SAM-ALLY", "<pc>"), ("Samwise Gamgee", "<name>"));

        private static readonly ReportFacts Facts = new("0.2.8.0", "Stable", "ROG Xbox Ally X (ASUSTeK COMPUTER INC. RC73XA_RC73XA)",
            "ROG Xbox Ally X", "10.0.26100.4652 (24H2)", "Scarlett", "Dynamic on battery, Manual plugged in", "en-US");

        // ── Scrubber ─────────────────────────────────────────────────

        [Theory]
        [InlineData(@"opened C:\Users\samwise\AppData\Local\x.log", @"opened C:\Users\<user>\AppData\Local\x.log")]
        [InlineData(@"path c:\users\Some One\Documents", @"path c:\users\<user>\Documents")]
        [InlineData(@"json ""C:\\Users\\otherperson\\Games""", @"json ""C:\\Users\\<user>\\Games""")]
        [InlineData("C:/Users/otherperson/Desktop/a.exe", "C:/Users/<user>/Desktop/a.exe")]
        [InlineData(@"D:\Documents and Settings\bob\x", @"D:\Documents and Settings\<user>\x")]
        public void Profile_paths_lose_the_user_name(string line, string expected) =>
            Assert.Equal(expected, Plain.Scrub(line));

        [Theory]
        [InlineData(@"C:\Users\Public\Desktop\Game.lnk")]
        [InlineData(@"C:\Users\Default\AppData")]
        public void Shared_profile_folders_keep_their_names(string line) => Assert.Equal(line, Plain.Scrub(line));

        [Fact]
        public void The_players_own_words_are_marked_whole_and_in_any_case()
        {
            Assert.Equal("[Home] hello <user>, on <pc>", Plain.Scrub("[Home] hello SamWise, on sam-ally"));
            Assert.Equal("name <name>", Plain.Scrub("name Samwise Gamgee"));
            // Not inside another word.
            Assert.Equal("samwisely", Plain.Scrub("samwisely"));
        }

        [Fact]
        public void A_user_name_that_is_also_a_mark_does_not_eat_the_mark()
        {
            var scrubber = Scrubber(("user", "<user>"));
            Assert.Equal(@"C:\Users\<user>\x and <user>", scrubber.Scrub(@"C:\Users\user\x and user"));
        }

        [Fact]
        public void Short_words_are_left_alone()
        {
            var scrubber = Scrubber(("al", "<user>"), ("", "<user>"), (null!, "<pc>"));
            Assert.Equal("al is all", scrubber.Scrub("al is all"));
        }

        [Theory]
        [InlineData("mail sam.gamgee+x@shire.example.org now", "mail <email> now")]
        [InlineData("to samwise@example.com", "to <email>")]
        public void Email_addresses_go(string line, string expected) => Assert.Equal(expected, Plain.Scrub(line));

        [Theory]
        [InlineData("Authorization: Bearer abcDEF123456ghiJKL", "Authorization: Bearer <secret>")]
        [InlineData("Basic dXNlcjpwYXNzd29yZA==", "Basic <secret>")]
        [InlineData("header Bot MTIzNDU2Nzg5MDEyMzQ1Njc4.GhIjKl", "header Bot <secret>")]
        [InlineData("tok eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjMifQ.abc123_-x end", "tok <secret> end")]
        [InlineData("https://discord.com/api/webhooks/123456/abcdefSECRET", "https://discord.com/api/webhooks/<secret>")]
        [InlineData("GET https://x.example/cb?code=abc123&state=zz9&lang=en", "GET https://x.example/cb?code=<secret>&state=<secret>&lang=en")]
        [InlineData("\"access_token\": \"ya29.a0AfH6SMB\"", "\"access_token\": \"<secret>\"")]
        [InlineData("SteamGridDbApiKey=0123abcd", "SteamGridDbApiKey=<secret>")]
        [InlineData("refresh_token=xyz789, next", "refresh_token=<secret>, next")]
        [InlineData("password: hunter22", "password: <secret>")]
        public void Things_that_look_like_secrets_go(string line, string expected) => Assert.Equal(expected, Plain.Scrub(line));

        [Fact]
        public void Long_random_runs_go_but_guids_and_words_stay()
        {
            Assert.Equal("key <secret> end", Plain.Scrub("key Zk3pQ9vL2mN8xR4tY7wB1cD5fG6hJ0aS end"));
            const string guid = "device {3f2504e0-4f89-11d3-9a0c-0305e82c3301} found";
            Assert.Equal(guid, Plain.Scrub(guid));
            const string words = "[Library] scarlett-catalogue-worktrees-and-more-words-here";
            Assert.Equal(words, Plain.Scrub(words));
            // A version, a path and an address are broken into short pieces and kept.
            const string normal = @"[Update] 0.2.8.74 from https://github.com/Eltarras/scarlett/releases/download/v0.2.8/ScarlettSetup-0.2.8-x64.exe";
            Assert.Equal(normal, Plain.Scrub(normal));
        }

        [Fact]
        public void Account_numbers_go()
        {
            Assert.Equal("steam <steam-id> xbox <xbox-id>", Plain.Scrub("steam 76561198012345678 xbox 2535412345678901"));
            Assert.Equal("app 1091500", Plain.Scrub("app 1091500"));
        }

        [Fact]
        public void Ordinary_log_lines_are_unchanged()
        {
            string[] lines =
            [
                "[10:01:02.123] [Power] limit 15 W (Silent), Dynamic target 60 FPS",
                "[10:01:02.200] [Input] key: A pressed",
                "[10:01:03.000] [Xbox] sign-in: done; gamertag known, Xbox user id known",
                "[10:01:04.500] [Theme] scarlett.default loaded in 12 ms",
                "[10:01:05.000] [Discord] the bot answered quickly, Basic mode stays, password set",
            ];
            foreach (var line in lines) Assert.Equal(line, Plain.Scrub(line));
        }

        // ── Size cap ─────────────────────────────────────────────────

        [Fact]
        public void The_log_keeps_its_last_lines_up_to_the_line_cap()
        {
            var log = Enumerable.Range(1, 5000).Select(i => $"line {i}").ToList();
            var kept = ProblemReport.CapLog(log, ProblemReport.MaxLogLines, ProblemReport.MaxLogBytes);
            Assert.Equal(ProblemReport.MaxLogLines, kept.Count);
            Assert.Equal("line 3001", kept[0]);
            Assert.Equal("line 5000", kept[^1]);
        }

        [Fact]
        public void The_log_keeps_its_last_lines_up_to_the_byte_cap()
        {
            var log = Enumerable.Range(1, 2000).Select(i => $"{i:D4} " + new string('x', 995)).ToList(); // 1,000 characters + a break
            var kept = ProblemReport.CapLog(log, ProblemReport.MaxLogLines, 10_010);
            Assert.Equal(10, kept.Count);
            Assert.StartsWith("1991 ", kept[0]);
            Assert.True(kept.Sum(l => Encoding.UTF8.GetByteCount(l) + 1) <= 10_010);
        }

        [Fact]
        public void A_huge_line_is_cut_and_multibyte_text_counts_in_bytes()
        {
            var kept = ProblemReport.CapLog([new string('y', 50_000)], 10, 1_000_000);
            Assert.Equal(ProblemReport.MaxLogLineLength, kept[0].Length);
            var wide = Enumerable.Repeat(new string('界', 100), 10).ToList(); // 300 bytes + a break each
            Assert.Equal(3, ProblemReport.CapLog(wide, 10, 903).Count);
        }

        [Fact]
        public void A_whole_report_stays_inside_the_cap()
        {
            var log = Enumerable.Range(1, 3000).Select(i => $"[10:00:00.000] [Test] {new string('z', 400)} {i}").ToList();
            var report = ProblemReport.Build(ProblemCategory.Crash, null, Facts, log, Plain, new DateTime(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc));
            Assert.True(report.LogBytes <= ProblemReport.MaxLogBytes);
            Assert.True(Encoding.UTF8.GetByteCount(report.ToJson("00112233445566778899aabbccddeeff")) < 600 * 1024);
            Assert.EndsWith(" 3000\n", report.Text);
        }

        [Fact]
        public void The_whole_text_goes_in_the_report_and_its_start_in_the_post()
        {
            string said = "Pressing the library button in a game, " + string.Join(' ', Enumerable.Range(1, 100).Select(i => $"then step {i}")) + ", and it doesn't come back.";
            var report = ProblemReport.Build(ProblemCategory.Other, said, Facts, ["[Test] a line"], Plain, DateTime.UtcNow);
            Assert.Contains("In the player's words: " + said + "\n", report.Text);
            Assert.Equal(said[..ProblemReport.MaxLineLength], report.Line);
            using var sent = JsonDocument.Parse(report.ToJson("00112233445566778899aabbccddeeff"));
            Assert.Equal(report.Line, sent.RootElement.GetProperty("line").GetString());
            Assert.Equal(report.Text, sent.RootElement.GetProperty("report").GetString());
        }

        [Theory]
        [InlineData(150)]  // in the post
        [InlineData(190)]  // across the post's end
        [InlineData(1500)] // only in the file
        [InlineData(3990)] // across the end of what is kept
        public void Personal_details_go_wherever_they_are_in_the_text(int at)
        {
            string filler = string.Concat(Enumerable.Repeat("so ", at / 3 + 1))[..at];
            string said = filler + @" samwise@example.com, Samwise Gamgee on SAM-ALLY, C:\Users\samwise\x, token=abc123def, 76561198012345678 " + new string('n', 3000);
            var report = ProblemReport.Build(ProblemCategory.Other, said, Facts, [], Plain, DateTime.UtcNow);
            foreach (var secret in new[] { "samwise", "gamgee", "sam-ally", "example", "abc123", "7656119" })
            {
                Assert.DoesNotContain(secret, report.Text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(secret, report.Line, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Fact]
        public void A_long_text_is_cut_and_takes_its_room_from_the_log()
        {
            var log = Enumerable.Range(1, 3000).Select(i => $"[10:00:00.000] [Test] {new string('z', 400)} {i}").ToList();
            var with = ProblemReport.Build(ProblemCategory.Other, new string('界', 200_000), Facts, log, Plain, DateTime.UtcNow);
            var without = ProblemReport.Build(ProblemCategory.Other, null, Facts, log, Plain, DateTime.UtcNow);
            string kept = new('界', ProblemReport.MaxSaidLength);
            Assert.Contains("In the player's words: " + kept + "\n", with.Text);
            Assert.DoesNotContain(kept + "界", with.Text);
            Assert.Equal(ProblemReport.MaxLineLength, with.Line.Length);
            Assert.True(Encoding.UTF8.GetByteCount(with.Text) <= Encoding.UTF8.GetByteCount(without.Text) + 500);
            Assert.EndsWith(" 3000\n", with.Text);
        }

        [Fact]
        public void The_post_never_gets_a_longer_line_than_the_service_takes()
        {
            // The marks are longer than a short name: scrubbed, a line cut to its length first grew past it, and the service refused it.
            var scrubber = Scrubber(("bob", "<user>"));
            var report = ProblemReport.Build(ProblemCategory.Other, string.Concat(Enumerable.Repeat("bob ", 60)), Facts, [], scrubber, DateTime.UtcNow);
            Assert.True(report.Line.Length <= ProblemReport.MaxLineLength);
            Assert.StartsWith("<user> <user>", report.Line);
        }

        // ── The report ───────────────────────────────────────────────

        [Fact]
        public void The_report_is_scrubbed_and_says_what_it_carries()
        {
            var log = new List<string> { @"[09:00:00.000] [Launch] C:\Users\samwise\Games\x.exe", "[09:00:01.000] [Net] token=abc123def" };
            var report = ProblemReport.Build(ProblemCategory.Controls, "  stick drifts\n after sleep, mail samwise@example.com  ", Facts, log, Plain,
                new DateTime(2026, 12, 17, 9, 30, 0, DateTimeKind.Utc));
            Assert.Equal("stick drifts after sleep, mail <email>", report.Line);
            Assert.Equal(2, report.LogLines);
            Assert.Equal(
                "Scarlett problem report\n" +
                "Problem: Controls\n" +
                "In the player's words: stick drifts after sleep, mail <email>\n" +
                "Scarlett: 0.2.8.0 (Stable channel)\n" +
                "Device: ROG Xbox Ally X (ASUSTeK COMPUTER INC. RC73XA_RC73XA)\n" +
                "Device profile: ROG Xbox Ally X\n" +
                "Windows: 10.0.26100.4652 (24H2)\n" +
                "Performance control: Scarlett\n" +
                "Power way: Dynamic on battery, Manual plugged in\n" +
                "Language: en-US\n" +
                "Made: 2026-12-17 09:30 UTC\n" +
                "\n" +
                "Recent log, the last 2 lines, oldest first:\n" +
                @"[09:00:00.000] [Launch] C:\Users\<user>\Games\x.exe" + "\n" +
                "[09:00:01.000] [Net] token=<secret>\n",
                report.Text);
        }

        [Fact]
        public void The_post_gets_the_start_of_the_text_and_nothing_added_says_so()
        {
            var report = ProblemReport.Build(ProblemCategory.Other, new string('a', 500), Facts, [], Plain, DateTime.UtcNow);
            Assert.Equal(ProblemReport.MaxLineLength, report.Line.Length);
            Assert.Contains("In the player's words: " + new string('a', 500) + "\n", report.Text);
            var empty = ProblemReport.Build(ProblemCategory.Other, "   ", Facts, [], Plain, DateTime.UtcNow);
            Assert.Equal("", empty.Line);
            Assert.Contains("In the player's words: (nothing added)\n", empty.Text);
            Assert.Contains("the last 0 lines", empty.Text);
        }

        [Fact]
        public void The_request_has_the_fields_the_service_reads()
        {
            var report = ProblemReport.Build(ProblemCategory.Power, "it \"sleeps\"", Facts with { Channel = "Experimental" },
                ["[x] one"], Plain, DateTime.UtcNow);
            using var doc = JsonDocument.Parse(report.ToJson("00112233445566778899aabbccddeeff"));
            var root = doc.RootElement;
            Assert.Equal(
                ["v", "install", "category", "line", "version", "channel", "device", "windows", "report"],
                root.EnumerateObject().Select(p => p.Name).ToArray());
            Assert.Equal(1, root.GetProperty("v").GetInt32());
            Assert.Equal("00112233445566778899aabbccddeeff", root.GetProperty("install").GetString());
            Assert.Equal("power", root.GetProperty("category").GetString());
            Assert.Equal("it \"sleeps\"", root.GetProperty("line").GetString());
            Assert.Equal("0.2.8.0", root.GetProperty("version").GetString());
            Assert.Equal("experimental", root.GetProperty("channel").GetString());
            Assert.Equal(Facts.Device, root.GetProperty("device").GetString());
            Assert.Equal(Facts.Windows, root.GetProperty("windows").GetString());
            Assert.Equal(report.Text, root.GetProperty("report").GetString());
        }

        [Theory]
        [InlineData("Crash", "crash")]
        [InlineData("Controls", "controls")]
        [InlineData("Power", "power")]
        [InlineData("Library", "library")]
        [InlineData("Display", "display")]
        [InlineData("Other", "other")]
        public void Categories_have_the_services_names(string category, string wire) =>
            Assert.Equal(wire, ProblemReport.WireId(Enum.Parse<ProblemCategory>(category)));

        // ── The limit ────────────────────────────────────────────────

        private static readonly DateTime Noon = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void A_first_report_may_go()
        {
            Assert.Equal(ReportWait.None, ReportLimit.Check(null, Noon).Wait);
            Assert.Equal(ReportWait.None, ReportLimit.Check([], Noon).Wait);
        }

        [Fact]
        public void One_a_minute()
        {
            var sent = ReportLimit.Record([], Noon);
            var (wait, left) = ReportLimit.Check(sent, Noon.AddSeconds(20));
            Assert.Equal(ReportWait.Minute, wait);
            Assert.Equal(TimeSpan.FromSeconds(40), left);
            Assert.Equal(ReportWait.None, ReportLimit.Check(sent, Noon.AddMinutes(1)).Wait);
        }

        [Fact]
        public void Ten_a_utc_day()
        {
            var sent = new List<DateTime>();
            for (int i = 0; i < ReportLimit.PerDay; i++) sent = ReportLimit.Record(sent, Noon.AddMinutes(2 * i));
            var (wait, left) = ReportLimit.Check(sent, Noon.AddHours(3));
            Assert.Equal(ReportWait.Day, wait);
            Assert.Equal(TimeSpan.FromHours(9), left);
            // The next UTC day starts afresh, and yesterday's are dropped when one is recorded.
            var tomorrow = Noon.Date.AddDays(1).AddMinutes(1);
            Assert.Equal(ReportWait.None, ReportLimit.Check(sent, tomorrow).Wait);
            Assert.Single(ReportLimit.Record(sent, tomorrow));
        }

        [Fact]
        public void A_clock_set_back_does_not_hold_reports_for_hours()
        {
            var sent = ReportLimit.Record([], Noon.AddHours(5));
            Assert.Equal(ReportWait.None, ReportLimit.Check(sent, Noon).Wait);
        }

        // ── The service's answers ────────────────────────────────────

        [Fact]
        public void A_sent_report_has_its_id()
        {
            var answer = ReportSender.Read(HttpStatusCode.OK, "{\"id\":\"SR-4F2KX\"}");
            Assert.True(answer.Sent);
            Assert.Equal("SR-4F2KX", answer.Id);
        }

        [Theory]
        [InlineData(HttpStatusCode.OK, "{\"id\":\"<b>hi</b>\"}", "Unreachable")]
        [InlineData(HttpStatusCode.OK, "not json", "Unreachable")]
        [InlineData(HttpStatusCode.TooManyRequests, "{\"error\":\"limit-minute\"}", "Minute")]
        [InlineData(HttpStatusCode.TooManyRequests, "{\"error\":\"limit-day\"}", "Day")]
        [InlineData(HttpStatusCode.TooManyRequests, "{\"error\":\"limit-total\"}", "Full")]
        [InlineData(HttpStatusCode.TooManyRequests, "", "Day")]
        [InlineData(HttpStatusCode.BadRequest, "{\"error\":\"invalid\"}", "Refused")]
        [InlineData(HttpStatusCode.RequestEntityTooLarge, "{\"error\":\"too-large\"}", "Refused")]
        [InlineData(HttpStatusCode.NotFound, "", "Unreachable")]
        [InlineData(HttpStatusCode.ServiceUnavailable, "{\"error\":\"not-configured\"}", "Unreachable")]
        [InlineData(HttpStatusCode.BadGateway, "{\"error\":\"unreachable\"}", "Unreachable")]
        public void Refusals_are_read(HttpStatusCode status, string body, string expected)
        {
            var answer = ReportSender.Read(status, body);
            Assert.False(answer.Sent);
            Assert.Equal(Enum.Parse<ReportRefusal>(expected), answer.Refusal);
        }

        [Fact]
        public async System.Threading.Tasks.Task No_answer_reads_as_unreachable()
        {
            using var http = new System.Net.Http.HttpClient(new Failing());
            var answer = await ReportSender.SendAsync(http, new Uri("https://example.invalid/report"), "{}", default);
            Assert.Equal(ReportRefusal.Unreachable, answer.Refusal);
        }

        private sealed class Failing : System.Net.Http.HttpMessageHandler
        {
            protected override System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage> SendAsync(
                System.Net.Http.HttpRequestMessage request, System.Threading.CancellationToken cancellationToken) =>
                throw new System.Net.Http.HttpRequestException("offline");
        }
    }
}
