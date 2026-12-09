using Scarlett.Services;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Scarlett.HostApi
{
    /// <summary>
    /// A contribution point (docs/modular-architecture.md, "Contribution registry"): a place the launcher fills from the
    /// registry, such as the header's tabs (<c>nav.tab</c>) or the rows of ≡ Options (<c>game.action</c>). Its contributions
    /// carry a <typeparamref name="TValue"/>, and their visibility predicates are asked about a
    /// <typeparamref name="TContext"/>: the settings for a tab, the layout for a Settings category, the game for a game action.
    /// </summary>
    internal sealed class ContributionPoint<TValue, TContext>
    {
        public ContributionPoint(string id)
        {
            ArgumentException.ThrowIfNullOrEmpty(id);
            Id = id;
        }

        /// <summary>Stable: "nav.tab", "settings.category", "game.action", …</summary>
        public string Id { get; }

        public override string ToString() => Id;
    }

    /// <summary>
    /// One contribution: its ID (unique on its point), its owner ("scarlett" for built-ins, otherwise the plugin's ID), its
    /// order hint (lower first), what it carries, and when it shows.
    /// </summary>
    internal sealed class Contribution<TValue, TContext>
    {
        private readonly Func<TContext, bool>? _visible;

        internal Contribution(string id, string owner, int order, long sequence, TValue value, Func<TContext, bool>? visible)
        {
            Id = id;
            Owner = owner;
            Order = order;
            Sequence = sequence;
            Value = value;
            _visible = visible;
        }

        public string Id { get; }

        public string Owner { get; }

        /// <summary>Where it goes among the point's contributions: lower first, and in the order they were added on a tie.</summary>
        public int Order { get; }

        public TValue Value { get; }

        /// <summary>When it was added, among every contribution: what breaks a tie between equal order hints.</summary>
        internal long Sequence { get; }

        /// <summary>
        /// It shows in this context (always, without a predicate). A predicate that throws is logged and counts as hidden, so a
        /// plugin's can't take a built-in screen down with it.
        /// </summary>
        public bool IsVisible(TContext context)
        {
            if (_visible == null) return true;
            try { return _visible(context); }
            catch (Exception ex)
            {
                DebugLogger.Log($"[Contributions] {Owner}'s {Id} visibility failed: {ex.Message}");
                return false;
            }
        }
    }

    /// <summary>
    /// The contribution registry: what built-ins register at startup and plugins once they're enabled (phase 6), by
    /// contribution point. Lookups are ordered by order hint and then by when each was added, so they're stable. An ID is
    /// unique on its point (the same ID can be used on another point): a second one is refused and logged, and the first
    /// stays. A plugin's contributions go together when it's turned off (<see cref="RemoveOwner"/>). No XAML: linked into
    /// the tests.
    /// </summary>
    /// <remarks>
    /// Lookups return a snapshot, so a caller can walk it while something registers. Each point's array is replaced (never
    /// changed in place) under the lock, already sorted, so a lookup copies nothing.
    /// </remarks>
    internal sealed class ContributionRegistry
    {
        /// <summary>The owner of Scarlett's own contributions.</summary>
        public const string ScarlettOwner = "scarlett";

        private readonly object _gate = new();
        private readonly Dictionary<string, Point> _points = new(StringComparer.Ordinal);
        private long _sequence;

        /// <summary>
        /// Add a contribution to <paramref name="point"/>. False, logged, when the point already has one with this ID: the one
        /// already there stays.
        /// </summary>
        /// <param name="order">Where it goes: lower first; equal hints keep the order they were added in.</param>
        /// <param name="visible">When it shows, given the point's context; null for always.</param>
        /// <param name="owner"><see cref="ScarlettOwner"/>, or the plugin's ID.</param>
        public bool Add<TValue, TContext>(ContributionPoint<TValue, TContext> point, string id, TValue value, int order = 0,
            Func<TContext, bool>? visible = null, string owner = ScarlettOwner)
        {
            ArgumentNullException.ThrowIfNull(point);
            ArgumentException.ThrowIfNullOrEmpty(id);
            ArgumentException.ThrowIfNullOrEmpty(owner);
            lock (_gate)
            {
                var items = PointFor(point, create: true)!;
                if (items.Contributions.FirstOrDefault(c => c.Id == id) is { } taken)
                {
                    DebugLogger.Log($"[Contributions] {owner}'s {point.Id} \"{id}\" refused: {taken.Owner} already added one with that ID");
                    return false;
                }
                var added = new Contribution<TValue, TContext>(id, owner, order, ++_sequence, value, visible);
                items.Contributions = items.Contributions.Append(added).OrderBy(c => c.Order).ThenBy(c => c.Sequence).ToArray();
                return true;
            }
        }

        /// <summary>Every contribution to the point, hidden ones too, in order.</summary>
        public IReadOnlyList<Contribution<TValue, TContext>> All<TValue, TContext>(ContributionPoint<TValue, TContext> point)
        {
            ArgumentNullException.ThrowIfNull(point);
            lock (_gate) return PointFor(point, create: false)?.Contributions ?? Array.Empty<Contribution<TValue, TContext>>();
        }

        /// <summary>The contributions to the point that show in this context, in order.</summary>
        public IReadOnlyList<Contribution<TValue, TContext>> Visible<TValue, TContext>(ContributionPoint<TValue, TContext> point,
            TContext context) =>
            All(point).Where(c => c.IsVisible(context)).ToArray();

        /// <summary>The point's contribution with this ID, or null.</summary>
        public Contribution<TValue, TContext>? Find<TValue, TContext>(ContributionPoint<TValue, TContext> point, string id) =>
            All(point).FirstOrDefault(c => c.Id == id);

        /// <summary>Remove everything this owner added, on every point (a plugin turned off). Returns how many went.</summary>
        public int RemoveOwner(string owner)
        {
            ArgumentException.ThrowIfNullOrEmpty(owner);
            lock (_gate) return _points.Values.Sum(point => point.RemoveOwner(owner));
        }

        /// <summary>The point's contributions; throws when its ID is already a point of other types.</summary>
        private Point<TValue, TContext>? PointFor<TValue, TContext>(ContributionPoint<TValue, TContext> point, bool create)
        {
            if (!_points.TryGetValue(point.Id, out var entry))
            {
                if (!create) return null;
                entry = new Point<TValue, TContext>();
                _points.Add(point.Id, entry);
            }
            return entry as Point<TValue, TContext>
                ?? throw new InvalidOperationException($"The contribution point {point.Id} was first used with other types than "
                    + $"{typeof(TValue).Name} for {typeof(TContext).Name}");
        }

        private abstract class Point
        {
            public abstract int RemoveOwner(string owner);
        }

        private sealed class Point<TValue, TContext> : Point
        {
            public Contribution<TValue, TContext>[] Contributions = Array.Empty<Contribution<TValue, TContext>>();

            public override int RemoveOwner(string owner)
            {
                var kept = Contributions.Where(c => c.Owner != owner).ToArray();
                int gone = Contributions.Length - kept.Length;
                Contributions = kept;
                return gone;
            }
        }
    }
}
