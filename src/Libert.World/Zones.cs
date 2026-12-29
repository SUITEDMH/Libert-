using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.World;

/// <summary>
/// Creates zones and answers where things are. Rules enforced at creation:
/// a child lives inside its parent, interiors never overlap except along the
/// ancestor chain, names are non-empty. Because a parent must exist before
/// its child, the hierarchy cannot contain cycles — and a cycle smuggled in
/// by a tampered save is refused as `world.broken_hierarchy` instead of
/// spinning forever. Queries return the deepest zone that contains a point,
/// ties broken by creation order.
/// </summary>
public static class Zones
{
    /// <summary>
    /// Creates a zone entity, optionally nested in an existing parent zone.
    /// A child must stay strictly smaller than its parent: equal bounds
    /// are refused with `world.child_equals_parent` so no child can cover
    /// its parent entirely and hide it from At. Pass `blocksMovement` to
    /// make the zone collision: nothing steps into it (see IsBlocked).
    /// </summary>
    public static Result<EntityId> Create(
        EntityStore store,
        string name,
        ZoneBounds bounds,
        EntityId? parent = null,
        bool blocksMovement = false,
        TerrainKind terrain = TerrainKind.Plain,
        ZoneScale? scale = null,
        ContentId? definitionId = null,
        int definitionVersion = 0)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (string.IsNullOrWhiteSpace(name))
            return Failure<EntityId>("world.invalid_name",
                "A zone needs a non-empty name.");
        if (!bounds.IsValid)
            return Failure<EntityId>("world.invalid_bounds",
                "Zone bounds must have a minimum that is not past the maximum.");

        var ancestors = new HashSet<EntityId>();
        if (parent is { } parentId)
        {
            var parentZone = store.Get<Zone>(parentId);
            if (parentZone.IsFailure
                && parentZone.Error?.Code == "entity.component_missing")
                return Failure<EntityId>("world.parent_not_a_zone",
                    $"Entity '{parentId}' is not a zone.");
            if (parentZone.IsFailure)
                return Failure<EntityId>(parentZone.Error!.Code,
                    parentZone.Error.Message);

            if (bounds.MinX < parentZone.Value.Bounds.MinX
                || bounds.MaxX > parentZone.Value.Bounds.MaxX
                || bounds.MinY < parentZone.Value.Bounds.MinY
                || bounds.MaxY > parentZone.Value.Bounds.MaxY)
                return Failure<EntityId>("world.child_outside_parent",
                    $"Zone '{name}' must stay inside its parent.");

            // An equal-bounds child would cover its parent entirely and
            // make the parent unreachable through At: the hierarchy stays
            // strictly smaller at every level.
            if (bounds == parentZone.Value.Bounds)
                return Failure<EntityId>("world.child_equals_parent",
                    $"Zone '{name}' must be strictly smaller than its parent.");

            ancestors.Add(parentId);
            var cursor = parentZone.Value.Parent;
            while (cursor is { } ancestorId)
            {
                // A cycle is only possible in a tampered save: creation
                // always walks towards entities that already existed.
                if (!ancestors.Add(ancestorId))
                    return Failure<EntityId>("world.broken_hierarchy",
                        $"Zone '{ancestorId}' of the chain points back to itself.");
                var ancestor = store.Get<Zone>(ancestorId);
                if (ancestor.IsFailure)
                    return Failure<EntityId>("world.broken_hierarchy",
                        $"Zone '{ancestorId}' of the chain is missing.");
                cursor = ancestor.Value.Parent;
            }
        }

        foreach (var existingId in store.With<Zone>())
        {
            var existing = store.Get<Zone>(existingId);
            if (existing.IsFailure)
                return Failure<EntityId>(existing.Error!.Code,
                    existing.Error.Message);
            if (!existing.Value.Bounds.Overlaps(bounds)
                || ancestors.Contains(existingId))
                continue;

            return Failure<EntityId>("world.overlapping_zone",
                $"Zone '{name}' overlaps zone '{existingId}'.");
        }

        var created = store.Create(definitionId, definitionVersion);
        if (created.IsFailure)
            return Result<EntityId>.Failure(created.Error!);

        var id = created.Value;
        var added = store.Add(id,
            new Zone(name.Trim(), bounds, parent, blocksMovement, terrain)
            {
                Scale = scale ?? ZoneScale.Identity
            });
        if (added.IsFailure)
        {
            _ = store.Remove(id);
            return Result<EntityId>.Failure(added.Error!);
        }

        return Result<EntityId>.Success(id);
    }

    /// <summary>
    /// Zones from a zone up to its root, nearest parent first. A non-zone or
    /// an unknown id refuses; a broken chain reports `world.broken_hierarchy`.
    /// </summary>
    public static Result<ImmutableArray<EntityId>> Ancestors(
        EntityStore store, EntityId zone)
    {
        ArgumentNullException.ThrowIfNull(store);

        var current = store.Get<Zone>(zone);
        if (current.IsFailure
            && current.Error?.Code == "entity.component_missing")
            return Failure<ImmutableArray<EntityId>>("world.not_a_zone",
                $"Entity '{zone}' is not a zone.");
        if (current.IsFailure)
            return Failure<ImmutableArray<EntityId>>(current.Error!.Code,
                current.Error.Message);

        var builder = ImmutableArray.CreateBuilder<EntityId>();
        // The starting zone joins the seen set: a tampered save can make the
        // chain point back on itself, which must refuse, never spin forever.
        var seen = new HashSet<EntityId> { zone };
        var cursor = current.Value.Parent;
        while (cursor is { } parentId)
        {
            if (!seen.Add(parentId))
                return Failure<ImmutableArray<EntityId>>(
                    "world.broken_hierarchy",
                    $"Zone '{parentId}' of the chain points back to itself.");
            builder.Add(parentId);
            var parent = store.Get<Zone>(parentId);
            if (parent.IsFailure)
                return Failure<ImmutableArray<EntityId>>(
                    "world.broken_hierarchy",
                    $"Zone '{parentId}' of the chain is missing.");
            cursor = parent.Value.Parent;
        }

        return Result<ImmutableArray<EntityId>>.Success(builder.ToImmutable());
    }

    /// <summary>
    /// The deepest zone containing the point — children win over their
    /// parents; same-depth ties (shared borders) go to the zone created
    /// first. `world.no_zone` when nothing contains it.
    /// </summary>
    public static Result<EntityId> At(
        EntityStore store, WorldPosition position)
    {
        ArgumentNullException.ThrowIfNull(store);

        // A complete valid snapshot lets the spatial index answer without
        // rescanning every zone. If any hierarchy is broken, use the original
        // per-point walk: it only reports a broken chain when that chain is
        // actually needed, which is observable on a tampered save.
        var index = ZoneIndex.Read(store);
        if (index.IsSuccess)
        {
            var found = index.Value.DeepestAt(position);
            return found is { } id
                ? Result<EntityId>.Success(id)
                : Failure<EntityId>("world.no_zone",
                    $"No zone contains ({position.X}, {position.Y}).");
        }

        return AtLinear(store, position);
    }

    private static Result<EntityId> AtLinear(
        EntityStore store, WorldPosition position)
    {
        ArgumentNullException.ThrowIfNull(store);

        EntityId? best = null;
        var bestDepth = -1;
        foreach (var id in store.With<Zone>())
        {
            var zone = store.Get<Zone>(id);
            if (zone.IsFailure)
                return Failure<EntityId>(zone.Error!.Code,
                    zone.Error.Message);
            if (!zone.Value.Bounds.Contains(position))
                continue;

            var ancestors = Ancestors(store, id);
            if (ancestors.IsFailure)
                return Failure<EntityId>(ancestors.Error!.Code,
                    ancestors.Error.Message);
            if (ancestors.Value.Length > bestDepth)
            {
                best = id;
                bestDepth = ancestors.Value.Length;
            }
        }

        return best is { } found
            ? Result<EntityId>.Success(found)
            : Failure<EntityId>("world.no_zone",
                $"No zone contains ({position.X}, {position.Y}).");
    }

    /// <summary>
    /// The single zone carrying this exact name, for a resume that rebuilds the
    /// view from the store instead of creating zones again. Refused when nobody
    /// carries it (<c>world.zone_not_found</c>) or when several do
    /// (<c>world.zone_name_ambiguous</c>): a name is a label, not an identity.
    /// </summary>
    public static Result<EntityId> Named(EntityStore store, string name)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(name);

        EntityId? found = null;
        foreach (var id in store.With<Zone>())
        {
            var zone = store.Get<Zone>(id);
            if (zone.IsFailure)
                return Failure<EntityId>(zone.Error!.Code, zone.Error.Message);
            if (!string.Equals(zone.Value.Name, name, StringComparison.Ordinal))
                continue;

            if (found is not null)
                return Failure<EntityId>("world.zone_name_ambiguous",
                    $"Several zones are named '{name}'.");
            found = id;
        }

        return found is { } unique
            ? Result<EntityId>.Success(unique)
            : Failure<EntityId>("world.zone_not_found",
                $"No zone is named '{name}'.");
    }

    /// <summary>
    /// True when the deepest zone containing the point is flagged as
    /// collision, so movement into it must be refused before the first
    /// cell is entered. A point outside every zone reads as walkable
    /// (`world.no_zone` becomes false); a broken hierarchy is reported
    /// instead of guessed, and the caller must treat that refusal as
    /// blocked too.
    /// </summary>
    public static Result<bool> IsBlocked(
        EntityStore store, WorldPosition position)
    {
        ArgumentNullException.ThrowIfNull(store);

        var at = At(store, position);
        if (at.IsFailure)
        {
            if (at.Error?.Code == "world.no_zone")
                return Result<bool>.Success(false);
            return Result<bool>.Failure(at.Error!);
        }

        var zone = store.Get<Zone>(at.Value);
        if (zone.IsFailure)
            return Result<bool>.Failure(zone.Error!);
        return Result<bool>.Success(zone.Value.BlocksMovement);
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));
}
