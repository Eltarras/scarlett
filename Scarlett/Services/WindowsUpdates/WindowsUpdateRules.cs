using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Scarlett.Models;

namespace Scarlett.Services.WindowsUpdates
{
    /// <summary>Where an update Windows offers goes on the page.</summary>
    internal enum WindowsUpdateGroup
    {
        /// <summary>Not listed: Defender's definitions, which Windows installs by itself several times a day, and drivers.</summary>
        Hidden,
        Normal,
        /// <summary>Optional and preview updates: each installed on its own only, never part of Install all, never announced.</summary>
        Optional,
        /// <summary>Only a link to Windows Settings: <see cref="WindowsSettingsReason"/>.</summary>
        InWindowsSettings,
    }

    /// <summary>Why an update is left to Windows Settings.</summary>
    internal enum WindowsSettingsReason { None, NewVersion, Terms, FailedTwice }

    /// <summary>Whether an update needs a restart, as Windows says before it is installed.</summary>
    internal enum RestartNeed { No, Maybe, Yes }

    /// <summary>One update as Windows' search gives it.</summary>
    /// <param name="DeploymentAction">4: optional (it only comes when a search asks for those by name).</param>
    /// <param name="RestartBehavior">Windows' InstallationRebootBehavior: 0 never, 1 always, 2 can ask for one.</param>
    /// <param name="RestartWaiting">Installed, and waiting for the restart that finishes it.</param>
    internal sealed record FoundUpdate(string Id, string Title, IReadOnlyList<string> Kbs, IReadOnlyList<string> Categories, int DeploymentAction,
        bool BrowseOnly, bool TermsAccepted, bool AsksQuestions, bool IsSoftware, int RestartBehavior, bool RestartWaiting);

    /// <summary>One update as the page lists it.</summary>
    internal sealed record WindowsUpdateOffer(string Id, string Title, string? Kb, WindowsUpdateGroup Group, WindowsSettingsReason Reason, RestartNeed Restart);

    /// <summary>Why no Windows update can be installed now.</summary>
    internal enum WindowsUpdateBlock { None, Busy, Managed, Paused, GameRunning, OnBattery, BatteryLow, Metered, Downloading }

    /// <summary>How an update turned out after the restart that was to finish it.</summary>
    internal enum UpdateVerdict
    {
        Unknown, Updated, Failed,
        /// <summary>Windows still wants its restart for it: the PC was only shut down and started again.</summary>
        Waiting,
    }

    /// <summary>
    /// The rules of Settings → Updates and about → Windows updates (design agreed with the user 2026-12-29), free of Windows
    /// calls so the tests can read them: which updates are listed and where, what holds an install back, when the restart is
    /// asked about, and how an update turned out.
    /// </summary>
    internal static class WindowsUpdateRules
    {
        // Windows Update's own classification IDs: the names beside them are in Windows' language.
        internal const string DefinitionUpdates = "e0789628-ce08-4437-be74-2495b842f43b";
        internal const string Upgrades = "3689bdc8-b205-4af4-8d4a-a63924c5e9d5";
        private const int OptionalInstallation = 4;

        internal const int MinBatteryPercent = 30;
        /// <summary>The restart question comes back at most this often.</summary>
        internal static readonly TimeSpan AskAgainAfter = TimeSpan.FromDays(1);
        /// <summary>What an install waited for stays unknown this long, then it is let go.</summary>
        internal static readonly TimeSpan ForgetAfter = TimeSpan.FromDays(7);

        /// <summary>
        /// The search, without admin rights. Both halves are needed: Windows leaves optional updates out unless they are
        /// asked for by name (December 2026's update came only that way in the test PC).
        /// </summary>
        internal const string Search = "(IsInstalled=0 and IsHidden=0 and Type='Software') or (IsInstalled=0 and IsHidden=0 and Type='Software' and DeploymentAction='OptionalInstallation')";

        // ── What is listed ─────────────────────────────────────────────────────────────────────────────────────

        internal static (WindowsUpdateGroup Group, WindowsSettingsReason Reason) Sort(FoundUpdate u, int failures = 0)
        {
            bool Is(string category) => u.Categories.Contains(category, StringComparer.OrdinalIgnoreCase);
            if (!u.IsSoftware || u.RestartWaiting || Is(DefinitionUpdates)) return (WindowsUpdateGroup.Hidden, WindowsSettingsReason.None);
            if (Is(Upgrades) || NewWindowsVersion(u.Title)) return (WindowsUpdateGroup.InWindowsSettings, WindowsSettingsReason.NewVersion);
            if (!u.TermsAccepted || u.AsksQuestions) return (WindowsUpdateGroup.InWindowsSettings, WindowsSettingsReason.Terms);
            if (failures >= 2) return (WindowsUpdateGroup.InWindowsSettings, WindowsSettingsReason.FailedTwice);
            return (u.DeploymentAction == OptionalInstallation || u.BrowseOnly ? WindowsUpdateGroup.Optional : WindowsUpdateGroup.Normal, WindowsSettingsReason.None);
        }

        /// <summary>
        /// A new Windows version by its title ("Windows 11, version 26H2", "Feature update to Windows 11…"), in case it comes
        /// without the Upgrades class. Not an update for a version ("2026-12 … for Windows 11, version 26H2").
        /// </summary>
        internal static bool NewWindowsVersion(string title) =>
            Regex.IsMatch(title.Trim(), @"^(Windows \d+, version \w+|Feature update to Windows)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>What is listed of a search, each update once, those that need no restart first and those that always do last.</summary>
        internal static IReadOnlyList<WindowsUpdateOffer> Offers(IEnumerable<FoundUpdate> found, IReadOnlyDictionary<string, int> failures)
        {
            var list = new List<WindowsUpdateOffer>();
            foreach (var u in found)
            {
                if (!Guid.TryParse(u.Id, out _) || list.Any(o => o.Id.Equals(u.Id, StringComparison.OrdinalIgnoreCase))) continue;
                var (group, reason) = Sort(u, failures.TryGetValue(u.Id, out int n) ? n : 0);
                if (group == WindowsUpdateGroup.Hidden) continue;
                list.Add(new(u.Id, Name(u.Title), Kb(u), group, reason, u.RestartBehavior switch { 1 => RestartNeed.Yes, 2 => RestartNeed.Maybe, _ => RestartNeed.No }));
            }
            return InOrder(list);
        }

        /// <summary>The order updates are installed in: one that waits for a restart can hold up those after it.</summary>
        internal static IReadOnlyList<WindowsUpdateOffer> InOrder(IEnumerable<WindowsUpdateOffer> offers) => offers.OrderBy(o => o.Restart).ToList();

        private static readonly Regex KbInTitle = new(@"\s*[\(\[]?\bKB(\d{5,8})\b[\)\]]?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The title without its KB number, which has a line of its own.</summary>
        internal static string Name(string title)
        {
            string name = Regex.Replace(KbInTitle.Replace(title, " "), @"\s{2,}", " ").Trim(' ', '-', '–', ',');
            return name.Length > 0 ? name : title.Trim();
        }

        private static string? Kb(FoundUpdate u)
        {
            string? number = u.Kbs.FirstOrDefault(k => k.Trim().Length > 0)?.Trim();
            if (number == null && KbInTitle.Match(u.Title) is { Success: true } m) number = m.Groups[1].Value;
            return number == null ? null : number.StartsWith("KB", StringComparison.OrdinalIgnoreCase) ? number.ToUpperInvariant() : "KB" + number;
        }

        // ── What holds an install back ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Why nothing can be installed now. A game suspended in Quick Resume doesn't count (the user's ruling 2026-12-29):
        /// only the restart ends it, and the question before that names it.
        /// </summary>
        internal static WindowsUpdateBlock Block(bool busy, bool managed, bool paused, bool gameRunning, bool pluggedIn, int? batteryPercent, bool metered, bool downloading)
        {
            if (busy) return WindowsUpdateBlock.Busy;
            if (managed) return WindowsUpdateBlock.Managed;
            if (paused) return WindowsUpdateBlock.Paused;
            if (gameRunning) return WindowsUpdateBlock.GameRunning;
            if (!pluggedIn) return WindowsUpdateBlock.OnBattery;
            if (batteryPercent is int p && p < MinBatteryPercent) return WindowsUpdateBlock.BatteryLow;
            if (metered) return WindowsUpdateBlock.Metered;
            if (downloading) return WindowsUpdateBlock.Downloading;
            return WindowsUpdateBlock.None;
        }

        /// <summary>
        /// Somebody else decides over this PC's updates: a server of their own, or Windows Update taken away. Values under
        /// HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate and its AU key. Updates put off by a policy aren't in the
        /// search's answer, so those need no rule here.
        /// </summary>
        internal static bool Managed(Func<string, object?> policy, Func<string, object?> automatic)
        {
            static bool On(object? value) => value is int n && n != 0;
            return (On(automatic("UseWUServer")) && policy("WUServer") is string { Length: > 0 })
                || On(policy("DisableWindowsUpdateAccess")) || On(policy("SetDisableUXWUAccess")) || On(policy("DoNotConnectToWindowsUpdateInternetLocations"));
        }

        /// <summary>Until when updates are paused in Windows Settings (UTC), from its own values ("2027-01-05T10:00:00Z"); null when they aren't.</summary>
        internal static DateTime? PausedUntil(IEnumerable<string?> ends, DateTime nowUtc)
        {
            DateTime? until = null;
            foreach (var text in ends)
                if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var end)
                    && end > nowUtc && (until == null || end > until)) until = end;
            return until;
        }

        // ── The restart ────────────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// A restart is waiting: Windows Update says so, or an install from Scarlett said so in this run of Windows. File
        /// renames waiting for a restart and Windows' component flag aren't asked: both are common leftovers.
        /// </summary>
        internal static bool RestartPending(bool? windowsSaysSo, IEnumerable<WindowsUpdateRecord> installed, string boot) =>
            windowsSaysSo == true || installed.Any(r => r.Boot == boot);

        /// <summary>The restart is asked about once when it is found, then at most once a day (a clock set back asks again).</summary>
        /// <param name="leftAlone">Updates are managed or paused on this PC and the restart isn't for one of Scarlett's: never asked.</param>
        internal static bool AskDue(bool pending, bool leftAlone, DateTime? askedAt, DateTime nowUtc) =>
            pending && !leftAlone && (askedAt is not { } at || nowUtc - at >= AskAgainAfter || at - nowUtc > TimeSpan.FromHours(1));

        /// <summary>Windows' active hours as its settings give them; null when they aren't set or make no sense.</summary>
        internal static (int Start, int End)? ActiveHours(object? start, object? end) =>
            start is int s && end is int e && s is >= 0 and < 24 && e is >= 0 and < 24 && s != e ? (s, e) : null;

        // ── After the restart ──────────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// How an update turned out once Windows restarted. Still offered: it isn't there. Otherwise Windows' own history has
        /// the last word (2 and 3 installed, 4 and 5 failed), and no word at all means it is there.
        /// </summary>
        /// <param name="answered">The search worked; without it nothing can be told.</param>
        /// <param name="stillWaiting">Windows Update lists it as waiting for a restart (<see cref="FoundUpdate.RestartWaiting"/>).</param>
        internal static UpdateVerdict AfterRestart(bool answered, bool stillWaiting, bool stillOffered, int? historyResult) =>
            !answered ? UpdateVerdict.Unknown
            : stillWaiting ? UpdateVerdict.Waiting
            : stillOffered || historyResult is 4 or 5 ? UpdateVerdict.Failed
            : UpdateVerdict.Updated;
    }
}
