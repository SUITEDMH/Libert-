using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Entities;

/// <summary>
/// The session system that owns the entity store: the store becomes session
/// state, captured and restored with every save (ARCH-006 decision 3). The
/// state JSON lists entities in creation order with their components keyed by
/// codec key; a component whose type has no codec refuses the capture, and an
/// unknown key, a duplicate or a malformed document refuses the restore.
/// </summary>
public sealed class EntityStoreSystem
    : ISimulationSystem, IStatefulSimulationSystem, IDeferredStatefulSimulationSystem
{
    private readonly ComponentCodecRegistry _codecs;

    private static readonly string[] RootFields = ["entities"];
    private static readonly string[] EntityFields =
        ["id", "definitionId", "definitionVersion", "components"];
    private static readonly string[] ComponentFields = ["key", "value"];

    public EntityStoreSystem(EntityStore store, ComponentCodecRegistry codecs)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(codecs);

        Store = store;
        _codecs = codecs;
    }

    /// <summary>The store this system owns and serializes.</summary>
    public EntityStore Store { get; }

    public SystemDescriptor Descriptor { get; } = new(
        ContentId.Parse("simulation.entities"),
        contractVersion: 1,
        SimulationPhase.ScheduledSystems,
        SystemPriority.Normal,
        interval: default);

    public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    public SystemExecutionResult Execute(in SimulationStepContext context)
        => SystemExecutionResult.Completed();

    public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    /// <summary>
    /// Raw material of the store's state: entity ids, definitions and component
    /// values copied by value, with no encoding. Called between two ticks under
    /// the session lock, so it must stay a fast copy (SES-022). Components are
    /// immutable by rule (ARCH-006), which makes the copy safe to encode later
    /// while the simulation goes on. Null when the store is empty.
    /// </summary>
    public object? CaptureRawState()
    {
        if (Store.Count == 0)
            return null;

        var entities = ImmutableArray.CreateBuilder<RawEntityCapture>(Store.Count);
        foreach (var id in Store.All())
        {
            if (Store.GetEntity(id) is not { IsSuccess: true } infoResult)
                throw new InvalidOperationException(
                    $"Entity '{id}' vanished while capturing.");
            if (Store.GetComponents(id) is not { IsSuccess: true } componentsResult)
                throw new InvalidOperationException(
                    $"Components of '{id}' vanished while capturing.");

            var info = infoResult.Value;
            var entries = componentsResult.Value;
            var components = ImmutableArray.CreateBuilder<RawComponentCapture>(entries.Length);
            foreach (var entry in entries)
                components.Add(new RawComponentCapture(entry.Type, entry.Value));

            entities.Add(new RawEntityCapture(
                id.Value, info.DefinitionId, info.DefinitionVersion,
                components.MoveToImmutable()));
        }

        return new EntityStoreRawCapture(entities.MoveToImmutable());
    }

    /// <summary>
    /// JSON of every entity and component of a raw copy, or null when the copy
    /// held nothing. Runs off the session lock: it reads only the raw material.
    /// An unregistered component type throws, which the scheduler turns into
    /// a refused save instead of a silent loss.
    /// </summary>
    public string EncodeState(object raw)
    {
        if (raw is not EntityStoreRawCapture capture)
            throw new ArgumentException(
                "The raw state is not an entity store capture.", nameof(raw));

        var entities = new JsonArray();
        foreach (var entity in capture.Entities)
        {
            var components = new List<(ContentId Key, JsonNode Value)>();
            foreach (var component in entity.Components)
            {
                if (!_codecs.TryGet(component.ComponentType, out var codec))
                    throw new InvalidOperationException(
                        $"No codec is registered for component '{component.ComponentType.FullName}'.");

                // A codec that writes something other than a JSON object would
                // produce a save that only fails at restore time; refuse here
                // instead, while the save can still be rejected as a whole.
                var written = JsonNode.Parse(codec.Write(component.Value));
                if (written is not JsonObject)
                    throw new InvalidOperationException(
                        $"The codec for '{component.ComponentType.FullName}' did not write a JSON object.");

                components.Add((codec.Key, written));
            }

            components.Sort((left, right) =>
                string.CompareOrdinal(left.Key.Value, right.Key.Value));

            var componentArray = new JsonArray();
            foreach (var (key, value) in components)
            {
                componentArray.Add(new JsonObject
                {
                    ["key"] = key.Value,
                    ["value"] = value
                });
            }

            entities.Add(new JsonObject
            {
                ["id"] = entity.Id.ToString("D"),
                ["definitionId"] = entity.DefinitionId?.Value,
                ["definitionVersion"] = entity.DefinitionVersion,
                ["components"] = componentArray
            });
        }

        return new JsonObject { ["entities"] = entities }.ToJsonString();
    }

    /// <summary>
    /// Encodes only the requested entities from an already decoded capture.
    /// The selection is validated before encoding and the capture order is kept.
    /// An empty selection produces an empty entities array.
    /// </summary>
    public Result<string> EncodeSelectedState(
        CapturedEntityStoreState capture,
        IReadOnlyCollection<EntityId> entityIds)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(entityIds);

        try
        {
            if (capture.Entities is null)
            {
                return Failure<string>("entity.capture_invalid_state",
                    "The decoded capture has no entity list.");
            }

            var byId = new Dictionary<EntityId, CapturedEntityState>();
            foreach (var entity in capture.Entities)
            {
                if (entity is null || entity.Info.Id.IsEmpty || entity.Components is null
                    || entity.Info.DefinitionVersion < 0
                    || (entity.Info.DefinitionId is null && entity.Info.DefinitionVersion != 0)
                    || (entity.Info.DefinitionId is { } definition
                        && !ContentId.TryParse(definition.Value, out _)))
                {
                    return Failure<string>("entity.capture_invalid_state",
                        "The decoded capture contains invalid entity metadata.");
                }
                if (!byId.TryAdd(entity.Info.Id, entity))
                {
                    return Failure<string>("entity.capture_duplicate_id",
                        $"Entity '{entity.Info.Id}' appears twice in the capture.");
                }

                var componentTypes = new HashSet<Type>();
                var componentKeys = new HashSet<ContentId>();
                foreach (var component in entity.Components)
                {
                    if (component is null || component.Codec is null
                        || component.Codec.ComponentType is null
                        || !typeof(IEntityComponent).IsAssignableFrom(component.Codec.ComponentType)
                        || !ContentId.TryParse(component.Codec.Key.Value, out _)
                        || component.Value is null
                        || !component.Codec.ComponentType.IsInstanceOfType(component.Value))
                    {
                        return Failure<string>("entity.capture_invalid_state",
                            $"Entity '{entity.Info.Id}' contains an invalid component.");
                    }
                    if (!componentTypes.Add(component.Codec.ComponentType)
                        || !componentKeys.Add(component.Codec.Key))
                    {
                        return Failure<string>("entity.capture_duplicate_component",
                            $"Entity '{entity.Info.Id}' contains a duplicate component.");
                    }
                }
            }

            var selectedIds = new HashSet<EntityId>();
            foreach (var id in entityIds)
            {
                if (id.IsEmpty)
                {
                    return Failure<string>("entity.capture_invalid_selection",
                        "A selected entity cannot have an empty id.");
                }
                if (!selectedIds.Add(id))
                    continue;
                if (!byId.ContainsKey(id))
                {
                    return Failure<string>("entity.capture_missing_entity",
                        $"Entity '{id}' is missing from the capture.");
                }
            }

            var entities = ImmutableArray.CreateBuilder<RawEntityCapture>();
            foreach (var entity in capture.Entities)
            {
                if (!selectedIds.Contains(entity.Info.Id))
                    continue;

                var components = ImmutableArray.CreateBuilder<RawComponentCapture>();
                foreach (var component in entity.Components)
                {
                    if (!_codecs.TryGet(component.Codec.ComponentType, out var codec)
                        || codec.Key != component.Codec.Key)
                    {
                        return Failure<string>("entity.capture_unknown_component",
                            $"No compatible codec is registered for component '{component.Codec.Key}'.");
                    }
                    components.Add(new RawComponentCapture(
                        component.Codec.ComponentType, component.Value));
                }

                entities.Add(new RawEntityCapture(
                    entity.Info.Id.Value, entity.Info.DefinitionId,
                    entity.Info.DefinitionVersion, components.ToImmutable()));
            }

            return Result<string>.Success(
                EncodeState(new EntityStoreRawCapture(entities.ToImmutable())));
        }
        catch (Exception exception)
        {
            // Codec.Write is allowed to refuse a value by throwing. Keep that
            // failure inside this Result boundary instead of leaking it to the caller.
            return Result<string>.Failure(Error.FromException(
                "entity.capture_state_failed",
                "The selected entity state could not be encoded",
                ErrorSeverity.Error, exception));
        }
    }

    /// <summary>JSON of every entity and component, or null when the store is empty.</summary>
    public string? CaptureState()
    {
        var raw = CaptureRawState();
        return raw is null ? null : EncodeState(raw);
    }

    /// <summary>
    /// Copies the live store into the decoded representation used by selective
    /// restore, without encoding JSON. Component values are immutable by rule,
    /// so the copy is detached from subsequent store writes just like
    /// <see cref="CaptureRawState"/>. This is intended for composition-level
    /// planners that run between two ticks; an unregistered component type is
    /// refused instead of being silently omitted.
    /// </summary>
    public Result<CapturedEntityStoreState> CaptureDecodedState()
    {
        var entities = new List<CapturedEntityState>(Store.Count);
        foreach (var id in Store.All())
        {
            var infoResult = Store.GetEntity(id);
            if (infoResult.IsFailure)
                return Result<CapturedEntityStoreState>.Failure(infoResult.Error!);
            var componentsResult = Store.GetComponents(id);
            if (componentsResult.IsFailure)
                return Result<CapturedEntityStoreState>.Failure(componentsResult.Error!);

            var components = new List<CapturedComponentState>(componentsResult.Value.Length);
            foreach (var entry in componentsResult.Value)
            {
                if (!_codecs.TryGet(entry.Type, out var codec))
                    return Result<CapturedEntityStoreState>.Failure(new Error(
                        "entity.capture_unknown_component",
                        $"No codec is registered for component '{entry.Type.FullName}'.",
                        ErrorSeverity.Error));
                components.Add(new CapturedComponentState(codec, entry.Value));
            }

            entities.Add(new CapturedEntityState(infoResult.Value,
                components));
        }

        return Result<CapturedEntityStoreState>.Success(
            new CapturedEntityStoreState(entities));
    }

    /// <summary>
    /// Reads and decodes a capture without changing the store. A null state is
    /// the legacy representation of an empty capture. The returned values are
    /// detached from the JSON document and can be used by a selective restore.
    /// </summary>
    public Result<CapturedEntityStoreState> ReadCapturedState(string? state)
        => ReadCapturedStateCore(state, selection: null);

    /// <summary>
    /// Reads only the requested entities from a capture. The JSON envelope,
    /// every entity/component structure and every component key are validated,
    /// but codecs are invoked only for selected entities. Component values
    /// outside the selection are not decoded; callers must select the complete
    /// dependency closure they intend to restore.
    /// </summary>
    public Result<CapturedEntityStoreState> ReadCapturedState(
        string? state,
        IReadOnlyCollection<EntityId> entityIds)
    {
        ArgumentNullException.ThrowIfNull(entityIds);
        return ReadCapturedStateCore(state, entityIds);
    }

    /// <summary>
    /// Reads a capture for a composition-level planner, invoking codecs only for
    /// the supplied component keys. All entities, the JSON structure and component
    /// keys are still validated; omitted values are not decoded. The returned
    /// partial state is for planning only and must not be passed to RestoreSelected.
    /// </summary>
    internal Result<CapturedEntityStoreState> ReadCapturedStateForPlanning(
        string? state,
        IReadOnlyCollection<ContentId> componentKeys)
    {
        ArgumentNullException.ThrowIfNull(componentKeys);
        return ReadCapturedStateCore(state, selection: null, componentKeys);
    }

    private Result<CapturedEntityStoreState> ReadCapturedStateCore(
        string? state,
        IReadOnlyCollection<EntityId>? selection,
        IReadOnlyCollection<ContentId>? componentKeys = null)
    {
        var selectedIds = selection is null ? null : new HashSet<EntityId>();
        if (selection is not null)
        {
            foreach (var id in selection)
            {
                if (id.IsEmpty)
                    return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                        "A selected entity cannot have an empty id.");
                selectedIds!.Add(id);
            }
        }

        if (state is null)
        {
            if (selectedIds is { Count: > 0 })
                return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                    "A selected entity is missing from the capture.");
            return Result<CapturedEntityStoreState>.Success(
                new CapturedEntityStoreState([]));
        }
        if (string.IsNullOrWhiteSpace(state))
            return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                "The captured state is empty.");

        JsonNode? root;
        try
        {
            // Parse once with the same duplicate-property refusal as the
            // previous document pass; GetRawText forced a second full parse.
            root = JsonNode.Parse(state,
                documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false });
        }
        catch (Exception exception) when (exception is JsonException
            or ArgumentException or NotSupportedException)
        {
            return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                "The captured state is not valid JSON.");
        }

        if (root is not JsonObject rootObject)
            return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                "The captured state must hold an entities array.");
        if (!HasOnlyFields(rootObject, RootFields))
            return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                "The captured state contains an unknown field.");
        if (rootObject["entities"] is not JsonArray entitiesArray)
            return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                "The captured state must hold an entities array.");

        var parsed = new List<CapturedEntityState>();
        var seenIds = new HashSet<EntityId>();
        foreach (var entityNode in entitiesArray)
        {
            if (entityNode is not JsonObject entityObject)
                return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                    "Every captured entity must be an object.");
            if (!HasOnlyFields(entityObject, EntityFields))
                return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                    $"Entity '{entityObject["id"]}' contains an unknown field.");

            if (entityObject["id"] is not JsonValue idValue
                || !idValue.TryGetValue<string>(out var idText)
                || !Guid.TryParse(idText, out var guid))
                return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                    "A captured entity needs a valid id.");
            var id = new EntityId(guid);
            // An empty id is refused by the store when it is applied, which would
            // stop the restore in the middle of filling the store: the reading
            // pass has to refuse it first, so that a refusal leaves nothing behind.
            if (id.IsEmpty)
                return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                    "A captured entity cannot have an empty id.");
            if (!seenIds.Add(id))
                return Failure<CapturedEntityStoreState>("entity.restore_duplicate_id",
                    $"Entity '{id}' appears twice in the capture.");
            var selected = selectedIds is null || selectedIds.Contains(id);

            if (!entityObject.ContainsKey("definitionId"))
                return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                    $"Entity '{id}' needs a definition reference.");
            ContentId? definitionId = null;
            var definitionNode = entityObject["definitionId"];
            var definitionKind = definitionNode?.GetValueKind() ?? JsonValueKind.Null;
            if (definitionKind == JsonValueKind.String)
            {
                var definitionText = definitionNode!.GetValue<string>();
                if (!ContentId.TryParse(definitionText, out var parsedDefinition))
                    return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                        $"Entity '{id}' references an invalid definition.");
                definitionId = parsedDefinition;
            }
            else if (definitionKind != JsonValueKind.Null)
            {
                return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                    $"Entity '{id}' has an invalid definition reference.");
            }

            if (entityObject["definitionVersion"] is not JsonValue versionValue
                || !versionValue.TryGetValue<long>(out var version)
                || version < int.MinValue
                || version > int.MaxValue)
                return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                    $"Entity '{id}' needs a definition version.");
            var definitionVersion = (int)version;
            if (definitionVersion < 0
                || (definitionId is null && definitionVersion != 0))
                return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                    $"Entity '{id}' has an inconsistent definition version.");

            if (entityObject["components"] is not JsonArray componentArray)
                return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                    $"Entity '{id}' needs a components array.");

            var components = new List<CapturedComponentState>();
            var seenKeys = new HashSet<ContentId>();
            foreach (var componentNode in componentArray)
            {
                if (componentNode is not JsonObject componentObject)
                    return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                        $"Entity '{id}' holds a component that is not an object.");
                if (!HasOnlyFields(componentObject, ComponentFields))
                    return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                        $"Component of entity '{id}' contains an unknown field.");
                if (componentObject["key"] is not JsonValue keyValue
                    || !keyValue.TryGetValue<string>(out var keyText)
                    || !ContentId.TryParse(keyText, out var key))
                    return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                        $"Entity '{id}' holds a component with an invalid key.");
                if (!seenKeys.Add(key))
                    return Failure<CapturedEntityStoreState>("entity.restore_duplicate_component",
                        $"Entity '{id}' has two components keyed '{key}'.");
                if (!_codecs.TryGetByKey(key, out var codec))
                    return Failure<CapturedEntityStoreState>("entity.restore_unknown_component",
                        $"No codec is registered for component key '{key}'.");
                if (componentObject["value"] is not { } valueNode)
                    return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                        $"Component '{key}' of entity '{id}' has no value.");

                var decode = selected
                    && (componentKeys is null || componentKeys.Contains(key));
                if (!decode)
                    continue;

                try
                {
                    var read = codec.Read(valueNode.ToJsonString());
                    if (read.IsFailure)
                        return Result<CapturedEntityStoreState>.Failure(read.Error!);
                    components.Add(new CapturedComponentState(codec, read.Value));
                }
                catch (Exception exception)
                {
                    return Result<CapturedEntityStoreState>.Failure(Error.FromException(
                        "entity.restore_invalid_state",
                        $"Component '{key}' of entity '{id}' could not be decoded",
                        ErrorSeverity.Error, exception));
                }
            }

            if (selected)
            {
                parsed.Add(new CapturedEntityState(
                    new EntityInfo(id, definitionId, definitionVersion), components));
            }
        }

        if (selectedIds is not null && selectedIds.Any(id => !seenIds.Contains(id)))
        {
            return Failure<CapturedEntityStoreState>("entity.restore_invalid_state",
                "A selected entity is missing from the capture.");
        }

        return Result<CapturedEntityStoreState>.Success(
            new CapturedEntityStoreState(parsed));
    }

    private static bool HasOnlyFields(JsonObject value, string[] allowed)
    {
        foreach (var property in value)
        {
            var known = false;
            for (var index = 0; index < allowed.Length; index++)
            {
                if (!string.Equals(property.Key, allowed[index], StringComparison.Ordinal))
                    continue;
                known = true;
                break;
            }
            if (!known)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Rebuilds the store from a complete capture. The store must be empty;
    /// a selective restore into an existing session uses <see cref="RestoreSelected"/>.
    /// Everything is parsed, validated and decoded first; only then is the store touched.
    /// </summary>
    public Result RestoreState(string? state)
    {
        if (Store.Count != 0)
            return Failure("entity.restore_invalid_state",
                "The store must be empty before a restore.");

        var read = ReadCapturedState(state);
        if (read.IsFailure)
            return Result.Failure(read.Error!);
        return Apply(read.Value.Entities, allowExistingIdentical: false);
    }

    /// <summary>
    /// Restores only the requested entities from an already decoded capture.
    /// Existing entities are reused only when their metadata and every component
    /// are identical; a conflicting id is refused. Unrelated entities in the
    /// target store are never changed. If an insertion fails, every entity created
    /// by this call is removed again, so the target is left as it was.
    /// </summary>
    public Result RestoreSelected(
        CapturedEntityStoreState state,
        IReadOnlyCollection<EntityId> entityIds)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(entityIds);

        List<CapturedEntityState> selected = [];
        try
        {
            if (state.Entities is null)
                return Failure("entity.restore_invalid_state",
                    "The decoded capture has no entity list.");

            var byId = new Dictionary<EntityId, CapturedEntityState>();
            foreach (var entity in state.Entities)
            {
                if (entity is null || entity.Components is null)
                    return Failure("entity.restore_invalid_state",
                        "The decoded capture contains an invalid entity.");
                if (!byId.TryAdd(entity.Info.Id, entity))
                    return Failure("entity.restore_duplicate_id",
                        $"Entity '{entity.Info.Id}' appears twice in the capture.");
                foreach (var component in entity.Components)
                {
                    if (component is null || component.Codec is null
                        || component.Codec.ComponentType is null)
                        return Failure("entity.restore_invalid_state",
                            "The decoded capture contains an invalid component.");
                }
            }

            var selectedIds = new HashSet<EntityId>();
            foreach (var id in entityIds)
            {
                if (!selectedIds.Add(id))
                    continue;
                if (!byId.ContainsKey(id))
                    return Failure("entity.restore_invalid_state",
                        $"Entity '{id}' is missing from the capture.");
            }

            // Keep capture order, rather than the order of the caller's set.
            selected = state.Entities
                .Where(entity => selectedIds.Contains(entity.Info.Id))
                .ToList();

            foreach (var entity in selected)
            {
                foreach (var component in entity.Components)
                {
                    if (!_codecs.TryGet(component.Codec.ComponentType, out var targetCodec)
                        || targetCodec.Key != component.Codec.Key)
                        return Failure("entity.restore_unknown_component",
                            $"No compatible codec is registered for component '{component.Codec.Key}'.");
                }

                if (Store.Contains(entity.Info.Id)
                    && ValidateExisting(entity) is { } existingError)
                    return Result.Failure(existingError);
            }
        }
        catch (Exception exception)
        {
            // Codec metadata and caller-provided collections are untrusted at
            // this boundary. Validate before Apply so a refusal cannot mutate
            // the target store.
            return Result.Failure(Error.FromException(
                "entity.restore_invalid_state",
                "The decoded capture could not be validated",
                ErrorSeverity.Error, exception));
        }

        return Apply(selected, allowExistingIdentical: true);
    }

    /// <summary>Returns null for an identical existing entity, or the refusal.</summary>
    private Error? ValidateExisting(CapturedEntityState source)
    {
        var currentInfo = Store.GetEntity(source.Info.Id);
        if (currentInfo.IsFailure)
            return currentInfo.Error;
        if (currentInfo.Value != source.Info)
            return Duplicate(source.Info.Id);

        var currentComponents = Store.GetComponents(source.Info.Id);
        if (currentComponents.IsFailure)
            return currentComponents.Error;
        if (currentComponents.Value.Length != source.Components.Count)
            return Duplicate(source.Info.Id);

        var currentByType = currentComponents.Value
            .ToDictionary(entry => entry.Type, entry => entry.Value);
        foreach (var component in source.Components)
        {
            if (!currentByType.TryGetValue(component.Codec.ComponentType, out var currentValue))
                return Duplicate(source.Info.Id);
            if (!_codecs.TryGet(component.Codec.ComponentType, out var targetCodec))
                return FailureError("entity.restore_unknown_component",
                    $"No codec is registered for component '{component.Codec.ComponentType.FullName}'.");

            try
            {
                var beforeJson = targetCodec.Write(currentValue);
                var afterJson = component.Codec.Write(component.Value);
                // Canonical codecs produce the same string for an identical
                // component. Avoid two JSON parses on this hot restore path;
                // keep DeepEquals as the fallback for different formatting or
                // for a third-party codec with the same key.
                if (string.Equals(beforeJson, afterJson, StringComparison.Ordinal))
                    continue;

                var before = JsonNode.Parse(beforeJson);
                var after = JsonNode.Parse(afterJson);
                if (!JsonNode.DeepEquals(before, after))
                    return Duplicate(source.Info.Id);
            }
            catch (Exception exception)
            {
                return Error.FromException("entity.restore_invalid_state",
                    "An existing component could not be compared", ErrorSeverity.Error, exception);
            }
        }
        return null;
    }

    private Result Apply(
        IReadOnlyList<CapturedEntityState> entities,
        bool allowExistingIdentical)
    {
        var created = new List<EntityId>();
        try
        {
            foreach (var entity in entities)
            {
                if (Store.Contains(entity.Info.Id))
                {
                    if (!allowExistingIdentical)
                        return Rollback(created, Duplicate(entity.Info.Id));
                    // RestoreSelected has already proved that this entity is identical.
                    continue;
                }

                var added = Store.AddEntity(
                    entity.Info.Id, entity.Info.DefinitionId, entity.Info.DefinitionVersion);
                if (added.IsFailure)
                    return Rollback(created, added.Error!);
                created.Add(entity.Info.Id);

                foreach (var component in entity.Components)
                {
                    var attached = Store.AddComponent(
                        entity.Info.Id, component.Codec.ComponentType, component.Value);
                    if (attached.IsFailure)
                        return Rollback(created, attached.Error!);
                }
            }
        }
        catch (Exception exception)
        {
            return Rollback(created, Error.FromException("entity.restore_invalid_state",
                "The entity restore failed unexpectedly", ErrorSeverity.Error, exception));
        }

        return Result.Success();
    }

    private Result Rollback(List<EntityId> created, Error error)
    {
        for (var index = created.Count - 1; index >= 0; index--)
            _ = Store.Remove(created[index]);
        return Result.Failure(error);
    }

    private static Error Duplicate(EntityId id)
        => new("entity.restore_duplicate_id",
            $"Entity '{id}' already exists with different state.", ErrorSeverity.Error);

    private static Error FailureError(string code, string message)
        => new(code, message, ErrorSeverity.Error);

    private static Result Failure(string code, string message)
        => Result.Failure(FailureError(code, message));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(FailureError(code, message));

    private sealed record EntityStoreRawCapture(
        ImmutableArray<RawEntityCapture> Entities);

    private sealed record RawEntityCapture(
        Guid Id,
        ContentId? DefinitionId,
        int? DefinitionVersion,
        ImmutableArray<RawComponentCapture> Components);

    private sealed record RawComponentCapture(Type ComponentType, object Value);
}
