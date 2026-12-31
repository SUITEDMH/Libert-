using System.Diagnostics;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Economy;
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
    IReadOnlyList<EntityId> ActiveRegions)
{
    /// <summary>True when the proposed transition was deferred without a partial commit.</summary>
    public bool Deferred { get; init; }

    /// <summary>Proposed changes still waiting for a later, atomic transition.</summary>
    public int PendingLoadedEntities { get; init; }

    public int PendingUnloadedEntities { get; init; }

    /// <summary>Main-thread duration of this update, including its preflight work.</summary>
    public TimeSpan Duration { get; init; }

    /// <summary>Estimated commit duration when a duration budget was configured.</summary>
    public TimeSpan? EstimatedDuration { get; init; }

    /// <summary>True for a budget deferral or an applied commit over its duration budget.</summary>
    public bool BudgetExceeded { get; init; }

    /// <summary>True when a newer focus explicitly replaces a deferred request.</summary>
    public bool SupersededPendingTransition { get; init; }
}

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
public sealed partial class DynamicRegionStreamer
    : ISimulationSystem, IDeferredStatefulSimulationSystem
{
    private readonly ComponentCodecRegistry _codecs;
    private readonly EntityStoreSystem _activeSystem;
    private readonly EntityId? _focus;
    private readonly Func<EntityId?>? _focusProvider;
    private readonly long _radiusCells;
    private readonly DynamicRegionTransitionOptions? _transitionOptions;
    private TransitionRequestKey? _deferredTransition;

    private EntityStore _archiveStore;
    private EntityStoreSystem _archiveSystem;
    private HashSet<EntityId> _unloaded = [];
    private List<EntityId> _order = [];

    // A projection update must not copy and revalidate the whole archive when
    // neither store changed since the previous synchronization. EntityStore's
    // state version covers active simulation writes as well as archive writes.
    private bool _archiveSynchronized;
    private long _synchronizedActiveVersion = -1;
    private long _synchronizedArchiveVersion = -1;
    private EntityStore? _synchronizedArchiveStore;
    private EntityStore? _rawArchiveStore;
    private long _rawArchiveVersion;
    private object? _rawArchiveCapture;
    private bool _hasRawArchiveCapture;
    private EntityStore? _decodedArchiveStore;
    private long _decodedArchiveVersion;
    private CapturedEntityStoreState? _decodedArchiveCapture;
    private EntityStore? _planArchiveStore;
    private long _planArchiveVersion;
    private DynamicRegionPlan? _planCache;
    private EntityId? _planFocusId;
    private WorldPosition? _planFocusPoint;
    private bool _planIncludeFocusLocation;
    private EntityStore? _completeJsonStore;
    private long _completeJsonVersion;
    private string? _completeJson;
    private bool _hasCompleteJson;
    private EntityStore? _activeJsonStore;
    private long _activeJsonVersion;
    private EntityId? _activeJsonFocusId;
    private WorldPosition? _activeJsonFocusPoint;
    private string? _activeJson;
    private bool _hasActiveJson;

    public DynamicRegionStreamer(
        EntityStore activeStore,
        ComponentCodecRegistry codecs,
        EntityId? focus = null,
        long radiusCells = long.MaxValue,
        Func<EntityId?>? focusProvider = null,
        DynamicRegionAsyncOptions? asyncOptions = null,
        DynamicRegionTransitionOptions? transitionOptions = null)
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
        _transitionOptions = transitionOptions;
        _archiveStore = new EntityStore();
        _archiveSystem = new EntityStoreSystem(_archiveStore, codecs);

        var initialized = SynchronizeArchive();
        if (initialized.IsFailure)
            throw new InvalidOperationException(
                $"The dynamic archive could not be initialized: "
                + $"{initialized.Error?.Code} - {initialized.Error?.Message}");

        _preparation = asyncOptions is null
            ? null
            : new DynamicRegionPreparationService(asyncOptions);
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
        => StopAsyncCore(cancellationToken);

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

    private Result<DynamicRegionUpdate> UpdateSynchronous(
        EntityId? focusId, WorldPosition? focusPoint,
        bool includeFocusLocation = true)
    {
        var watch = Stopwatch.StartNew();
        var requestKey = new TransitionRequestKey(
            focusId, focusPoint, includeFocusLocation);
        var supersededPending = _deferredTransition is not null
            && _deferredTransition != requestKey;
        var synchronized = SynchronizeArchive();
        if (synchronized.IsFailure)
            return Result<DynamicRegionUpdate>.Failure(synchronized.Error!);
        var captured = GetArchiveCapture();
        if (captured.IsFailure)
            return Result<DynamicRegionUpdate>.Failure(captured.Error!);
        var planned = PlanArchive(
            captured.Value, focusId, focusPoint, includeFocusLocation);
        if (planned.IsFailure)
            return Result<DynamicRegionUpdate>.Failure(planned.Error!);
        var desired = planned.Value.EntityIds;
        var activeOrder = Store.OrderedEntities;
        var toLoad = desired
            .Where(id => !Store.Contains(id))
            .ToArray();
        var toUnload = activeOrder
            .Where(id => !desired.Contains(id))
            .ToArray();
        var work = new DynamicRegionTransitionWork(toLoad.Length, toUnload.Length);

        // A transition needs a detached order for rollback. A stable update
        // can keep the read-only view because it performs no store mutation.
        // Take the snapshot before the optional budget estimator as well.
        IReadOnlyList<EntityId> rollbackOrder = activeOrder;
        if (work.EntityCount > 0)
            rollbackOrder = Store.All();

        var budget = CheckTransitionBudget(work);
        if (budget.IsFailure)
            return Result<DynamicRegionUpdate>.Failure(budget.Error!);

        // Admission control happens before RestoreSelected or RemoveEntities.
        // A deferred update therefore leaves the previous active projection
        // intact and returns the proposed work explicitly for the host to log.
        if (budget.Value.Deferred)
        {
            _deferredTransition = requestKey;
            watch.Stop();
            return Result<DynamicRegionUpdate>.Success(new DynamicRegionUpdate(
                0, 0, Store.Count, _archiveStore.Count,
                Store.With<WorldRegion>().ToArray())
            {
                Deferred = true,
                PendingLoadedEntities = toLoad.Length,
                PendingUnloadedEntities = toUnload.Length,
                Duration = watch.Elapsed,
                EstimatedDuration = budget.Value.EstimatedDuration,
                BudgetExceeded = true,
                SupersededPendingTransition = supersededPending,
            });
        }

        var loaded = new List<EntityId>();
        var removed = new List<EntityId>();

        if (toLoad.Length > 0)
        {
            var restored = _activeSystem.RestoreSelected(captured.Value, toLoad);
            if (restored.IsFailure)
                return Result<DynamicRegionUpdate>.Failure(restored.Error!);
            loaded.AddRange(toLoad);
        }
        if (toUnload.Length > 0)
        {
            var removal = Store.RemoveEntities(toUnload);
            if (removal.IsFailure)
            {
                var rollback = RollbackProjection(loaded, removed, captured.Value);
                _ = Store.ReorderCreation(rollbackOrder);
                return Result<DynamicRegionUpdate>.Failure(
                    rollback is null ? removal.Error! : Error.Combine(
                        "world.dynamic_projection_rollback_failed",
                        "The dynamic projection and its rollback both failed.",
                        ErrorSeverity.Critical, removal.Error!, rollback));
            }
            removed.AddRange(toUnload);
        }
        // ReorderCreation advances both order and state versions even when the
        // requested order is already current. Avoid that no-op: dynamic streaming
        // runs every tick and must not invalidate the spatial index needlessly.
        var archiveOrder = _archiveStore.OrderedEntities;
        activeOrder = Store.OrderedEntities;
        if (!HasCanonicalOrder(activeOrder, archiveOrder, Store))
        {
            var reordered = Store.ReorderCreation(archiveOrder);
            if (reordered.IsFailure)
            {
                var rollback = RollbackProjection(loaded, removed, captured.Value);
                _ = Store.ReorderCreation(rollbackOrder);
                return Result<DynamicRegionUpdate>.Failure(
                    rollback is null ? reordered.Error! : Error.Combine(
                        "world.dynamic_projection_rollback_failed",
                        "The dynamic projection and its rollback both failed.",
                        ErrorSeverity.Critical, reordered.Error!, rollback));
            }
            activeOrder = Store.OrderedEntities;
        }

        // From here on, archive-minus-active is exactly the frozen set. This
        // also lets SynchronizeArchive distinguish an intentional deletion from
        // an entity that is merely unloaded. Reuse both collections when the
        // archive order and the active projection are unchanged.
        if (work.EntityCount > 0
            || !HasSameOrder(archiveOrder, _order)
            || !HasSameActiveProjection(activeOrder))
        {
            _unloaded = archiveOrder
                .Where(id => !Store.Contains(id))
                .ToHashSet();
            _order = archiveOrder.ToList();
        }

        _deferredTransition = null;
        watch.Stop();
        var overDuration = work.EntityCount > 0
            && _transitionOptions?.MaxDuration is { } maxDuration
            && watch.Elapsed > maxDuration;
        return Result<DynamicRegionUpdate>.Success(new DynamicRegionUpdate(
            loaded.Count, removed.Count, Store.Count, _archiveStore.Count,
            Store.With<WorldRegion>().ToArray())
        {
            Duration = watch.Elapsed,
            EstimatedDuration = budget.Value.EstimatedDuration,
            BudgetExceeded = overDuration,
            SupersededPendingTransition = supersededPending,
        });
    }

    private static bool HasCanonicalOrder(
        IReadOnlyList<EntityId> activeOrder,
        IReadOnlyList<EntityId> archiveOrder,
        EntityStore store)
    {
        var activeIndex = 0;
        foreach (var id in archiveOrder)
        {
            if (!store.Contains(id))
                continue;
            if (activeIndex >= activeOrder.Count || activeOrder[activeIndex] != id)
                return false;
            activeIndex++;
        }
        return activeIndex == activeOrder.Count;
    }

    private static bool HasSameOrder(
        IReadOnlyList<EntityId> left, IReadOnlyList<EntityId> right)
    {
        if (left.Count != right.Count)
            return false;
        for (var index = 0; index < left.Count; index++)
        {
            if (left[index] != right[index])
                return false;
        }
        return true;
    }

    private bool HasSameActiveProjection(IReadOnlyList<EntityId> activeOrder)
    {
        var activeIndex = 0;
        foreach (var id in _order)
        {
            if (_unloaded.Contains(id))
                continue;
            if (activeIndex >= activeOrder.Count || activeOrder[activeIndex] != id)
                return false;
            activeIndex++;
        }
        return activeIndex == activeOrder.Count;
    }

    private Result<TransitionBudgetCheck> CheckTransitionBudget(
        DynamicRegionTransitionWork work)
    {
        if (_transitionOptions is not { } options || work.EntityCount == 0)
            return Result<TransitionBudgetCheck>.Success(
                new TransitionBudgetCheck(null, false));

        if (options.MaxEntities is { } maxEntities
            && work.EntityCount > maxEntities)
        {
            return Result<TransitionBudgetCheck>.Success(
                new TransitionBudgetCheck(null, true));
        }

        if (options.MaxDuration is not { } maxDuration)
            return Result<TransitionBudgetCheck>.Success(
                new TransitionBudgetCheck(null, false));

        TimeSpan estimated;
        try
        {
            estimated = options.EstimateDuration!(work);
        }
        catch (Exception exception)
        {
            return Result<TransitionBudgetCheck>.Failure(Error.FromException(
                "world.dynamic_transition_budget_failed",
                "The dynamic transition budget estimator failed.",
                ErrorSeverity.Error, exception));
        }

        if (estimated < TimeSpan.Zero)
        {
            return Result<TransitionBudgetCheck>.Failure(new Error(
                "world.dynamic_transition_budget_invalid",
                "The dynamic transition budget estimator returned a negative duration.",
                ErrorSeverity.Error));
        }

        return Result<TransitionBudgetCheck>.Success(
            new TransitionBudgetCheck(estimated, estimated > maxDuration));
    }

    private sealed record TransitionRequestKey(
        EntityId? FocusId, WorldPosition? FocusPoint, bool IncludeFocusLocation);

    private sealed record TransitionBudgetCheck(
        TimeSpan? EstimatedDuration, bool Deferred);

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
        if (_hasRawArchiveCapture
            && ReferenceEquals(_rawArchiveStore, _archiveStore)
            && _rawArchiveVersion == _archiveStore.StateVersion)
        {
            return _rawArchiveCapture;
        }

        var raw = _archiveSystem.CaptureRawState();
        _rawArchiveStore = _archiveStore;
        _rawArchiveVersion = _archiveStore.StateVersion;
        _rawArchiveCapture = raw;
        _hasRawArchiveCapture = true;
        return raw;
    }

    /// <summary>Encodes a raw archive capture off the session lock.</summary>
    public string EncodeState(object raw)
        => _activeSystem.EncodeState(raw);

    /// <summary>JSON of the complete archive, including frozen entities.</summary>
    public string? CaptureState()
    {
        var synchronized = SynchronizeArchive();
        if (synchronized.IsFailure)
            throw new InvalidOperationException(
                $"The dynamic archive could not be captured: "
                + $"{synchronized.Error?.Code} - {synchronized.Error?.Message}");

        if (_hasCompleteJson
            && ReferenceEquals(_completeJsonStore, _archiveStore)
            && _completeJsonVersion == _archiveStore.StateVersion)
        {
            return _completeJson;
        }

        var raw = CaptureRawState();
        var encoded = raw is null ? null : EncodeState(raw);
        _completeJsonStore = _archiveStore;
        _completeJsonVersion = _archiveStore.StateVersion;
        _completeJson = encoded;
        _hasCompleteJson = true;
        return encoded;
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

        var focusId = _focusProvider?.Invoke() ?? _focus;
        var focusPoint = Interest.FocusPoint(Store, focusId);
        if (_hasActiveJson
            && ReferenceEquals(_activeJsonStore, _archiveStore)
            && _activeJsonVersion == _archiveStore.StateVersion
            && _activeJsonFocusId == focusId
            && _activeJsonFocusPoint == focusPoint)
        {
            return Result<string>.Success(_activeJson!);
        }

        var captured = GetArchiveCapture();
        if (captured.IsFailure)
            return Result<string>.Failure(captured.Error!);

        var planned = PlanArchive(captured.Value, focusId, focusPoint,
            includeFocusLocation: true);
        if (planned.IsFailure)
            return Result<string>.Failure(planned.Error!);

        var encoded = _archiveSystem.EncodeSelectedState(
            captured.Value, planned.Value.EntityIds);
        if (encoded.IsSuccess)
        {
            _activeJsonStore = _archiveStore;
            _activeJsonVersion = _archiveStore.StateVersion;
            _activeJsonFocusId = focusId;
            _activeJsonFocusPoint = focusPoint;
            _activeJson = encoded.Value;
            _hasActiveJson = true;
        }
        return encoded;
    }

    /// <summary>
    /// Reads the projection state of every currently known resource node. Pending
    /// states preview the configured focus plan, or the focus of a deferred atomic
    /// transition; they are not persisted components and do not change harvesting
    /// or regrowth rules. As with the other capture reads, archive reconciliation
    /// copies active writes but never changes the active store or resource quantities.
    /// The complete read enumerates both stores and is intended for diagnostics,
    /// not per-frame use at large populations.
    /// </summary>
    public Result<IReadOnlyDictionary<EntityId, ResourceNodeProjectionState>>
        GetResourceNodeProjectionStates()
        => ReadResourceNodeProjectionStates();

    /// <summary>
    /// Reads one resource node's projection state with direct component lookups,
    /// without the additional enumeration of the ResourceNode component sets.
    /// An unknown or depleted node is reported as
    /// <see cref="ResourceNodeProjectionState.Missing"/>.
    /// </summary>
    public Result<ResourceNodeProjectionState> GetResourceNodeProjectionState(EntityId node)
    {
        var planned = GetResourceNodeProjectionPlan();
        if (planned.IsFailure)
            return Result<ResourceNodeProjectionState>.Failure(planned.Error!);
        var inActive = Store.Get<ResourceNode>(node).IsSuccess;
        var inArchive = _archiveStore.Get<ResourceNode>(node).IsSuccess;
        return Result<ResourceNodeProjectionState>.Success(ProjectionState(
            inActive, inArchive, planned.Value.EntityIds.Contains(node)));
    }

    private Result<IReadOnlyDictionary<EntityId, ResourceNodeProjectionState>>
        ReadResourceNodeProjectionStates()
    {
        var planned = GetResourceNodeProjectionPlan();
        if (planned.IsFailure)
            return Result<IReadOnlyDictionary<EntityId, ResourceNodeProjectionState>>.Failure(
                planned.Error!);

        var active = Store.With<ResourceNode>().ToHashSet();
        var archived = _archiveStore.With<ResourceNode>().ToHashSet();
        var desired = planned.Value.EntityIds;
        var states = new Dictionary<EntityId, ResourceNodeProjectionState>();
        foreach (var id in active.Union(archived))
        {
            states[id] = ProjectionState(
                active.Contains(id), archived.Contains(id), desired.Contains(id));
        }

        return Result<IReadOnlyDictionary<EntityId, ResourceNodeProjectionState>>.Success(states);
    }

    private Result<DynamicRegionPlan> GetResourceNodeProjectionPlan()
    {
        var synchronized = SynchronizeArchive();
        if (synchronized.IsFailure)
            return Result<DynamicRegionPlan>.Failure(synchronized.Error!);

        // A deferred request owns the focus of the atomic transition that is
        // still waiting. In particular, Update(WorldPosition) may use an
        // explicit point which is not the focus entity's stored location.
        var deferred = _deferredTransition;
        var focusId = deferred?.FocusId ?? _focusProvider?.Invoke() ?? _focus;
        var focusPoint = deferred?.FocusPoint
            ?? Interest.FocusPoint(Store, focusId);
        var includeFocusLocation = deferred?.IncludeFocusLocation ?? true;
        var captured = GetArchiveCapture();
        if (captured.IsFailure)
            return Result<DynamicRegionPlan>.Failure(captured.Error!);
        return PlanArchive(captured.Value, focusId, focusPoint, includeFocusLocation);
    }

    private static ResourceNodeProjectionState ProjectionState(
        bool inActive, bool inArchive, bool selected)
        => (inActive, inArchive, selected) switch
        {
            (true, _, true) => ResourceNodeProjectionState.Active,
            (true, _, false) => ResourceNodeProjectionState.PendingUnload,
            (false, true, true) => ResourceNodeProjectionState.PendingLoad,
            (false, true, false) => ResourceNodeProjectionState.Archived,
            _ => ResourceNodeProjectionState.Missing,
        };

    /// <summary>
    /// Encodes the dependency closure of one region from the complete archive,
    /// independently of the current focus and active projection. The resulting
    /// JSON fragment has the ordinary entity-store shape and can be restored
    /// selectively. The active projection is not changed.
    /// </summary>
    public Result<string> CaptureRegionState(EntityId regionId)
    {
        var synchronized = SynchronizeArchive();
        if (synchronized.IsFailure)
            return Result<string>.Failure(synchronized.Error!);

        var captured = GetArchiveCapture();
        if (captured.IsFailure)
            return Result<string>.Failure(captured.Error!);

        var region = WorldRegionRestore.PlanRegions(captured.Value, [regionId]);
        if (region.IsFailure)
            return Result<string>.Failure(region.Error!);

        return _archiveSystem.EncodeSelectedState(captured.Value, region.Value);
    }

    /// <summary>
    /// Restores a complete entity capture into both stores. The active store is
    /// initially full, so the first projection can use the restored player
    /// location; the host may then call <see cref="Update()"/> to freeze distant
    /// regions. As with EntityStoreSystem, both stores must be empty beforehand.
    /// </summary>
    public Result RestoreState(string? state)
    {
        InvalidatePreparation();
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
        // A restore replaces the complete world. Deferred work and diagnostics
        // from the previous archive must not leak into the next projection.
        _deferredTransition = null;
        LastPreparedApplicationThreadId = 0;
        // A restored store is a new archive instance and its version counter
        // starts at zero. Force one full reconciliation rather than comparing
        // only numeric cursors with the previous archive.
        _archiveSynchronized = false;
        _synchronizedActiveVersion = -1;
        _synchronizedArchiveVersion = -1;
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
        if (_archiveSynchronized
            && ReferenceEquals(_synchronizedArchiveStore, _archiveStore)
            && _synchronizedActiveVersion == Store.StateVersion
            && _synchronizedArchiveVersion == _archiveStore.StateVersion)
        {
            return Result.Success();
        }

        var activeChanges = Store.ChangesSince(
            _synchronizedActiveVersion, out var activeComplete);
        var archiveChanges = _archiveStore.ChangesSince(
            _synchronizedArchiveVersion, out var archiveComplete);
        var changedIds = new HashSet<EntityId>();
        var compareAllEntities = !_archiveSynchronized
            || !activeComplete || !archiveComplete;
        var fullSynchronization = compareAllEntities;
        if (!compareAllEntities)
        {
            void Collect(IReadOnlyCollection<EntityStore.Change> changes)
            {
                foreach (var change in changes)
                {
                    if (change.Kind == EntityStore.ChangeKind.OrderChanged)
                    {
                        fullSynchronization = true;
                        continue;
                    }
                    if (change.Id is not { } id)
                    {
                        fullSynchronization = true;
                        compareAllEntities = true;
                        continue;
                    }
                    changedIds.Add(id);
                    if (change.Kind != EntityStore.ChangeKind.EntityUpdated)
                        fullSynchronization = true;
                }
            }

            Collect(activeChanges);
            Collect(archiveChanges);
            if (changedIds.Count == 0)
                fullSynchronization = true;
        }
        if (!fullSynchronization)
        {
            foreach (var id in changedIds)
            {
                if (Store.Contains(id) && !_archiveStore.Contains(id))
                {
                    fullSynchronization = true;
                    break;
                }
            }
        }
        if (!fullSynchronization)
            return SynchronizeComponents(changedIds);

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

        var orderedSet = ordered.ToHashSet();
        var removeIds = new List<EntityId>();
        foreach (var id in archiveIds)
        {
            if (!orderedSet.Contains(id))
                removeIds.Add(id);
        }

        // Frozen entities already have the desired values in the archive. Only
        // active entities can have changed since the previous synchronization.
        var updates = new List<(EntityInfo Info, IReadOnlyList<ComponentEntry> Components)>();
        foreach (var id in ordered)
        {
            if (!activeSet.Contains(id))
                continue;
            if (_archiveStore.Contains(id)
                && !compareAllEntities
                && !changedIds.Contains(id))
            {
                continue;
            }
            var info = Store.GetEntity(id);
            if (info.IsFailure)
                return Result.Failure(info.Error!);
            var components = Store.GetComponents(id);
            if (components.IsFailure)
                return Result.Failure(components.Error!);
            if (_archiveStore.Contains(id)
                && EntityEquals(_archiveStore, id, info.Value, components.Value))
            {
                continue;
            }
            updates.Add((info.Value, components.Value));
        }

        var synchronized = _archiveStore.ApplyEntityChanges(
            removeIds, updates, ordered);
        if (synchronized.IsFailure)
            return synchronized;

        _order = ordered;
        _unloaded = _archiveStore.All()
            .Where(id => !activeSet.Contains(id))
            .ToHashSet();
        MarkArchiveSynchronized();
        return Result.Success();
    }

    private Result SynchronizeComponents(HashSet<EntityId> changedIds)
    {
        var updates = new List<(EntityInfo Info, IReadOnlyList<ComponentEntry> Components)>();
        foreach (var id in changedIds)
        {
            // Archive-only changes belong to frozen entities and need no
            // active overwrite. Active-only ids trigger the full path above.
            if (!Store.Contains(id) || !_archiveStore.Contains(id))
                continue;
            var info = Store.GetEntity(id);
            if (info.IsFailure)
                return Result.Failure(info.Error!);
            var components = Store.GetComponents(id);
            if (components.IsFailure)
                return Result.Failure(components.Error!);
            if (EntityEquals(_archiveStore, id, info.Value, components.Value))
                continue;
            updates.Add((info.Value, components.Value));
        }

        var synchronized = _archiveStore.ApplyEntityChanges(
            [], updates, _archiveStore.All());
        if (synchronized.IsFailure)
            return synchronized;

        // Entity membership and creation order did not change on this path.
        MarkArchiveSynchronized();
        return Result.Success();
    }

    private Result<CapturedEntityStoreState> GetArchiveCapture()
    {
        if (_decodedArchiveCapture is not null
            && ReferenceEquals(_decodedArchiveStore, _archiveStore)
            && _decodedArchiveVersion == _archiveStore.StateVersion)
        {
            return Result<CapturedEntityStoreState>.Success(_decodedArchiveCapture);
        }

        var captured = _archiveSystem.CaptureDecodedState();
        if (captured.IsFailure)
            return captured;

        _decodedArchiveStore = _archiveStore;
        _decodedArchiveVersion = _archiveStore.StateVersion;
        _decodedArchiveCapture = captured.Value;
        return captured;
    }

    private Result<DynamicRegionPlan> PlanArchive(
        CapturedEntityStoreState capture,
        EntityId? focusId,
        WorldPosition? focusPoint,
        bool includeFocusLocation)
    {
        if (_planCache is not null
            && ReferenceEquals(_planArchiveStore, _archiveStore)
            && _planArchiveVersion == _archiveStore.StateVersion
            && _planFocusId == focusId
            && _planFocusPoint == focusPoint
            && _planIncludeFocusLocation == includeFocusLocation)
        {
            return Result<DynamicRegionPlan>.Success(_planCache);
        }

        var planned = DynamicRegionPlanner.Plan(
            _archiveStore, _codecs, capture,
            focusId, focusPoint, _radiusCells, includeFocusLocation);
        if (planned.IsFailure)
            return planned;

        _planArchiveStore = _archiveStore;
        _planArchiveVersion = _archiveStore.StateVersion;
        _planCache = planned.Value;
        _planFocusId = focusId;
        _planFocusPoint = focusPoint;
        _planIncludeFocusLocation = includeFocusLocation;
        return planned;
    }

    private void MarkArchiveSynchronized()
    {
        _archiveSynchronized = true;
        _synchronizedActiveVersion = Store.StateVersion;
        _synchronizedArchiveVersion = _archiveStore.StateVersion;
        _synchronizedArchiveStore = _archiveStore;
    }

    private static bool EntityEquals(
        EntityStore archive,
        EntityId id,
        EntityInfo info,
        IReadOnlyList<ComponentEntry> components)
    {
        var currentInfo = archive.GetEntity(id);
        if (currentInfo.IsFailure || currentInfo.Value != info)
            return false;
        var currentComponents = archive.GetComponents(id);
        if (currentComponents.IsFailure
            || currentComponents.Value.Length != components.Count)
        {
            return false;
        }

        foreach (var entry in components)
        {
            var found = false;
            foreach (var current in currentComponents.Value)
            {
                if (current.Type != entry.Type)
                    continue;
                // A different reference may be an equal record, but copying it
                // is safe; sharing a reference is safe only under the immutable
                // component contract and avoids needless writes.
                if (!ReferenceEquals(current.Value, entry.Value))
                    return false;
                found = true;
                break;
            }
            if (!found)
                return false;
        }
        return true;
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
