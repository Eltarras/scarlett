namespace Scarlett.Services
{
    /// <summary>
    /// In place of the app's log, which writes to %LOCALAPPDATA%\Scarlett: tests leave the files of a Scarlett on the same
    /// computer alone.
    /// </summary>
    internal static class DebugLogger
    {
        /// <summary>For tests of what goes into the log, or must stay out of it. They run beside others: look for your own lines.</summary>
        public static event System.Action<string>? Logged;

        public static void Log(string message) => Logged?.Invoke(message);
    }
}
