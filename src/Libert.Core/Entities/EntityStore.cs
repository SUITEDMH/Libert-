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

    public EntityStore(Func<EntityId>? idFactory = null)
        => _newId = idFactory ?? EntityId.New;

    /// <summary>Number of live entities.</summary>
    public int Count => _entities.Count;

    /// <summary>
    /// Creates an entity, optionally referencing a content definition. A version
    /// requires a definition; ids that are empty or already used are refused.
    /// </summary>
    public Result<EntityId> Create(
        ContentId? definitionId = null, int definitionVersion = 0)
    {
        if (definitionVersion < 0
            || (definitionId is null && definitionVersion != 0))
            return Failure<EntityId>("entity.invalid_state",
                "A definition version requires a definition and cannot be negative.");

        var id = _newId();
        if (id.IsEmpty)
            return Failure<EntityId>("entity.invalid_state",
                "The id factory returned an empty entity id.");
        if (_entities.ContainsKey(id))
            return Failure<EntityId>("entity.duplicate_id",
                "The id factory returned an entity id that already exists.");

        _entities[id] = new EntityInfo(id, definitionId, definitionVersion);
        _components[id] = [];
        _creationOrder.Add(id);
        return Result<EntityId>.Success(id);
    }

    /// <summary>
    /// Removes an entity and all of its components. Refuses an unknown id.
    /// </summary>
    public Result Remove(EntityId id)
    {
        if (!_entities.Remove(id))
            return Failure("entity.unknown",
                $"Entity '{id}' does not exist.");

        _components.Remove(id);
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
    {
        if (!_components.TryGetValue(id, out var components))
            return Failure("entity.unknown",
                $"Entity '{id}' does not exist.");
        if (component is null)
            return Failure("entity.invalid_state",
                $"A null {typeof(TComponent).Name} component is refused.");
        if (components.ContainsKey(typeof(TComponent)))
            return Failure("entity.component_exists",
                $"Entity '{id}' already has a {typeof(TComponent).Name} component.");

        components[typeof(TComponent)] = component;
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

        return Result.Success();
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

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));
}
