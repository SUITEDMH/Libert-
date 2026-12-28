using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Simulation.Entities;
using Libert.World;

namespace Libert.Composition;

/// <summary>The active entity set computed from the archived world and one focus.</summary>
internal sealed record DynamicRegionPlan(
    HashSet<EntityId> EntityIds,
    HashSet<EntityId> RegionIds);

/// <summary>
/// Builds the active projection without mutating either store. Region closures
/// are validated by the existing selective-restore planner on a detached staging
/// store; global entities and explicit references are then closed as well.
/// </summary>
internal static class DynamicRegionPlanner
{
    /// <summary>Builds one projection from a complete archive.</summary>
    /// <param name="includeFocusLocation">
    /// False when an explicit focus point must not also select the focus entity's stored region.
    /// </param>
    public static Result<DynamicRegionPlan> Plan(
        EntityStore archive,
        ComponentCodecRegistry codecs,
        CapturedEntityStoreState capture,
        EntityId? focusId,
        WorldPosition? focusPoint,
        long radiusCells,
        bool includeFocusLocation = true)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(codecs);
        ArgumentNullException.ThrowIfNull(capture);

        var byId = new Dictionary<EntityId, CapturedEntityState>();
        foreach (var entity in capture.Entities)
        {
            if (!byId.TryAdd(entity.Info.Id, entity))
                return Failure<DynamicRegionPlan>("entity.restore_duplicate_id",
                    $"Entity '{entity.Info.Id}' appears twice in the archive.");
        }

        var regionIds = archive.With<WorldRegion>();
        // No readable focus means fail-open, exactly like Interest. A world
        // without regions is legacy content and is never filtered either.
        if (focusPoint is not { } focus || regionIds.Length == 0)
        {
            return Result<DynamicRegionPlan>.Success(new DynamicRegionPlan(
                byId.Keys.ToHashSet(), regionIds.ToHashSet()));
        }

        var regions = new Dictionary<EntityId, WorldRegion>();
        var zoneOwners = new HashSet<EntityId>();
        foreach (var regionId in regionIds)
        {
            var regionResult = archive.Get<WorldRegion>(regionId);
            if (regionResult.IsFailure)
                return Failure<DynamicRegionPlan>(regionResult.Error!.Code,
                    regionResult.Error.Message);
            var region = regionResult.Value;
            if (!region.Bounds.IsValid || region.Zones.IsDefault)
                return Failure<DynamicRegionPlan>("world.region_invalid",
                    $"Region '{regionId}' is invalid.");
            regions.Add(regionId, region);
            foreach (var zoneId in region.Zones)
            {
                if (zoneId.IsEmpty || !zoneOwners.Add(zoneId))
                    return Failure<DynamicRegionPlan>("world.region_duplicate_zone",
                        $"Zone '{zoneId}' appears more than once in the region closure.");
            }
        }

        var desiredRegions = regions.Keys
            .Where(id => IsNear(regions[id].Bounds, focus, radiusCells))
            .ToHashSet();
        var pinned = new HashSet<EntityId>();

        foreach (var id in archive.All())
        {
            var location = archive.Get<Location>(id);
            if (location.IsFailure
                && location.Error?.Code != "entity.component_missing")
                return Failure<DynamicRegionPlan>(location.Error!.Code,
                    location.Error.Message);

            var zone = archive.Get<Zone>(id);
            var region = archive.Get<WorldRegion>(id);
            if (zone.IsSuccess && region.IsSuccess)
                return Failure<DynamicRegionPlan>("world.restore_invalid_entity",
                    $"Entity '{id}' cannot be both a zone and a region.");

            if (id == focusId)
            {
                pinned.Add(id);
                if (includeFocusLocation && location.IsSuccess)
                {
                    foreach (var containing in ContainingRegions(
                                 regions, location.Value.Position))
                        desiredRegions.Add(containing);
                }
                continue;
            }

            if (location.IsSuccess)
            {
                // A located entity outside every region is unrelated to the
                // streamed world and stays active. Inside a region it belongs
                // to that region's load unit.
                if (ContainingRegions(regions, location.Value.Position).Count == 0)
                    pinned.Add(id);
                continue;
            }

            if (region.IsSuccess)
                continue; // regions are roots selected by their bounds
            if (zone.IsSuccess && zoneOwners.Contains(id))
                continue; // a zone belongs to its region's load unit

            // Climate, standalone zones and other global entities remain in
            // the active projection. Their explicit references are closed below.
            pinned.Add(id);
        }

        var desired = new HashSet<EntityId>(pinned);
        if (desiredRegions.Count > 0)
        {
            // Use one detached staging store for every selected region. The
            // existing restore planner then validates overlaps and shared
            // dependencies between regions too, before the real store is touched.
            var staging = new EntityStore();
            var stagingSystem = new EntityStoreSystem(staging, codecs);
            foreach (var regionId in regionIds.Where(desiredRegions.Contains))
            {
                var restored = WorldRegionRestore.RestoreRegion(
                    stagingSystem, capture, regionId);
                if (restored.IsFailure)
                    return Result<DynamicRegionPlan>.Failure(restored.Error!);
            }
            foreach (var id in staging.All())
                desired.Add(id);
        }

        if (AddReferenceClosure(byId, desired) is { } referenceError)
            return Result<DynamicRegionPlan>.Failure(referenceError);

        return Result<DynamicRegionPlan>.Success(new DynamicRegionPlan(
            desired, desiredRegions));
    }

    private static Error? AddReferenceClosure(
        IReadOnlyDictionary<EntityId, CapturedEntityState> byId,
        HashSet<EntityId> desired)
    {
        var pending = new Queue<EntityId>(desired);
        while (pending.Count > 0)
        {
            var id = pending.Dequeue();
            if (!byId.TryGetValue(id, out var entity))
                return Error("world.restore_missing_reference",
                    $"Entity '{id}' required by the active projection is missing from the archive.");

            foreach (var reference in WorldRegionRestore.References(
                         entity.Components.Select(component => component.Value)))
            {
                if (reference.IsEmpty)
                    return Error("world.restore_invalid_reference",
                        $"Entity '{id}' contains an empty entity reference.");
                if (!byId.ContainsKey(reference))
                    return Error("world.restore_missing_reference",
                        $"Entity '{id}' references missing entity '{reference}'.");
                if (desired.Add(reference))
                    pending.Enqueue(reference);
            }
        }
        return null;
    }

    private static List<EntityId> ContainingRegions(
        IReadOnlyDictionary<EntityId, WorldRegion> regions,
        WorldPosition position)
    {
        var containing = new List<EntityId>();
        foreach (var (id, region) in regions)
        {
            if (region.Bounds.Contains(position))
                containing.Add(id);
        }
        return containing;
    }

    private static bool IsNear(
        ZoneBounds bounds, WorldPosition focus, long radiusCells)
    {
        // Distance to the rectangle, in the same Chebyshev metric as Interest.
        // Decimal arithmetic keeps extreme saved coordinates from overflowing.
        var deltaX = Math.Max(0m, Math.Max(
            (decimal)bounds.MinX - focus.X,
            (decimal)focus.X - bounds.MaxX));
        var deltaY = Math.Max(0m, Math.Max(
            (decimal)bounds.MinY - focus.Y,
            (decimal)focus.Y - bounds.MaxY));
        return Math.Max(deltaX, deltaY) <= Math.Max(0m, (decimal)radiusCells);
    }

    private static Error Error(string code, string message)
        => new(code, message, ErrorSeverity.Error);

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(Error(code, message));
}
