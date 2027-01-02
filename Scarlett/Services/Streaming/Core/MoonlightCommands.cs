using System.Collections.Generic;
using System.Globalization;

namespace Scarlett.Services.Streaming
{
    /// <summary>
    /// Moonlight's command line (moonlight-qt 6.2.0, app/cli/commandlineparser.cpp), as Scarlett runs it. Each argument on its
    /// own: Windows' quoting is .NET's.
    /// </summary>
    internal static class MoonlightCommands
    {
        /// <summary>Whether it is paired with the PC: it ends with 0 when it is, and shows no window.</summary>
        public static IReadOnlyList<string> List(string address) => ["list", address];

        /// <summary>
        /// Pairs with a PIN Scarlett picked (the PC gives it to Sunshine). It shows a window that says how it went and then
        /// stays, whatever came of it: its exit code says nothing, and Scarlett closes it.
        /// </summary>
        public static IReadOnlyList<string> Pair(string address, string pin) => ["pair", address, "--pin", pin];

        /// <summary>
        /// Whether to try pairing again after the PC's answer. In one of 18 tries Moonlight 6.2.0 calls the right PIN incorrect,
        /// which the PC answers with 409: it takes the key made of the PIN and its own random salt for a text, which ends at the
        /// first zero byte (nvpairingmanager.cpp). The next try has another salt, so five in a row go wrong about once in two million
        /// times. After 204 the PC did its part, and Moonlight didn't get to keep it. Any other answer stays the same however
        /// often it is asked.
        /// </summary>
        public static bool PairAgain(int? status, int tries) => status switch { 409 => tries < 5, 204 => tries < 3, _ => false };

        /// <summary>
        /// Streams the PC's Desktop, where the game was started: at this screen's own size and rate, in a window without a
        /// frame over all of it, so that Quick access can still show above it.
        /// </summary>
        public static IReadOnlyList<string> Stream(string address, int width, int height, int hz) =>
        [
            "stream", address, HostProtocol.StreamedApp, "--resolution", $"{Text(Mode(width, height, hz).Width)}x{Text(Mode(width, height, hz).Height)}", "--fps", Text(Rate(hz)),
            "--display-mode", "borderless", "--quit-after",
        ];

        /// <summary>What Moonlight asks for on this screen, which is also the display the PC makes for it.</summary>
        public static (int Width, int Height, int Rate) Mode(int width, int height, int hz) => (Size(width, 1280), Size(height, 720), Rate(hz));

        private static int Size(int size, int otherwise) => size is >= 256 and <= 8192 ? size & ~1 : otherwise;

        private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

        /// <summary>The screen's rate, up to 120: more costs a handheld's battery and Wi-Fi more than it shows.</summary>
        internal static int Rate(int hz) => hz is < 30 or > 1000 ? 60 : hz > 120 ? 120 : hz;

        /// <summary>
        /// What Moonlight starts from the first time: nothing about it on Discord, no test against its makers' servers, and no
        /// search of its own for PCs. The player can change these in Moonlight; they are written once.
        /// </summary>
        public const string FirstSettings = "[General]\r\nrichpresence=false\r\ndetectnetblocking=false\r\nmdns=false\r\n";
    }
}
