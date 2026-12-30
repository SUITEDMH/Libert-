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
/// use the same validation rules as selective restore, without staging inserts;
/// global entities and explicit references are then closed as well.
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

        // The capture is already decoded. Index its spatial components once
        // instead of performing three store lookups for every entity.
        var locations = new Dictionary<EntityId, WorldPosition>(capture.Entities.Count);
        var zoneIds = new HashSet<EntityId>();
        var regionIds = new List<EntityId>(capture.Entities.Count);
        var regions = new Dictionary<EntityId, WorldRegion>();
        foreach (var entity in capture.Entities)
        {
            var id = entity.Info.Id;
            foreach (var component in entity.Components)
            {
                if (component.Codec.ComponentType == typeof(Location)
                    && component.Value is Location location)
                {
                    locations[id] = location.Position;
                }
                else if (component.Codec.ComponentType == typeof(Zone))
                {
                    zoneIds.Add(id);
                }
                else if (component.Codec.ComponentType == typeof(WorldRegion))
                {
                    regionIds.Add(id);
                    if (component.Value is WorldRegion region)
                        regions[id] = region;
                }
            }
        }
        var regionIdSet = regionIds.ToHashSet();

        // No readable focus means fail-open, exactly like Interest. A world
        // without regions is legacy content and is never filtered either.
        if (focusPoint is not { } focus || regionIds.Count == 0)
        {
            return Result<DynamicRegionPlan>.Success(new DynamicRegionPlan(
                byId.Keys.ToHashSet(), regionIdSet));
        }

        var zoneOwners = new HashSet<EntityId>();
        foreach (var regionId in regionIds)
        {
            if (!regions.TryGetValue(regionId, out var region)
                || !region.Bounds.IsValid || region.Zones.IsDefault)
            {
                return Failure<DynamicRegionPlan>("world.region_invalid",
                    $"Region '{regionId}' is invalid.");
            }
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

        foreach (var entity in capture.Entities)
        {
            var id = entity.Info.Id;
            var hasLocation = locations.TryGetValue(id, out var position);
            var isZone = zoneIds.Contains(id);
            var isRegion = regionIdSet.Contains(id);
            if (isZone && isRegion)
                return Failure<DynamicRegionPlan>("world.restore_invalid_entity",
                    $"Entity '{id}' cannot be both a zone and a region.");

            if (id == focusId)
            {
                pinned.Add(id);
                if (includeFocusLocation && hasLocation)
                    AddContainingRegions(regions, position, desiredRegions);
                continue;
            }

            if (hasLocation)
            {
                // A located entity outside every region is unrelated to the
                // streamed world and stays active. Inside a region it belongs
                // to that region's load unit.
                if (!IsContainedByAnyRegion(regions, position))
                    pinned.Add(id);
                continue;
            }

            if (isRegion)
                continue; // regions are roots selected by their bounds
            if (isZone && zoneOwners.Contains(id))
                continue; // a zone belongs to its region's load unit

            // Climate, standalone zones and other global entities remain in
            // the active projection. Their explicit references are closed below.
            pinned.Add(id);
        }

        var incomingFamilyReferences = WorldRegionRestore.BuildIncomingFamilyReferences(
            byId.Values);
        var desired = new HashSet<EntityId>(pinned);
        if (desiredRegions.Count > 0)
        {
            // Compute all region closures together. The restore path still
            // validates and applies one region atomically; the projection only
            // needs the validated union and must not pay for staging inserts.
            var regionClosure = WorldRegionRestore.PlanRegions(
                capture, regionIds.Where(desiredRegions.Contains).ToArray(),
                locations, byId, incomingFamilyReferences);
            if (regionClosure.IsFailure)
                return Result<DynamicRegionPlan>.Failure(regionClosure.Error!);
            foreach (var id in regionClosure.Value)
                desired.Add(id);
        }
        if (AddReferenceClosure(byId, desired, incomingFamilyReferences) is { } referenceError)
            return Result<DynamicRegionPlan>.Failure(referenceError);

        return Result<DynamicRegionPlan>.Success(new DynamicRegionPlan(
            desired, desiredRegions));
    }

    private static Error? AddReferenceClosure(
        IReadOnlyDictionary<EntityId, CapturedEntityState> byId,
        HashSet<EntityId> desired,
        IReadOnlyDictionary<EntityId, List<EntityId>> incomingFamilyReferences)
    {
        var pending = new Queue<EntityId>(desired);

        Error? AddReference(EntityId sourceId, EntityId reference)
        {
            if (reference.IsEmpty)
                return Error("world.restore_invalid_reference",
                    $"Entity '{sourceId}' contains an empty entity reference.");
            if (!byId.ContainsKey(reference))
                return Error("world.restore_missing_reference",
                    $"Entity '{sourceId}' references missing entity '{reference}'.");
            if (desired.Add(reference))
                pending.Enqueue(reference);
            return null;
        }

        while (pending.Count > 0)
        {
            var id = pending.Dequeue();
            if (!byId.TryGetValue(id, out var entity))
                return Error("world.restore_missing_reference",
                    $"Entity '{id}' required by the active projection is missing from the archive.");

            foreach (var reference in WorldRegionRestore.References(
                         entity.Components.Select(component => component.Value)))
            {
                if (AddReference(id, reference) is { } referenceError)
                    return referenceError;
            }
            if (incomingFamilyReferences.TryGetValue(id, out var sources))
            {
                foreach (var reference in sources)
                {
                    if (AddReference(id, reference) is { } referenceError)
                        return referenceError;
                }
            }
        }
        return null;
    }

    private static bool IsContainedByAnyRegion(
        IReadOnlyDictionary<EntityId, WorldRegion> regions,
        WorldPosition position)
    {
        foreach (var region in regions.Values)
        {
            if (region.Bounds.Contains(position))
                return true;
        }
        return false;
    }

    private static void AddContainingRegions(
        IReadOnlyDictionary<EntityId, WorldRegion> regions,
        WorldPosition position,
        HashSet<EntityId> desiredRegions)
    {
        foreach (var (id, region) in regions)
        {
            if (region.Bounds.Contains(position))
                desiredRegions.Add(id);
        }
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
