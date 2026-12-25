using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.World;

/// <summary>
/// The zone hierarchy read once, so a caller that asks about many points pays
/// one walk instead of one walk per point. <see cref="Zones.At"/> reads every
/// zone of the store and allocates the ancestor set of each candidate;
/// <see cref="Zones.IsBlocked"/> is that same walk followed by one flag read.
/// A walking system asked it again for every walker on every step, which is
/// what ARCH-007 §3.3 measures and what this type removes: the answers are
/// identical (deepest zone containing the point, first in creation order when
/// two zones are as deep, a point outside every zone not blocked), only the
/// cost changes.
/// </summary>
public sealed class ZoneIndex
{
    private readonly ImmutableArray<Entry> _entries;

    private ZoneIndex(ImmutableArray<Entry> entries)
        => _entries = entries;

    /// <summary>How many zones were read.</summary>
    public int Count => _entries.Length;

    /// <summary>
    /// Reads the hierarchy once. A broken chain (a parent that is not a zone, a
    /// cycle) is refused exactly as <see cref="Zones.At"/> refuses it, so a
    /// caller that keeps its old path on failure keeps its old behaviour.
    /// </summary>
    public static Result<ZoneIndex> Read(EntityStore store)
    {
        ArgumentNullException.ThrowIfNull(store);

        var entries = ImmutableArray.CreateBuilder<Entry>();
        foreach (var id in store.With<Zone>())
        {
            var zone = store.Get<Zone>(id);
            if (zone.IsFailure)
                return Failure<ZoneIndex>(zone.Error!.Code, zone.Error.Message);

            var ancestors = Zones.Ancestors(store, id);
            if (ancestors.IsFailure)
                return Failure<ZoneIndex>(ancestors.Error!.Code,
                    ancestors.Error.Message);

            entries.Add(new Entry(id, zone.Value.Bounds,
                ancestors.Value.Length, zone.Value.BlocksMovement));
        }

        return Result<ZoneIndex>.Success(new ZoneIndex(entries.ToImmutable()));
    }

    /// <summary>
    /// The deepest zone containing the point, or null outside every zone. The
    /// first zone read wins a tie, like <see cref="Zones.At"/>.
    /// </summary>
    public EntityId? DeepestAt(WorldPosition position)
    {
        EntityId? best = null;
        var bestDepth = -1;
        foreach (var entry in _entries)
        {
            if (!entry.Bounds.Contains(position) || entry.Depth <= bestDepth)
                continue;
            best = entry.Id;
            bestDepth = entry.Depth;
        }

        return best;
    }

    /// <summary>
    /// The rule of <see cref="Zones.IsBlocked"/> without the store: the deepest
    /// zone containing the point decides, and a point outside every zone is
    /// walkable.
    /// </summary>
    public bool IsBlocked(WorldPosition position)
    {
        var best = -1;
        var blocked = false;
        foreach (var entry in _entries)
        {
            if (!entry.Bounds.Contains(position) || entry.Depth <= best)
                continue;
            best = entry.Depth;
            blocked = entry.BlocksMovement;
        }

        return best >= 0 && blocked;
    }

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));

    private readonly record struct Entry(
        EntityId Id, ZoneBounds Bounds, int Depth, bool BlocksMovement);
}
