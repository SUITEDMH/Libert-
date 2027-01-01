using System.Collections.Immutable;
using Libert.Characters;
using Libert.Content;
using Libert.Economy;
using Libert.Core.Activities;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Composition;

/// <summary>
/// Executor for the explicitly supported content activity subset. It is invoked
/// by ActivityRuntime, whose registration belongs to host composition. Every
/// invocation is validated on a detached store and committed in one atomic store transition;
/// a refused or failed invocation leaves the original store untouched.
/// </summary>
public static class ContentActivityExecutor
{
    public static ActivityResult Execute(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context)
        => Execute(store, catalog, context, correlationId: null);

    internal static ActivityResult Execute(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        Guid? correlationId)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(catalog);

        try
        {
            var fetched = catalog.Get(context.Definition.Id);
            if (fetched.IsFailure)
                return Refused(fetched.Error!);
            if (fetched.Value.Category != ContentCategory.Activity)
                return Refused(MakeError("activity.invalid_definition",
                    $"'{context.Definition.Id}' n'est pas une activité."));

            var parsed = ContentActivityDefinition.FromEntry(
                fetched.Value, catalog.Version, catalog);
            if (parsed.IsFailure)
                return Refused(parsed.Error!);
            var definition = parsed.Value;
            if (definition.Definition.Version != context.Definition.Version)
                return Refused(MakeError("activity.version_mismatch",
                    $"L'activité '{context.Definition.Id}' attend la version "
                    + $"{definition.Definition.Version}, pas {context.Definition.Version}."));
            if (!store.Contains(context.Actor))
                return Refused(MakeError("entity.unknown",
                    $"L'acteur '{context.Actor}' n'existe pas."));

            return definition.Action switch
            {
                ContentActivityAction.Harvest => Harvest(store, catalog, context, definition, correlationId),
                ContentActivityAction.AssignJob => AssignJob(store, catalog, context, definition, correlationId),
                ContentActivityAction.AddStock => AddStock(store, catalog, context, definition, correlationId),
                _ => Refused(MakeError("activity.unsupported_action",
                    $"L'action de '{context.Definition.Id}' n'est pas prise en charge."))
            };
        }
        catch (Exception exception)
        {
            return ActivityResult.Failed(Error.FromException(
                "activity.execution_failed", "L'exécution de l'activité a échoué.",
                ErrorSeverity.Critical, exception));
        }
    }

    private static ActivityResult Harvest(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid? correlationId)
    {
        if (context.Target is not { } target)
            return Refused(MakeError("activity.target_required",
                "Une activité harvest exige une cible."));
        if (target == context.Actor)
            return Refused(MakeError("economy.self_harvest",
                "Un acteur ne peut pas se récolter lui-même."));
        if (!store.Contains(target))
            return Refused(MakeError("entity.unknown",
                $"La cible '{target}' n'existe pas."));

        var node = store.Get<ResourceNode>(target);
        if (node.IsFailure)
            return Refused(node.Error!);
        if (definition.Resource is not { } resource
            || node.Value.Item != resource)
            return Refused(MakeError("activity.resource_mismatch",
                $"Le gisement ne produit pas '{definition.Resource}'."));
        if (node.Value.Quantity < definition.Quantity)
            return Refused(MakeError("economy.depleted",
                $"Il ne reste que {node.Value.Quantity} unité(s) sur la cible."));

        var occupation = store.Get<Occupation>(context.Actor);
        if (occupation.IsFailure)
            return Refused(MakeError("activity.job_required",
                "Une récolte exige d'abord un métier assigné."));
        var jobEntry = catalog.Get(occupation.Value.Job);
        if (jobEntry.IsFailure || jobEntry.Value.Category != ContentCategory.Job)
            return Refused(MakeError("activity.job_unknown",
                $"Le métier '{occupation.Value.Job}' est absent du catalogue."));
        var job = ContentJobDefinition.FromEntry(jobEntry.Value, catalog.Version, catalog);
        if (job.IsFailure)
            return Refused(job.Error!);
        if (job.Value.Produces != resource)
            return Refused(MakeError("activity.production_mismatch",
                $"Le métier '{occupation.Value.Job}' ne produit pas '{resource}'."));

        return ExecuteTransactional(store, context, definition, correlationId, transactionStore =>
        {
            var taken = Harvesting.Take(transactionStore, context.Actor, target, definition.Quantity);
            if (taken.IsFailure)
                return Result.Failure(taken.Error!);
            var career = CareerProgression.CompleteWork(
                transactionStore, context.Actor, job.Value);
            return career.IsSuccess
                ? Result.Success()
                : Result.Failure(career.Error!);
        });
    }

    private static ActivityResult AssignJob(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid? correlationId)
    {
        if (definition.Job is not { } jobId)
            return Refused(MakeError("activity.job_required",
                "L'activité assign_job doit déclarer un métier."));
        var jobEntry = catalog.Get(jobId);
        if (jobEntry.IsFailure || jobEntry.Value.Category != ContentCategory.Job)
            return Refused(MakeError("activity.job_unknown",
                $"Le métier '{jobId}' est absent du catalogue."));
        var job = ContentJobDefinition.FromEntry(jobEntry.Value, catalog.Version, catalog);
        if (job.IsFailure)
            return Refused(job.Error!);

        var identity = store.Get<CharacterIdentity>(context.Actor);
        if (identity.IsFailure)
            return Refused(MakeError("job.not_a_character",
                $"'{context.Actor}' n'est pas un personnage."));
        if (context.Instant.Ticks < identity.Value.BornAt.Ticks)
            return Refused(MakeError("history.before_birth",
                "Une affectation de métier ne peut pas précéder la naissance."));

        return ExecuteTransactional(store, context, definition, correlationId,
            transactionStore => Jobs.Assign(
                transactionStore, context.Actor, jobId, context.Instant));
    }

    private static ActivityResult AddStock(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid? correlationId)
    {
        if (definition.Resource is not { } resource)
            return Refused(MakeError("activity.resource_required",
                "L'activité add_stock doit déclarer une ressource."));
        var resourceEntry = catalog.Get(resource);
        if (resourceEntry.IsFailure || resourceEntry.Value.Category != ContentCategory.Item)
            return Refused(MakeError("activity.resource_unknown",
                $"La ressource '{resource}' est absente ou n'est pas un objet."));

        var current = Stocks.Quantity(store, context.Actor, resource);
        if (current.IsFailure)
            return Refused(current.Error!);
        if (current.Value > long.MaxValue - definition.Quantity)
            return Refused(MakeError("economy.quantity_overflow",
                "Le stock déborderait la capacité d'un entier long."));

        return ExecuteTransactional(store, context, definition, correlationId,
            transactionStore => Stocks.Add(
                transactionStore, context.Actor, resource, definition.Quantity));
    }

    private static ActivityResult ExecuteTransactional(
        EntityStore store,
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid? correlationId,
        Func<EntityStore, Result> operation)
    {
        var transaction = StoreTransaction.Capture(store);
        if (transaction.IsFailure)
            return ActivityResult.Failed(transaction.Error!);

        try
        {
            // The supported operations replace immutable components. Running
            // them on a detached store keeps the original untouched when an
            // operation refuses or throws halfway through its writes.
            var outcome = operation(transaction.Value.Store);
            if (outcome.IsFailure)
                return Refused(outcome.Error!);

            var completed = ActivityResult.Completed(new IDomainEvent[]
            {
                ContentActivityEvents.Executed(context, definition, correlationId)
            });
            var committed = transaction.Value.Commit(store);
            return committed.IsFailure
                ? ActivityResult.Failed(Error.Combine(
                    "activity.commit_failed",
                    "La validation atomique des changements a échoué.",
                    ErrorSeverity.Critical, committed.Error!))
                : completed;
        }
        catch (Exception exception)
        {
            return ActivityResult.Failed(Error.FromException(
                "activity.execution_failed", "L'exécution de l'activité a échoué.",
                ErrorSeverity.Critical, exception));
        }
    }

    private static ActivityResult Refused(Error error)
        => ActivityResult.Refused(error);

    private static ActivityResult Refused(string code, string message)
        => Refused(MakeError(code, message));

    private static Error MakeError(string code, string message)
        => new(code, message, ErrorSeverity.Error);

    /// <summary>
    /// A detached store used to validate an activity before one atomic commit.
    /// The original snapshot is retained only to avoid emitting updates for
    /// entities whose information and components did not change.
    /// </summary>
    internal sealed class StoreTransaction
    {
        private readonly EntityStore _store;
        private readonly ImmutableArray<EntitySnapshot> _before;

        private StoreTransaction(
            EntityStore store,
            ImmutableArray<EntitySnapshot> before)
        {
            _store = store;
            _before = before;
        }

        public EntityStore Store => _store;

        private sealed record EntitySnapshot(
            EntityInfo Info,
            ImmutableArray<ComponentEntry> Components);

        public static Result<StoreTransaction> Capture(EntityStore store)
        {
            try
            {
                var working = new EntityStore();
                var entities = ImmutableArray.CreateBuilder<EntitySnapshot>();
                foreach (var id in store.All())
                {
                    var info = store.GetEntity(id);
                    if (info.IsFailure)
                        return Result<StoreTransaction>.Failure(info.Error!);
                    var components = store.GetComponents(id);
                    if (components.IsFailure)
                        return Result<StoreTransaction>.Failure(components.Error!);
                    entities.Add(new EntitySnapshot(info.Value, components.Value));

                    var added = working.AddEntity(
                        info.Value.Id, info.Value.DefinitionId, info.Value.DefinitionVersion);
                    if (added.IsFailure)
                        return Result<StoreTransaction>.Failure(added.Error!);
                    foreach (var component in components.Value)
                    {
                        var restored = working.AddComponent(
                            id, component.Type, component.Value);
                        if (restored.IsFailure)
                            return Result<StoreTransaction>.Failure(restored.Error!);
                    }
                }
                return Result<StoreTransaction>.Success(
                    new StoreTransaction(working, entities.ToImmutable()));
            }
            catch (Exception exception)
            {
                return Result<StoreTransaction>.Failure(Error.FromException(
                    "activity.snapshot_failed", "La copie du store a échoué.",
                    ErrorSeverity.Critical, exception));
            }
        }

        public Result Commit(EntityStore target)
        {
            try
            {
                var beforeById = _before.ToDictionary(entity => entity.Info.Id);
                var removals = _before
                    .Select(entity => entity.Info.Id)
                    .Where(id => !_store.Contains(id))
                    .ToArray();
                var updates = new List<(
                    EntityInfo Info,
                    IReadOnlyList<ComponentEntry> Components)>();

                foreach (var id in _store.All())
                {
                    var info = _store.GetEntity(id);
                    if (info.IsFailure)
                        return Result.Failure(info.Error!);
                    var components = _store.GetComponents(id);
                    if (components.IsFailure)
                        return Result.Failure(components.Error!);

                    if (!beforeById.TryGetValue(id, out var before)
                        || before.Info != info.Value
                        || !ComponentsEqual(before.Components, components.Value))
                    {
                        updates.Add((info.Value, components.Value));
                    }
                }

                return target.ApplyEntityChanges(removals, updates, _store.All());
            }
            catch (Exception exception)
            {
                return Result.Failure(Error.FromException(
                    "activity.commit_failed", "Le commit atomique du store a échoué.",
                    ErrorSeverity.Critical, exception));
            }
        }

        private static bool ComponentsEqual(
            ImmutableArray<ComponentEntry> left,
            ImmutableArray<ComponentEntry> right)
        {
            if (left.Length != right.Length)
                return false;

            foreach (var entry in left)
            {
                var found = false;
                foreach (var candidate in right)
                {
                    if (candidate.Type != entry.Type)
                        continue;
                    found = true;
                    if (!object.Equals(entry.Value, candidate.Value))
                        return false;
                    break;
                }
                if (!found)
                    return false;
            }
            return true;
        }
    }
}
