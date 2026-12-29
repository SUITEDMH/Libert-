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
    private Type? _singleComponentVersionType;
    private long _orderVersion;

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
        return Result.Success();
    }

    public bool Contains(EntityId id) => _entities.ContainsKey(id);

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
        BumpComponentVersion(componentType);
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

        components[typeof(TComponent)] = component;
        BumpComponentVersion(typeof(TComponent));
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

        return Result<TComponent>.Success((TComponent)component);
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

        BumpComponentVersion(typeof(TComponent));
        return Result.Success();
    }

    /// <summary>
    /// Ids of all live entities, in creation order — a stable order across
    /// runs of the same session.
    /// </summary>
    public ImmutableArray<EntityId> All() => [.. _creationOrder];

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
            builder.Add(new ComponentEntry(type, value));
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
        var builder = ImmutableArray.CreateBuilder<EntityId>();
        foreach (var id in _creationOrder)
        {
            if (_components[id].ContainsKey(type))
                builder.Add(id);
        }

        return builder.ToImmutable();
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
