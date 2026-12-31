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
/// Opt-in executor for the explicitly supported content activity subset. It is
/// deliberately not registered in a session by default. Every invocation is
/// validated before mutation and is rolled back if an operation or an exception
/// leaves a partial write.
/// </summary>
public static class ContentActivityExecutor
{
    public static ActivityResult Execute(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context)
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
                ContentActivityAction.Harvest => Harvest(store, catalog, context, definition),
                ContentActivityAction.AssignJob => AssignJob(store, catalog, context, definition),
                ContentActivityAction.AddStock => AddStock(store, catalog, context, definition),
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
        ContentActivityDefinition definition)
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

        return ExecuteTransactional(store, context, definition, () =>
        {
            var taken = Harvesting.Take(store, context.Actor, target, definition.Quantity);
            return taken.IsSuccess
                ? Result.Success()
                : Result.Failure(taken.Error!);
        });
    }

    private static ActivityResult AssignJob(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        ContentActivityDefinition definition)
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

        return ExecuteTransactional(store, context, definition,
            () => Jobs.Assign(store, context.Actor, jobId, context.Instant));
    }

    private static ActivityResult AddStock(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        ContentActivityDefinition definition)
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

        return ExecuteTransactional(store, context, definition,
            () => Stocks.Add(store, context.Actor, resource, definition.Quantity));
    }

    private static ActivityResult ExecuteTransactional(
        EntityStore store,
        ActivityContext context,
        ContentActivityDefinition definition,
        Func<Result> operation)
    {
        var snapshot = StoreSnapshot.Capture(store);
        if (snapshot.IsFailure)
            return ActivityResult.Failed(snapshot.Error!);

        try
        {
            var outcome = operation();
            if (outcome.IsSuccess)
            {
                return ActivityResult.Completed(new IDomainEvent[]
                {
                    ContentActivityEvents.Executed(context, definition)
                });
            }

            var rollback = snapshot.Value.Restore(store);
            return rollback.IsFailure
                ? ActivityResult.Failed(Error.Combine(
                    "activity.rollback_failed",
                    "L'opération et son rollback ont échoué.",
                    ErrorSeverity.Critical,
                    new[] { outcome.Error!, rollback.Error! }))
                : Refused(outcome.Error!);
        }
        catch (Exception exception)
        {
            var error = Error.FromException(
                "activity.execution_failed", "L'exécution de l'activité a échoué.",
                ErrorSeverity.Critical, exception);
            var rollback = snapshot.Value.Restore(store);
            return rollback.IsFailure
                ? ActivityResult.Failed(Error.Combine(
                    "activity.rollback_failed",
                    "L'exécution et son rollback ont échoué.",
                    ErrorSeverity.Critical,
                    new[] { error, rollback.Error! }))
                : ActivityResult.Failed(error);
        }
    }

    private static ActivityResult Refused(Error error)
        => ActivityResult.Refused(error);

    private static ActivityResult Refused(string code, string message)
        => Refused(MakeError(code, message));

    private static Error MakeError(string code, string message)
        => new(code, message, ErrorSeverity.Error);

    /// <summary>A complete store snapshot used only by the opt-in executor.</summary>
    private sealed class StoreSnapshot
    {
        private readonly ImmutableArray<EntitySnapshot> _entities;

        private StoreSnapshot(ImmutableArray<EntitySnapshot> entities)
            => _entities = entities;

        private sealed record EntitySnapshot(
            EntityInfo Info,
            ImmutableArray<ComponentEntry> Components);

        public static Result<StoreSnapshot> Capture(EntityStore store)
        {
            try
            {
                var entities = ImmutableArray.CreateBuilder<EntitySnapshot>();
                foreach (var id in store.All())
                {
                    var info = store.GetEntity(id);
                    if (info.IsFailure)
                        return Result<StoreSnapshot>.Failure(info.Error!);
                    var components = store.GetComponents(id);
                    if (components.IsFailure)
                        return Result<StoreSnapshot>.Failure(components.Error!);
                    entities.Add(new EntitySnapshot(info.Value, components.Value));
                }
                return Result<StoreSnapshot>.Success(
                    new StoreSnapshot(entities.ToImmutable()));
            }
            catch (Exception exception)
            {
                return Result<StoreSnapshot>.Failure(Error.FromException(
                    "activity.snapshot_failed", "La snapshot du store a échoué.",
                    ErrorSeverity.Critical, exception));
            }
        }

        public Result Restore(EntityStore store)
        {
            try
            {
                foreach (var id in store.All())
                {
                    var removed = store.Remove(id);
                    if (removed.IsFailure)
                        return removed;
                }

                foreach (var entity in _entities)
                {
                    var added = store.AddEntity(
                        entity.Info.Id, entity.Info.DefinitionId, entity.Info.DefinitionVersion);
                    if (added.IsFailure)
                        return Result.Failure(added.Error!);
                    foreach (var component in entity.Components)
                    {
                        var restored = store.AddComponent(
                            entity.Info.Id, component.Type, component.Value);
                        if (restored.IsFailure)
                            return restored;
                    }
                }
                return Result.Success();
            }
            catch (Exception exception)
            {
                return Result.Failure(Error.FromException(
                    "activity.rollback_failed", "La restauration du store a échoué.",
                    ErrorSeverity.Critical, exception));
            }
        }
    }
}
