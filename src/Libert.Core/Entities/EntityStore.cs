using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Core.Entities;

/// <summary>
/// Holds the runtime entities of a session: stable ids, definition references
/// and module-owned typed components. The store never interprets component
/// data. Identifiers come from an injectable factory so a simulation can draw
/// them from its session randomness and keep them reproducible across a
/// restore. Not thread-safe: it is used from the simulation thread only.
/// </summary>
public sealed class EntityStore
{
    private readonly Dictionary<EntityId, EntityInfo> _entities = [];
    private readonly Dictionary<EntityId, Dictionary<Type, object>> _components = [];
    private readonly List<EntityId> _creationOrder = [];
    private readonly Func<EntityId> _newId;
    private readonly Dictionary<Type, long> _componentVersions = [];
    private readonly Dictionary<Type, (long MembershipVersion, ImmutableArray<EntityId> Ids)> _componentMembershipCache = [];
    private Dictionary<ContentId, EntityId?> _definitionLookup = [];
    private long? _definitionLookupVersion;
    private Type? _singleComponentVersionType;
    private long _componentMembershipVersion;
    private long _orderVersion;
    private long _stateVersion;
    internal const int ChangeHistoryLimit = 8192;
    private readonly List<Change> _changes = [];
    private long? _historySafeCursor;

    internal enum ChangeKind
    {
        EntityAdded,
        EntityRemoved,
        EntityUpdated,
        OrderChanged
    }

    internal readonly record struct Change(
        EntityId? Id, long Version, ChangeKind Kind);

    private interface IComponentBox
    {
        object UntypedValue { get; }
    }

    private sealed class ComponentBox<TComponent> : IComponentBox
        where TComponent : IEntityComponent
    {
        public ComponentBox(TComponent value) => Value = value;
        public TComponent Value { get; set; }
        public object UntypedValue => Value!;
    }

    public EntityStore(Func<EntityId>? idFactory = null)
        => _newId = idFactory ?? EntityId.New;

    /// <summary>Number of live entities.</summary>
    public int Count => _entities.Count;

    /// <summary>
    /// Monotonic token for explicit creation-order changes. It changes when
    /// ReorderCreation succeeds. Adding or removing a component is tracked by
    /// GetComponentVersion instead, so loading an unrelated entity does not
    /// invalidate an ordered component snapshot.
    /// </summary>
    public long OrderVersion => _orderVersion;

    /// <summary>
    /// Monotonic token for every entity, component or creation-order mutation.
    /// Composition services use it to reuse a synchronized copy only while the
    /// store is unchanged; failed mutations do not advance it.
    /// </summary>
    public long StateVersion => _stateVersion;

    /// <summary>
    /// Returns changes after a consumer's cursor. If the bounded history no
    /// longer contains the complete interval, complete is false and the caller
    /// must use a full synchronization instead of trusting a partial delta.
    /// </summary>
    internal IReadOnlyCollection<Change> ChangesSince(long version, out bool complete)
    {
        if (version > _stateVersion)
        {
            complete = false;
            return [];
        }
        // Once a trim has discarded the prefix, only cursors at or after the
        // last discarded version can exclude every possibly missing change.
        // Earlier cursors conservatively request a full synchronization.
        complete = _historySafeCursor is not { } safeCursor || version >= safeCursor;
        if (_changes.Count == 0)
            return [];
        var low = 0;
        var high = _changes.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (_changes[middle].Version <= version)
                low = middle + 1;
            else
                high = middle;
        }
        return low == _changes.Count
            ? []
            : _changes.GetRange(low, _changes.Count - low);
    }

    /// <summary>
    /// Monotonic token for one component type. Once observed by an indexed
    /// reader, a successful add, replace, or remove of that component changes
    /// it. This lets indexed views invalidate only when their component data
    /// can actually have changed.
    /// </summary>
    public long GetComponentVersion(Type componentType)
    {
        ArgumentNullException.ThrowIfNull(componentType);
        if (!_componentVersions.TryGetValue(componentType, out var version))
        {
            version = 0;
            _componentVersions[componentType] = version;
            _singleComponentVersionType = _componentVersions.Count == 1
                ? componentType
                : null;
        }
        return version;
    }

    /// <summary>
    /// Creates an entity, optionally referencing a content definition. A version
    /// requires a definition; ids that are empty or already used are refused.
    /// </summary>
    public Result<EntityId> Create(
        ContentId? definitionId = null, int definitionVersion = 0)
    {
        var definitionError = ValidateDefinition(definitionId, definitionVersion);
        if (definitionError is not null)
            return Failure<EntityId>(definitionError.Code, definitionError.Message);

        var id = _newId();
        if (id.IsEmpty)
            return Failure<EntityId>("entity.invalid_state",
                "The id factory returned an empty entity id.");

        return AddEntity(id, definitionId, definitionVersion);
    }

    /// <summary>
    /// Re-creates an entity under a known id: the restore path, where ids
    /// come from the capture instead of the factory. The same definition and
    /// duplicate rules as <see cref="Create"/> apply.
    /// </summary>
    public Result<EntityId> AddEntity(
        EntityId id, ContentId? definitionId = null, int definitionVersion = 0)
    {
        var definitionError = ValidateDefinition(definitionId, definitionVersion);
        if (definitionError is not null)
            return Failure<EntityId>(definitionError.Code, definitionError.Message);
        if (id.IsEmpty)
            return Failure<EntityId>("entity.invalid_state",
                "An empty entity id is refused.");
        if (_entities.ContainsKey(id))
            return Failure<EntityId>("entity.duplicate_id",
                "The entity id already exists.");

        _entities[id] = new EntityInfo(id, definitionId, definitionVersion);
        _components[id] = [];
        _creationOrder.Add(id);
        BumpComponentMembershipVersion();
        RecordChange(id, ChangeKind.EntityAdded);
        return Result<EntityId>.Success(id);
    }

    private static Error? ValidateDefinition(
        ContentId? definitionId, int definitionVersion)
        => definitionVersion < 0 || (definitionId is null && definitionVersion != 0)
            ? new Error("entity.invalid_state",
                "A definition version requires a definition and cannot be negative.",
                ErrorSeverity.Error)
            : null;

    /// <summary>
    /// Removes an entity and all of its components. Refuses an unknown id.
    /// </summary>
    public Result Remove(EntityId id)
    {
        if (!_entities.Remove(id))
            return Failure("entity.unknown",
                $"Entity '{id}' does not exist.");

        if (_components.Remove(id, out var components))
        {
            foreach (var componentType in components.Keys)
                BumpComponentVersion(componentType);
        }
        _creationOrder.Remove(id); // O(n): fine while populations stay modest.
        BumpComponentMembershipVersion();
        RecordChange(id, ChangeKind.EntityRemoved);
        return Result.Success();
    }

    /// <summary>
    /// Removes a set of entities with one creation-order compaction. All ids
    /// are validated before mutation, so a refusal leaves the store unchanged.
    /// </summary>
    internal Result RemoveEntities(IReadOnlyCollection<EntityId> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        if (ids.Count == 0)
            return Result.Success();

        var removalSet = new HashSet<EntityId>();
        foreach (var id in ids)
        {
            if (!removalSet.Add(id))
                return Failure("entity.invalid_state",
                    $"Entity '{id}' is removed more than once.");
            if (!_entities.ContainsKey(id))
                return Failure("entity.unknown",
                    $"Entity '{id}' does not exist.");
        }

        foreach (var id in ids)
        {
            _entities.Remove(id);
            if (_components.Remove(id, out var components))
            {
                foreach (var componentType in components.Keys)
                    BumpComponentVersion(componentType);
            }
        }
        _creationOrder.RemoveAll(id => removalSet.Contains(id));
        BumpComponentMembershipVersion();
        BumpStateVersion();
        foreach (var id in ids)
            AddChange(new Change(id, _stateVersion, ChangeKind.EntityRemoved));
        return Result.Success();
    }

    public bool Contains(EntityId id) => _entities.ContainsKey(id);

    /// <summary>
    /// Resolves a definition to exactly one live entity. Missing and ambiguous
    /// definitions both return null, which is the relation-bonus contract.
    /// The index is rebuilt after any store mutation and reused while the
    /// state is unchanged, avoiding a full entity scan for every NPC habit.
    /// </summary>
    public EntityId? FindUniqueByDefinition(ContentId definition)
    {
        if (string.IsNullOrEmpty(definition.Value))
            return null;

        EnsureDefinitionLookup();
        return _definitionLookup.TryGetValue(definition, out var resolved)
            ? resolved
            : null;
    }

    /// <summary>Metadata of an entity: id and referenced definition.</summary>
    public Result<EntityInfo> GetEntity(EntityId id)
        => _entities.TryGetValue(id, out var info)
            ? Result<EntityInfo>.Success(info)
            : Failure<EntityInfo>("entity.unknown",
                $"Entity '{id}' does not exist.");

    /// <summary>
    /// Attaches a component to an entity. Refuses an unknown entity, a null
    /// component or a component type that is already attached.
    /// </summary>
    public Result Add<TComponent>(EntityId id, TComponent component)
        where TComponent : IEntityComponent
        => AddComponent(id, typeof(TComponent), component!);

    /// <summary>
    /// Attaches a component whose type is only known at run time — the path
    /// used when a capture is restored from decoded JSON. The stored key is
    /// <paramref name="componentType"/>, not the runtime type of the value.
    /// </summary>
    public Result AddComponent(EntityId id, Type componentType, object component)
    {
        ArgumentNullException.ThrowIfNull(componentType);
        if (!_components.TryGetValue(id, out var components))
            return Failure("entity.unknown",
                $"Entity '{id}' does not exist.");
        if (!typeof(IEntityComponent).IsAssignableFrom(componentType))
            return Failure("entity.invalid_state",
                $"{componentType.Name} is not a component type.");
        if (component is null)
            return Failure("entity.invalid_state",
                $"A null {componentType.Name} component is refused.");
        if (!componentType.IsInstanceOfType(component))
            return Failure("entity.invalid_state",
                $"The value is not a {componentType.Name} component.");
        if (components.ContainsKey(componentType))
            return Failure("entity.component_exists",
                $"Entity '{id}' already has a {componentType.Name} component.");

        components[componentType] = component;
        BumpComponentMembershipVersion();
        BumpComponentVersion(componentType);
        RecordChange(id, ChangeKind.EntityUpdated);
        return Result.Success();
    }

    /// <summary>
    /// Attaches or replaces the component of one type on an entity. Refuses an
    /// unknown entity or a null component.
    /// </summary>
    public Result Set<TComponent>(EntityId id, TComponent component)
        where TComponent : IEntityComponent
    {
        if (!_components.TryGetValue(id, out var components))
            return Failure("entity.unknown",
                $"Entity '{id}' does not exist.");
        if (component is null)
            return Failure("entity.invalid_state",
                $"A null {typeof(TComponent).Name} component is refused.");

        var componentType = typeof(TComponent);
        var hasExisting = components.TryGetValue(componentType, out var existing);
        if (componentType.IsValueType)
        {
            if (hasExisting && existing is ComponentBox<TComponent> box)
                box.Value = component;
            else
                components[componentType] = new ComponentBox<TComponent>(component);
        }
        else
        {
            components[componentType] = component;
        }
        if (!hasExisting)
            BumpComponentMembershipVersion();
        BumpComponentVersion(componentType);
        RecordChange(id, ChangeKind.EntityUpdated);
        return Result.Success();
    }

    /// <summary>
    /// Reads the component of one type. A missing component is an explicit
    /// failure, never a default value: a value component can legitimately be
    /// zero.
    /// </summary>
    public Result<TComponent> Get<TComponent>(EntityId id)
        where TComponent : IEntityComponent
    {
        if (!_components.TryGetValue(id, out var components))
            return Failure<TComponent>("entity.unknown",
                $"Entity '{id}' does not exist.");
        if (!components.TryGetValue(typeof(TComponent), out var component))
            return Failure<TComponent>("entity.component_missing",
                $"Entity '{id}' has no {typeof(TComponent).Name} component.");

        return Result<TComponent>.Success(
            component is ComponentBox<TComponent> box
                ? box.Value
                : (TComponent)component);
    }

    /// <summary>
    /// Detaches the component of one type from an entity.
    /// </summary>
    public Result RemoveComponent<TComponent>(EntityId id)
        where TComponent : IEntityComponent
    {
        if (!_components.TryGetValue(id, out var components))
            return Failure("entity.unknown",
                $"Entity '{id}' does not exist.");
        if (!components.Remove(typeof(TComponent)))
            return Failure("entity.component_missing",
                $"Entity '{id}' has no {typeof(TComponent).Name} component.");

        BumpComponentMembershipVersion();
        BumpComponentVersion(typeof(TComponent));
        RecordChange(id, ChangeKind.EntityUpdated);
        return Result.Success();
    }

    /// <summary>
    /// Ids of all live entities, in creation order — a stable order across
    /// runs of the same session.
    /// </summary>
    public ImmutableArray<EntityId> All() => [.. _creationOrder];

    // Composition consumes this read-only view on its hot projection path. The
    // public All() API keeps returning a detached immutable snapshot.
    internal IReadOnlyList<EntityId> OrderedEntities => _creationOrder;

    /// <summary>
    /// Applies a validated synchronization delta as one store transition. All
    /// inputs and the canonical order are checked before any dictionary is
    /// changed, so a refusal leaves the original store untouched.
    /// </summary>
    internal Result ApplyEntityChanges(
        IReadOnlyCollection<EntityId> removeIds,
        IReadOnlyList<(EntityInfo Info, IReadOnlyList<ComponentEntry> Components)> updates,
        IReadOnlyCollection<EntityId> canonicalOrder)
    {
        ArgumentNullException.ThrowIfNull(removeIds);
        ArgumentNullException.ThrowIfNull(updates);
        ArgumentNullException.ThrowIfNull(canonicalOrder);

        var removals = new HashSet<EntityId>();
        foreach (var id in removeIds)
        {
            if (!removals.Add(id))
                return Failure("entity.invalid_state",
                    $"Entity '{id}' is removed more than once.");
            if (!_entities.ContainsKey(id))
                return Failure("entity.unknown",
                    $"Entity '{id}' does not exist.");
        }

        var validatedUpdates = new Dictionary<EntityId, Dictionary<Type, object>>();
        var addedUpdates = new HashSet<EntityId>();
        var expectedLive = _entities.Keys.ToHashSet();
        expectedLive.ExceptWith(removals);
        foreach (var update in updates)
        {
            var info = update.Info;
            var definitionError = ValidateDefinition(
                info.DefinitionId, info.DefinitionVersion);
            if (definitionError is not null)
                return Result.Failure(definitionError);
            if (info.Id.IsEmpty)
                return Failure("entity.invalid_state", "An empty entity id is refused.");
            if (validatedUpdates.ContainsKey(info.Id))
                return Failure("entity.duplicate_id",
                    $"Entity '{info.Id}' is updated more than once.");

            var components = ValidateComponents(info.Id, update.Components);
            if (components.IsFailure)
                return Result.Failure(components.Error!);
            validatedUpdates.Add(info.Id, components.Value);
            if (removals.Contains(info.Id) || !_entities.ContainsKey(info.Id))
                addedUpdates.Add(info.Id);
            expectedLive.Add(info.Id);
        }

        var seen = new HashSet<EntityId>();
        foreach (var id in canonicalOrder)
        {
            if (!seen.Add(id) || !expectedLive.Contains(id))
                return Failure("entity.invalid_state",
                    $"Entity '{id}' is invalid in the canonical creation order.");
        }
        if (seen.Count != expectedLive.Count)
            return Failure("entity.invalid_state",
                "The canonical creation order must contain every live entity exactly once.");

        var orderChanged = !_creationOrder.SequenceEqual(canonicalOrder);
        if (removals.Count == 0 && updates.Count == 0 && !orderChanged)
            return Result.Success();

        foreach (var id in removeIds)
        {
            if (_components.Remove(id, out var oldComponents))
            {
                foreach (var type in oldComponents.Keys)
                    BumpComponentVersion(type);
            }
            _entities.Remove(id);
        }

        foreach (var update in updates)
        {
            var id = update.Info.Id;
            var previous = _components.TryGetValue(id, out var oldComponents)
                ? oldComponents
                : null;
            _entities[id] = update.Info;
            _components[id] = validatedUpdates[id];
            if (previous is not null)
            {
                foreach (var type in previous.Keys)
                    BumpComponentVersion(type);
            }
            foreach (var type in validatedUpdates[id].Keys)
                BumpComponentVersion(type);
        }

        _creationOrder.Clear();
        _creationOrder.AddRange(canonicalOrder);
        if (orderChanged)
            _orderVersion = unchecked(_orderVersion + 1);
        BumpComponentMembershipVersion();
        BumpStateVersion();
        foreach (var id in removeIds)
            AddChange(new Change(id, _stateVersion, ChangeKind.EntityRemoved));
        foreach (var update in updates)
            AddChange(new Change(update.Info.Id, _stateVersion,
                addedUpdates.Contains(update.Info.Id)
                    ? ChangeKind.EntityAdded
                    : ChangeKind.EntityUpdated));
        if (orderChanged)
            AddChange(new Change(null, _stateVersion, ChangeKind.OrderChanged));
        return Result.Success();
    }

    private static Result<Dictionary<Type, object>> ValidateComponents(
        EntityId id,
        IReadOnlyList<ComponentEntry> components)
    {
        ArgumentNullException.ThrowIfNull(components);
        var validated = new Dictionary<Type, object>(components.Count);
        foreach (var entry in components)
        {
            if (entry.Type is null
                || !typeof(IEntityComponent).IsAssignableFrom(entry.Type))
                return Failure<Dictionary<Type, object>>("entity.invalid_state",
                    $"{entry.Type?.Name} is not a component type.");
            if (entry.Value is null)
                return Failure<Dictionary<Type, object>>("entity.invalid_state",
                    $"A null {entry.Type.Name} component is refused.");
            if (!entry.Type.IsInstanceOfType(entry.Value))
                return Failure<Dictionary<Type, object>>("entity.invalid_state",
                    $"The value is not a {entry.Type.Name} component.");
            if (!validated.TryAdd(entry.Type, entry.Value))
                return Failure<Dictionary<Type, object>>("entity.component_exists",
                    $"Entity '{id}' already has a {entry.Type.Name} component.");
        }
        return Result<Dictionary<Type, object>>.Success(validated);
    }

    /// <summary>
    /// Restores the canonical creation order of the live entities without
    /// changing any entity or component. <paramref name="canonicalOrder"/> may
    /// be a superset containing archived ids; every live id must occur exactly
    /// once. This is used by dynamic region streaming, where remove/re-add must
    /// not change zone tie-breaking or subsequent capture order.
    /// </summary>
    public Result ReorderCreation(IReadOnlyCollection<EntityId> canonicalOrder)
    {
        ArgumentNullException.ThrowIfNull(canonicalOrder);
        var live = _entities.Keys.ToHashSet();
        var seen = new HashSet<EntityId>();
        var reordered = new List<EntityId>(live.Count);
        foreach (var id in canonicalOrder)
        {
            if (!seen.Add(id))
                return Failure("entity.invalid_state",
                    $"Entity '{id}' appears twice in the canonical creation order.");
            if (live.Contains(id))
                reordered.Add(id);
        }

        if (reordered.Count != live.Count
            || reordered.Any(id => !live.Contains(id)))
            return Failure("entity.invalid_state",
                "The canonical creation order must contain every live entity exactly once.");

        _creationOrder.Clear();
        _creationOrder.AddRange(reordered);
        _orderVersion = unchecked(_orderVersion + 1);
        BumpComponentMembershipVersion();
        RecordOrderChange();
        return Result.Success();
    }

    /// <summary>
    /// Every component of an entity with the type it was stored under, in no
    /// defined order; the caller sorts by codec key when it serializes.
    /// </summary>
    public Result<ImmutableArray<ComponentEntry>> GetComponents(EntityId id)
    {
        if (!_components.TryGetValue(id, out var components))
            return Failure<ImmutableArray<ComponentEntry>>("entity.unknown",
                $"Entity '{id}' does not exist.");

        var builder = ImmutableArray.CreateBuilder<ComponentEntry>(components.Count);
        foreach (var (type, value) in components)
        {
            var raw = value is IComponentBox box ? box.UntypedValue : value;
            builder.Add(new ComponentEntry(type, raw));
        }
        return Result<ImmutableArray<ComponentEntry>>.Success(builder.MoveToImmutable());
    }

    /// <summary>
    /// Ids of the entities holding a component type, in creation order — a
    /// stable order across runs of the same session.
    /// </summary>
    public ImmutableArray<EntityId> With<TComponent>()
        where TComponent : IEntityComponent
    {
        var type = typeof(TComponent);
        var membershipVersion = _componentMembershipVersion;
        if (_componentMembershipCache.TryGetValue(type, out var cached)
            && cached.MembershipVersion == membershipVersion)
            return cached.Ids;

        var builder = ImmutableArray.CreateBuilder<EntityId>();
        foreach (var id in _creationOrder)
        {
            if (_components[id].ContainsKey(type))
                builder.Add(id);
        }

        var ids = builder.ToImmutable();
        _componentMembershipCache[type] = (membershipVersion, ids);
        return ids;
    }

    private void EnsureDefinitionLookup()
    {
        if (_definitionLookupVersion == _stateVersion)
            return;

        var index = new Dictionary<ContentId, EntityId?>();
        var ambiguous = new HashSet<ContentId>();
        foreach (var id in _creationOrder)
        {
            if (_entities[id].DefinitionId is not { } definition
                || ambiguous.Contains(definition))
                continue;
            if (index.TryGetValue(definition, out _))
            {
                index[definition] = null;
                ambiguous.Add(definition);
                continue;
            }
            index.Add(definition, id);
        }

        _definitionLookup = index;
        _definitionLookupVersion = _stateVersion;
    }

    private void BumpComponentMembershipVersion()
        => _componentMembershipVersion = unchecked(_componentMembershipVersion + 1);

    private void BumpStateVersion()
        => _stateVersion = unchecked(_stateVersion + 1);

    private void RecordChange(EntityId id, ChangeKind kind)
    {
        BumpStateVersion();
        AddChange(new Change(id, _stateVersion, kind));
    }

    private void RecordOrderChange()
    {
        BumpStateVersion();
        AddChange(new Change(null, _stateVersion, ChangeKind.OrderChanged));
    }

    private void AddChange(Change change)
    {
        // The post-append trim keeps the count bounded. Reserve enough room
        // for the next append at the threshold so a large batch does not make
        // List<T> grow again on every tick after the trim.
        if (_changes.Count == _changes.Capacity
            && _changes.Count >= ChangeHistoryLimit * 2)
            _changes.Capacity = Math.Max(
                ChangeHistoryLimit * 3, _changes.Capacity + 1);
        _changes.Add(change);
        // Trim in blocks. Removing one element on every append after the
        // limit would shift the whole history and make bulk restores quadratic.
        if (_changes.Count <= ChangeHistoryLimit * 2)
            return;

        var removeCount = _changes.Count - ChangeHistoryLimit;
        var removedLastVersion = _changes[removeCount - 1].Version;
        _changes.RemoveRange(0, removeCount);
        // A batch can contain several changes with the same state version.
        // Cursors before the last discarded version may need changes from
        // that batch which are no longer retained; force a full sync for them.
        _historySafeCursor = removedLastVersion;
    }

    private void BumpComponentVersion(Type componentType)
    {
        // Types not observed by an indexed reader need no bookkeeping. The
        // first observation starts at zero and therefore describes the
        // snapshot built from that moment onward.
        if (_componentVersions.Count == 0)
            return;

        // The common indexed view has one component type (usually Zone).
        // Other component edits can then be ignored by reference comparison,
        // rather than paying a dictionary lookup on every Location/Walker Set.
        if (_singleComponentVersionType is { } trackedType
            && trackedType != componentType)
            return;

        if (_componentVersions.TryGetValue(componentType, out var version))
            _componentVersions[componentType] = unchecked(version + 1);
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));
}
