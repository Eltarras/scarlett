using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Scarlett.Services.Streaming
{
    /// <summary>What a PC's answer to a launch means for the player.</summary>
    internal enum LaunchOutcome
    {
        Started,
        /// <summary>Another device streams from it, on a display of its own that this one's game would open on.</summary>
        InUse,
        NotThere,
        NotPaired,
        NoAnswer,
        Failed,
    }

    /// <summary>
    /// The display a PC makes for this device while it streams (<see cref="LaunchRequest"/>): whether the PC did, whether the
    /// player is told when it didn't, and the word that keeps it there. Free of WinUI and of the settings.
    /// </summary>
    internal static class HostDisplay
    {
        /// <summary>Whether the game was started, and which display is streamed; null from a Scarlett Host from before it could make one.</summary>
        public static (LaunchOutcome Outcome, string? Display) Read(HostAnswer? answer) => answer switch
        {
            null => (LaunchOutcome.NoAnswer, null),
            { Status: 204 } => (LaunchOutcome.Started, null),
            { Status: 200 } a => (LaunchOutcome.Started, a.Read<LaunchAnswer>()?.Display),
            { Status: 404 } => (LaunchOutcome.NotThere, null),
            { Status: 409 } => (LaunchOutcome.InUse, null),
            { Status: HostClient.NotPaired } => (LaunchOutcome.NotPaired, null),
            _ => (LaunchOutcome.Failed, null),
        };

        /// <summary>
        /// The normal screen is streamed though this device could have had its own, and the player is told: each time the PC
        /// couldn't make one, and once (until Scarlett is started again) when it was never set up there. Not when the player
        /// turned it off on the PC, and not for an older Scarlett Host, which knows nothing about it.
        /// </summary>
        public static bool WorthANote(string? display, string hostId, ISet<string> told) =>
            display == StreamedDisplay.Failed || (display == StreamedDisplay.Missing && told.Add(hostId));

        /// <summary>
        /// Tells the PC that this device still streams, every few seconds, and then that it is over: at once when
        /// <paramref name="streams"/> says so, a few times if it doesn't answer. It stops when the PC says that the display is
        /// gone (somebody there wanted their screens back), which the stream survives: the normal screen is shown from then on.
        /// Without this, the PC takes the display away after a minute.
        /// </summary>
        public static async Task KeepAsync(Func<bool> streams, Func<bool, Task<HostAnswer?>> tell, TimeSpan? look = null, TimeSpan? every = null, CancellationToken ct = default)
        {
            var pause = look ?? TimeSpan.FromMilliseconds(500);
            long word = (long)(every ?? HostProtocol.StreamWordEvery).TotalMilliseconds, said = Environment.TickCount64;
            while (streams())
            {
                await Task.Delay(pause, ct);
                if (Environment.TickCount64 - said < word || !streams()) continue;
                said = Environment.TickCount64;
                if (await tell(false) is { Status: 410 or HostClient.NotPaired }) return;
            }
            for (int i = 0; i < 3 && await tell(true) == null; i++) await Task.Delay(pause, ct);
        }
    }
}
