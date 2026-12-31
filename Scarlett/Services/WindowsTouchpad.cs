using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Scarlett.Services
{
    /// <summary>
    /// Everything Scarlett changes in Windows' own touchpad and mouse settings, on a Legion Go 2. One place for all of it:
    /// Windows takes the touchpad's settings only all at once, so two would undo each other.
    /// Palm rejection (Settings → Touchpad → Taps → Touchpad sensitivity) is off while desktop controls are on: Windows
    /// ignores the trackpad for a while after key presses, which desktop controls send all the time. When, and what to
    /// write, is <see cref="WindowsPalmRules"/>'s. Trackpad speed and Pointer acceleration are <see cref="WindowsTouchpadRules"/>'.
    /// The player's values always come back. They are written to a file before anything is changed, and put back when what
    /// changed them goes off and when Scarlett closes. Should Scarlett end in any other way, a watcher does it: this program again, without a
    /// window, which waits for Scarlett to end and does nothing else. Scarlett's next start looks at the file too. And
    /// the change is never saved to the profile, so signing out undoes it whatever happens.
    /// </summary>
    internal static class WindowsTouchpad
    {
        internal const string WatchFlag = "--palm-rejection-watch";
        // The name is from when it was palm rejection only: a note that version left behind is still found.
        private const string FileName = "windows-palm-rejection";
        private static readonly object Gate = new();
        private static bool _ours, _watched, _closed;
        private static string? _folder;

        // ── Palm rejection ──

        /// <summary>Switch it off, or put the player's value back. <paramref name="folder"/>: where the note is kept.</summary>
        internal static void SetPalm(bool off, string folder)
        {
            lock (Gate)
            {
                _folder = folder;
                try
                {
                    var note = ReadNote(folder);
                    int? kept = note.Palm;
                    if (!off && kept == null)
                    {
                        _ours = false;
                        return;
                    }
                    if (Read() is not { } settings)
                    {
                        DebugLogger.Log($"[Palm] Windows' touchpad settings can't be read (error {Marshal.GetLastWin32Error()}); left alone");
                        return;
                    }
                    int current = settings[Sensitivity];
                    var (write, keep) = WindowsPalmRules.Next(off, current, kept, _ours);
                    // The note first: whatever happens from here on finds it.
                    if (keep != null) SaveNote(folder, note with { Palm = keep });
                    // Read again right before: whatever else the player changed meanwhile stays.
                    if (write is { } next && !(Read() is { } now && Write(now, Sensitivity, next)))
                    {
                        DebugLogger.Log($"[Palm] Windows' own palm rejection: {current} -> {next} refused (error {Marshal.GetLastWin32Error()})");
                        if (off && kept == null) SaveNote(folder, note);
                        return;
                    }
                    if (keep == null && kept != null) SaveNote(folder, note with { Palm = null });
                    _ours = off && (keep != null || _ours);
                    if (write != null) DebugLogger.Log($"[Palm] Windows' own palm rejection {(off ? "off" : "back")}: touchpad sensitivity {current} -> {write}");
                    else if (kept != null && keep == null) DebugLogger.Log($"[Palm] touchpad sensitivity was changed to {current} in Windows; left like that");
                    if (off && keep != null && !_watched) StartWatcher(folder);
                }
                catch (Exception ex) { DebugLogger.Log($"[Palm] Windows' own palm rejection: {ex.Message}"); }
            }
        }

        // ── Trackpad speed and Pointer acceleration ──

        /// <summary>Windows' settings were changed or put back. Any thread.</summary>
        internal static Action? Changed;
        /// <summary>
        /// The player changed the speed, or what acceleration goes by, in Windows itself: the rows follow. With what was asked
        /// for when that was found. Not on the UI thread.
        /// </summary>
        internal static Action<TrackpadWants, bool, bool>? PlayersAgain;

        private static volatile TrackpadWants? _wants;
        // What Windows was left with for the rows; anything else later on is the player's doing. Under Gate, as the next two.
        private static IReadOnlyDictionary<WindowsPointerValue, int> _left = new Dictionary<WindowsPointerValue, int>();
        private static (TrackpadWants Asked, TrackpadWants Now)? _judged;

        /// <summary>Whether Windows' touchpad settings can be read and changed: from Windows 11 24H2 on.</summary>
        internal static bool Available => _available || (_available = Read() != null);
        private static bool _available;

        /// <summary>
        /// What the rows ask for, <see cref="TrackpadWants.Nothing"/> while they don't apply. Done in the background; the first
        /// time also what a run that crashed left behind.
        /// </summary>
        internal static void Want(TrackpadWants wants, string folder)
        {
            if (wants == _wants) return;
            _folder = folder;
            _wants = wants;
            Task.Run(Follow);
        }

        /// <summary>Scarlett is in front again: the player may have been to Windows' settings. Costs nothing while nothing is changed.</summary>
        internal static void Look()
        {
            if (_wants is { } wants && wants != TrackpadWants.Nothing) Task.Run(Follow);
        }

        private static void Follow()
        {
            TrackpadWants asked;
            bool speed, acceleration;
            lock (Gate)
            {
                if (_closed || _wants is not { } wants || _folder is not { } folder) return;
                asked = wants;
                // Found to be the player's already, and the rows haven't followed yet: not set again meanwhile.
                if (_judged is { } judged && judged.Asked == wants) wants = judged.Now;
                else _judged = null;
                (speed, acceleration) = Apply(wants, folder);
                if (speed || acceleration) _judged = (asked, new TrackpadWants(speed ? null : wants.Speed, acceleration || wants.Acceleration));
            }
            if (speed || acceleration) PlayersAgain?.Invoke(asked, speed, acceleration);
        }

        /// <summary>Bring Windows in line with the rows, under <see cref="Gate"/>.</summary>
        /// <returns>Whether the player changed the speed, or what acceleration goes by, in Windows meanwhile.</returns>
        private static (bool Speed, bool Acceleration) Apply(TrackpadWants wants, string folder)
        {
            bool speed = false, acceleration = false, wrote = false;
            try
            {
                // Changed in the very moment between looking and writing: looked at again.
                for (int go = 0; go < 3; go++)
                {
                    var note = ReadNote(folder);
                    if (wants == TrackpadWants.Nothing && note.Values.Count == 0 && _left.Count == 0) break;
                    if (Current() is not { } current)
                    {
                        DebugLogger.Log($"[Trackpad] Windows' touchpad and mouse settings can't be read (error {Marshal.GetLastWin32Error()}); left alone");
                        break;
                    }
                    var plan = WindowsTouchpadRules.Plan(wants, current, note.Values, _left);
                    (speed, acceleration) = (speed || plan.SpeedIsPlayers, acceleration || plan.AccelerationIsPlayers);
                    if (plan.SpeedIsPlayers || plan.AccelerationIsPlayers)
                    {
                        wants = new TrackpadWants(plan.SpeedIsPlayers ? null : wants.Speed, plan.AccelerationIsPlayers || wants.Acceleration);
                        if (plan.SpeedIsPlayers) DebugLogger.Log("[Trackpad] the pointer's speed was changed in Windows; left like that");
                        if (plan.AccelerationIsPlayers) DebugLogger.Log("[Trackpad] the pointer's acceleration was changed in Windows; left like that");
                    }
                    var keep = new Dictionary<WindowsPointerValue, KeptValue>(plan.Keep);
                    var left = new Dictionary<WindowsPointerValue, int>(plan.Left);

                    var back = Put(plan.Back.Select(entry => (entry.Key, note.Values[entry.Key].Wrote, entry.Value)).ToList());
                    // Still Scarlett's, so still noted, and nothing else is written there.
                    foreach (var value in back.Refused.Concat(back.Changed)) (keep[value], left[value]) = (note.Values[value], note.Values[value].Wrote);
                    // The note before anything new, and to take over what a run that crashed noted.
                    if (!Same(note.Values, keep) || (!note.Empty && note.By != Environment.ProcessId)) SaveNote(folder, note with { Values = keep });
                    var set = Put(plan.Set.Where(entry => !back.Refused.Contains(entry.Key) && !back.Changed.Contains(entry.Key))
                        .Select(entry => (entry.Key, keep[entry.Key].Own, entry.Value)).ToList());
                    // Not Scarlett's then. One the player changed just now stays in what was left: the look after this one tells.
                    foreach (var value in set.Refused.Concat(set.Changed)) keep.Remove(value);
                    foreach (var value in set.Refused) left.Remove(value);
                    if (set.Refused.Count + set.Changed.Count > 0) SaveNote(folder, note with { Values = keep });
                    _left = left;
                    wrote |= plan.Back.Count > 0 || plan.Set.Count > 0;
                    if (keep.Count > 0 && !_watched) StartWatcher(folder);
                    if (back.Changed.Count + set.Changed.Count == 0) break;
                }
            }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Trackpad] Windows' touchpad and mouse settings: {ex.Message}");
                _left = new Dictionary<WindowsPointerValue, int>(); // how far it got isn't known; the note says what is Scarlett's
            }
            if (wrote) Changed?.Invoke();
            return (speed, acceleration);
        }

        /// <summary>Write values, each only where Windows still has the one it is changed from, asked right before.</summary>
        /// <returns>Those Windows refused, and those that had been changed.</returns>
        private static (HashSet<WindowsPointerValue> Refused, HashSet<WindowsPointerValue> Changed) Put(List<(WindowsPointerValue Value, int From, int To)> values)
        {
            var refused = new HashSet<WindowsPointerValue>();
            var changed = new HashSet<WindowsPointerValue>();
            // Those of the touchpad in one go.
            foreach (var together in values.GroupBy(entry => entry.Value switch
            {
                WindowsPointerValue.Precision => 1,
                WindowsPointerValue.MouseSpeed => 2,
                _ => 0,
            }))
            {
                var current = Current(out var pad, out var mouse);
                var now = together.Where(entry => current == null || current[entry.Value] == entry.From).ToList();
                changed.UnionWith(together.Except(now).Select(entry => entry.Value));
                if (now.Count == 0) continue;
                bool ok = current != null;
                int error = ok ? 0 : Marshal.GetLastWin32Error();
                if (ok)
                {
                    foreach (var (value, _, to) in now)
                    {
                        if (value == WindowsPointerValue.TouchpadSpeed) pad[CursorSpeed] = to;
                        else if (value == WindowsPointerValue.FollowsPrecision)
                            pad[Options] = to != 0 ? pad[Options] | TrackpadStartSpeed.FollowsPrecision : pad[Options] & ~TrackpadStartSpeed.FollowsPrecision;
                        else if (value == WindowsPointerValue.Precision) mouse[2] = to; // the first two are its thresholds
                    }
                    ok = together.Key switch
                    {
                        0 => SystemParametersInfoW(SetTouchpad, Bytes, pad, 0),
                        1 => SystemParametersInfoW(SetMouse, 0, mouse, 0),
                        _ => SetMouseSpeedW(SetMouseSpeed, 0, now[0].To, 0),
                    };
                    if (!ok) error = Marshal.GetLastWin32Error();
                }
                if (!ok) refused.UnionWith(now.Select(entry => entry.Value));
                DebugLogger.Log($"[Trackpad] in Windows: {string.Join(", ", now.Select(entry => $"{Name(entry.Value)} {entry.From} -> {entry.To}"))}{(ok ? "" : $" refused (error {error})")}");
            }
            return (refused, changed);
        }

        private static bool Same(IReadOnlyDictionary<WindowsPointerValue, KeptValue> one, IReadOnlyDictionary<WindowsPointerValue, KeptValue> other) =>
            one.Count == other.Count && one.All(entry => other.TryGetValue(entry.Key, out var value) && value == entry.Value);

        private static string Name(WindowsPointerValue value) => value switch
        {
            WindowsPointerValue.TouchpadSpeed => "touchpad speed",
            WindowsPointerValue.FollowsPrecision => "trackpad follows pointer precision",
            WindowsPointerValue.Precision => "pointer precision",
            _ => "mouse speed",
        };

        // ── Giving back ──

        /// <summary>Scarlett is closing: the player's values back.</summary>
        /// <returns>As <see cref="Apply"/>: the rows still have to follow.</returns>
        internal static (bool Speed, bool Acceleration) Close()
        {
            lock (Gate)
            {
                if (_closed || _folder is not { } folder) return default;
                _closed = true;
                var players = Apply(TrackpadWants.Nothing, folder);
                SetPalm(off: false, folder);
                return players;
            }
        }

        private static void StartWatcher(string folder)
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            foreach (string arg in new[] { WatchFlag, Environment.ProcessId.ToString(), folder }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start);
            _watched = process != null; // one is enough: it stays until this Scarlett ends
        }

        internal static bool IsWatcher(string[] args) => args.Length == 3 && args[0] == WatchFlag;

        /// <summary>The watcher: waits for the Scarlett that started it to end, and puts back what that one left behind.</summary>
        internal static int Watch(string[] args)
        {
            if (!int.TryParse(args[1], out int scarlett)) return 2;
            string folder = args[2];
            try
            {
                using var process = Process.GetProcessById(scarlett);
                process.WaitForExit();
            }
            catch (ArgumentException) { } // ended already
            try
            {
                // No note: Scarlett closed as it should. Another one's: it has started again and looks after it.
                var note = ReadNote(folder);
                if (note.Empty || note.By != scarlett) return 0;
                if (note.Palm is { } kept)
                {
                    if (Read() is not { } settings) return 1;
                    if (settings[Sensitivity] == WindowsPalmRules.Off && !Write(settings, Sensitivity, kept)) return 1;
                    SaveNote(folder, note = note with { Palm = null }, scarlett);
                }
                if (note.Values.Count == 0) return 0;
                if (Current() is not { } current) return 1;
                var (back, keep) = WindowsTouchpadRules.AfterEnd(current, note.Values);
                var put = Put(back.Select(entry => (entry.Key, note.Values[entry.Key].Wrote, entry.Value)).ToList());
                var still = new Dictionary<WindowsPointerValue, KeptValue>(keep);
                foreach (var value in put.Refused.Concat(put.Changed)) still[value] = note.Values[value];
                SaveNote(folder, note with { Values = still }, scarlett);
                return put.Refused.Count == 0 ? 0 : 1;
            }
            catch { return 1; } // the note stays: Scarlett's next start puts it back
        }

        // ── The note ──

        private static WindowsTouchpadNote ReadNote(string folder)
        {
            string file = Path.Combine(folder, FileName);
            return File.Exists(file) ? WindowsTouchpadNote.Read(File.ReadAllLines(file)) : WindowsTouchpadNote.None;
        }

        /// <summary>Written beside and then put in place: ended in the middle of it, the note from before is still there.</summary>
        /// <param name="by">The Scarlett whose note it is; 0: this one.</param>
        private static void SaveNote(string folder, WindowsTouchpadNote note, int by = 0)
        {
            string file = Path.Combine(folder, FileName);
            if (note.Empty)
            {
                File.Delete(file);
                return;
            }
            File.WriteAllText(file + ".new", (note with { By = by == 0 ? Environment.ProcessId : by }).Text());
            File.Move(file + ".new", file, overwrite: true);
        }

        // ── Windows ──

        // TOUCHPAD_PARAMETERS_V1: 11 numbers, the first its version, the fifth its options, the sixth the sensitivity, the
        // seventh the speed.
        private const int Count = 11, Bytes = Count * sizeof(int), Options = 4, Sensitivity = 5, CursorSpeed = 6;
        private const uint GetTouchpad = 0xAE, SetTouchpad = 0xAF, GetMouse = 0x03, SetMouse = 0x04, GetMouseSpeed = 0x70, SetMouseSpeed = 0x71;

        private static int[]? Read()
        {
            var settings = new int[Count];
            settings[0] = 1;
            return SystemParametersInfoW(GetTouchpad, Bytes, settings, 0) ? settings : null;
        }

        /// <summary>For this sign-in only: not saved to the profile. The other settings go back as they are now.</summary>
        private static bool Write(int[] settings, int which, int value)
        {
            settings[which] = value;
            return SystemParametersInfoW(SetTouchpad, Bytes, settings, 0);
        }

        private static Dictionary<WindowsPointerValue, int>? Current() => Current(out _, out _);

        private static Dictionary<WindowsPointerValue, int>? Current(out int[] pad, out int[] mouse)
        {
            pad = Read() ?? Array.Empty<int>();
            mouse = new int[3];
            var speed = new int[1];
            if (pad.Length == 0 || !SystemParametersInfoW(GetMouse, 0, mouse, 0) || !SystemParametersInfoW(GetMouseSpeed, 0, speed, 0)) return null;
            return new Dictionary<WindowsPointerValue, int>
            {
                [WindowsPointerValue.TouchpadSpeed] = pad[CursorSpeed],
                [WindowsPointerValue.FollowsPrecision] = (pad[Options] & TrackpadStartSpeed.FollowsPrecision) != 0 ? 1 : 0,
                [WindowsPointerValue.Precision] = mouse[2],
                [WindowsPointerValue.MouseSpeed] = speed[0],
            };
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfoW(uint action, uint size, [In, Out] int[] settings, uint flags);

        // The mouse speed goes in place of the pointer.
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetMouseSpeedW(uint action, uint size, nint speed, uint flags);
    }
}
