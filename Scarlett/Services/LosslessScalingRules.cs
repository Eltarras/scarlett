using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Scarlett.Services
{
    /// <summary>Where the Scale shortcut Scarlett presses for Lossless Scaling came from.</summary>
    internal enum LosslessShortcutSource
    {
        /// <summary>Read from Lossless Scaling's own settings file.</summary>
        Settings,
        /// <summary>The settings file is missing, unreadable or has no shortcut: Lossless Scaling's default (Ctrl + Alt + S).</summary>
        Default,
        /// <summary>The settings name a key Scarlett can't press for it: nothing is pressed.</summary>
        Unsupported,
    }

    /// <summary>The Scale shortcut as a <see cref="KeyCombo"/> value (0 when unsupported), and its text as the file has it.</summary>
    internal sealed record LosslessShortcut(int Combo, LosslessShortcutSource Source, string? Raw = null);

    /// <summary>What Scarlett last did for a game session: the outcome of its last attempt, and how many times it pressed the shortcut.</summary>
    internal enum LosslessOutcome
    {
        None,
        /// <summary>The shortcut was pressed with the game in front.</summary>
        Asked,
        /// <summary>Lossless Scaling didn't start (or Scarlett couldn't find it).</summary>
        DidNotStart,
        /// <summary>The game wasn't in front when the shortcut was due, so nothing was pressed.</summary>
        NotInFront,
        /// <summary>Lossless Scaling's shortcut is one Scarlett can't press.</summary>
        NoShortcut,
        /// <summary>Nothing was pressed, as that would have stopped it: it already seemed to be scaling the game, or its own Auto Scale does it.</summary>
        AlreadyScaling,
    }

    /// <summary>What to do instead of pressing the Scale shortcut blindly: it switches scaling off as well as on.</summary>
    internal enum LosslessPress { Press, AlreadyOn, LeaveToAutoScale }

    /// <summary>
    /// Auto Scale in the profile Lossless Scaling uses for a game: on or not, in a profile that names the game (Own) or only
    /// the one for all others, and the delay set for it (read as seconds).
    /// </summary>
    internal readonly record struct LosslessAutoScale(bool On, bool Own, TimeSpan Delay);

    /// <summary>One look at a game Scarlett asked Lossless Scaling to scale, at a time since watching began.</summary>
    /// <param name="Scaling">The scaled output is seen.</param>
    /// <param name="InFront">A window of the game's is in front: <paramref name="Window"/>, at <paramref name="Box"/>.</param>
    /// <param name="PlayerActed">The player pressed the shortcut, or brought up Lossless Scaling's own window.</param>
    internal readonly record struct LosslessLook(TimeSpan At, bool Scaling, bool InFront, long Window, ScreenBox Box, bool PlayerActed);

    internal enum LosslessNext { Wait, PressAgain, Done }

    /// <summary>
    /// Whether to press the Scale shortcut again after scaling stopped by itself, for a short while after Scarlett's press.
    /// Only on what was seen: the scaled output came up after the press, and went away while the game lost the front or
    /// its window changed (Lossless Scaling stops then), or at once, which no player does. If the output was never seen,
    /// a press could just as well switch scaling off, so there is none. Whatever the player does about scaling ends it,
    /// and so does scaling that stopped for no reason seen: that may have been the player.
    /// </summary>
    internal sealed class LosslessKeepOn
    {
        /// <summary>How long after its first press Scarlett looks after it: a game's start, with its window changes.</summary>
        public static readonly TimeSpan Watched = TimeSpan.FromSeconds(60);
        /// <summary>Scaling that goes this soon after the press didn't take, whatever else is seen.</summary>
        public static readonly TimeSpan AtOnce = TimeSpan.FromSeconds(1.5);
        /// <summary>How far apart the output's end and its cause, a lost front or a changed window, may be seen.</summary>
        public static readonly TimeSpan Grace = TimeSpan.FromSeconds(1);
        /// <summary>The game has to be in front, its window unchanged, this long first. Scaling that comes back by itself does so before.</summary>
        public static readonly TimeSpan Steady = TimeSpan.FromSeconds(3);
        /// <summary>Presses after the first one, at most.</summary>
        public const int MostAgain = 2;

        private TimeSpan _pressed, _gone, _steadySince;
        private TimeSpan? _moved;
        private int _again;
        private bool _seen, _stopped, _expected, _steady, _done;
        private (long Window, ScreenBox Box) _now;
        private (long Window, ScreenBox Box)? _last;

        public LosslessNext Next(LosslessLook look)
        {
            if (_done || look.PlayerActed || look.At >= Watched) return End();
            var here = (look.Window, look.Box);
            if (!look.InFront || _last is { } last && last != here) _moved = look.At;
            _last = here;
            if (look.Scaling)
            {
                _seen = true;
                _stopped = _expected = _steady = false;
                return LosslessNext.Wait;
            }
            if (!_seen) return LosslessNext.Wait;
            if (!_stopped)
            {
                _stopped = true;
                _gone = look.At;
                _expected = _again == 0 && look.At - _pressed <= AtOnce;
            }
            if (_moved is { } moved && moved >= _gone - Grace) _expected = true;
            if (!_expected) return look.At - _gone > Grace ? End() : LosslessNext.Wait;
            if (!look.InFront) { _steady = false; return LosslessNext.Wait; }
            if (!_steady || here != _now)
            {
                _steady = true;
                _now = here;
                _steadySince = look.At;
            }
            if (look.At - _steadySince < Steady) return LosslessNext.Wait;
            if (_again >= MostAgain) return End();
            _again++;
            _pressed = look.At;
            _seen = _stopped = _expected = _steady = false;
            return LosslessNext.PressAgain;
        }

        private LosslessNext End()
        {
            _done = true;
            return LosslessNext.Done;
        }
    }

    /// <summary>Why Scarlett couldn't switch Lossless Scaling's frame generation (None: it could, or it is still switching).</summary>
    internal enum LosslessFrameGenProblem
    {
        None,
        /// <summary>Lossless Scaling didn't close (it runs as admin, or closes to the tray and couldn't be ended).</summary>
        CouldNotClose,
        /// <summary>Its settings file is missing, unreadable or not the shape Scarlett knows, or the change didn't hold.</summary>
        SettingsUnchanged,
        /// <summary>It didn't start again.</summary>
        DidNotStart,
        /// <summary>The game wasn't in front when the shortcut was due (or has no window).</summary>
        NotInFront,
        /// <summary>Its shortcut is one Scarlett can't press.</summary>
        NoShortcut,
    }

    /// <summary>
    /// The result of changing frame generation in Lossless Scaling's settings text: the new text (null when it couldn't be
    /// changed), the profile changed (its Title), whether anything changed, why not, and whether that profile also upscales.
    /// </summary>
    internal sealed record LosslessFrameGenEdit(string? Xml, string? Profile, bool Changed, string? Problem, bool Upscales);

    /// <summary>
    /// The LSFG version a profile in Lossless Scaling's settings is set to: 3 or 4 (0: frame generation is off there, or an
    /// older version), and what the profile is known by: its title, with its Path when it has one, as titles can repeat
    /// (null: no profile). Unknown: it holds a value Scarlett doesn't know, such as a later version's, which it leaves alone.
    /// </summary>
    internal sealed record LosslessLsfgSeen(int Version, string? Profile, bool Unknown);

    /// <summary>
    /// What a game's start does with the frame generation chosen for it in Scarlett: write it to the profile the game shares
    /// (Default), nothing as the game's own profile has it already, or nothing as that profile is set to something else.
    /// </summary>
    internal enum LosslessAtStart { Write, HasIt, LeaveAlone }

    /// <summary>
    /// The LSFG version kept for one of Lossless Scaling's profiles, as its file can't say it while frame generation is
    /// off. <paramref name="Seen"/> is the version the file held when this was kept (0: none): once the file holds
    /// another one, the player changed it in Lossless Scaling and the file's counts (see <see cref="LosslessScalingRules.LsfgFor"/>).
    /// </summary>
    public sealed record LosslessLsfgChoice(int Version, int Seen)
    {
        /// <summary>As the settings file is read: a value missing there is 0, which counts as none kept (LSFG 3).</summary>
        public LosslessLsfgChoice() : this(0, 0) { }
    }

    /// <summary>
    /// Adaptive frame generation as chosen for a game: the target frame rate (0: the most the screen shows), and whether
    /// the game had Adaptive rather than a multiplier when frame generation was last on for it.
    /// </summary>
    public sealed record LosslessAdaptiveChoice(int Target, bool Last)
    {
        /// <summary>As the settings file is read: nothing chosen.</summary>
        public LosslessAdaptiveChoice() : this(0, false) { }
    }

    /// <summary>The frame generation part of one of Lossless Scaling's profiles, each value as its file has it (null: not there).</summary>
    public sealed record LosslessValues(string? FrameGeneration, string? Mode, string? Multiplier, string? Target, string? DrawFps)
    {
        /// <summary>As the settings file is read.</summary>
        public LosslessValues() : this(null, null, null, null, null) { }
    }

    /// <summary>
    /// The profile all games without one of their own share (Default), which Scarlett writes a game's choice to: what the
    /// player had set there (null: not known), and what Scarlett wrote last. Once the file holds something else than that,
    /// the player changed it in Lossless Scaling, and it is the player's again (<see cref="LosslessScalingRules.SharedBefore"/>).
    /// </summary>
    public sealed record LosslessShared(LosslessValues? Own, LosslessValues? Written)
    {
        /// <summary>As the settings file is read: nothing known.</summary>
        public LosslessShared() : this(null, null) { }
    }

    /// <summary>
    /// Lossless Scaling (a separate app, sold on Steam) for the in-game menu: where it installs, the shortcut its settings
    /// hold, when Scarlett asks it to scale a game by itself, and the frame generation part of its settings. Nothing here
    /// starts, presses or writes anything, so it can be tested; <see cref="LosslessScaling"/> acts on it.
    /// </summary>
    /// <remarks>
    /// Settings.xml is written by .NET's XmlSerializer: a Settings root with the app's options, and GameProfiles holding
    /// one Profile per profile (Title "Default" first; others carry a Path: executable names, full paths or window titles,
    /// separated by ";"; some tools write it as Filter too). Lossless Scaling keeps its settings in memory, reads the file
    /// when it starts and writes it back when it closes, so Scarlett changes the file only while it isn't running. Only frame generation (FrameGeneration,
    /// LSFG3Mode1, LSFG3Multiplier, LSFG3Target) and its own frame counter (DrawFps) are ever changed, in the profile it uses for the game.
    /// Lossless Scaling 3.3 added LSFG 4: FrameGeneration is then LSFG4, and its mode, multiplier, target and flow scale stay
    /// in the elements LSFG 3 has (LSFG3Mode1, LSFG3Multiplier, LSFG3Target, LSFGFlowScale); there are none named for LSFG 4.
    /// Adaptive (since 3.1) is LSFG3Mode1 ADAPTIVE with the target frame rate in LSFG3Target: seen in a settings file for
    /// LSFG 3 only, so Scarlett writes it for LSFG 3 only (<see cref="AdaptiveWith"/>).
    /// </remarks>
    internal static class LosslessScalingRules
    {
        public const string SteamAppId = "993090";
        public const string ExeName = "LosslessScaling.exe";
        public const string ProcessName = "LosslessScaling";
        /// <summary>Steam's install folder for it when its app manifest can't be read.</summary>
        public const string DefaultInstallFolder = "Lossless Scaling";

        /// <summary>Lossless Scaling's default Scale shortcut: Ctrl + Alt + S.</summary>
        public static readonly int DefaultCombo = KeyCombo.Pack(0x53, ctrl: true, alt: true);

        /// <summary>
        /// Where LosslessScaling.exe would be in each Steam library: in the folder its app manifest names, then in Steam's
        /// usual folder name, without repeats.
        /// </summary>
        /// <param name="libraries">Each library's "steamapps" folder, with the install folder its manifest for the app names (null: no manifest there).</param>
        public static IReadOnlyList<string> ExeCandidates(IEnumerable<(string SteamApps, string? InstallDir)> libraries)
        {
            var paths = new List<string>();
            void Add(string path)
            {
                if (!paths.Contains(path, StringComparer.OrdinalIgnoreCase)) paths.Add(path);
            }
            var all = libraries.ToList();
            foreach (var (apps, dir) in all)
                if (!string.IsNullOrWhiteSpace(dir) && dir.IndexOfAny(Path.GetInvalidPathChars()) < 0)
                    Add(Path.Combine(apps, "common", dir.Trim(), ExeName));
            foreach (var (apps, _) in all)
                Add(Path.Combine(apps, "common", DefaultInstallFolder, ExeName));
            return paths;
        }

        /// <summary>
        /// The Scale shortcut from the text of Lossless Scaling's Settings.xml (null: there is no file). Its root element is
        /// Settings, with Hotkey naming the key (as .NET's WPF names keys: "S", "D1", "F5") and HotkeyModifierKeys the
        /// modifiers, space separated ("Alt Control"). Anything unreadable falls back to the app's own default.
        /// </summary>
        public static LosslessShortcut ShortcutFrom(string? settingsXml)
        {
            if (string.IsNullOrWhiteSpace(settingsXml)) return new(DefaultCombo, LosslessShortcutSource.Default);
            XElement? root;
            try { root = XDocument.Parse(settingsXml).Root; }
            catch (System.Xml.XmlException) { return new(DefaultCombo, LosslessShortcutSource.Default); }
            string? key = Child(root, "Hotkey");
            if (string.IsNullOrWhiteSpace(key)) return new(DefaultCombo, LosslessShortcutSource.Default);
            string? modifiers = Child(root, "HotkeyModifierKeys");
            string raw = string.IsNullOrWhiteSpace(modifiers) ? key.Trim() : $"{modifiers.Trim()} + {key.Trim()}";
            return ParseShortcut(key, modifiers) is int combo
                ? new LosslessShortcut(combo, LosslessShortcutSource.Settings, raw)
                : new LosslessShortcut(0, LosslessShortcutSource.Unsupported, raw);
        }

        /// <summary>Whether the settings say Lossless Scaling starts with admin rights (it then asks Windows each time it starts).</summary>
        public static bool StartsAsAdmin(string? settingsXml)
        {
            if (string.IsNullOrWhiteSpace(settingsXml)) return false;
            try { return string.Equals(Child(XDocument.Parse(settingsXml).Root, "StartAsAdmin")?.Trim(), "true", StringComparison.OrdinalIgnoreCase); }
            catch (System.Xml.XmlException) { return false; }
        }

        /// <summary>A direct child's text, matched by local name so a namespace on the file can't hide it.</summary>
        private static string? Child(XElement? parent, string name) =>
            parent?.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value;

        /// <summary>
        /// A key and its modifiers as a <see cref="KeyCombo"/> value, or null when Scarlett can't press it: a key it doesn't
        /// know, a modifier key on its own, or a modifier name it doesn't know.
        /// </summary>
        public static int? ParseShortcut(string? key, string? modifiers)
        {
            if (VirtualKey(key) is not int vk) return null;
            int flags = 0;
            foreach (var part in (modifiers ?? "").Split(new[] { ' ', ',', '+', '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                switch (part.ToLowerInvariant())
                {
                    case "none": break;
                    case "control" or "ctrl": flags |= KeyCombo.Ctrl; break;
                    case "alt": flags |= KeyCombo.Alt; break;
                    case "shift": flags |= KeyCombo.Shift; break;
                    case "windows" or "win": flags |= KeyCombo.Win; break;
                    default: return null;
                }
            }
            return KeyCombo.Pack(vk, flags);
        }

        private static readonly Dictionary<string, int> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Space"] = 0x20, ["Tab"] = 0x09, ["Return"] = 0x0D, ["Enter"] = 0x0D, ["Escape"] = 0x1B, ["Back"] = 0x08,
            ["Insert"] = 0x2D, ["Delete"] = 0x2E, ["Home"] = 0x24, ["End"] = 0x23,
            ["PageUp"] = 0x21, ["Prior"] = 0x21, ["PageDown"] = 0x22, ["Next"] = 0x22,
            ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28,
            ["Multiply"] = 0x6A, ["Add"] = 0x6B, ["Subtract"] = 0x6D, ["Decimal"] = 0x6E, ["Divide"] = 0x6F,
            ["Pause"] = 0x13, ["Scroll"] = 0x91, ["PrintScreen"] = 0x2C, ["Snapshot"] = 0x2C,
            ["OemTilde"] = 0xC0, ["Oem3"] = 0xC0,
        };

        /// <summary>The virtual-key code for a WPF key name ("S", "D1", "NumPad2", "F5", "Home"), or null.</summary>
        public static int? VirtualKey(string? name)
        {
            var n = name?.Trim();
            if (string.IsNullOrEmpty(n)) return null;
            if (n.Length == 1 && char.IsAsciiLetter(n[0])) return char.ToUpperInvariant(n[0]);
            if (n.Length == 1 && char.IsAsciiDigit(n[0])) return n[0];
            if (n.Length == 2 && (n[0] is 'D' or 'd') && char.IsAsciiDigit(n[1])) return n[1];
            if (n.Length == 7 && n.StartsWith("NumPad", StringComparison.OrdinalIgnoreCase) && char.IsAsciiDigit(n[6])) return 0x60 + (n[6] - '0');
            if (n.Length is 2 or 3 && (n[0] is 'F' or 'f') && int.TryParse(n.AsSpan(1), out int f) && f is >= 1 and <= 24) return 0x70 + f - 1;
            return NamedKeys.TryGetValue(n, out int vk) ? vk : null;
        }

        // ── Scaling a game by itself ────────────────────────────────────

        /// <summary>
        /// How long the game's window has to stay in front before Scarlett presses the shortcut for it: past splash screens
        /// and the first resolution change, which can replace the window.
        /// </summary>
        public static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(8);

        /// <summary>One game session: the game and the process its window belongs to.</summary>
        public static string SessionKey(string gameKey, int processId) => $"{gameKey}|{processId}";

        // Programs in a game's folder that come before the game and have their own windows.
        private static readonly string[] NotTheGame = { "launcher", "bootstrap", "crashhandler", "crashreport", "setup", "prereq", "redist" };

        /// <summary>A launcher, crash reporter or installer in the game's folder, by its program's name: never scaled by itself.</summary>
        public static bool LooksLikeLauncher(string? programPath)
        {
            if (string.IsNullOrWhiteSpace(programPath)) return false;
            string name = Path.GetFileNameWithoutExtension(programPath).Replace("_", "").Replace("-", "").Replace(" ", "");
            return NotTheGame.Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// The window is at least half its display's width and height: a game, windowed smaller than the screen for
        /// Lossless Scaling to upscale, or full screen; not a small launcher or dialog.
        /// </summary>
        public static bool BigEnough(ScreenBox window, ScreenBox display) =>
            display.Width > 0 && display.Height > 0 && window.Width * 2 >= display.Width && window.Height * 2 >= display.Height;

        /// <summary>Whether Scarlett presses the shortcut for the game in front now, by itself.</summary>
        /// <param name="wanted">The player turned on "Scale when this game starts" for it.</param>
        /// <param name="handledThisSession">Scarlett already pressed (or decided not to) for this session; the shortcut turns scaling on and off, so it is pressed once.</param>
        /// <param name="inFrontFor">How long this window has been in front without the in-game menu over it.</param>
        public static bool AutoScaleDue(bool wanted, bool handledThisSession, TimeSpan inFrontFor, bool minimized, bool bigEnough, bool launcher) =>
            wanted && !handledThisSession && !minimized && bigEnough && !launcher && inFrontFor >= SettleTime;

        /// <summary>
        /// A Lossless Scaling window that looks like its scaled output: shown, not minimized, always on top and covering
        /// the game's whole display. A guess from the outside (Lossless Scaling doesn't say whether it is scaling): used
        /// only to avoid pressing the shortcut by itself when that would stop scaling, and in the log.
        /// </summary>
        public static bool LooksLikeScalingOutput(bool visible, bool minimized, bool topmost, ScreenBox window, ScreenBox display)
        {
            if (!visible || minimized || !topmost || display.Width <= 0 || display.Height <= 0) return false;
            long left = Math.Max(window.X, display.X), top = Math.Max(window.Y, display.Y);
            long right = Math.Min((long)window.X + window.Width, (long)display.X + display.Width);
            long bottom = Math.Min((long)window.Y + window.Height, (long)display.Y + display.Height);
            if (right <= left || bottom <= top) return false;
            return (right - left) * (bottom - top) * 100 >= (long)display.Width * display.Height * 95;
        }

        /// <summary>Starts Lossless Scaling minimized: its own option, for this start only (its developer names it on Steam, 2023).</summary>
        public const string StartMinimized = "-StartMinimized";

        /// <summary>
        /// Whether a window of Lossless Scaling's, started by Scarlett for the game in front, is to be minimized: any that shows,
        /// but not the scaled output, which is always on top and may be up already with Auto Scale.
        /// </summary>
        public static bool InTheWay(bool visible, bool minimized, bool topmost) => visible && !minimized && !topmost;

        /// <summary>
        /// Whether a window says Lossless Scaling is about set up: one that shows, minimized or not. Started minimized with
        /// "Minimize to tray" on (<paramref name="toTray"/>) none ever shows, and its main window, hidden, says it.
        /// </summary>
        public static bool IsUp(bool visible, bool hasTitle, ScreenBox size, bool toTray) =>
            visible || toTray && hasTitle && size.Width >= 320 && size.Height >= 200;

        /// <summary>"Minimize to tray" is on in Lossless Scaling's settings.</summary>
        public static bool MinimizesToTray(string? settingsXml) => IsValue(Element(ParseSettings(settingsXml)?.Root, "MinimizeToTray")?.Value, "true");

        /// <summary>
        /// Before a press meant to turn scaling on: not when it is on already, nor when Lossless Scaling's Auto Scale turns it
        /// on by itself, which can come a moment later than this look. A press the player asked for to turn it on or off
        /// (<paramref name="toScale"/> false) is always made.
        /// </summary>
        /// <param name="autoScales">The game's own profile has Auto Scale, and Lossless Scaling or the game has just started.</param>
        public static LosslessPress BeforePress(bool toScale, bool looksScaled, bool autoScales) =>
            !toScale ? LosslessPress.Press : looksScaled ? LosslessPress.AlreadyOn : autoScales ? LosslessPress.LeaveToAutoScale : LosslessPress.Press;

        /// <summary>Auto Scale in the profile Lossless Scaling uses for a game. Its settings are only read for this.</summary>
        public static LosslessAutoScale AutoScaleFor(string? settingsXml, string? exePath, string? windowTitle)
        {
            var (profile, own) = FindProfile(ParseSettings(settingsXml)?.Root, exePath, windowTitle);
            if (!IsValue(Element(profile, "AutoScale")?.Value, "true")) return new(false, own, TimeSpan.Zero);
            int.TryParse(Element(profile, "AutoScaleDelay")?.Value.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int seconds);
            return new(true, own, TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 10)));
        }

        /// <summary>
        /// After Scarlett's latest press in a session: true when it asked to scale, false when to stop. The shortcut
        /// switches scaling on and off, and Lossless Scaling starts out not scaling, so odd presses ask to scale.
        /// </summary>
        public static bool AskedToScale(int presses) => presses % 2 == 1;

        // ── Frame generation (its settings file) ────────────────────────

        /// <summary>The frame generation choices Scarlett offers: off, then a fixed 2×, 3× and 4× (with LSFG 3 or 4).</summary>
        public static readonly int[] FrameGenChoices = { 0, 2, 3, 4 };

        /// <summary>
        /// Adaptive among those choices, after 4×: as many frames as it takes to reach a target. It is kept and passed on as a
        /// multiplier is; no multiplier is 1, and a Scarlett that doesn't know it takes it for off.
        /// </summary>
        public const int Adaptive = 1;

        /// <summary>Settings.xml's values: FrameGeneration off, LSFG 3 or LSFG 4, and the two modes they share.</summary>
        public const string FrameGenOff = "Off", FrameGenLsfg3 = "LSFG3", FrameGenLsfg4 = "LSFG4", LsfgFixed = "FIXED", LsfgAdaptive = "ADAPTIVE";

        // FrameGeneration's values from before LSFG 3: choosing a multiplier in Scarlett replaces them.
        private static readonly string[] OlderFrameGen = { "LSFG", "LSFG1", "LSFG2" };

        /// <summary>The first Lossless Scaling with Adaptive.</summary>
        public static readonly Version FirstWithAdaptive = new(3, 1);

        /// <summary>The first Lossless Scaling with LSFG 4.</summary>
        public static readonly Version FirstWithLsfg4 = new(3, 3);

        /// <summary>The LSFG version Scarlett starts with where the player chose none.</summary>
        public const int DefaultLsfg = 3;

        /// <summary>
        /// How long Scarlett waits after the last change before it applies one: each change restarts Lossless Scaling, so
        /// pressing three times to go from off to 4× restarts it once.
        /// </summary>
        public static readonly TimeSpan FrameGenSettle = TimeSpan.FromMilliseconds(700);

        /// <summary>One of <see cref="FrameGenChoices"/> from any number: below 2 is off, above 4 is 4×. <see cref="Adaptive"/> stays where it can be chosen, and is off elsewhere.</summary>
        public static int FrameGenChoice(int multiplier, bool adaptive = false) =>
            multiplier == Adaptive && adaptive ? Adaptive : multiplier < 2 ? 0 : Math.Min(multiplier, 4);

        /// <summary>
        /// The tile's A press: Off goes to 2×, or back to Adaptive where the game had that last (<paramref name="adaptiveLast"/>);
        /// anything on goes off (3× and 4× are chosen directly).
        /// </summary>
        public static int ToggledFrameGen(int current, bool adaptiveLast = false) => current > 0 ? 0 : adaptiveLast ? Adaptive : 2;

        // ── Adaptive ────────────────────────────────────────────────────

        /// <summary>
        /// Whether Scarlett sets Adaptive with this LSFG version. Only with LSFG 3: how Lossless Scaling itself stores
        /// Adaptive with LSFG 4 hasn't been seen in a file of its own yet, and it can reject a file with a value it doesn't know.
        /// </summary>
        public static bool AdaptiveWith(int lsfg) => lsfg == 3;

        /// <summary>A choice as it can be had: Adaptive where it can't (another LSFG version was picked with it) is 2×.</summary>
        public static int Fitting(int multiplier, bool adaptive) => multiplier == Adaptive && !adaptive ? 2 : multiplier;

        /// <summary>
        /// Whether Adaptive can be set in the profile Lossless Scaling uses for a game: its mode and target are in the file
        /// already, with values Scarlett knows. They are never added, as their names come from 3.1 and later.
        /// </summary>
        /// <param name="app">LosslessScaling.exe's file version, or null when it can't be read (the file decides then).</param>
        public static bool CanAdapt(Version? app, string? settingsXml, string? exePath, string? windowTitle) =>
            (app == null || app >= FirstWithAdaptive) && HoldsAdaptiveElements(ProfileFor(ParseSettings(settingsXml)?.Root, exePath, windowTitle));

        private static bool HoldsAdaptiveElements(XElement? profile) =>
            Element(profile, "LSFG3Mode1") is { HasElements: false } mode && (IsValue(mode.Value, LsfgFixed) || IsValue(mode.Value, LsfgAdaptive))
            && Element(profile, "LSFG3Target") is { HasElements: false } target && WholeNumber(target.Value) != null;

        /// <summary>
        /// The target frame rates Adaptive can have on a screen, the highest first. Without VRR its refresh rate or half of
        /// it, so each frame stays for as long as the next. With VRR the most that stays inside what it covers, then 120, 90
        /// and 60 where they are lower.
        /// </summary>
        /// <param name="hz">The refresh rate now; 0 when it can't be read: no targets.</param>
        /// <param name="vrrCeiling">With VRR: VrrRules.Ceiling. 0: without.</param>
        public static IReadOnlyList<int> AdaptiveTargets(int hz, int vrrCeiling) =>
            vrrCeiling > 0 ? new[] { vrrCeiling }.Concat(new[] { 120, 90, 60 }.Where(x => x < vrrCeiling)).ToList()
            : hz > 1 ? new[] { hz, hz / 2 } : Array.Empty<int>();

        /// <summary>
        /// The target for a game on this screen: the one chosen, or the nearest to it where the screen has others (a game
        /// played on the handheld and on a TV); the highest where none was chosen. 0: no targets here.
        /// </summary>
        public static int AdaptiveTarget(int chosen, IReadOnlyList<int> targets) =>
            targets.Count == 0 ? 0 : chosen <= 0 ? targets[0] : targets.OrderBy(x => Math.Abs(x - chosen)).First();

        /// <summary>What to keep for a target picked from the list: 0 for the highest, so it follows the screen, else itself.</summary>
        public static int KeptTarget(int target, IReadOnlyList<int> targets) => targets.Count > 0 && target == targets[0] ? 0 : target;

        /// <summary>The next target for ‹ › (› is higher), stopping at the ends.</summary>
        public static int SteppedTarget(int current, IReadOnlyList<int> targets, int dir)
        {
            if (targets.Count == 0) return current;
            int at = Math.Max(0, targets.ToList().IndexOf(AdaptiveTarget(current, targets)));
            return targets[Math.Clamp(at - Math.Sign(dir), 0, targets.Count - 1)];
        }

        /// <summary>The frame rate limit that goes with a multiplier: the game's own frames, multiplied, fill what the screen shows.</summary>
        public static int FittingLimit(int multiplier, int most) => multiplier >= 2 ? most / multiplier : 0;

        /// <summary>
        /// The Command Center tile's steps where LSFG 4 can be chosen: Off, then 2×, 3× and 4× with the version the player
        /// has, then the same with the other one, so the steps after Off never change the version by themselves. Without
        /// LSFG 4: Off, 2×, 3×, 4×. Where Adaptive can be chosen it follows the 4× of a version that has it.
        /// </summary>
        public static IReadOnlyList<(int Lsfg, int Multiplier)> TileChoices(int lsfg, bool lsfg4, bool adaptive = false)
        {
            IEnumerable<(int, int)> On(int version) => Steps(adaptive && AdaptiveWith(version)).Where(x => x > 0).Select(x => (version, x));
            if (!lsfg4) return new[] { (DefaultLsfg, 0) }.Concat(On(DefaultLsfg)).ToList();
            return new[] { (lsfg, 0) }.Concat(On(lsfg)).Concat(On(lsfg == 4 ? 3 : 4)).ToList();
        }

        private static IEnumerable<int> Steps(bool adaptive) => adaptive ? FrameGenChoices.Append(Adaptive) : FrameGenChoices;

        /// <summary>Where a choice stands among <see cref="TileChoices"/> (Off, whatever its version, is the first).</summary>
        public static int TileChoiceAt(IReadOnlyList<(int Lsfg, int Multiplier)> choices, int lsfg, int multiplier)
        {
            multiplier = FrameGenChoice(multiplier, adaptive: true);
            for (int i = 0; i < choices.Count; i++)
                if (choices[i].Multiplier == multiplier && (multiplier == 0 || choices[i].Lsfg == lsfg)) return i;
            return 0;
        }

        /// <summary>The next choice for ‹ › (Off, 2×, 3×, 4×, and Adaptive where it can be chosen), stopping at the ends.</summary>
        public static int SteppedFrameGen(int current, int dir, bool adaptive = false)
        {
            var steps = Steps(adaptive).ToList();
            return steps[Math.Clamp(steps.IndexOf(FrameGenChoice(current, adaptive)) + Math.Sign(dir), 0, steps.Count - 1)];
        }

        // The Profile elements in the order Lossless Scaling 3.2 writes them: one that is missing is added after the
        // nearest one before it that is there (else before the nearest one after it, else at the end).
        private static readonly string[] ProfileOrder =
        {
            "Title", "Path", "Filter", "AutoScale", "AutoScaleDelay", "ScalingMode", "ScalingFitMode", "ScaleFactor", "ResizeBeforeScaling", "WindowedMode",
            "ScalingType", "FSRType", "LS1Type", "LSFG2Mode", "LSFG3Mode1", "LSFG3Multiplier", "LSFG3Target", "LSFGFlowScale", "LSFGSize",
            "Anime4kType", "Sharpness", "LS1Sharpness", "VRS", "FrameGeneration", "ClipCursor", "AdjustCursorSpeed", "HideCursor", "ScaleCursor",
            "SyncMode", "MaxFrameLatency", "GsyncSupport", "HdrSupport", "DrawFps", "CaptureApi", "QueueTarget", "PreferredGpuId", "OutputDisplayId",
            "CropInput", "CropInputLeft", "CropInputTop", "CropInputRight", "CropInputBottom", "MultiDisplayMode",
        };

        /// <summary>A direct child, matched by local name.</summary>
        private static XElement? Element(XElement? parent, string name) =>
            parent?.Elements().FirstOrDefault(e => e.Name.LocalName == name);

        /// <summary>A program's file name from a Windows path (on any system the tests run on).</summary>
        private static string? FileName(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            var p = path.Trim();
            return p.Substring(p.LastIndexOfAny(new[] { '\\', '/' }) + 1);
        }

        /// <summary>
        /// The profile Lossless Scaling uses for a game: the first whose Path or Filter (entries separated by ";") names
        /// the game's program, by file name or full path, or its window title; else the one titled Default; else the first.
        /// </summary>
        private static XElement? ProfileFor(XElement? root, string? exePath, string? windowTitle) => FindProfile(root, exePath, windowTitle).Profile;

        /// <summary><see cref="ProfileFor"/>, and whether it is the game's own: it names the game, and isn't only the one used for games without.</summary>
        private static (XElement? Profile, bool Own) FindProfile(XElement? root, string? exePath, string? windowTitle)
        {
            var profiles = Element(root, "GameProfiles")?.Elements().Where(e => e.Name.LocalName == "Profile").ToList();
            if (profiles == null || profiles.Count == 0) return (null, false);
            string? exeName = FileName(exePath);
            bool Same(string entry, string? what) => !string.IsNullOrWhiteSpace(what) && string.Equals(entry, what.Trim(), StringComparison.OrdinalIgnoreCase);
            foreach (var p in profiles)
            {
                foreach (var entry in $"{Element(p, "Path")?.Value};{Element(p, "Filter")?.Value}".Split(';').Select(x => x.Trim()).Where(x => x.Length > 0))
                    if (Same(entry, exeName) || Same(entry, exePath) || Same(entry, windowTitle)) return (p, true);
            }
            return (profiles.FirstOrDefault(p => string.Equals(Element(p, "Title")?.Value.Trim(), "Default", StringComparison.OrdinalIgnoreCase)) ?? profiles[0], false);
        }

        private static XDocument? ParseSettings(string? settingsXml)
        {
            if (string.IsNullOrWhiteSpace(settingsXml)) return null;
            try
            {
                var doc = XDocument.Parse(settingsXml, LoadOptions.PreserveWhitespace);
                return doc.Root?.Name.LocalName == "Settings" ? doc : null;
            }
            catch (System.Xml.XmlException) { return null; }
        }

        /// <summary>Whether Scarlett can change frame generation in this settings text: it reads as Lossless Scaling's and has a profile.</summary>
        public static bool CanEditFrameGeneration(string? settingsXml) => ProfileFor(ParseSettings(settingsXml)?.Root, null, null) != null;

        /// <summary>
        /// Whether the installed Lossless Scaling has LSFG 4: its program is 3.3 or later (3.3's file version is 3.3.0.0).
        /// Where that can't be read, its own settings holding LSFG 4 in some profile say so: only a version that has it writes that.
        /// </summary>
        /// <param name="app">LosslessScaling.exe's file version, or null when it can't be read.</param>
        public static bool SupportsLsfg4(Version? app, string? settingsXml) =>
            app != null ? app >= FirstWithLsfg4
            : Element(ParseSettings(settingsXml)?.Root, "GameProfiles")?.Elements().Any(p => LsfgVersion(Element(p, "FrameGeneration")?.Value) == 4) == true;

        /// <summary>FrameGeneration's value as an LSFG version: 3, 4, or 0 for anything else.</summary>
        private static int LsfgVersion(string? value) =>
            IsValue(value, FrameGenLsfg4) ? 4 : IsValue(value, FrameGenLsfg3) ? 3 : 0;

        private static bool IsValue(string? value, string name) => string.Equals(value?.Trim(), name, StringComparison.OrdinalIgnoreCase);

        private static int? WholeNumber(string? value) =>
            int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : null;

        /// <summary>A FrameGeneration value Scarlett doesn't know (a later version's): never replaced.</summary>
        private static bool UnknownFrameGen(string? value) =>
            !string.IsNullOrWhiteSpace(value) && LsfgVersion(value) == 0 && !IsValue(value, FrameGenOff) && !OlderFrameGen.Any(x => IsValue(value, x));

        /// <summary>The LSFG version set in the profile Lossless Scaling uses for a game.</summary>
        public static LosslessLsfgSeen LsfgIn(string? settingsXml, string? exePath, string? windowTitle)
        {
            var profile = ProfileFor(ParseSettings(settingsXml)?.Root, exePath, windowTitle);
            return profile == null ? new(0, null, false) : LsfgOf(profile);
        }

        private static LosslessLsfgSeen LsfgOf(XElement profile)
        {
            string? value = Element(profile, "FrameGeneration")?.Value;
            string title = Element(profile, "Title")?.Value.Trim() ?? "", path = Element(profile, "Path")?.Value.Trim() ?? "";
            return new(LsfgVersion(value), path.Length > 0 ? $"{title}|{path}" : title, UnknownFrameGen(value));
        }

        /// <summary>
        /// The versions chosen in Lossless Scaling since they were last kept, by profile: what each profile holds where that
        /// isn't what its kept record saw. Frame generation turned off there keeps the version, but is noted, so the same
        /// version turned on there again counts as chosen. LSFG 3 where nothing is kept is left out: it is the default anyway.
        /// </summary>
        public static IReadOnlyDictionary<string, LosslessLsfgChoice> LsfgNews(string? settingsXml, IReadOnlyDictionary<string, LosslessLsfgChoice> kept)
        {
            var news = new Dictionary<string, LosslessLsfgChoice>();
            var met = new HashSet<string>();
            foreach (var profile in Element(ParseSettings(settingsXml)?.Root, "GameProfiles")?.Elements().Where(e => e.Name.LocalName == "Profile") ?? Enumerable.Empty<XElement>())
            {
                var seen = LsfgOf(profile);
                if (!met.Add(seen.Profile!) || seen.Unknown) continue; // of two alike, only the first is ever used
                var was = kept.TryGetValue(seen.Profile!, out var k) ? k : null;
                if (seen.Version == 0) { if (was is { Seen: not 0 }) news[seen.Profile!] = was with { Seen = 0 }; }
                else if (was == null ? seen.Version != DefaultLsfg : seen.Version != was.Seen) news[seen.Profile!] = new(seen.Version, seen.Version);
            }
            return news;
        }

        /// <summary>
        /// What to keep for a profile once Scarlett has written it: the version, seen in the file only while frame generation is
        /// on. <paramref name="chosen"/> where that is another one: Adaptive needs LSFG 3 whatever the profile is set to.
        /// </summary>
        public static LosslessLsfgChoice LsfgWritten(int lsfg, int multiplier, int? chosen = null) => new(chosen ?? lsfg, multiplier > 0 ? lsfg : 0);

        /// <summary>
        /// The LSFG version to use for a profile: the one its settings hold when that is news (the player chose it in
        /// Lossless Scaling), else the one kept for it (chosen in Scarlett, or what it had before frame generation went
        /// off), else LSFG 3. Always 3 without LSFG 4.
        /// </summary>
        public static int LsfgFor(LosslessLsfgSeen seen, LosslessLsfgChoice? kept, bool lsfg4)
        {
            if (!lsfg4) return DefaultLsfg;
            int version = seen.Version != 0 && seen.Version != kept?.Seen ? seen.Version : kept?.Version ?? DefaultLsfg;
            return version == 4 ? 4 : 3;
        }

        /// <summary>
        /// What the profile Lossless Scaling uses for a game holds: the frame generation multiplier (0: off; null: the file
        /// can't tell, or it is set to something Scarlett doesn't offer, such as LSFG 2 or adaptive), whether its own
        /// frame counter is on, and the profile's title.
        /// </summary>
        public static (int? Multiplier, bool? DrawFps, string? Profile) FrameGenerationIn(string? settingsXml, string? exePath, string? windowTitle)
        {
            var profile = ProfileFor(ParseSettings(settingsXml)?.Root, exePath, windowTitle);
            if (profile == null) return (null, null, null);
            string? Value(string name) => Element(profile, name)?.Value.Trim();
            bool? drawFps = bool.TryParse(Value("DrawFps"), out var d) ? d : null;
            string title = Value("Title") ?? "";
            string? fg = Value("FrameGeneration");
            if (string.Equals(fg, FrameGenOff, StringComparison.OrdinalIgnoreCase)) return (0, drawFps, title);
            if (LsfgVersion(fg) == 0
                || !string.Equals(Value("LSFG3Mode1"), LsfgFixed, StringComparison.OrdinalIgnoreCase)
                || !int.TryParse(Value("LSFG3Multiplier"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int x))
                return (null, drawFps, title);
            return (x, drawFps, title);
        }

        /// <summary>The target of Adaptive in the profile Lossless Scaling uses for a game, where it is set the way Scarlett sets it (LSFG 3); null otherwise.</summary>
        public static int? AdaptiveIn(string? settingsXml, string? exePath, string? windowTitle)
        {
            var profile = ProfileFor(ParseSettings(settingsXml)?.Root, exePath, windowTitle);
            return AdaptiveWith(LsfgVersion(Element(profile, "FrameGeneration")?.Value)) && IsValue(Element(profile, "LSFG3Mode1")?.Value, LsfgAdaptive)
                ? WholeNumber(Element(profile, "LSFG3Target")?.Value) : null;
        }

        /// <summary>
        /// Frame generation as the profile Lossless Scaling uses for a game has it, for showing what was set there and Scarlett
        /// doesn't offer: Adaptive (with any version), or the multiplier as written ("2.5"). Null: off, or not known.
        /// </summary>
        public static (bool Adaptive, string? Multiplier)? SetIn(string? settingsXml, string? exePath, string? windowTitle)
        {
            var profile = ProfileFor(ParseSettings(settingsXml)?.Root, exePath, windowTitle);
            if (LsfgVersion(Element(profile, "FrameGeneration")?.Value) == 0) return null;
            string? mode = Element(profile, "LSFG3Mode1")?.Value, x = Element(profile, "LSFG3Multiplier")?.Value.Trim();
            return IsValue(mode, LsfgAdaptive) ? (true, null) : IsValue(mode, LsfgFixed) && !string.IsNullOrEmpty(x) ? (false, x) : null;
        }

        // ── The shared profile, between games ───────────────────────────

        /// <summary>The frame generation part of the profile games without their own share; null: there is none.</summary>
        public static LosslessValues? SharedValues(string? settingsXml)
        {
            var profile = ProfileFor(ParseSettings(settingsXml)?.Root, null, null);
            string? Value(string name) => Element(profile, name)?.Value.Trim();
            return profile == null ? null : new(Value("FrameGeneration"), Value("LSFG3Mode1"), Value("LSFG3Multiplier"), Value("LSFG3Target"), Value("DrawFps"));
        }

        /// <summary>
        /// What to keep before Scarlett writes a game's choice to the shared profile: what it holds is the player's unless it
        /// is what Scarlett wrote last. Nothing kept yet, and it looks like a choice of Scarlett's from before this was kept
        /// (<paramref name="chosen"/>: the multipliers it has for games): then whose it is isn't known.
        /// </summary>
        public static LosslessShared SharedBefore(LosslessShared? kept, LosslessValues now, IEnumerable<int> chosen)
        {
            if (kept?.Written != null) return now == kept.Written ? kept : kept with { Own = now };
            bool perhapsOurs = IsValue(now.Mode, LsfgFixed) && IsValue(now.DrawFps, "false") && LsfgVersion(now.FrameGeneration) != 0
                               && WholeNumber(now.Multiplier) is int x && chosen.Contains(x);
            return new(perhapsOurs ? null : now, null);
        }

        /// <summary>
        /// What to put back in the shared profile as a game starts for which nothing was chosen: what the player had there,
        /// where it still holds what Scarlett wrote for another game. Null: nothing to do, also where the game has a profile of its own.
        /// </summary>
        public static LosslessValues? SharedToPutBack(LosslessShared? kept, string? settingsXml, string? exePath, string? windowTitle)
        {
            if (kept is not { Own: { } own, Written: { } written } || own == written) return null;
            var (profile, isOwn) = FindProfile(ParseSettings(settingsXml)?.Root, exePath, windowTitle);
            return profile != null && !isOwn && SharedValues(settingsXml) == written ? own : null;
        }

        /// <summary>The settings text with these values in the shared profile, only where it has each of them; null when it can't be changed.</summary>
        public static string? WithSharedValues(string? settingsXml, LosslessValues values)
        {
            var root = ParseSettings(settingsXml)?.Root;
            var profile = ProfileFor(root, null, null);
            if (profile == null) return null;
            foreach (var (name, value) in new[]
                     {
                         ("FrameGeneration", values.FrameGeneration), ("LSFG3Mode1", values.Mode), ("LSFG3Multiplier", values.Multiplier),
                         ("LSFG3Target", values.Target), ("DrawFps", values.DrawFps),
                     })
                if (value != null && Element(profile, name) is { HasElements: false } e) e.Value = value;
            return Serialize(settingsXml!, root!);
        }

        /// <summary>
        /// What Scarlett may do to Lossless Scaling's settings by itself as a game starts, with this multiplier and LSFG version
        /// chosen for the game before. A profile of the game's own is never written then, only when the player chooses something
        /// for that game: what it holds may have been set in Lossless Scaling since, or never have been Scarlett's (adaptive).
        /// </summary>
        public static LosslessAtStart AtStart(string? settingsXml, string? exePath, string? windowTitle, int multiplier, int lsfg)
        {
            if (multiplier == 0) return LosslessAtStart.LeaveAlone;
            var (profile, own) = FindProfile(ParseSettings(settingsXml)?.Root, exePath, windowTitle);
            if (profile == null) return LosslessAtStart.Write; // the write says why it can't
            var seen = LsfgOf(profile);
            if (seen.Unknown) return LosslessAtStart.LeaveAlone;
            if (!own) return LosslessAtStart.Write;
            // Adaptive with another target than the game's is still the choice: the target goes by the screen it was set on.
            bool has = multiplier == Adaptive ? AdaptiveIn(settingsXml, exePath, windowTitle) != null
                : seen.Version == lsfg && FrameGenerationIn(settingsXml, exePath, windowTitle).Multiplier == multiplier;
            return has ? LosslessAtStart.HasIt : LosslessAtStart.LeaveAlone;
        }

        /// <summary>
        /// Whether the settings already hold what a start would make them hold: a Lossless Scaling that runs is left running
        /// then. With Auto Scale it may be scaling the game by now, and closing it would stop that for nothing.
        /// </summary>
        public static bool HeldAtStart(string? settingsXml, string? exePath, string? windowTitle, int multiplier, int lsfg, int target = 0) =>
            AtStart(settingsXml, exePath, windowTitle, multiplier, lsfg) switch
            {
                LosslessAtStart.HasIt => true,
                LosslessAtStart.Write => WithFrameGeneration(settingsXml, exePath, windowTitle, multiplier, lsfg, target) is { Problem: null, Changed: false },
                _ => false,
            };

        /// <summary>
        /// Lossless Scaling's settings text with frame generation set for a game, in the profile it uses for the game (see
        /// <see cref="ProfileFor"/>). N×: FrameGeneration LSFG3 or LSFG4, LSFG3Mode1 FIXED, LSFG3Multiplier N and DrawFps false
        /// (Scarlett's overlay shows the frame rates instead). Adaptive: LSFG3Mode1 ADAPTIVE and LSFG3Target in their place,
        /// only with LSFG 3 and where both elements are there (<see cref="CanAdapt"/>). Off: FrameGeneration Off, the rest left as it is. Nothing
        /// else changes: other elements, their order, unknown ones, the declaration, indentation and line endings stay.
        /// A missing element is added beside its neighbours. Text that isn't Lossless Scaling's settings is never changed,
        /// nor a profile whose FrameGeneration is one Scarlett doesn't know.
        /// </summary>
        /// <param name="lsfg">The LSFG version to generate with, 3 or 4 (4 only where <see cref="SupportsLsfg4"/>); unused for off.</param>
        /// <param name="target">Adaptive's target frame rate; unused for the rest.</param>
        public static LosslessFrameGenEdit WithFrameGeneration(string? settingsXml, string? exePath, string? windowTitle, int multiplier, int lsfg, int target = 0)
        {
            static LosslessFrameGenEdit Fail(string why) => new(null, null, false, why, false);
            static string Text(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            multiplier = FrameGenChoice(multiplier, adaptive: true);
            if (string.IsNullOrWhiteSpace(settingsXml)) return Fail("there is no settings file");
            XDocument doc;
            try { doc = XDocument.Parse(settingsXml, LoadOptions.PreserveWhitespace); }
            catch (System.Xml.XmlException ex) { return Fail("it isn't readable: " + ex.Message); }
            var root = doc.Root;
            if (root == null || root.Name.LocalName != "Settings") return Fail("it isn't Lossless Scaling's settings");
            var profile = ProfileFor(root, exePath, windowTitle);
            if (profile == null) return Fail("it has no profiles");
            string title = Element(profile, "Title")?.Value.Trim() ?? "";
            if (Element(profile, "FrameGeneration") is { HasElements: false } now && UnknownFrameGen(now.Value))
                return Fail($"its frame generation is \"{now.Value.Trim()}\", which Scarlett doesn't know");
            bool upscales = !string.Equals(Element(profile, "ScalingType")?.Value.Trim() ?? FrameGenOff, FrameGenOff, StringComparison.OrdinalIgnoreCase);

            if (multiplier == Adaptive && (!AdaptiveWith(lsfg) || target <= 0 || !HoldsAdaptiveElements(profile)))
                return Fail($"Adaptive can't be set there (LSFG {lsfg}, target {target})");

            string version = lsfg == 4 ? FrameGenLsfg4 : FrameGenLsfg3;
            var changes = multiplier switch
            {
                0 => new[] { ("FrameGeneration", FrameGenOff) },
                Adaptive => new[] { ("FrameGeneration", version), ("LSFG3Mode1", LsfgAdaptive), ("LSFG3Target", Text(target)), ("DrawFps", "false") },
                _ => new[] { ("FrameGeneration", version), ("LSFG3Mode1", LsfgFixed), ("LSFG3Multiplier", Text(multiplier)), ("DrawFps", "false") },
            };
            foreach (var (name, _) in changes)
                if (Element(profile, name) is { HasElements: true }) return Fail($"its {name} isn't a plain value");
            bool changed = false;
            foreach (var (name, value) in changes)
            {
                var e = Element(profile, name);
                if (e == null) { Insert(profile, name, value); changed = true; }
                else if (e.Value != value) { e.Value = value; changed = true; }
            }
            if (!changed) return new LosslessFrameGenEdit(settingsXml, title, false, null, upscales);
            var text = Serialize(settingsXml, root);
            return text == null ? Fail("its layout isn't one Scarlett can keep") : new LosslessFrameGenEdit(text, title, true, null, upscales);
        }

        /// <summary>Add a missing element to a profile next to its neighbours, indented as they are.</summary>
        private static void Insert(XElement profile, string name, string value)
        {
            var element = new XElement(profile.Name.Namespace + name, value);
            int at = Array.IndexOf(ProfileOrder, name);
            XElement? Present(int i) => i >= 0 && i < ProfileOrder.Length ? Element(profile, ProfileOrder[i]) : null;
            // The indentation the profile's children have: the whitespace before its first child element.
            string? indent = (profile.Elements().FirstOrDefault()?.PreviousNode as XText)?.Value;
            for (int i = at - 1; i >= 0; i--)
                if (Present(i) is { } before)
                {
                    if (indent != null) before.AddAfterSelf(new XText(indent), element);
                    else before.AddAfterSelf(element);
                    return;
                }
            for (int i = at + 1; at >= 0 && i < ProfileOrder.Length; i++)
                if (Present(i) is { } after)
                {
                    if (indent != null) after.AddBeforeSelf(element, new XText(indent));
                    else after.AddBeforeSelf(element);
                    return;
                }
            var last = profile.Elements().LastOrDefault();
            if (last != null && indent != null) last.AddAfterSelf(new XText(indent), element);
            else if (last != null) last.AddAfterSelf(element);
            else profile.Add(element);
        }

        /// <summary>
        /// The changed root put back between the original text's prologue (declaration, comments) and whatever followed
        /// the root, with the original's line endings. Null when the root's place in the text can't be found.
        /// </summary>
        private static string? Serialize(string original, XElement root)
        {
            int start = RootStart(original);
            string close = "</" + root.Name.LocalName;
            int closeAt = original.LastIndexOf(close, StringComparison.Ordinal);
            int end = closeAt < 0 ? -1 : original.IndexOf('>', closeAt);
            if (start < 0 || end < 0 || end < start) return null;
            string body = root.ToString(SaveOptions.DisableFormatting).Replace("\r\n", "\n");
            if (original.Contains("\r\n", StringComparison.Ordinal)) body = body.Replace("\n", "\r\n");
            return original.Substring(0, start) + body + original.Substring(end + 1);
        }

        /// <summary>Where the root element's start tag is: the first "&lt;" that isn't the declaration, a comment, a processing instruction or a DOCTYPE.</summary>
        private static int RootStart(string text)
        {
            int i = 0;
            while ((i = text.IndexOf('<', i)) >= 0)
            {
                if (string.CompareOrdinal(text, i, "<!--", 0, 4) == 0)
                {
                    int e = text.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    if (e < 0) return -1;
                    i = e + 3;
                }
                else if (i + 1 < text.Length && (text[i + 1] == '?' || text[i + 1] == '!'))
                {
                    int e = text.IndexOf('>', i + 2);
                    if (e < 0) return -1;
                    i = e + 1;
                }
                else return i;
            }
            return -1;
        }
    }
}
