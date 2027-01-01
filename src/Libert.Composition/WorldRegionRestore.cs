using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Simulation.Activities;
using Libert.Simulation.Entities;
using Libert.World;

namespace Libert.Composition;

/// <summary>
/// Restores one region from an entity-store capture into an existing session.
/// The region is the unit of selection. Its parent regions, member zones,
/// parent zones, located entities and explicit entity references form the
/// dependency closure. Located entities are selected inside the requested
/// region's bounds, not inside its ancestors' bounds. Other entities in the
/// target store are left alone.
/// </summary>
public static class WorldRegionRestore
{
    /// <summary>
    /// Reads a capture and restores the requested region atomically. A lightweight
    /// first pass computes the region closure without decoding unrelated components;
    /// a second pass decodes all components of the source entities in that closure.
    /// </summary>
    public static Result RestoreRegion(
        EntityStoreSystem targetSystem,
        string capturedState,
        EntityId regionId)
    {
        ArgumentNullException.ThrowIfNull(targetSystem);
        if (string.IsNullOrWhiteSpace(capturedState))
            return Failure("entity.restore_invalid_state",
                "A region restore needs a captured entity state.");

        var planning = targetSystem.ReadCapturedStateForPlanning(
            capturedState, RegionPlanningComponentKeys);
        if (planning.IsFailure)
            return Result.Failure(planning.Error!);

        var sourceIds = planning.Value.Entities
            .Select(entity => entity.Info.Id)
            .ToHashSet();
        var decoded = new Dictionary<EntityId, CapturedEntityState>();

        while (true)
        {
            // Start with the lightweight planning view. As soon as an entity
            // enters the closure, decode all of its components and recompute
            // the closure so newly discovered references are followed too.
            var capture = MergePlanningCapture(planning.Value, decoded);
            var requiredResult = PlanRegion(targetSystem.Store, capture, regionId);
            if (requiredResult.IsFailure)
                return Result.Failure(requiredResult.Error!);

            var required = requiredResult.Value;
            var missing = required
                .Where(id => sourceIds.Contains(id) && !decoded.ContainsKey(id))
                .ToArray();
            if (missing.Length > 0)
            {
                var read = targetSystem.ReadCapturedState(capturedState, missing);
                if (read.IsFailure)
                    return Result.Failure(read.Error!);
                foreach (var entity in read.Value.Entities)
                    decoded[entity.Info.Id] = entity;
                continue;
            }

            // Every required source entity has now been fully decoded. Keep
            // capture order and exclude target-only dependencies from the
            // selective restore; they are already present in the target.
            var toRead = required.Where(sourceIds.Contains).ToArray();
            var toReadSet = toRead.ToHashSet();
            var entities = planning.Value.Entities
                .Where(entity => toReadSet.Contains(entity.Info.Id))
                .Select(entity => decoded[entity.Info.Id])
                .ToArray();
            return targetSystem.RestoreSelected(
                new CapturedEntityStoreState(entities), toRead);
        }
    }

    private static CapturedEntityStoreState MergePlanningCapture(
        CapturedEntityStoreState planning,
        IReadOnlyDictionary<EntityId, CapturedEntityState> decoded)
    {
        var entities = new List<CapturedEntityState>(planning.Entities.Count);
        foreach (var entity in planning.Entities)
            entities.Add(decoded.TryGetValue(entity.Info.Id, out var full) ? full : entity);
        return new CapturedEntityStoreState(entities);
    }

    /// <summary>
    /// Restores an already decoded capture. Entities already present in the
    /// target are reused only when identical; a conflicting id refuses the
    /// whole operation. No JSON or store is changed while the closure is built.
    /// </summary>
    public static Result RestoreRegion(
        EntityStoreSystem targetSystem,
        CapturedEntityStoreState capture,
        EntityId regionId)
    {
        ArgumentNullException.ThrowIfNull(targetSystem);
        ArgumentNullException.ThrowIfNull(capture);
        if (regionId.IsEmpty)
            return Failure("world.region_not_found", "A region needs a valid id.");

        var requiredResult = PlanRegion(targetSystem.Store, capture, regionId);
        if (requiredResult.IsFailure)
            return Result.Failure(requiredResult.Error!);
        var required = requiredResult.Value;

        // Target-only dependencies are already in the session and need no
        // insertion. RestoreSelected reuses identical existing entities and
        // refuses conflicts before applying any missing one.
        var sourceIds = capture.Entities
            .Select(entity => entity.Info.Id)
            .ToHashSet();
        var toImport = required.Where(sourceIds.Contains).ToArray();
        return targetSystem.RestoreSelected(capture, toImport);
    }

    private static Result<HashSet<EntityId>> PlanRegion(
        EntityStore target,
        CapturedEntityStoreState capture,
        EntityId regionId)
    {
        if (regionId.IsEmpty)
            return Failure<HashSet<EntityId>>("world.region_not_found",
                "A region needs a valid id.");

        var graphResult = CreateGraph(target, capture);
        if (graphResult.IsFailure)
            return Result<HashSet<EntityId>>.Failure(graphResult.Error!);
        var graph = graphResult.Value;
        var requiredResult = BuildRequired(graph, capture.Entities, [regionId]);
        if (requiredResult.IsFailure)
            return requiredResult;

        if (ValidateGeometry(graph, requiredResult.Value) is { } geometryError)
            return Result<HashSet<EntityId>>.Failure(geometryError);
        return Result<HashSet<EntityId>>.Success(requiredResult.Value);
    }

    /// <summary>
    /// Computes the union of several region closures without changing a store.
    /// The dynamic projection uses this path instead of restoring every region
    /// into a staging store, which would repeat the complete capture scan and
    /// insertion work for every region.
    /// </summary>
    internal static Result<HashSet<EntityId>> PlanRegions(
        CapturedEntityStoreState capture,
        IReadOnlyCollection<EntityId> regionIds,
        IReadOnlyDictionary<EntityId, WorldPosition>? locations = null,
        IReadOnlyDictionary<EntityId, CapturedEntityState>? byId = null,
        IReadOnlyDictionary<EntityId, List<EntityId>>? incomingFamilyReferences = null)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(regionIds);
        if (regionIds.Count == 0)
            return Result<HashSet<EntityId>>.Success([]);

        var graphResult = CreateGraph(new EntityStore(), capture, incomingFamilyReferences);
        if (graphResult.IsFailure)
            return Result<HashSet<EntityId>>.Failure(graphResult.Error!);
        var graph = graphResult.Value;
        var requiredResult = BuildRequired(
            graph, capture.Entities, regionIds, locations, byId);
        if (requiredResult.IsFailure)
            return Result<HashSet<EntityId>>.Failure(requiredResult.Error!);
        var required = requiredResult.Value;

        if (ValidateGeometry(graph, required) is { } geometryError)
            return Result<HashSet<EntityId>>.Failure(geometryError);
        return Result<HashSet<EntityId>>.Success(required);
    }

    private static Result<RestoreGraph> CreateGraph(
        EntityStore target,
        CapturedEntityStoreState capture,
        IReadOnlyDictionary<EntityId, List<EntityId>>? incomingFamilyReferences = null)
    {
        try
        {
            if (capture.Entities is null)
                return Result<RestoreGraph>.Failure(Error(
                    "entity.restore_invalid_state",
                    "The decoded capture has no entity list."));

            var sourceIds = new HashSet<EntityId>();
            foreach (var entity in capture.Entities)
            {
                if (entity is null || entity.Components is null)
                    return Result<RestoreGraph>.Failure(Error(
                        "entity.restore_invalid_state",
                        "The decoded capture contains an invalid entity."));
                if (entity.Info.Id.IsEmpty || !sourceIds.Add(entity.Info.Id))
                    return Result<RestoreGraph>.Failure(Error(
                        "entity.restore_duplicate_id",
                        $"Entity '{entity.Info.Id}' is empty or appears twice in the capture."));
                foreach (var component in entity.Components)
                {
                    if (component is null || component.Codec is null
                        || component.Codec.ComponentType is null)
                        return Result<RestoreGraph>.Failure(Error(
                            "entity.restore_invalid_state",
                            "The decoded capture contains an invalid component."));
                }
            }

            return Result<RestoreGraph>.Success(
                new RestoreGraph(target, capture, incomingFamilyReferences));
        }
        catch (Exception exception)
        {
            // A decoded capture can carry an untrusted codec entry. Keep its
            // metadata failures inside the restore Result boundary.
            return Result<RestoreGraph>.Failure(Libert.Core.Results.Error.FromException(
                "entity.restore_invalid_state",
                "The decoded capture could not be validated",
                ErrorSeverity.Error, exception));
        }
    }

    private static Result<HashSet<EntityId>> BuildRequired(
        RestoreGraph graph,
        IReadOnlyList<CapturedEntityState> sourceEntities,
        IReadOnlyCollection<EntityId> regionIds,
        IReadOnlyDictionary<EntityId, WorldPosition>? locations = null,
        IReadOnlyDictionary<EntityId, CapturedEntityState>? byId = null)
    {
        var required = new HashSet<EntityId>();
        var pending = new Queue<EntityId>();
        var locationBounds = new List<ZoneBounds>(regionIds.Count);
        foreach (var regionId in regionIds)
        {
            if (regionId.IsEmpty || !graph.HasSource(regionId)
                || !graph.TryComponent<WorldRegion>(regionId, out var region))
            {
                return Failure<HashSet<EntityId>>("world.region_not_found",
                    $"Region '{regionId}' is missing from the capture.");
            }

            locationBounds.Add(region.Bounds);
            if (required.Add(regionId))
                pending.Enqueue(regionId);
        }

        // References can reveal more entities, whose references must then be
        // followed. Spatial selection stays anchored to each requested region:
        // parent zones must not pull the whole parent territory into a child restore.
        while (true)
        {
            while (pending.Count > 0)
            {
                var id = pending.Dequeue();
                if (!graph.Exists(id))
                    return Failure<HashSet<EntityId>>("world.restore_missing_reference",
                        $"Entity '{id}' required by the region is missing.");
                var references = byId is not null && byId.TryGetValue(id, out var sourceEntity)
                    ? WorldRegionRestore.References(
                        sourceEntity.Components.Select(component => component.Value))
                    : graph.References(id);
                foreach (var reference in references)
                {
                    if (reference.IsEmpty)
                        return Failure<HashSet<EntityId>>("world.restore_invalid_reference",
                            $"Entity '{id}' contains an empty entity reference.");
                    if (!graph.Exists(reference))
                        return Failure<HashSet<EntityId>>("world.restore_missing_reference",
                            $"Entity '{id}' references missing entity '{reference}'.");
                    if (required.Add(reference))
                        pending.Enqueue(reference);
                }
                // A symmetric alliance/conflict can be stored on the other
                // family. Follow that incoming fact as well as outgoing ones.
                foreach (var reference in graph.IncomingFamilyReferences(id))
                {
                    if (!graph.Exists(reference))
                        return Failure<HashSet<EntityId>>("world.restore_missing_reference",
                            $"Entity '{id}' has an incoming family reference from missing entity '{reference}'.");
                    if (required.Add(reference))
                        pending.Enqueue(reference);
                }
            }

            var addedLocation = false;
            foreach (var bounds in locationBounds)
            {
                foreach (var entity in sourceEntities)
                {
                    var id = entity.Info.Id;
                    if (required.Contains(id)
                        || !TryGetLocation(graph, locations, id, out var position)
                        || !bounds.Contains(position))
                        continue;
                    required.Add(id);
                    pending.Enqueue(id);
                    addedLocation = true;
                }
            }

            if (!addedLocation)
                break;
        }

        return Result<HashSet<EntityId>>.Success(required);
    }

    private static bool TryGetLocation(
        RestoreGraph graph,
        IReadOnlyDictionary<EntityId, WorldPosition>? locations,
        EntityId id,
        out WorldPosition position)
    {
        if (locations is not null)
            return locations.TryGetValue(id, out position);
        if (graph.TryComponent<Location>(id, out var location))
        {
            position = location.Position;
            return true;
        }
        position = default;
        return false;
    }

    private static Error? ValidateGeometry(RestoreGraph graph, HashSet<EntityId> required)
    {
        var zones = new Dictionary<EntityId, Zone>();
        var regions = new Dictionary<EntityId, WorldRegion>();
        foreach (var id in required)
        {
            var isZone = graph.TryComponent<Zone>(id, out var zone);
            var isRegion = graph.TryComponent<WorldRegion>(id, out var region);
            if (isZone && isRegion)
                return Error("world.restore_invalid_entity",
                    $"Entity '{id}' cannot be both a zone and a region.");
            if (isZone)
                zones.Add(id, zone);
            if (isRegion)
                regions.Add(id, region);
        }

        // Validate every parent chain, including chains that pass through an
        // entity already present in the target session.
        foreach (var (id, zone) in zones)
        {
            if (string.IsNullOrWhiteSpace(zone.Name))
                return Error("world.invalid_name", $"Zone '{id}' has no name.");
            if (!zone.Bounds.IsValid || zone.Scale is null
                || zone.Scale.WorldUnitsPerCell <= 0)
                return Error("world.invalid_bounds", $"Zone '{id}' is invalid.");
            if (ValidateZoneChain(zones, id) is { } zoneError)
                return zoneError;
        }

        var zoneOwners = new Dictionary<EntityId, EntityId>();
        foreach (var (id, region) in regions)
        {
            if (string.IsNullOrWhiteSpace(region.Name) || !region.Bounds.IsValid
                || region.Zones.IsDefault || !region.Simulation.IsValid)
                return Error("world.region_invalid", $"Region '{id}' is invalid.");
            if (ValidateRegionChain(regions, id) is { } regionError)
                return regionError;

            var seen = new HashSet<EntityId>();
            foreach (var zoneId in region.Zones)
            {
                if (zoneId.IsEmpty || !seen.Add(zoneId)
                    || !zoneOwners.TryAdd(zoneId, id))
                    return Error("world.region_duplicate_zone",
                        $"Zone '{zoneId}' appears more than once in the region closure.");
                if (!zones.TryGetValue(zoneId, out var zone))
                    return Error("world.region_zone_not_found",
                        $"Region '{id}' references missing zone '{zoneId}'.");
                if (!Contains(region.Bounds, zone.Bounds))
                    return Error("world.region_zone_outside",
                        $"Zone '{zoneId}' must stay inside region '{id}'.");
            }
        }

        // A zone already owned by an unrelated region in the target cannot be
        // adopted silently by the restored region.
        foreach (var otherId in graph.Target.With<WorldRegion>())
        {
            if (regions.ContainsKey(otherId))
                continue;
            var other = graph.Target.Get<WorldRegion>(otherId);
            if (other.IsFailure)
                return other.Error!;
            if (other.Value.Zones.IsDefault)
                return Error("world.region_invalid",
                    $"Region '{otherId}' has no initialized zone list.");
            foreach (var zoneId in other.Value.Zones)
            {
                if (zones.ContainsKey(zoneId))
                    return Error("world.zone_already_in_region",
                        $"Zone '{zoneId}' already belongs to region '{otherId}'.");
            }
        }

        // Check overlaps only for pairs involving the closure. Existing
        // target/target pairs are unrelated to this operation.
        var allZones = new Dictionary<EntityId, Zone>();
        foreach (var id in graph.Target.With<Zone>())
        {
            var current = graph.Target.Get<Zone>(id);
            if (current.IsFailure)
                return current.Error!;
            allZones[id] = current.Value;
        }
        foreach (var (id, zone) in zones)
            allZones[id] = zone;

        var zonePairList = zones.ToArray();
        for (var leftIndex = 0; leftIndex < zonePairList.Length; leftIndex++)
        {
            var (leftId, left) = zonePairList[leftIndex];
            for (var rightIndex = leftIndex + 1; rightIndex < zonePairList.Length; rightIndex++)
            {
                var (rightId, right) = zonePairList[rightIndex];
                if (!AreRelated(allZones, leftId, rightId)
                    && left.Bounds.Overlaps(right.Bounds))
                    return Error("world.overlapping_zone",
                        $"Zones '{leftId}' and '{rightId}' overlap.");
            }
            foreach (var (rightId, right) in allZones)
            {
                if (zones.ContainsKey(rightId))
                    continue;
                if (!AreRelated(allZones, leftId, rightId)
                    && left.Bounds.Overlaps(right.Bounds))
                    return Error("world.overlapping_zone",
                        $"Zone '{leftId}' overlaps existing zone '{rightId}'.");
            }
        }

        return null;
    }

    private static Error? ValidateZoneChain(
        IReadOnlyDictionary<EntityId, Zone> zones,
        EntityId start)
    {
        var seen = new HashSet<EntityId>();
        var currentId = start;
        while (true)
        {
            if (!seen.Add(currentId))
                return Error("world.broken_hierarchy",
                    $"Zone '{start}' has a cyclic parent chain.");
            if (!zones.TryGetValue(currentId, out var current))
                return Error("world.broken_hierarchy",
                    $"Zone '{start}' has missing ancestor '{currentId}'.");
            if (current.Parent is not { } parentId)
                return null;
            if (!zones.TryGetValue(parentId, out var parent))
                return Error("world.broken_hierarchy",
                    $"Zone '{currentId}' has missing parent '{parentId}'.");
            if (!Contains(parent.Bounds, current.Bounds))
                return Error("world.child_outside_parent",
                    $"Zone '{currentId}' must stay inside its parent.");
            if (parent.Bounds == current.Bounds)
                return Error("world.child_equals_parent",
                    $"Zone '{currentId}' must be strictly smaller than its parent.");
            currentId = parentId;
        }
    }

    private static Error? ValidateRegionChain(
        IReadOnlyDictionary<EntityId, WorldRegion> regions,
        EntityId start)
    {
        var seen = new HashSet<EntityId>();
        var currentId = start;
        while (true)
        {
            if (!seen.Add(currentId))
                return Error("world.broken_hierarchy",
                    $"Region '{start}' has a cyclic parent chain.");
            if (!regions.TryGetValue(currentId, out var current))
                return Error("world.region_parent_not_found",
                    $"Region '{start}' has missing ancestor '{currentId}'.");
            if (current.Parent is not { } parentId)
                return null;
            if (!regions.TryGetValue(parentId, out var parent))
                return Error("world.region_parent_not_found",
                    $"Region '{currentId}' has missing parent '{parentId}'.");
            if (!Contains(parent.Bounds, current.Bounds))
                return Error("world.region_outside_parent",
                    $"Region '{currentId}' must stay inside its parent.");
            currentId = parentId;
        }
    }

    private static bool AreRelated(
        IReadOnlyDictionary<EntityId, Zone> zones,
        EntityId left,
        EntityId right)
        => IsAncestor(zones, left, right) || IsAncestor(zones, right, left);

    private static bool IsAncestor(
        IReadOnlyDictionary<EntityId, Zone> zones,
        EntityId ancestor,
        EntityId descendant)
    {
        if (!zones.TryGetValue(descendant, out var zone))
            return false;
        var seen = new HashSet<EntityId> { descendant };
        var cursor = zone.Parent;
        while (cursor is { } id)
        {
            if (id == ancestor)
                return true;
            if (!seen.Add(id) || !zones.TryGetValue(id, out var parent))
                return false;
            cursor = parent.Parent;
        }
        return false;
    }

    private static bool Contains(ZoneBounds outer, ZoneBounds inner)
        => inner.MinX >= outer.MinX && inner.MaxX <= outer.MaxX
            && inner.MinY >= outer.MinY && inner.MaxY <= outer.MaxY;

    private static Error Error(string code, string message)
        => new(code, message, ErrorSeverity.Error);

    private static Result Failure(string code, string message)
        => Result.Failure(Error(code, message));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(Error(code, message));

    // Spatial components and incoming symmetric family links are global inputs
    // to the planning pass. Other outgoing references are decoded only when
    // their entity enters the closure, so an invalid value outside the closure
    // cannot block a selective restore. Alliances and conflicts remain global
    // because their incoming links must be indexed across the whole capture.
    private static readonly HashSet<ContentId> RegionPlanningComponentKeys =
    [
        ContentId.Parse("world.location"),
        ContentId.Parse("world.zone"),
        ContentId.Parse("world.region"),
        ContentId.Parse("family.alliances"),
        ContentId.Parse("family.conflicts")
    ];

    /// <summary>
    /// Entity references carried by the world and character components. The
    /// dynamic region planner uses the same reference contract as selective
    /// restore, so a projection cannot leave an active component pointing at
    /// an entity that was unloaded with its region.
    /// </summary>
    public static IEnumerable<EntityId> References(IEnumerable<object> components)
    {
        ArgumentNullException.ThrowIfNull(components);
        foreach (var component in components)
        {
            switch (component)
            {
                case WorldRegion region:
                    if (region.Parent is { } regionParent)
                        yield return regionParent;
                    if (!region.Zones.IsDefault)
                    {
                        foreach (var zone in region.Zones)
                            yield return zone;
                    }
                    break;
                case Zone zone:
                    if (zone.Parent is { } zoneParent)
                        yield return zoneParent;
                    break;
                case CarriedBy carried:
                    yield return carried.Carrier;
                    break;
                case Parentage parentage:
                    if (!parentage.Links.IsDefault)
                    {
                        foreach (var link in parentage.Links)
                            yield return link.Parent;
                    }
                    break;
                case SocialRelations relations:
                    if (!relations.Links.IsDefault)
                    {
                        foreach (var link in relations.Links)
                            yield return link.Other;
                    }
                    break;
                case FamilyMembership membership:
                    yield return membership.Family;
                    break;
                case FamilySuccession succession:
                    yield return succession.Heir;
                    break;
                case InheritancePlan plan:
                    if (!plan.Beneficiaries.IsDefault)
                    {
                        foreach (var beneficiary in plan.Beneficiaries)
                            yield return beneficiary.Recipient;
                    }
                    break;
                case FamilyAlliances alliances:
                    if (!alliances.Links.IsDefault)
                    {
                        foreach (var link in alliances.Links)
                            yield return link.OtherFamily;
                    }
                    break;
                case FamilyConflicts conflicts:
                    if (!conflicts.Links.IsDefault)
                    {
                        foreach (var link in conflicts.Links)
                            yield return link.OtherFamily;
                    }
                    break;
                case DeferredActivityEffectQueue queue:
                    if (queue.Effects.IsDefaultOrEmpty)
                        break;
                    foreach (var effect in queue.Effects)
                    {
                        yield return effect.Context.Actor;
                        if (effect.Context.Target is { } target)
                            yield return target;
                    }
                    break;
            }
        }
    }

    /// <summary>
    /// Indexes the source entities that carry an incoming symmetric family
    /// link. Alliances and conflicts are read in both directions even though
    /// each fact is stored only once, so following outgoing references alone
    /// would lose the other family during a selective restore.
    /// </summary>
    internal static Dictionary<EntityId, List<EntityId>> BuildIncomingFamilyReferences(
        IEnumerable<CapturedEntityState> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var incoming = new Dictionary<EntityId, List<EntityId>>();
        foreach (var entity in entities)
        {
            foreach (var component in entity.Components)
            {
                switch (component.Value)
                {
                    case FamilyAlliances alliances when !alliances.Links.IsDefault:
                        foreach (var link in alliances.Links)
                            AddIncoming(incoming, link.OtherFamily, entity.Info.Id);
                        break;
                    case FamilyConflicts conflicts when !conflicts.Links.IsDefault:
                        foreach (var link in conflicts.Links)
                            AddIncoming(incoming, link.OtherFamily, entity.Info.Id);
                        break;
                }
            }
        }
        return incoming;
    }

    private static void AddIncoming(
        Dictionary<EntityId, List<EntityId>> incoming,
        EntityId otherFamily,
        EntityId source)
    {
        if (!incoming.TryGetValue(otherFamily, out var sources))
            incoming[otherFamily] = sources = [];
        sources.Add(source);
    }

    /// <summary>Read-only view of the capture plus the existing target store.</summary>
    private sealed class RestoreGraph
    {
        private readonly Dictionary<EntityId, CapturedEntityState> _source;
        private readonly Dictionary<EntityId, IReadOnlyList<object>> _components = [];
        private readonly IReadOnlyDictionary<EntityId, List<EntityId>> _incomingFamilyReferences;

        public RestoreGraph(
            EntityStore target,
            CapturedEntityStoreState capture,
            IReadOnlyDictionary<EntityId, List<EntityId>>? incomingFamilyReferences = null)
        {
            Target = target;
            _source = new Dictionary<EntityId, CapturedEntityState>();
            foreach (var entity in capture.Entities)
            {
                if (!_source.TryAdd(entity.Info.Id, entity))
                    throw new InvalidOperationException("Duplicate captured entity id.");
            }
            _incomingFamilyReferences = incomingFamilyReferences
                ?? BuildIncomingFamilyReferences(_source.Values);
        }

        public EntityStore Target { get; }

        public bool HasSource(EntityId id) => _source.ContainsKey(id);

        public IReadOnlyList<EntityId> IncomingFamilyReferences(EntityId id)
            => _incomingFamilyReferences.TryGetValue(id, out var sources)
                ? sources
                : Array.Empty<EntityId>();

        public bool Exists(EntityId id)
            => _source.ContainsKey(id) || Target.Contains(id);

        public bool TryComponent<T>(EntityId id, out T value)
            where T : IEntityComponent
        {
            // The spatial planner probes Location for every source entity. Do
            // not allocate and cache a component array just for that probe;
            // source components are already an immutable read-only list.
            if (_source.TryGetValue(id, out var entity))
            {
                foreach (var component in entity.Components)
                {
                    if (component.Value is T typed)
                    {
                        value = typed;
                        return true;
                    }
                }
                value = default!;
                return false;
            }

            foreach (var component in Components(id))
            {
                if (component is T typed)
                {
                    value = typed;
                    return true;
                }
            }
            value = default!;
            return false;
        }

        public IEnumerable<EntityId> References(EntityId id)
        {
            if (_source.TryGetValue(id, out var entity))
            {
                return WorldRegionRestore.References(
                    entity.Components.Select(component => component.Value));
            }
            return WorldRegionRestore.References(Components(id));
        }

        private IReadOnlyList<object> Components(EntityId id)
        {
            if (_components.TryGetValue(id, out var cached))
                return cached;

            IReadOnlyList<object> components;
            if (_source.TryGetValue(id, out var entity))
            {
                components = entity.Components
                    .Select(component => component.Value).ToArray();
            }
            else
            {
                var stored = Target.GetComponents(id);
                if (stored.IsFailure)
                    throw new InvalidOperationException(
                        $"Entity '{id}' disappeared while building the restore closure.");
                components = stored.Value.Select(entry => entry.Value).ToArray();
            }

            _components[id] = components;
            return components;
        }
    }
}
