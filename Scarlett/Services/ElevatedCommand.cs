using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Scarlett.Services
{
    /// <summary>
    /// The arguments that run a PowerShell script through powershell.exe as administrator (Verb "runas"), with the script
    /// on the command line rather than in a file: a file a normal process can write could be changed between being
    /// written and being run elevated.
    /// <para>
    /// The script goes in compressed. -EncodedCommand alone takes Base64 of UTF-16, about 2.7 characters per character
    /// of script, and Windows caps a command line at 32,767 characters: 0.2.1's handoff to Scarlett on an Ally without
    /// an Xbox button came to about 34,000, so Windows couldn't start PowerShell and no admin prompt showed. GZip
    /// shrinks the scripts several times over, and a short bootstrap unpacks and runs them in its own scope, where
    /// <c>exit</c> still ends PowerShell with the script's code.
    /// </para>
    /// Kept apart from the callers so it can be checked without Windows.
    /// </summary>
    internal static class ElevatedCommand
    {
        /// <summary>The longest command line Windows starts a program with, in characters.</summary>
        internal const int MaxCommandLine = 32767;

        /// <summary>
        /// What is kept back for powershell.exe's own path, which Windows puts in front of the arguments (quoted, up to
        /// MAX_PATH), and the space after it.
        /// </summary>
        internal const int ProgramReserve = 300;

        /// <summary>The longest arguments <see cref="Arguments"/> hands out.</summary>
        internal const int MaxArguments = MaxCommandLine - ProgramReserve;

        private const string Switches = "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand ";

        /// <summary>
        /// The arguments for powershell.exe that run <paramref name="script"/>, or null when even compressed it would
        /// be too long for Windows to start (the caller says so instead of showing a prompt that never comes).
        /// </summary>
        internal static string? Arguments(string script)
        {
            string arguments = Switches + Encode(Bootstrap(Pack(script)));
            return arguments.Length <= MaxArguments ? arguments : null;
        }

        /// <summary>The script as UTF-8, GZip-compressed, in Base64.</summary>
        internal static string Pack(string script)
        {
            using var buffer = new MemoryStream();
            using (var gzip = new GZipStream(buffer, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                byte[] text = new UTF8Encoding(false).GetBytes(script);
                gzip.Write(text, 0, text.Length);
            }
            return Convert.ToBase64String(buffer.ToArray());
        }

        /// <summary>
        /// The script that unpacks <paramref name="packed"/> (<see cref="Pack"/>) and dot-sources it, so its functions and
        /// variables live where they would have at the top of the command. Works in Windows PowerShell 5.1.
        /// </summary>
        internal static string Bootstrap(string packed) =>
            "$scarlettZip = New-Object System.IO.Compression.GZipStream((New-Object System.IO.MemoryStream(,[Convert]::FromBase64String('"
            + packed + "'))), [System.IO.Compression.CompressionMode]::Decompress); "
            + "$scarlettReader = New-Object System.IO.StreamReader($scarlettZip, (New-Object System.Text.UTF8Encoding($false))); "
            + "$scarlettScript = [scriptblock]::Create($scarlettReader.ReadToEnd()); $scarlettReader.Dispose(); "
            + "Remove-Variable scarlettZip, scarlettReader; "
            + ". $scarlettScript";

        /// <summary>A command as -EncodedCommand takes it: Base64 of UTF-16.</summary>
        internal static string Encode(string command) => Convert.ToBase64String(Encoding.Unicode.GetBytes(command));

        /// <summary>The script inside <paramref name="arguments"/> (<see cref="Arguments"/>) again, for the tests.</summary>
        internal static string Unpack(string arguments)
        {
            string command = Encoding.Unicode.GetString(Convert.FromBase64String(arguments.Substring(Switches.Length)));
            int start = command.IndexOf("FromBase64String('", StringComparison.Ordinal) + "FromBase64String('".Length;
            string packed = command.Substring(start, command.IndexOf('\'', start) - start);
            using var gzip = new GZipStream(new MemoryStream(Convert.FromBase64String(packed)), CompressionMode.Decompress);
            using var reader = new StreamReader(gzip, new UTF8Encoding(false));
            return reader.ReadToEnd();
        }
    }
}
