using Libert.Content;
using Libert.Core.Activities;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Activities;
using Libert.Simulation.Systems;

namespace Libert.Composition;

/// <summary>
/// Composition-root activity runtime. Requests are persisted as queue components;
/// due effects are applied explicitly through registered application ports.
/// The host explicitly registers this system; the Godot composition enables it
/// by default for fresh sessions and captures that support the runtime.
/// </summary>
public sealed class ActivityRuntime : ISimulationSystem
{
    public static readonly ContentId HarvestEffectId = ContentId.Parse("activity.harvest");
    public static readonly ContentId AssignJobEffectId = ContentId.Parse("activity.assign_job");
    public static readonly ContentId AddStockEffectId = ContentId.Parse("activity.add_stock");
    public static readonly ContentId DigEffectId = ContentId.Parse("activity.dig");
    public static readonly ContentId FellEffectId = ContentId.Parse("activity.fell");
    public static readonly ContentId SortEffectId = ContentId.Parse("activity.sort");
    public static readonly ContentId TransportEffectId = ContentId.Parse("activity.transport");

    private readonly EntityStore _store;
    private readonly ContentCatalog _catalog;
    private readonly DomainEventDispatcher? _events;
    private readonly Func<EntityStore, DeferredActivityEffectApplierRegistry> _applierFactory;

    public ActivityRuntime(
        EntityStore store,
        ContentCatalog catalog,
        DomainEventDispatcher? events = null,
        Func<EntityStore, DeferredActivityEffectApplierRegistry>? applierFactory = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _events = events;
        _applierFactory = applierFactory
            ?? (working => CreateDefaultRegistry(working, catalog));
    }

    public SystemDescriptor Descriptor { get; } = new(
        ContentId.Parse(ActivityRuntimeComposition.SystemId),
        contractVersion: 1,
        SimulationPhase.InteractionResolution,
        SystemPriority.Normal,
        interval: default,
        isCritical: false,
        allowMissingFromLegacyCapture: true);

    /// <summary>Last refused or failed application, for host diagnostics.</summary>
    public Error? LastError { get; private set; }

    public int PendingCount
    {
        get
        {
            var count = 0;
            foreach (var id in _store.With<DeferredActivityEffectQueue>())
            {
                var queue = _store.Get<DeferredActivityEffectQueue>(id);
                if (queue.IsSuccess && !queue.Value.Effects.IsDefaultOrEmpty)
                    count += queue.Value.Effects.Length;
            }
            return count;
        }
    }

    public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    /// <summary>Executes an activity immediately and publishes its facts.</summary>
    public ActivityResult ExecuteImmediate(ActivityContext context)
    {
        var result = ContentActivityExecutor.Execute(_store, _catalog, context);
        Publish(result.Events);
        return result;
    }

    /// <summary>
    /// Schedules one supported content activity. Even a zero delay does not run
    /// the activity in this call; the scheduler applies it on a later tick.
    /// </summary>
    public Result<DeferredActivityEffect> Schedule(
        ActivityContext context, SimulationDuration delay)
    {
        var due = DeferredActivityEffectSchedule.DueAt(context, delay);
        if (due.IsFailure)
            return Result<DeferredActivityEffect>.Failure(due.Error!);
        if (!ContentId.TryParse(context.Definition.Id.Value, out _)
            || !_store.Contains(context.Actor))
            return Result<DeferredActivityEffect>.Failure(MakeError(
                "activity.invalid_context", "L'activité ou son acteur est invalide."));

        try
        {
            var fetched = _catalog.Get(context.Definition.Id);
            if (fetched.IsFailure)
                return Result<DeferredActivityEffect>.Failure(fetched.Error!);
            if (fetched.Value.Category != ContentCategory.Activity)
                return Result<DeferredActivityEffect>.Failure(MakeError(
                    "activity.invalid_definition",
                    $"'{context.Definition.Id}' n'est pas une activité."));

            var parsed = ContentActivityDefinition.FromEntry(
                fetched.Value, _catalog.Version, _catalog);
            if (parsed.IsFailure)
                return Result<DeferredActivityEffect>.Failure(parsed.Error!);
            if (parsed.Value.Definition.Version != context.Definition.Version)
                return Result<DeferredActivityEffect>.Failure(MakeError(
                    "activity.version_mismatch",
                    $"L'activité '{context.Definition.Id}' attend la version "
                    + $"{parsed.Value.Definition.Version}, pas {context.Definition.Version}."));

            var effectId = parsed.Value.Action switch
            {
                ContentActivityAction.Harvest => HarvestEffectId,
                ContentActivityAction.AssignJob => AssignJobEffectId,
                ContentActivityAction.AddStock => AddStockEffectId,
                ContentActivityAction.Dig => DigEffectId,
                ContentActivityAction.Fell => FellEffectId,
                ContentActivityAction.Sort => SortEffectId,
                ContentActivityAction.Transport => TransportEffectId,
                _ => (ContentId?)null
            };
            if (effectId is not { } selectedEffectId)
                return Result<DeferredActivityEffect>.Failure(MakeError(
                    "activity.unsupported_action",
                    $"L'action de '{context.Definition.Id}' n'est pas prise en charge."));

            var effect = new DeferredActivityEffect(
                EventId.New(), 1, context, due.Value, Guid.NewGuid(), selectedEffectId);
            var queueResult = ReadQueue(_store, context.Actor);
            if (queueResult.IsFailure)
                return Result<DeferredActivityEffect>.Failure(queueResult.Error!);

            var updated = queueResult.Value.Add(effect);
            var valid = updated.Validate();
            if (valid.IsFailure)
                return Result<DeferredActivityEffect>.Failure(valid.Error!);

            var stored = WriteQueue(_store, context.Actor, updated);
            return stored.IsFailure
                ? Result<DeferredActivityEffect>.Failure(stored.Error!)
                : Result<DeferredActivityEffect>.Success(effect);
        }
        catch (Exception exception) when (exception is ArgumentException
            or InvalidOperationException or OverflowException or NullReferenceException)
        {
            return Result<DeferredActivityEffect>.Failure(Error.FromException(
                "activity.schedule_failed", "La planification de l'activité a échoué.",
                ErrorSeverity.Critical, exception));
        }
    }

    public SystemExecutionResult Execute(in SimulationStepContext context)
    {
        LastError = null;

        try
        {
            // Queue membership is cached by EntityStore. Reading only these
            // components avoids copying the whole store on ticks with no due
            // effect; the detached transaction remains the only mutation path.
            var queueOwners = _store.With<DeferredActivityEffectQueue>();
            if (queueOwners.Length == 0)
                return SystemExecutionResult.Completed();

            var initial = ReadBatch(_store, queueOwners, context);
            if (initial.IsFailure)
                return SystemExecutionResult.Failed(initial.Error!);
            if (initial.Value.Due.Count == 0)
                return SystemExecutionResult.Completed();

            var transaction = ContentActivityExecutor.StoreTransaction.Capture(_store);
            if (transaction.IsFailure)
                return SystemExecutionResult.Failed(transaction.Error!);

            // All due work happens on a detached store. The original store is
            // not touched until every due application and queue removal succeeds.
            var working = transaction.Value.Store;
            var workingQueueOwners = working.With<DeferredActivityEffectQueue>();
            if (workingQueueOwners.Length == 0)
                return SystemExecutionResult.Completed();

            var batch = ReadBatch(working, workingQueueOwners, context);
            if (batch.IsFailure)
                return SystemExecutionResult.Failed(batch.Error!);
            if (batch.Value.Due.Count == 0)
                return SystemExecutionResult.Completed();

            var registry = _applierFactory(working);
            if (registry is null)
                return SystemExecutionResult.Failed(MakeError(
                    "activity.applier_registry_missing",
                    "Le registre des applicateurs d'effets est absent."));

            // Resolve every application before the first working-store mutation.
            var applications = new List<DueApplication>(batch.Value.Due.Count);
            foreach (var effect in batch.Value.Due)
            {
                var resolved = registry.Resolve(effect.EffectId);
                if (resolved.IsFailure)
                {
                    LastError = resolved.Error;
                    return SystemExecutionResult.Failed(resolved.Error!);
                }
                applications.Add(new DueApplication(
                    effect, batch.Value.Owners[effect.Id], resolved.Value));
            }

            var events = new List<IDomainEvent>();
            foreach (var application in applications)
            {
                var result = DeferredActivityEffectApplication.Apply(
                    application.Effect, context.Instant, application.Applier);
                if (result.Status != ActivityResultStatus.Completed)
                {
                    // Discard the detached transaction: a business refusal,
                    // failure or cancellation leaves the original store and
                    // every pending queue exactly as they were.
                    LastError = result.Error ?? MakeError(
                        "activity.effect_application_failed", "L'application a échoué sans erreur.");
                    return SystemExecutionResult.Skipped();
                }

                var removed = RemoveEffect(
                    working, application.Owner, application.Effect.Id);
                if (removed.IsFailure)
                    return SystemExecutionResult.Failed(removed.Error!);
                events.AddRange(result.Events);
            }

            var committed = transaction.Value.Commit(_store);
            if (committed.IsFailure)
            {
                LastError = committed.Error;
                return SystemExecutionResult.Failed(committed.Error!);
            }

            // Publishing is deliberately after the atomic store transition.
            Publish(events);
            return SystemExecutionResult.Completed();
        }
        catch (Exception exception) when (exception is ArgumentException
            or InvalidOperationException or OverflowException or NullReferenceException)
        {
            return SystemExecutionResult.Failed(Error.FromException(
                "activity.runtime_failed", "Le runtime des activités a échoué.",
                ErrorSeverity.Critical, exception));
        }
    }

    private static Result<PendingBatch> ReadBatch(
        EntityStore store,
        IReadOnlyList<EntityId> queueOwners,
        in SimulationStepContext context)
    {
        // Only due effects need to be materialized and sorted. Future effects
        // still participate in identity validation through the owners map.
        var duePending = new List<PendingEffect>();
        var owners = new Dictionary<EventId, EntityId>();
        foreach (var owner in queueOwners)
        {
            var queueResult = store.Get<DeferredActivityEffectQueue>(owner);
            if (queueResult.IsFailure)
                return Result<PendingBatch>.Failure(queueResult.Error!);
            var valid = queueResult.Value.Validate();
            if (valid.IsFailure)
                return Result<PendingBatch>.Failure(valid.Error!);

            foreach (var effect in queueResult.Value.Effects)
            {
                if (effect.Context.Actor != owner
                    || effect.Context.SessionId != context.SessionId)
                {
                    return Result<PendingBatch>.Failure(MakeError(
                        "activities.queue_invalid",
                        $"L'effet '{effect.Id}' appartient à une autre entité ou session."));
                }
                if (!owners.TryAdd(effect.Id, owner))
                {
                    return Result<PendingBatch>.Failure(MakeError(
                        "activities.queue_duplicate_effect",
                        $"L'effet '{effect.Id}' apparaît dans plusieurs files."));
                }
                if (effect.DueAt.Ticks <= context.Instant.Ticks)
                    duePending.Add(new PendingEffect(owner, effect));
            }
        }

        var due = DeferredActivityEffectSchedule.GetDue(
            duePending.Select(entry => entry.Effect), context.Instant);
        if (due.IsFailure)
            return Result<PendingBatch>.Failure(due.Error!);
        return Result<PendingBatch>.Success(new PendingBatch(owners, due.Value));
    }

    private static DeferredActivityEffectApplierRegistry CreateDefaultRegistry(
        EntityStore store, ContentCatalog catalog)
    {
        var registry = new DeferredActivityEffectApplierRegistry();
        Register(registry, HarvestEffectId,
            new ContentEffectApplier(store, catalog, ContentActivityAction.Harvest));
        Register(registry, AssignJobEffectId,
            new ContentEffectApplier(store, catalog, ContentActivityAction.AssignJob));
        Register(registry, AddStockEffectId,
            new ContentEffectApplier(store, catalog, ContentActivityAction.AddStock));
        Register(registry, DigEffectId,
            new ContentEffectApplier(store, catalog, ContentActivityAction.Dig));
        Register(registry, FellEffectId,
            new ContentEffectApplier(store, catalog, ContentActivityAction.Fell));
        Register(registry, SortEffectId,
            new ContentEffectApplier(store, catalog, ContentActivityAction.Sort));
        Register(registry, TransportEffectId,
            new ContentEffectApplier(store, catalog, ContentActivityAction.Transport));
        return registry;
    }

    private static void Register(
        DeferredActivityEffectApplierRegistry registry,
        ContentId effectId,
        IDeferredActivityEffectApplier applier)
    {
        var registered = registry.Register(effectId, applier);
        if (registered.IsFailure)
            throw new InvalidOperationException(registered.Error?.Message);
    }

    private static Result<DeferredActivityEffectQueue> ReadQueue(
        EntityStore store, EntityId actor)
    {
        var existing = store.Get<DeferredActivityEffectQueue>(actor);
        if (existing.IsSuccess)
            return Result<DeferredActivityEffectQueue>.Success(existing.Value);
        if (existing.Error?.Code != "entity.component_missing")
            return Result<DeferredActivityEffectQueue>.Failure(existing.Error!);
        return Result<DeferredActivityEffectQueue>.Success(DeferredActivityEffectQueue.Empty);
    }

    private static Result WriteQueue(
        EntityStore store, EntityId actor, DeferredActivityEffectQueue queue)
    {
        var valid = queue.Validate();
        if (valid.IsFailure)
            return valid;

        var existing = store.Get<DeferredActivityEffectQueue>(actor);
        if (existing.IsSuccess)
            return store.Set(actor, queue);
        if (existing.Error?.Code == "entity.component_missing")
            return store.Add(actor, queue);
        return Result.Failure(existing.Error!);
    }

    private static Result RemoveEffect(
        EntityStore store, EntityId owner, EventId effectId)
    {
        var queueResult = store.Get<DeferredActivityEffectQueue>(owner);
        if (queueResult.IsFailure)
            return Result.Failure(queueResult.Error!);
        var queue = queueResult.Value;
        var updated = queue.Remove(effectId);
        if (updated.Effects.Length == queue.Effects.Length)
            return Result.Failure(MakeError("activities.queue_invalid",
                $"L'effet '{effectId}' est absent de la file de '{owner}'."));
        return store.Set(owner, updated);
    }

    private void Publish(IReadOnlyList<IDomainEvent> events)
    {
        if (_events is null)
            return;
        foreach (var domainEvent in events)
            _events.Publish(domainEvent);
    }

    private static Error MakeError(string code, string message)
        => new(code, message, ErrorSeverity.Error);

    private sealed record PendingEffect(EntityId Owner, DeferredActivityEffect Effect);

    private sealed record PendingBatch(
        IReadOnlyDictionary<EventId, EntityId> Owners,
        IReadOnlyList<DeferredActivityEffect> Due);

    private sealed record DueApplication(
        DeferredActivityEffect Effect,
        EntityId Owner,
        IDeferredActivityEffectApplier Applier);

    private sealed class ContentEffectApplier : IDeferredActivityEffectApplier
    {
        private readonly EntityStore _store;
        private readonly ContentCatalog _catalog;
        private readonly ContentActivityAction _expectedAction;

        public ContentEffectApplier(
            EntityStore store, ContentCatalog catalog, ContentActivityAction expectedAction)
        {
            _store = store;
            _catalog = catalog;
            _expectedAction = expectedAction;
        }

        public ActivityResult Apply(
            DeferredActivityEffect effect,
            SimulationInstant appliedAt,
            CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
                return ActivityResult.Refused(MakeError("activity.effect_cancelled",
                    "L'application de l'effet différé a été annulée."));

            var fetched = _catalog.Get(effect.Context.Definition.Id);
            if (fetched.IsFailure)
                return ActivityResult.Refused(fetched.Error!);
            var parsed = ContentActivityDefinition.FromEntry(
                fetched.Value, _catalog.Version, _catalog);
            if (parsed.IsFailure)
                return ActivityResult.Refused(parsed.Error!);
            if (parsed.Value.Action != _expectedAction)
                return ActivityResult.Refused(MakeError("activity.unsupported_action",
                    "L'effet différé ne correspond pas à l'action de l'activité."));

            var context = new ActivityContext(
                effect.Context.Definition, effect.Context.SessionId,
                effect.Context.Actor, appliedAt, effect.Context.Target);
            return ContentActivityExecutor.Execute(
                _store, _catalog, context, effect.CorrelationId);
        }
    }
}
