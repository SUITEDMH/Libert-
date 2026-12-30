using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Simulation.Entities;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.Composition;

/// <summary>Counts and identifiers produced by one dynamic projection update.</summary>
public sealed record DynamicRegionUpdate(
    int LoadedEntities,
    int UnloadedEntities,
    int ActiveEntities,
    int ArchivedEntities,
    IReadOnlyList<EntityId> ActiveRegions);

/// <summary>
/// Streams region load units between a complete archive and the active entity
/// store used by simulation. The archive is the state persisted by this system;
/// the active store contains only the focus, global entities and the regions
/// near the focus. Distant entities are frozen in the archive until reloaded.
///
/// The entity JSON fragment intentionally has the same shape and system id as
/// <see cref="EntityStoreSystem"/>: a dynamic capture can therefore be restored
/// by an ordinary session, and an ordinary capture can be opened by this system.
/// </summary>
public sealed class DynamicRegionStreamer
    : ISimulationSystem, IDeferredStatefulSimulationSystem
{
    private readonly ComponentCodecRegistry _codecs;
    private readonly EntityStoreSystem _activeSystem;
    private readonly EntityId? _focus;
    private readonly Func<EntityId?>? _focusProvider;
    private readonly long _radiusCells;

    private EntityStore _archiveStore;
    private EntityStoreSystem _archiveSystem;
    private HashSet<EntityId> _unloaded = [];
    private List<EntityId> _order = [];

    public DynamicRegionStreamer(
        EntityStore activeStore,
        ComponentCodecRegistry codecs,
        EntityId? focus = null,
        long radiusCells = long.MaxValue,
        Func<EntityId?>? focusProvider = null)
    {
        ArgumentNullException.ThrowIfNull(activeStore);
        ArgumentNullException.ThrowIfNull(codecs);
        if (focus is not null && focusProvider is not null)
            throw new ArgumentException(
                "Choose either a fixed focus or a focus provider, not both.",
                nameof(focusProvider));

        Store = activeStore;
        _activeSystem = new EntityStoreSystem(activeStore, codecs);
        _codecs = codecs;
        _focus = focus;
        _focusProvider = focusProvider;
        _radiusCells = radiusCells;
        _archiveStore = new EntityStore();
        _archiveSystem = new EntityStoreSystem(_archiveStore, codecs);

        var initialized = SynchronizeArchive();
        if (initialized.IsFailure)
            throw new InvalidOperationException(
                $"The dynamic archive could not be initialized: "
                + $"{initialized.Error?.Code} - {initialized.Error?.Message}");
    }

    /// <summary>The active store owned by simulation and its systems.</summary>
    public EntityStore Store { get; }

    /// <summary>
    /// The complete archived world. Treat it as read-only: simulation writes
    /// belong in <see cref="Store"/>, and the next capture synchronizes them.
    /// </summary>
    public EntityStore ArchiveStore => _archiveStore;

    public SystemDescriptor Descriptor { get; } = new(
        ContentId.Parse("simulation.entities"),
        contractVersion: 1,
        // Projection must precede every scheduled simulation system, otherwise
        // a distant entity can advance once before being unloaded.
        SimulationPhase.CommandCollection,
        SystemPriority.Normal,
        interval: default);

    public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    /// <summary>Projects the world at the start of a scheduler tick.</summary>
    public SystemExecutionResult Execute(in SimulationStepContext context)
    {
        var updated = Update();
        return updated.IsFailure
            ? SystemExecutionResult.Failed(updated.Error!)
            : SystemExecutionResult.Completed();
    }

    /// <summary>Updates the projection from the configured focus provider.</summary>
    public Result<DynamicRegionUpdate> Update()
    {
        var focusId = _focusProvider?.Invoke() ?? _focus;
        var focusPoint = Interest.FocusPoint(Store, focusId);
        return Update(focusId, focusPoint);
    }

    /// <summary>
    /// Updates the projection from an explicitly supplied focus position. The
    /// configured focus id, when present, remains pinned as an entity; its stored
    /// location does not also select another region.
    /// </summary>
    public Result<DynamicRegionUpdate> Update(WorldPosition focusPoint)
    {
        var focusId = _focusProvider?.Invoke() ?? _focus;
        return Update(focusId, focusPoint, includeFocusLocation: false);
    }

    private Result<DynamicRegionUpdate> Update(
        EntityId? focusId, WorldPosition? focusPoint,
        bool includeFocusLocation = true)
    {
        var synchronized = SynchronizeArchive();
        if (synchronized.IsFailure)
            return Result<DynamicRegionUpdate>.Failure(synchronized.Error!);

        var captured = _archiveSystem.CaptureDecodedState();
        if (captured.IsFailure)
            return Result<DynamicRegionUpdate>.Failure(captured.Error!);

        var planned = DynamicRegionPlanner.Plan(
            _archiveStore, _codecs, captured.Value,
            focusId, focusPoint, _radiusCells, includeFocusLocation);
        if (planned.IsFailure)
            return Result<DynamicRegionUpdate>.Failure(planned.Error!);

        var desired = planned.Value.EntityIds;
        var toLoad = desired
            .Where(id => !Store.Contains(id))
            .ToArray();
        var toUnload = Store.All()
            .Where(id => !desired.Contains(id))
            .ToArray();
        var loaded = new List<EntityId>();
        var removed = new List<EntityId>();
        var originalOrder = Store.All();

        if (toLoad.Length > 0)
        {
            var restored = _activeSystem.RestoreSelected(captured.Value, toLoad);
            if (restored.IsFailure)
                return Result<DynamicRegionUpdate>.Failure(restored.Error!);
            loaded.AddRange(toLoad);
        }

        foreach (var id in toUnload)
        {
            var removal = Store.Remove(id);
            if (removal.IsFailure)
            {
                var rollback = RollbackProjection(loaded, removed, captured.Value);
                _ = Store.ReorderCreation(originalOrder);
                return Result<DynamicRegionUpdate>.Failure(
                    rollback is null ? removal.Error! : Error.Combine(
                        "world.dynamic_projection_rollback_failed",
                        "The dynamic projection and its rollback both failed.",
                        ErrorSeverity.Critical, removal.Error!, rollback));
            }
            removed.Add(id);
        }

        var reordered = Store.ReorderCreation(_archiveStore.All());
        if (reordered.IsFailure)
        {
            var rollback = RollbackProjection(loaded, removed, captured.Value);
            _ = Store.ReorderCreation(originalOrder);
            return Result<DynamicRegionUpdate>.Failure(
                rollback is null ? reordered.Error! : Error.Combine(
                    "world.dynamic_projection_rollback_failed",
                    "The dynamic projection and its rollback both failed.",
                    ErrorSeverity.Critical, reordered.Error!, rollback));
        }

        // From here on, archive-minus-active is exactly the frozen set. This
        // also lets SynchronizeArchive distinguish an intentional deletion from
        // an entity that is merely unloaded.
        _unloaded = _archiveStore.All()
            .Where(id => !Store.Contains(id))
            .ToHashSet();
        _order = _archiveStore.All().ToList();

        return Result<DynamicRegionUpdate>.Success(new DynamicRegionUpdate(
            loaded.Count, removed.Count, Store.Count, _archiveStore.Count,
            Store.With<WorldRegion>().ToArray()));
    }

    /// <summary>
    /// Fast raw copy of the complete archive, taken under the session lock.
    /// Synchronization copies immutable component values directly and performs
    /// no JSON encoding; encoding remains deferred to <see cref="EncodeState"/>.
    /// </summary>
    public object? CaptureRawState()
    {
        var synchronized = SynchronizeArchive();
        if (synchronized.IsFailure)
            throw new InvalidOperationException(
                $"The dynamic archive could not be captured: "
                + $"{synchronized.Error?.Code} - {synchronized.Error?.Message}");
        return _archiveSystem.CaptureRawState();
    }

    /// <summary>Encodes a raw archive capture off the session lock.</summary>
    public string EncodeState(object raw)
        => _activeSystem.EncodeState(raw);

    /// <summary>JSON of the complete archive, including frozen entities.</summary>
    public string? CaptureState()
    {
        var raw = CaptureRawState();
        return raw is null ? null : EncodeState(raw);
    }

    /// <summary>
    /// JSON of only the projection selected for the current focus. This is an
    /// entity fragment for region/streaming use, not a complete session save:
    /// <see cref="CaptureState"/> remains the complete archive, including frozen
    /// entities. Planning does not call Update and leaves the active store unchanged.
    /// </summary>
    public Result<string> CaptureActiveState()
    {
        var synchronized = SynchronizeArchive();
        if (synchronized.IsFailure)
            return Result<string>.Failure(synchronized.Error!);

        var captured = _archiveSystem.CaptureDecodedState();
        if (captured.IsFailure)
            return Result<string>.Failure(captured.Error!);

        var focusId = _focusProvider?.Invoke() ?? _focus;
        var focusPoint = Interest.FocusPoint(Store, focusId);
        var planned = DynamicRegionPlanner.Plan(
            _archiveStore, _codecs, captured.Value,
            focusId, focusPoint, _radiusCells);
        if (planned.IsFailure)
            return Result<string>.Failure(planned.Error!);

        return _archiveSystem.EncodeSelectedState(
            captured.Value, planned.Value.EntityIds);
    }

    /// <summary>
    /// Restores a complete entity capture into both stores. The active store is
    /// initially full, so the first projection can use the restored player
    /// location; the host may then call <see cref="Update()"/> to freeze distant
    /// regions. As with EntityStoreSystem, both stores must be empty beforehand.
    /// </summary>
    public Result RestoreState(string? state)
    {
        if (Store.Count != 0 || _archiveStore.Count != 0)
            return Result.Failure(new Error(
                "entity.restore_invalid_state",
                "Both dynamic stores must be empty before a restore.",
                ErrorSeverity.Error));

        var fullStore = new EntityStore();
        var fullSystem = new EntityStoreSystem(fullStore, _codecs);
        var restored = fullSystem.RestoreState(state);
        if (restored.IsFailure)
            return restored;

        var captured = fullSystem.CaptureDecodedState();
        if (captured.IsFailure)
            return Result.Failure(captured.Error!);
        var active = _activeSystem.RestoreSelected(
            captured.Value, fullStore.All());
        if (active.IsFailure)
            return active;

        _archiveStore = fullStore;
        _archiveSystem = fullSystem;
        _order = fullStore.All().ToList();
        _unloaded.Clear();
        return Result.Success();
    }

    /// <summary>
    /// Rebuilds the complete archive from the active store plus the frozen set.
    /// An entity absent from both the active store and the frozen set was
    /// deliberately deleted and is removed from the archive instead of being
    /// resurrected on the next save.
    /// </summary>
    private Result SynchronizeArchive()
    {
        var activeIds = Store.All();
        var archiveIds = _archiveStore.All();
        var activeSet = activeIds.ToHashSet();
        var archiveSet = archiveIds.ToHashSet();
        var unloaded = new HashSet<EntityId>(_unloaded);
        unloaded.IntersectWith(archiveSet);
        unloaded.ExceptWith(activeSet);

        var ordered = new List<EntityId>();
        var seen = new HashSet<EntityId>();
        foreach (var id in _order)
        {
            if (!seen.Add(id))
                continue;
            if (activeSet.Contains(id)
                || (unloaded.Contains(id) && archiveSet.Contains(id)))
                ordered.Add(id);
        }
        foreach (var id in activeIds)
        {
            if (seen.Add(id))
                ordered.Add(id);
        }
        foreach (var id in archiveIds)
        {
            if (unloaded.Contains(id) && seen.Add(id))
                ordered.Add(id);
        }

        var replacement = new EntityStore();
        foreach (var id in ordered)
        {
            var source = activeSet.Contains(id) ? Store : _archiveStore;
            var copied = CopyEntity(source, replacement, id);
            if (copied.IsFailure)
                return copied;
        }

        _archiveStore = replacement;
        _archiveSystem = new EntityStoreSystem(replacement, _codecs);
        _order = ordered;
        _unloaded = replacement.All()
            .Where(id => !activeSet.Contains(id))
            .ToHashSet();
        return Result.Success();
    }

    private static Result CopyEntity(
        EntityStore source, EntityStore target, EntityId id)
    {
        var info = source.GetEntity(id);
        if (info.IsFailure)
            return Result.Failure(info.Error!);
        var components = source.GetComponents(id);
        if (components.IsFailure)
            return Result.Failure(components.Error!);

        var added = target.AddEntity(
            info.Value.Id, info.Value.DefinitionId, info.Value.DefinitionVersion);
        if (added.IsFailure)
            return Result.Failure(added.Error!);

        foreach (var entry in components.Value)
        {
            var attached = target.AddComponent(id, entry.Type, entry.Value);
            if (attached.IsFailure)
            {
                _ = target.Remove(id);
                return Result.Failure(attached.Error!);
            }
        }
        return Result.Success();
    }

    private Error? RollbackProjection(
        IReadOnlyList<EntityId> loaded,
        IReadOnlyList<EntityId> removed,
        CapturedEntityStoreState capture)
    {
        for (var index = loaded.Count - 1; index >= 0; index--)
            _ = Store.Remove(loaded[index]);
        if (removed.Count == 0)
            return null;

        // Removal is expected to be infallible after the id precheck because
        // the store is single-threaded. If an unexpected refusal occurs, put
        // back every removed entity from the still-complete archive.
        var restored = _activeSystem.RestoreSelected(capture, removed);
        return restored.IsFailure ? restored.Error : null;
    }

}
