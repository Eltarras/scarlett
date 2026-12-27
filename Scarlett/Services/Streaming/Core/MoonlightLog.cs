using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// What Moonlight wrote about a stream that failed, for Scarlett's own log. Its log has the PC's name, its address and the
    /// player's keys in it, so nothing is copied from it: only the steps and errors known here are told, by their names and
    /// numbers (moonlight-common-c, Connection.c, and moonlight-qt 6.2.0, session.cpp).
    /// </summary>
    internal static partial class MoonlightLog
    {
        /// <summary>The steps that failed and how the connection ended, in the order they came; empty when it tells of none.</summary>
        public static string Problems(IEnumerable<string> lines)
        {
            var found = new List<string>();
            string step = "";
            foreach (string line in lines)
            {
                if (Step().Match(line) is { Success: true } started) step = started.Groups[1].Value;
                else if (Done().IsMatch(line)) step = "";
                if (NotPaired().IsMatch(line)) Add("it isn't paired with Sunshine");
                else if (NoConnection().IsMatch(line)) Add("it couldn't reach Sunshine");
                else if (NoDesktop().IsMatch(line)) Add("Sunshine has no Desktop to stream");
                else if (Failed().Match(line) is { Success: true } failed) Add($"{(step == "" ? "a step" : step)} failed ({failed.Groups[1].Value})");
                else if (Terminated().Match(line) is { Success: true } ended && ended.Groups[1].Value is var code && code != "0")
                    Add($"the connection ended ({code}{Meaning(code)})");
            }
            return string.Join("; ", found);

            void Add(string what)
            {
                if (found.Count < 6 && !found.Contains(what)) found.Add(what);
            }
        }

        /// <summary>moonlight-common-c, Limelight.h: ML_ERROR_….</summary>
        private static string Meaning(string code) => code switch
        {
            "-100" => ", no video came: its ports may be closed",
            "-101" => ", no whole picture came: a poor connection",
            "-102" => ", the PC ended it early",
            "-103" => ", protected content on the PC's screen",
            "-104" => ", the PC couldn't encode the picture",
            _ => "",
        };

        [GeneratedRegex(@"\b((?:Initializing|Starting) (?:platform|audio stream|RTSP handshake|control stream|video stream|input stream)|Resolving host name)\.\.\.")]
        private static partial Regex Step();

        // Before it connects it says what is wrong as a sentence with the PC's name in it (app/cli/startstream.cpp).
        [GeneratedRegex(@"Qt Critical: .*\bhas not been paired\b")]
        private static partial Regex NotPaired();

        [GeneratedRegex(@"Qt Critical: .*\bFailed to connect to ")]
        private static partial Regex NoConnection();

        [GeneratedRegex(@"Qt Critical: .*\bFailed to find application ")]
        private static partial Regex NoDesktop();

        [GeneratedRegex(@"\(\d+\): done\s*$")]
        private static partial Regex Done();

        // The step's own line only: closing a stream breaks off what still reads, which also ends in "failed: 10004".
        [GeneratedRegex(@"\(\d+\): (?:Video stream start )?failed: (-?\d{1,10})\s*$")]
        private static partial Regex Failed();

        [GeneratedRegex(@"\bConnection terminated: (-?\d{1,10})\s*$")]
        private static partial Regex Terminated();
    }
}
