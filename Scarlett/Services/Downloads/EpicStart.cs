using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Scarlett.Services.Downloads
{
    /// <summary>What the player can answer when an Epic game didn't start (<see cref="EpicStart"/>).</summary>
    internal enum EpicAnswer { Update, PlayAsItIs, PlayOffline, TryAgain, SignIn }

    /// <summary>
    /// What the loading screen asks when Legendary didn't start a game, as the keys of its texts ({0} is the game) and its
    /// answers in order. Null for a reason there is no answer to. No WinUI here.
    /// </summary>
    internal static class EpicStart
    {
        /// <param name="offline">Epic lets the game run offline (<see cref="OfflineAllowed"/>).</param>
        public static (string Title, string Text, IReadOnlyList<EpicAnswer> Answers)? Ask(LegendaryRefusal why, bool offline) => why switch
        {
            LegendaryRefusal.OutOfDate => ("ThereIsAnUpdateFor0", "EpicUpdateOrOldVersion", new[] { EpicAnswer.Update, EpicAnswer.PlayAsItIs }),
            LegendaryRefusal.SignIn when offline => ("EpicCantBeReached", "EpicCantBeReachedPlayOffline", new[] { EpicAnswer.PlayOffline, EpicAnswer.TryAgain }),
            LegendaryRefusal.SignIn => ("EpicCantBeReached", "0NeedsEpicToStart", new[] { EpicAnswer.TryAgain }),
            LegendaryRefusal.SignedOut => ("SignInToEpicToPlay0", "EpicSignInHasEnded", new[] { EpicAnswer.SignIn }),
            _ => null,
        };

        public static string Label(EpicAnswer answer) => answer switch
        {
            EpicAnswer.Update => "UpdateNow",
            EpicAnswer.PlayAsItIs => "PlayWithoutUpdate",
            EpicAnswer.PlayOffline => "PlayOffline",
            EpicAnswer.TryAgain => "TryAgain",
            EpicAnswer.SignIn => "SignIn",
            _ => throw new ArgumentOutOfRangeException(nameof(answer)),
        };

        /// <summary>Whether installed.json says that the game may run offline. No when it doesn't say.</summary>
        public static bool OfflineAllowed(string? installedJson, string app)
        {
            if (string.IsNullOrWhiteSpace(installedJson)) return false;
            try
            {
                using var doc = JsonDocument.Parse(installedJson);
                return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(app, out var game)
                    && game.ValueKind == JsonValueKind.Object && game.TryGetProperty("can_run_offline", out var can) && can.ValueKind == JsonValueKind.True;
            }
            catch (JsonException) { return false; }
        }
    }
}
