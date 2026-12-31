using System.Runtime.InteropServices;

namespace Scarlett.Services
{
    /// <summary>
    /// Whether Scarlett has run since the player signed in to Windows. Kept as a global atom, which outlives the process
    /// and goes with the Windows session, so signing out or restarting clears it with nothing to tidy up.
    /// </summary>
    internal static class SignInSession
    {
        private const string RanAtom = "Scarlett.RanSinceSignIn";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GlobalFindAtomW")] private static extern ushort GlobalFindAtom(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GlobalAddAtomW", SetLastError = true)] private static extern ushort GlobalAddAtom(string name);

        public static bool ScarlettRan => GlobalFindAtom(RanAtom) != 0;

        /// <summary>This run is Scarlett's first since the player signed in (<see cref="MarkRan"/> found out).</summary>
        public static bool FirstRun { get; private set; }

        /// <summary>Scarlett is running now. If Windows refuses, a late sign-in start opens Scarlett as it used to.</summary>
        public static void MarkRan()
        {
            FirstRun = !ScarlettRan;
            if (!ScarlettRan && GlobalAddAtom(RanAtom) == 0)
                DebugLogger.Log($"[Startup] couldn't note that Scarlett ran: error {Marshal.GetLastPInvokeError()}");
        }
    }
}
