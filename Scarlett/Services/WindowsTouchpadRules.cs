using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Scarlett.Services
{
    /// <summary>What the rows ask for. "As in Windows" and "On" ask for nothing: Windows then has the player's own values.</summary>
    /// <param name="Speed">Trackpad speed, 1 to 10; null: as in Windows.</param>
    /// <param name="Acceleration">Pointer acceleration; false: off.</param>
    internal sealed record TrackpadWants(int? Speed, bool Acceleration)
    {
        internal static readonly TrackpadWants Nothing = new(null, true);
    }

    /// <summary>One of Windows' numbers that the two rows change. The names are in the note on disk.</summary>
    internal enum WindowsPointerValue
    {
        /// <summary>Settings → Touchpad → Cursor speed, 1 to 20.</summary>
        TouchpadSpeed,
        /// <summary>The trackpad follows Enhance pointer precision (mouseAccelSettingHonored, in no settings page): 0 or 1.</summary>
        FollowsPrecision,
        /// <summary>Enhance pointer precision: 0 off.</summary>
        Precision,
        /// <summary>Settings → Mouse → Mouse pointer speed, 1 to 20.</summary>
        MouseSpeed,
    }

    /// <summary>What the note keeps for a value: the player's own and what Scarlett wrote instead.</summary>
    internal readonly record struct KeptValue(int Own, int Wrote)
    {
        /// <summary>Found changed by the player after Scarlett had ended: nothing to give back, only the row still has to follow.</summary>
        internal static KeptValue Players(int value) => new(value, value);
        internal bool IsPlayers => Own == Wrote;
    }

    /// <summary>
    /// The note on disk. Its first two lines are all that earlier versions wrote: the player's touchpad sensitivity (empty
    /// while that isn't changed) and the Scarlett that wrote it. After them a line for each other value: name, own, wrote.
    /// </summary>
    internal sealed record WindowsTouchpadNote(int? Palm, int By, IReadOnlyDictionary<WindowsPointerValue, KeptValue> Values)
    {
        internal static readonly WindowsTouchpadNote None = new(null, 0, new Dictionary<WindowsPointerValue, KeptValue>());

        internal bool Empty => Palm == null && Values.Count == 0;

        internal static WindowsTouchpadNote Read(IReadOnlyList<string> lines)
        {
            int by = 0;
            if (lines.Count > 1) int.TryParse(lines[1], out by);
            var values = new Dictionary<WindowsPointerValue, KeptValue>();
            foreach (string line in lines.Skip(2))
            {
                string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 3 && Enum.TryParse(parts[0], out WindowsPointerValue value) && Enum.IsDefined(value)
                    && int.TryParse(parts[1], out int own) && int.TryParse(parts[2], out int wrote) && WindowsTouchpadRules.Known(value, own))
                    values[value] = new KeptValue(own, wrote);
            }
            return new WindowsTouchpadNote(lines.Count > 0 ? WindowsPalmRules.Read(lines[0]) : null, by, values);
        }

        internal string Text() => string.Join("\n", new[] { Palm?.ToString(CultureInfo.InvariantCulture) ?? "", By.ToString(CultureInfo.InvariantCulture) }
            .Concat(Values.OrderBy(entry => entry.Key).Select(entry => FormattableString.Invariant($"{entry.Key} {entry.Value.Own} {entry.Value.Wrote}"))));
    }

    /// <summary>
    /// What to do about the two rows, in this order: <see cref="Back"/>, then the note with <see cref="Keep"/>, then
    /// <see cref="Set"/>. Wherever Scarlett is ended in between, the note on disk is right about what Windows has.
    /// </summary>
    /// <param name="SpeedIsPlayers">The player changed the speed in Windows meanwhile: the row goes back to "As in Windows".</param>
    /// <param name="AccelerationIsPlayers">The same for what acceleration goes by: the row goes back to On.</param>
    /// <param name="Back">The player's own values, for where Windows has what Scarlett wrote.</param>
    /// <param name="Keep">What the note is to say.</param>
    /// <param name="Set">New values, for where Windows has the player's own.</param>
    /// <param name="Left">What Windows is left with for the rows, by this run of Scarlett: anything else later on is the player's doing.</param>
    internal sealed record WindowsTouchpadPlan(bool SpeedIsPlayers, bool AccelerationIsPlayers,
        IReadOnlyDictionary<WindowsPointerValue, int> Back, IReadOnlyDictionary<WindowsPointerValue, KeptValue> Keep,
        IReadOnlyDictionary<WindowsPointerValue, int> Set, IReadOnlyDictionary<WindowsPointerValue, int> Left);

    /// <summary>
    /// Trackpad speed and Pointer acceleration (Settings → Controller, with Enhanced trackpad on): which of Windows' own
    /// settings they change, and how the player's values come back. The trackpad's movement stays Windows'. No Windows calls.
    /// </summary>
    internal static class WindowsTouchpadRules
    {
        internal const int Slowest = 1, Fastest = 10;

        /// <summary>The row's steps: As in Windows, 1 to 10.</summary>
        internal static int? Step(int? speed, int by)
        {
            int next = Math.Clamp((Speed(speed) ?? 0) + by, 0, Fastest);
            return next == 0 ? null : next;
        }

        /// <summary>A saved speed; one the row doesn't have counts as "As in Windows".</summary>
        internal static int? Speed(int? saved) => saved is >= Slowest and <= Fastest ? saved : null;

        /// <summary>A value Windows can have. One it may add later is left alone, as it couldn't be given back for certain.</summary>
        internal static bool Known(WindowsPointerValue value, int number) => value switch
        {
            WindowsPointerValue.TouchpadSpeed or WindowsPointerValue.MouseSpeed => number is >= 1 and <= 20,
            WindowsPointerValue.FollowsPrecision => number is 0 or 1,
            _ => number is >= 0 and <= 2,
        };

        /// <param name="wants">What the rows ask for.</param>
        /// <param name="current">What Windows has, every value.</param>
        /// <param name="kept">The note.</param>
        /// <param name="left">What this run of Scarlett left Windows with; empty at first, also after a crash.</param>
        internal static WindowsTouchpadPlan Plan(TrackpadWants wants, IReadOnlyDictionary<WindowsPointerValue, int> current,
            IReadOnlyDictionary<WindowsPointerValue, KeptValue> kept, IReadOnlyDictionary<WindowsPointerValue, int> left)
        {
            var targets = Targets(wants);
            bool speed = Players(WindowsPointerValue.TouchpadSpeed) || Players(WindowsPointerValue.MouseSpeed);
            bool acceleration = Players(WindowsPointerValue.FollowsPrecision) || Players(WindowsPointerValue.Precision);
            targets = Targets(new TrackpadWants(speed ? null : wants.Speed, acceleration || wants.Acceleration));

            var back = new Dictionary<WindowsPointerValue, int>();
            var keep = new Dictionary<WindowsPointerValue, KeptValue>();
            var set = new Dictionary<WindowsPointerValue, int>();
            var leave = new Dictionary<WindowsPointerValue, int>();
            foreach (var value in Enum.GetValues<WindowsPointerValue>())
            {
                int own = Own(value);
                int? target = targets.TryGetValue(value, out int wanted) ? wanted : null;
                if (Holds(value) && target == kept[value].Wrote) keep[value] = kept[value];
                else
                {
                    if (Holds(value)) back[value] = own;
                    if (!Known(value, own)) continue;
                    if (target is { } next && next != own)
                    {
                        keep[value] = new KeptValue(own, next);
                        set[value] = next;
                    }
                }
                if (target is { } stays) leave[value] = stays;
            }
            return new WindowsTouchpadPlan(speed, acceleration, back, keep, set, leave);

            // Windows has what Scarlett wrote, in this run or in one that crashed.
            bool Holds(WindowsPointerValue value) => kept.TryGetValue(value, out var known) && !known.IsPlayers && current[value] == known.Wrote;
            int Own(WindowsPointerValue value) => Holds(value) ? kept[value].Own : current[value];

            // Not what it was left with. When the row was moved meanwhile, that is the newer word: the value then only counts
            // as the player's own. After a crash the player's own value says nothing: signing in again brings it back too.
            bool Players(WindowsPointerValue value)
            {
                if (left.TryGetValue(value, out int before))
                    return current[value] != before && (!targets.TryGetValue(value, out int target) || target == before);
                return kept.TryGetValue(value, out var known) && (known.IsPlayers || (current[value] != known.Wrote && current[value] != known.Own));
            }

            // Without acceleration Windows moves the pointer by the mouse's speed, and the touchpad's does nothing. That can
            // be how the player has it, with the hidden switch set in the registry.
            Dictionary<WindowsPointerValue, int> Targets(TrackpadWants wants)
            {
                var to = new Dictionary<WindowsPointerValue, int>();
                if (!wants.Acceleration) (to[WindowsPointerValue.FollowsPrecision], to[WindowsPointerValue.Precision]) = (1, 0);
                bool plain = !wants.Acceleration
                    || TrackpadStartSpeed.Plain(Own(WindowsPointerValue.FollowsPrecision) != 0, Own(WindowsPointerValue.Precision) != 0);
                if (Speed(wants.Speed) is { } speed)
                    to[plain ? WindowsPointerValue.MouseSpeed : WindowsPointerValue.TouchpadSpeed] = plain ? MouseSpeed(speed) : speed * 2;
                return to;
            }
        }

        /// <summary>
        /// Scarlett ended without giving back: what to write now, and what the note is to say after that. A value the player
        /// changed meanwhile stays, and stays noted as theirs, so that the next start puts the row back.
        /// </summary>
        internal static (IReadOnlyDictionary<WindowsPointerValue, int> Back, IReadOnlyDictionary<WindowsPointerValue, KeptValue> Keep) AfterEnd(
            IReadOnlyDictionary<WindowsPointerValue, int> current, IReadOnlyDictionary<WindowsPointerValue, KeptValue> kept)
        {
            var back = new Dictionary<WindowsPointerValue, int>();
            var keep = new Dictionary<WindowsPointerValue, KeptValue>();
            foreach (var (value, known) in kept)
            {
                if (known.IsPlayers) keep[value] = known;
                else if (current[value] == known.Wrote) back[value] = known.Own;
                else if (current[value] != known.Own) keep[value] = KeptValue.Players(current[value]);
            }
            return (back, keep);
        }

        /// <summary>
        /// The mouse speed whose share of the usual distance is nearest to a trackpad speed's, where 5 of 10 is Windows' own
        /// 10 of 20. Windows has no more than these, so 7 and 8 are the same one.
        /// </summary>
        internal static int MouseSpeed(int speed) =>
            Enumerable.Range(1, 20).MinBy(mouse => Math.Abs(TrackpadStartSpeed.MouseShare(mouse) - speed / 5.0));
    }
}
