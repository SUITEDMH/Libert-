using System.Collections.Immutable;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Economy;
using Libert.World;

namespace Libert.Composition;

/// <summary>Entity ids created from the stable ids of a world content block.</summary>
public sealed record MaterializedWorld(
    ImmutableDictionary<ContentId, EntityId> Zones,
    ImmutableDictionary<ContentId, EntityId> Regions)
{
    public ImmutableDictionary<ContentId, EntityId> Resources { get; init; }
        = ImmutableDictionary<ContentId, EntityId>.Empty;
}

/// <summary>
/// Materializes validated world definitions into ordinary zone and region
/// entities. Definitions already present in the store are reused by their
/// stable content id and version. No zone is cloned: definitions become
/// references to the entities created here or reused here, and a failed
/// materialization rolls back every new entity without touching reused ones.
/// </summary>
public static class WorldContentFactory
{
    public static Result<MaterializedWorld> Materialize(
        EntityStore store, WorldContentDefinitions? world, int definitionVersion = 1)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (definitionVersion < 1)
            return Failure(Error("content.invalid_document",
                "World content definitions need a positive version."));
        if (world is null)
            return Result<MaterializedWorld>.Success(new MaterializedWorld(
                ImmutableDictionary<ContentId, EntityId>.Empty,
                ImmutableDictionary<ContentId, EntityId>.Empty));

        var zones = new Dictionary<ContentId, EntityId>();
        var regions = new Dictionary<ContentId, EntityId>();
        var resources = new Dictionary<ContentId, EntityId>();
        var zoneDefinitions = new Dictionary<ContentId, WorldZoneDefinition>();
        var regionDefinitions = new Dictionary<ContentId, WorldRegionDefinition>();
        var scales = new Dictionary<ContentId, ZoneScale>();
        var created = new List<EntityId>();
        var allIds = new HashSet<ContentId>();

        foreach (var scale in world.Scales)
        {
            if (scale.Scale is null)
                return Failure(Error("content.invalid_parameter",
                    $"Scale '{scale.Id}' has no value."));
            if (!allIds.Add(scale.Id) || !scales.TryAdd(scale.Id, scale.Scale))
                return Failure(Duplicate(scale.Id));
        }
        foreach (var zone in world.Zones)
        {
            if (!allIds.Add(zone.Id) || !zoneDefinitions.TryAdd(zone.Id, zone))
                return Failure(Duplicate(zone.Id));
        }
        foreach (var region in world.Regions)
        {
            if (!allIds.Add(region.Id) || !regionDefinitions.TryAdd(region.Id, region))
                return Failure(Duplicate(region.Id));
        }
        foreach (var resource in world.Resources)
        {
            if (!allIds.Add(resource.Id))
                return Failure(Duplicate(resource.Id));
            if (resource.Quantity <= 0 || resource.Quantity > ResourceNode.MaxQuantity
                || resource.Capacity <= 0 || resource.Capacity > ResourceNode.MaxQuantity
                || resource.Capacity < resource.Quantity
                || resource.Quantity > WorldResourceDefinition.MaxQuantity
                || resource.Capacity > WorldResourceDefinition.MaxQuantity)
                return Failure(Error("content.out_of_range",
                    $"Resource '{resource.Id}' has invalid quantity or capacity."));
            if (!regionDefinitions.TryGetValue(resource.Region, out var region))
                return Failure(Error("content.missing_reference",
                    $"Resource '{resource.Id}' references missing region '{resource.Region}'."));
            if (!region.Bounds.Contains(resource.Position))
                return Failure(Error("content.incompatible_content",
                    $"Resource '{resource.Id}' is outside region '{resource.Region}'."));
        }

        // A content id is a stable identity, not a name to match again. Only
        // entities explicitly stamped with one of these ids can be reused;
        // an unrelated entity with the same geometry is never adopted.
        var existingByDefinition = new Dictionary<ContentId, EntityId>();
        foreach (var entityId in store.All())
        {
            var info = store.GetEntity(entityId);
            if (info.IsFailure)
                return Failure(info.Error!);
            if (info.Value.DefinitionId is not { } definitionId
                || !allIds.Contains(definitionId))
                continue;
            if (!existingByDefinition.TryAdd(definitionId, entityId))
                return Failure(Duplicate(definitionId));
        }
        foreach (var scale in world.Scales)
        {
            if (existingByDefinition.ContainsKey(scale.Id))
                return Failure(Duplicate(scale.Id));
        }

        var zoneStates = new Dictionary<ContentId, byte>();
        var regionStates = new Dictionary<ContentId, byte>();

        Error? CreateZone(ContentId id)
        {
            if (zones.ContainsKey(id))
                return null;
            if (zoneStates.TryGetValue(id, out var state) && state == 1)
                return Error("content.cycle", $"Zone cycle at '{id}'.");
            if (!zoneDefinitions.TryGetValue(id, out var definition))
                return Error("content.missing_reference", $"Missing zone '{id}'.");
            zoneStates[id] = 1;

            EntityId? parent = null;
            if (definition.Parent is { } parentId)
            {
                if (CreateZone(parentId) is { } parentError)
                    return parentError;
                parent = zones[parentId];
            }

            ZoneScale? scale = null;
            if (definition.Scale is { } scaleId)
            {
                if (!scales.TryGetValue(scaleId, out var definedScale))
                    return Error("content.missing_reference",
                        $"Zone '{id}' references missing scale '{scaleId}'.");
                scale = definedScale;
            }

            if (existingByDefinition.TryGetValue(id, out var existingId))
            {
                if (CheckExistingZone(store, existingId, definition, scale,
                        parent, definitionVersion) is { } reuseError)
                    return reuseError;
                zones.Add(id, existingId);
                zoneStates[id] = 2;
                return null;
            }

            var added = Zones.Create(store, definition.Name, definition.Bounds,
                parent, definition.BlocksMovement, definition.Terrain, scale,
                id, definitionVersion);
            if (added.IsFailure)
                return added.Error;
            zones.Add(id, added.Value);
            created.Add(added.Value);
            zoneStates[id] = 2;
            return null;
        }

        Error? CreateRegion(ContentId id)
        {
            if (regions.ContainsKey(id))
                return null;
            if (regionStates.TryGetValue(id, out var state) && state == 1)
                return Error("content.cycle", $"Region cycle at '{id}'.");
            if (!regionDefinitions.TryGetValue(id, out var definition))
                return Error("content.missing_reference", $"Missing region '{id}'.");
            regionStates[id] = 1;

            EntityId? parent = null;
            if (definition.Parent is { } parentId)
            {
                if (CreateRegion(parentId) is { } parentError)
                    return parentError;
                parent = regions[parentId];
            }

            var zoneIds = new List<EntityId>(definition.Zones.Length);
            foreach (var zoneId in definition.Zones)
            {
                if (!zones.TryGetValue(zoneId, out var zone))
                    return Error("content.missing_reference",
                        $"Region '{id}' references missing zone '{zoneId}'.");
                zoneIds.Add(zone);
            }

            if (existingByDefinition.TryGetValue(id, out var existingId))
            {
                if (CheckExistingRegion(store, existingId, definition, parent,
                        zoneIds, definitionVersion) is { } reuseError)
                    return reuseError;
                regions.Add(id, existingId);
                regionStates[id] = 2;
                return null;
            }

            var added = Regions.Create(store, definition.Name, definition.Bounds,
                parent, zoneIds, definition.InitialSimulation, id, definitionVersion);
            if (added.IsFailure)
                return added.Error;
            regions.Add(id, added.Value);
            created.Add(added.Value);
            regionStates[id] = 2;
            return null;
        }

        Error? CreateResource(WorldResourceDefinition definition)
        {
            if (resources.ContainsKey(definition.Id))
                return null;
            if (!regions.TryGetValue(definition.Region, out _))
                return Error("content.missing_reference",
                    $"Resource '{definition.Id}' references missing region '{definition.Region}'.");

            if (existingByDefinition.TryGetValue(definition.Id, out var existingId))
            {
                if (CheckExistingResource(store, existingId, definition, definitionVersion)
                    is { } reuseError)
                    return reuseError;
                resources.Add(definition.Id, existingId);
                return null;
            }

            var added = store.Create(definition.Id, definitionVersion);
            if (added.IsFailure)
                return added.Error;
            created.Add(added.Value);
            if (store.Set(added.Value, new Location(definition.Position)) is { IsSuccess: false } located)
                return located.Error;
            if (store.Set(added.Value,
                    new ResourceNode(definition.Item, definition.Quantity, definition.Capacity))
                is { IsSuccess: false } stocked)
                return stocked.Error;
            resources.Add(definition.Id, added.Value);
            return null;
        }

        foreach (var id in zoneDefinitions.Keys)
        {
            if (CreateZone(id) is { } error)
            {
                Rollback(store, created);
                return Result<MaterializedWorld>.Failure(error);
            }
        }
        foreach (var id in regionDefinitions.Keys)
        {
            if (CreateRegion(id) is { } error)
            {
                Rollback(store, created);
                return Result<MaterializedWorld>.Failure(error);
            }
        }
        foreach (var definition in world.Resources)
        {
            if (CreateResource(definition) is { } error)
            {
                Rollback(store, created);
                return Result<MaterializedWorld>.Failure(error);
            }
        }

        return Result<MaterializedWorld>.Success(new MaterializedWorld(
            zones.ToImmutableDictionary(), regions.ToImmutableDictionary())
        {
            Resources = resources.ToImmutableDictionary()
        });
    }

    private static Error? CheckExistingResource(
        EntityStore store,
        EntityId entityId,
        WorldResourceDefinition definition,
        int definitionVersion)
    {
        if (CheckDefinitionVersion(store, entityId, definitionVersion) is { } versionError)
            return versionError;
        if (store.Get<Zone>(entityId).IsSuccess || store.Get<WorldRegion>(entityId).IsSuccess)
            return Incompatible($"Entity '{entityId}' cannot be both a resource and world geometry.");
        var location = store.Get<Location>(entityId);
        var node = store.Get<ResourceNode>(entityId);
        if (location.IsFailure || node.IsFailure
            || !ResourceNode.Validate(node.Value).IsSuccess
            || location.Value.Position != definition.Position
            || node.Value.Item != definition.Item
            || node.Value.FullCapacity != definition.Capacity
            || node.Value.Quantity <= 0
            || node.Value.Quantity > node.Value.FullCapacity)
            return Incompatible(
                $"Entity '{entityId}' does not match resource definition '{definition.Id}'.");
        // Quantity is live state: harvesting may legitimately make it lower than
        // the document's initial value. Reuse must never refill or overwrite it.
        return null;
    }

    private static Error? CheckExistingZone(
        EntityStore store,
        EntityId entityId,
        WorldZoneDefinition definition,
        ZoneScale? scale,
        EntityId? parent,
        int definitionVersion)
    {
        if (CheckDefinitionVersion(store, entityId, definitionVersion) is { } versionError)
            return versionError;
        var current = store.Get<Zone>(entityId);
        if (current.IsFailure)
            return Incompatible($"Entity '{entityId}' is not a reusable zone.");
        var zone = current.Value;
        var expectedScale = scale ?? ZoneScale.Identity;
        if (string.IsNullOrWhiteSpace(definition.Name)
            || zone.Name != definition.Name.Trim()
            || zone.Bounds != definition.Bounds
            || zone.Parent != parent
            || zone.BlocksMovement != definition.BlocksMovement
            || zone.Terrain != definition.Terrain
            || zone.Scale is null
            || zone.Scale != expectedScale)
            return Incompatible(
                $"Entity '{entityId}' does not match zone definition '{definition.Id}'.");
        return ValidateReusedZoneGeometry(store, entityId, zone, parent);
    }

    private static Error? CheckExistingRegion(
        EntityStore store,
        EntityId entityId,
        WorldRegionDefinition definition,
        EntityId? parent,
        IReadOnlyList<EntityId> expectedZones,
        int definitionVersion)
    {
        if (CheckDefinitionVersion(store, entityId, definitionVersion) is { } versionError)
            return versionError;
        var current = store.Get<WorldRegion>(entityId);
        if (current.IsFailure)
            return Incompatible($"Entity '{entityId}' is not a reusable region.");
        var region = current.Value;
        if (string.IsNullOrWhiteSpace(definition.Name)
            || !definition.Bounds.IsValid
            || !definition.InitialSimulation.IsValid
            || region.Name != definition.Name.Trim()
            || !region.Bounds.IsValid
            || region.Bounds != definition.Bounds
            || region.Parent != parent
            || region.Zones.IsDefault
            || !region.Zones.SequenceEqual(expectedZones)
            || !region.Simulation.IsValid)
            return Incompatible(
                $"Entity '{entityId}' does not match region definition '{definition.Id}'.");

        if (parent is { } parentId)
        {
            var parentRegion = store.Get<WorldRegion>(parentId);
            if (parentRegion.IsFailure)
                return Incompatible($"Region parent '{parentId}' is missing.");
            if (!Contains(parentRegion.Value.Bounds, region.Bounds))
                return new Error("world.region_outside_parent",
                    $"Region '{entityId}' must stay inside its parent.",
                    ErrorSeverity.Error);
        }

        var seen = new HashSet<EntityId>();
        foreach (var zoneId in region.Zones)
        {
            if (!seen.Add(zoneId))
                return new Error("world.region_duplicate_zone",
                    "Region zones must be valid, unique entity ids.",
                    ErrorSeverity.Error);
            var zone = store.Get<Zone>(zoneId);
            if (zone.IsFailure)
                return Incompatible($"Region zone '{zoneId}' is missing.");
            if (!Contains(region.Bounds, zone.Value.Bounds))
                return new Error("world.region_zone_outside",
                    $"Zone '{zoneId}' must stay inside region '{entityId}'.",
                    ErrorSeverity.Error);
            foreach (var otherRegionId in store.With<WorldRegion>())
            {
                if (otherRegionId == entityId)
                    continue;
                var other = store.Get<WorldRegion>(otherRegionId);
                if (other.IsFailure || other.Value.Zones.IsDefault)
                    return Incompatible($"Region '{otherRegionId}' is invalid.");
                if (other.Value.Zones.Contains(zoneId))
                    return new Error("world.zone_already_in_region",
                        $"Zone '{zoneId}' already belongs to region '{otherRegionId}'.",
                        ErrorSeverity.Error);
            }
        }
        return null;
    }

    private static Error? CheckDefinitionVersion(
        EntityStore store, EntityId entityId, int expectedVersion)
    {
        var info = store.GetEntity(entityId);
        if (info.IsFailure)
            return info.Error;
        return info.Value.DefinitionVersion == expectedVersion
            ? null
            : Incompatible($"Entity '{entityId}' has definition version "
                + $"{info.Value.DefinitionVersion}, expected {expectedVersion}.");
    }

    private static Error? ValidateReusedZoneGeometry(
        EntityStore store, EntityId entityId, Zone zone, EntityId? parent)
    {
        if (!zone.Bounds.IsValid)
            return new Error("world.invalid_bounds", "Zone bounds are invalid.",
                ErrorSeverity.Error);
        if (parent is { } parentId)
        {
            var parentZone = store.Get<Zone>(parentId);
            if (parentZone.IsFailure)
                return Incompatible($"Zone parent '{parentId}' is missing.");
            if (!Contains(parentZone.Value.Bounds, zone.Bounds))
                return new Error("world.child_outside_parent",
                    $"Zone '{entityId}' must stay inside its parent.",
                    ErrorSeverity.Error);
            if (parentZone.Value.Bounds == zone.Bounds)
                return new Error("world.child_equals_parent",
                    $"Zone '{entityId}' must be strictly smaller than its parent.",
                    ErrorSeverity.Error);
        }

        var ancestorsResult = Zones.Ancestors(store, entityId);
        if (ancestorsResult.IsFailure)
            return ancestorsResult.Error;
        var ancestors = ancestorsResult.Value.ToHashSet();
        foreach (var otherId in store.With<Zone>())
        {
            if (otherId == entityId || ancestors.Contains(otherId))
                continue;
            var otherResult = store.Get<Zone>(otherId);
            if (otherResult.IsFailure)
                return otherResult.Error!;
            var other = otherResult.Value;
            var otherAncestorsResult = Zones.Ancestors(store, otherId);
            if (otherAncestorsResult.IsFailure)
                return otherAncestorsResult.Error;

            // Ancestors and descendants may overlap by design. Every other
            // overlapping zone is a geometry error, just as at zone creation.
            if (otherAncestorsResult.Value.Contains(entityId))
            {
                if (!Contains(zone.Bounds, other.Bounds) || other.Bounds == zone.Bounds)
                    return new Error("world.child_outside_parent",
                        $"Zone '{otherId}' is not strictly inside '{entityId}'.",
                        ErrorSeverity.Error);
                continue;
            }
            if (other.Bounds.Overlaps(zone.Bounds))
                return new Error("world.overlapping_zone",
                    $"Zone '{entityId}' overlaps zone '{otherId}'.",
                    ErrorSeverity.Error);
        }
        return null;
    }

    private static bool Contains(ZoneBounds outer, ZoneBounds inner)
        => inner.MinX >= outer.MinX && inner.MaxX <= outer.MaxX
            && inner.MinY >= outer.MinY && inner.MaxY <= outer.MaxY;

    private static void Rollback(EntityStore store, List<EntityId> created)
    {
        for (var index = created.Count - 1; index >= 0; index--)
            _ = store.Remove(created[index]);
    }

    private static Error Duplicate(ContentId id)
        => Error("content.duplicate_id", $"Duplicate world definition '{id}'.");

    private static Error Incompatible(string message)
        => Error("content.incompatible_content", message);

    private static Error Error(string code, string message)
        => new(code, message, ErrorSeverity.Error);

    private static Result<MaterializedWorld> Failure(Error error)
        => Result<MaterializedWorld>.Failure(error);
}
