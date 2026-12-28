using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.World;

/// <summary>
/// Creates and edits logical regions without duplicating their zones. All
/// validation happens before a new entity is added; edits replace one region
/// component only after the complete membership has been checked.
/// </summary>
public static class Regions
{
    /// <summary>Creates a region and its private simulation state.</summary>
    public static Result<EntityId> Create(
        EntityStore store,
        string name,
        ZoneBounds bounds,
        EntityId? parent = null,
        IEnumerable<EntityId>? zones = null,
        RegionSimulationState? simulation = null,
        ContentId? definitionId = null,
        int definitionVersion = 0)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (string.IsNullOrWhiteSpace(name))
            return Failure<EntityId>("world.invalid_name",
                "A region needs a non-empty name.");
        if (!bounds.IsValid)
            return Failure<EntityId>("world.invalid_bounds",
                "Region bounds must have a minimum that is not past the maximum.");

        var state = simulation ?? RegionSimulationState.Initial;
        if (!state.IsValid)
            return Failure<EntityId>("world.region_invalid_simulation",
                "A region simulation cursor cannot be negative.");

        if (parent is { } parentId)
        {
            var parentResult = store.Get<WorldRegion>(parentId);
            if (parentResult.IsFailure
                && parentResult.Error?.Code == "entity.component_missing")
                return Failure<EntityId>("world.parent_not_a_region",
                    $"Entity '{parentId}' is not a region.");
            if (parentResult.IsFailure)
                return Failure<EntityId>("world.region_parent_not_found",
                    $"Region parent '{parentId}' does not exist.");
            if (!Contains(parentResult.Value.Bounds, bounds))
                return Failure<EntityId>("world.region_outside_parent",
                    $"Region '{name}' must stay inside its parent.");
        }

        var zoneIds = zones?.ToArray() ?? [];
        if (ValidateZones(store, bounds, zoneIds, null) is { } zoneError)
            return Result<EntityId>.Failure(zoneError);

        var created = store.Create(definitionId, definitionVersion);
        if (created.IsFailure)
            return Result<EntityId>.Failure(created.Error!);

        var region = new WorldRegion(name.Trim(), bounds, parent)
        {
            Zones = zoneIds.ToImmutableArray(),
            Simulation = state
        };
        var added = store.Add(created.Value, region);
        if (added.IsFailure)
        {
            _ = store.Remove(created.Value);
            return Result<EntityId>.Failure(added.Error!);
        }

        return Result<EntityId>.Success(created.Value);
    }

    /// <summary>Adds one existing zone to a region after validating it.</summary>
    public static Result AddZone(
        EntityStore store, EntityId regionId, EntityId zoneId)
    {
        ArgumentNullException.ThrowIfNull(store);

        var regionResult = store.Get<WorldRegion>(regionId);
        if (regionResult.IsFailure)
            return Result.Failure(regionResult.Error!);
        var region = regionResult.Value;
        if (region.Zones.Contains(zoneId))
            return Failure("world.region_duplicate_zone",
                $"Zone '{zoneId}' is already in region '{regionId}'.");

        var candidate = region.Zones.Add(zoneId).ToArray();
        if (ValidateZones(store, region.Bounds, candidate, regionId) is { } error)
            return Result.Failure(error);

        return store.Set(regionId, region with { Zones = region.Zones.Add(zoneId) });
    }

    /// <summary>Replaces only the simulation state of an existing region.</summary>
    public static Result SetSimulationState(
        EntityStore store, EntityId regionId, RegionSimulationState state)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (!state.IsValid)
            return Failure("world.region_invalid_simulation",
                "A region simulation cursor cannot be negative.");
        var region = store.Get<WorldRegion>(regionId);
        if (region.IsFailure)
            return Result.Failure(region.Error!);
        return store.Set(regionId, region.Value with { Simulation = state });
    }

    /// <summary>Reads the simulation state owned by one region.</summary>
    public static Result<RegionSimulationState> GetSimulationState(
        EntityStore store, EntityId regionId)
    {
        ArgumentNullException.ThrowIfNull(store);

        var region = store.Get<WorldRegion>(regionId);
        return region.IsFailure
            ? Result<RegionSimulationState>.Failure(region.Error!)
            : Result<RegionSimulationState>.Success(region.Value.Simulation);
    }

    private static Error? ValidateZones(
        EntityStore store,
        ZoneBounds bounds,
        IReadOnlyCollection<EntityId> zoneIds,
        EntityId? ownerRegion)
    {
        var seen = new HashSet<EntityId>();
        foreach (var zoneId in zoneIds)
        {
            if (zoneId.IsEmpty || !seen.Add(zoneId))
                return new Error("world.region_duplicate_zone",
                    "Region zones must be valid, unique entity ids.",
                    ErrorSeverity.Error);

            var zone = store.Get<Zone>(zoneId);
            if (zone.IsFailure
                && zone.Error?.Code == "entity.component_missing")
                return new Error("world.region_zone_not_a_zone",
                    $"Entity '{zoneId}' is not a zone.", ErrorSeverity.Error);
            if (zone.IsFailure)
                return new Error("world.region_zone_not_found",
                    $"Zone '{zoneId}' does not exist.", ErrorSeverity.Error);
            if (!Contains(bounds, zone.Value.Bounds))
                return new Error("world.region_zone_outside",
                    $"Zone '{zoneId}' must stay inside region bounds.",
                    ErrorSeverity.Error);

            foreach (var otherRegionId in store.With<WorldRegion>())
            {
                if (otherRegionId == ownerRegion)
                    continue;
                var other = store.Get<WorldRegion>(otherRegionId);
                if (other.IsFailure)
                    return other.Error!;
                if (other.Value.Zones.Contains(zoneId))
                    return new Error("world.zone_already_in_region",
                        $"Zone '{zoneId}' already belongs to region '{otherRegionId}'.",
                        ErrorSeverity.Error);
            }
        }

        return null;
    }

    private static bool Contains(ZoneBounds outer, ZoneBounds inner)
        => inner.MinX >= outer.MinX && inner.MaxX <= outer.MaxX
            && inner.MinY >= outer.MinY && inner.MaxY <= outer.MaxY;

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));
}
