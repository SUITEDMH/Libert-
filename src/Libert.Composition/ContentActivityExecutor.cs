using System.Buffers.Binary;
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
using Libert.World;
using Libert.Simulation.Randomness;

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
        => Execute(store, catalog, context, correlationId: null, sessionSeed: null);

    internal static ActivityResult Execute(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        Guid? correlationId,
        ulong? sessionSeed = null)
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

            // One attempt owns one correlation id and one pure random seed.
            // Deferred effects supply both from their persisted queue entry;
            // immediate calls generate the id once and share it across events.
            var attemptId = correlationId ?? Guid.NewGuid();
            var seed = sessionSeed ?? SessionSeed(context.SessionId);

            return definition.Action switch
            {
                ContentActivityAction.Harvest => Extract(store, catalog, context,
                    definition, attemptId, requireJob: true, completeCareer: true, fetched.Value.Era),
                ContentActivityAction.Dig => Extract(store, catalog, context,
                    definition, attemptId, requireJob: false, completeCareer: false, fetched.Value.Era),
                ContentActivityAction.Fell => Extract(store, catalog, context,
                    definition, attemptId, requireJob: false, completeCareer: false, fetched.Value.Era),
                ContentActivityAction.AssignJob => AssignJob(store, catalog, context, definition, attemptId),
                ContentActivityAction.AddStock => AddStock(store, catalog, context, definition, attemptId),
                ContentActivityAction.Sort => Sort(store, context, definition, attemptId),
                ContentActivityAction.Transport => Transport(store, catalog, context,
                    definition, attemptId, fetched.Value.Era),
                ContentActivityAction.Extract => ExtractBone(store, catalog, context,
                    definition, attemptId, fetched.Value.Era),
                ContentActivityAction.Hunt => RiskActivity(store, catalog, context,
                    definition, attemptId, seed, fetched.Value.Era),
                ContentActivityAction.Fish => RiskActivity(store, catalog, context,
                    definition, attemptId, seed, fetched.Value.Era),
                ContentActivityAction.Trap => RiskActivity(store, catalog, context,
                    definition, attemptId, seed, fetched.Value.Era),
                ContentActivityAction.Butcher => Butcher(store, catalog, context,
                    definition, attemptId, fetched.Value.Era),
                ContentActivityAction.SortByState => SortByState(store, catalog, context,
                    definition, attemptId),
                ContentActivityAction.Store => Store(store, catalog, context,
                    definition, attemptId, fetched.Value.Era),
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

    private static ActivityResult Extract(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid? correlationId,
        bool requireJob,
        bool completeCareer,
        ContentId? era)
    {
        if (context.Target is not { } target)
            return Refused(MakeError("activity.target_required",
                "Une activité d'extraction exige une cible."));
        if (target == context.Actor)
            return Refused(MakeError("economy.self_harvest",
                "Un acteur ne peut pas s'extraire lui-même."));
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

        ContentJobDefinition? selectedJob = null;
        if (requireJob)
        {
            var occupation = store.Get<Occupation>(context.Actor);
            if (occupation.IsFailure)
                return Refused(MakeError("activity.job_required",
                    "Une récolte exige d'abord un métier assigné."));
            var jobEntry = catalog.Get(occupation.Value.Job);
            if (jobEntry.IsFailure || jobEntry.Value.Category != ContentCategory.Job)
                return Refused(MakeError("activity.job_unknown",
                    $"Le métier '{occupation.Value.Job}' est absent du catalogue."));
            var job = ContentJobDefinition.FromEntry(
                jobEntry.Value, catalog.Version, catalog);
            if (job.IsFailure)
                return Refused(job.Error!);
            if (job.Value.Produces != resource && !job.Value.ProducesAny)
                return Refused(MakeError("activity.production_mismatch",
                    $"Le métier '{occupation.Value.Job}' ne produit pas '{resource}'."));
            selectedJob = job.Value;
        }

        // Legacy documents without a declared interaction range predate
        // physical reach rules. When an era declares one, extraction must
        // validate the same reach as the other physical gestures.
        if (DeclaresInteractionReach(catalog, era))
        {
            var reach = ReadInteractionReach(catalog, era);
            if (reach.IsFailure)
                return Refused(reach.Error!);
            var physical = ValidatePhysicalTarget(store, catalog, context, target, reach.Value);
            if (physical.IsFailure)
                return Refused(physical.Error!);
        }

        return ExecuteTransactional(store, context, definition, correlationId, transactionStore =>
        {
            var taken = InventoryOperations.Extract(transactionStore, context.Actor,
                target, resource, definition.Quantity);
            if (taken.IsFailure)
                return Result.Failure(taken.Error!);
            if (!completeCareer)
                return Result.Success();
            if (selectedJob is not { } job)
                return Result.Failure(MakeError("activity.job_required",
                    "La carrière de récolte est indisponible."));
            var career = CareerProgression.CompleteWork(
                transactionStore, context.Actor, job);
            return career.IsSuccess
                ? Result.Success()
                : Result.Failure(career.Error!);
        });
    }

    private static ActivityResult Sort(
        EntityStore store,
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid? correlationId)
    {
        if (context.Target is not null)
            return Refused(MakeError("activity.target_forbidden",
                "sort porte sur le stock de l'acteur, pas sur une cible."));
        return ExecuteTransactional(store, context, definition, correlationId,
            transactionStore => InventoryOperations.Sort(transactionStore, context.Actor));
    }

    private static ActivityResult Transport(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid? correlationId,
        ContentId? era)
    {
        if (definition.Mode == "deliver_stock")
            return DeliverStock(store, context, definition, correlationId);

        if (context.Target is not { } target)
            return Refused(MakeError("activity.target_required",
                "Une activité transport exige un objet cible."));
        if (target == context.Actor)
            return Refused(MakeError("world.carried_object_invalid_interaction",
                "Un objet ne peut pas être porté par lui-même."));
        if (!store.Contains(target))
            return Refused(MakeError("entity.unknown",
                $"L'objet '{target}' n'existe pas."));

        EntityId? destination = null;
        if (definition.Destination is { } destinationName)
        {
            var destinationZone = Zones.Named(store, destinationName);
            if (destinationZone.IsFailure)
                return Refused(destinationZone.Error!);
            destination = destinationZone.Value;
            var validTarget = ValidateTransportItem(store, catalog, target, definition);
            if (validTarget.IsFailure)
                return Refused(validTarget.Error!);

            // A carried charge is dropped only after its carrier reaches the
            // declared destination. Picking it up elsewhere remains possible.
            var carried = store.Get<CarriedBy>(target);
            if (carried.IsSuccess && carried.Value.Carrier == context.Actor
                && store.Contains(context.Actor))
            {
                var actorLocation = store.Get<Location>(context.Actor);
                var zone = store.Get<Zone>(destination.Value);
                if (actorLocation.IsFailure)
                    return Refused(actorLocation.Error!);
                if (zone.IsFailure)
                    return Refused(zone.Error!);
                if (!zone.Value.Bounds.Contains(actorLocation.Value.Position))
                    return Refused(MakeError("world.destination_required",
                        $"La charge doit être portée jusqu'à '{destinationName}'."));
            }
        }

        var reach = ReadInteractionReach(catalog, era);
        if (reach.IsFailure)
            return Refused(reach.Error!);
        return ExecuteTransactional(store, context, definition, correlationId, transactionStore =>
        {
            var interaction = CarriedObjectInteractions.TryInteract(
                transactionStore, context.Actor, target, reach.Value);
            if (interaction.IsFailure)
                return Result.Failure(interaction.Error!);
            if (interaction.Value == CarriedObjectInteractionStatus.OutOfReach)
                return Result.Failure(MakeError("world.out_of_reach",
                    "L'objet est hors de portée de l'acteur."));
            return Result.Success();
        });
    }

    private static ActivityResult DeliverStock(
        EntityStore store,
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid? correlationId)
    {
        if (context.Target is not { } target || target == context.Actor)
            return Refused(MakeError("activity.target_required",
                "deliver_stock exige la zone de stockage de destination."));
        if (definition.Destination is not { } destinationName)
            return Refused(MakeError("activity.invalid_definition",
                "deliver_stock doit déclarer une destination."));
        var destination = Zones.Named(store, destinationName);
        if (destination.IsFailure)
            return Refused(destination.Error!);
        if (destination.Value != target)
            return Refused(MakeError("activity.invalid_target",
                "La cible doit être la zone de destination déclarée."));

        var actorLocation = store.Get<Location>(context.Actor);
        if (actorLocation.IsFailure)
            return Refused(actorLocation.Error!);
        var zone = store.Get<Zone>(target);
        if (zone.IsFailure)
            return Refused(zone.Error!);
        if (!zone.Value.Bounds.Contains(actorLocation.Value.Position))
            return Refused(MakeError("world.destination_required",
                $"Le joueur doit être dans '{destinationName}' pour livrer son stock."));

        var actorStock = store.Get<Stock>(context.Actor);
        if (actorStock.IsFailure && actorStock.Error?.Code != "entity.component_missing")
            return Refused(actorStock.Error!);
        if (actorStock.IsSuccess)
        {
            if (actorStock.Value.Lines.IsDefault)
                return Refused(MakeError("economy.stock_invalid",
                    "Le stock du joueur est malformed."));
            if (actorStock.Value.Lines.Length > 0)
            {
                // Quantity performs the same full-stock validation as every
                // other economy operation, including duplicate-line checks.
                var validation = Stocks.Quantity(store, context.Actor,
                    actorStock.Value.Lines[0].Resource);
                if (validation.IsFailure)
                    return Refused(validation.Error!);
            }
            if (actorStock.Value.Lines.Length == 0)
                return Refused(MakeError("activity.stock_empty",
                    "Le stock du joueur est vide."));
        }
        else
        {
            return Refused(MakeError("activity.stock_empty",
                "Le stock du joueur est vide."));
        }

        var lines = actorStock.Value.Lines;
        return ExecuteTransactional(store, context, definition, correlationId, transactionStore =>
        {
            foreach (var line in lines)
            {
                var added = Stocks.Add(transactionStore, context.Actor, target,
                    line.Resource, line.Quantity);
                if (added.IsFailure)
                    return Result.Failure(added.Error!);
                var removed = Stocks.Remove(transactionStore, context.Actor,
                    line.Resource, line.Quantity);
                if (removed.IsFailure)
                    return Result.Failure(removed.Error!);
            }
            return Result.Success();
        });
    }

    private static Result ValidateTransportItem(
        EntityStore store,
        ContentCatalog catalog,
        EntityId target,
        ContentActivityDefinition definition)
    {
        var identity = store.Get<CharacterIdentity>(target);
        if (identity.IsSuccess)
            return Result.Failure(MakeError("activity.transport_invalid_target",
                "Un personnage ne peut pas être transporté comme une charge."));
        if (identity.IsFailure && identity.Error?.Code != "entity.component_missing")
            return Result.Failure(identity.Error!);

        ContentId actual;
        var node = store.Get<ResourceNode>(target);
        if (node.IsSuccess)
        {
            actual = node.Value.Item;
        }
        else
        {
            if (node.Error?.Code != "entity.component_missing")
                return Result.Failure(node.Error!);
            var info = store.GetEntity(target);
            if (info.IsFailure)
                return Result.Failure(info.Error!);
            if (info.Value.DefinitionId is not { } definitionId)
                return Result.Failure(MakeError("activity.transport_invalid_target",
                    "Une charge simple doit avoir une définition d'objet."));
            actual = definitionId;
        }

        var item = catalog.Get(actual);
        if (item.IsFailure || item.Value.Category != ContentCategory.Item)
            return Result.Failure(MakeError("activity.transport_invalid_target",
                "La charge doit être un objet du catalogue."));
        if (definition.Resource is { } expected && actual != expected
            || definition.AcceptedResources.Length > 0
                && !definition.AcceptedResources.Contains(actual))
            return Result.Failure(MakeError("activity.resource_mismatch",
                $"La charge '{actual}' n'accepte pas cette activité."));
        return Result.Success();
    }

    private static bool DeclaresInteractionReach(ContentCatalog catalog, ContentId? era)
    {
        if (era is not { } eraId)
            return false;
        var entry = catalog.Get(eraId);
        return entry.IsSuccess && entry.Value.Category == ContentCategory.Era
            && entry.Value.Parameters.ContainsKey("interaction_reach_cells");
    }

    private static Result<long> ReadInteractionReach(
        ContentCatalog catalog,
        ContentId? era)
    {
        if (era is not { } eraId)
            return Result<long>.Failure(MakeError("activity.reach_unavailable",
                "L'accès physique exige une ère déclarant interaction_reach_cells."));
        var eraEntry = catalog.Get(eraId);
        if (eraEntry.IsFailure || eraEntry.Value.Category != ContentCategory.Era)
            return Result<long>.Failure(MakeError("activity.reach_unavailable",
                "L'ère de l'activité est introuvable."));
        var parameter = eraEntry.Value.Parameter("interaction_reach_cells");
        if (parameter.IsFailure || parameter.Value.Number is not { } reach
            || reach < 0 || reach > long.MaxValue || reach != decimal.Truncate(reach))
        {
            return Result<long>.Failure(MakeError("activity.reach_unavailable",
                "La portée d'interaction doit être un entier positif ou nul."));
        }
        return Result<long>.Success((long)reach);
    }

    private static ActivityResult AssignJob(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid? correlationId)
    {
        if (context.Target is not null)
            return Refused(MakeError("activity.target_forbidden",
                "assign_job porte sur l'acteur, pas sur une cible."));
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
        if (context.Target is not null)
            return Refused(MakeError("activity.target_forbidden",
                "add_stock crédite le stock de l'acteur, pas une cible."));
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

    private static ActivityResult ExtractBone(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid? correlationId,
        ContentId? era)
    {
        if (context.Target is not { } target || target == context.Actor)
            return Refused(MakeError("activity.target_required",
                "extraire exige une cible d'os distincte de l'acteur."));
        var nodeResult = ReadNode(store, target);
        if (nodeResult.IsFailure)
            return Refused(nodeResult.Error!);
        var node = nodeResult.Value;
        if (node.Item != definition.Resource || node.Quantity != 1)
            return Refused(MakeError("activity.resource_mismatch",
                "extraire attend un seul os de la ressource déclarée."));
        if (definition.Output is not { } output
            || definition.Remainder is not { } remainder
            || node.FullCapacity < definition.RemainderQuantity)
            return Refused(MakeError("activity.invalid_target",
                "La cible ne peut pas recevoir l'os transformé."));

        var reach = ReadInteractionReach(catalog, era);
        if (reach.IsFailure)
            return Refused(reach.Error!);
        var physical = ValidatePhysicalTarget(store, catalog, context, target, reach.Value);
        if (physical.IsFailure)
            return Refused(physical.Error!);

        return ExecuteTransactional(store, context, definition, correlationId, transactionStore =>
        {
            var added = Stocks.Add(transactionStore, context.Actor, output,
                definition.OutputQuantity);
            if (added.IsFailure)
                return Result.Failure(added.Error!);
            if (definition.Byproduct is { } byproduct)
            {
                var secondary = Stocks.Add(transactionStore, context.Actor, byproduct,
                    definition.ByproductQuantity);
                if (secondary.IsFailure)
                    return Result.Failure(secondary.Error!);
            }
            var transformed = transactionStore.Set(target, node with
            {
                Item = remainder,
                Quantity = definition.RemainderQuantity
            });
            return transformed.IsSuccess ? Result.Success() : Result.Failure(transformed.Error!);
        });
    }

    private static ActivityResult RiskActivity(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid attemptId,
        ulong sessionSeed,
        ContentId? era)
    {
        if (context.Target is not { } target || target == context.Actor)
            return Refused(MakeError("activity.target_required",
                "Une activité de risque exige une cible distincte de l'acteur."));
        var nodeResult = ReadNode(store, target);
        if (nodeResult.IsFailure)
            return Refused(nodeResult.Error!);
        var node = nodeResult.Value;
        if (node.Item != definition.Resource || node.Quantity < definition.Quantity)
            return Refused(MakeError("activity.resource_mismatch",
                "La cible ne contient pas la ressource et la quantité déclarées."));
        if (definition.Remainder is { } remainder
            && (node.Quantity != 1 || node.FullCapacity < definition.RemainderQuantity))
            return Refused(MakeError("activity.invalid_target",
                "La transformation de la proie exige une cible d'une unité."));

        var preconditions = ValidateRiskPreconditions(store, context, definition);
        if (preconditions.IsFailure)
            return Refused(preconditions.Error!);
        var reach = ReadInteractionReach(catalog, era);
        if (reach.IsFailure)
            return Refused(reach.Error!);
        var physical = ValidatePhysicalTarget(store, catalog, context, target, reach.Value);
        if (physical.IsFailure)
            return Refused(physical.Error!);

        return ExecuteTransactionalWithEvents(store, context, definition, attemptId,
            transactionStore =>
            {
                var success = ActivityRisk.Succeeds(
                    context, definition, attemptId, sessionSeed);
                if (definition.Consumable is { } consumable)
                {
                    var consumed = Stocks.Remove(transactionStore, context.Actor, consumable, 1);
                    if (consumed.IsFailure)
                        return Result<IReadOnlyList<IDomainEvent>>.Failure(consumed.Error!);
                }

                if (!success)
                    return RiskEvents(context, definition, attemptId, false);

                if (definition.Remainder is { } remainderId)
                {
                    var transformed = transactionStore.Set(target, node with
                    {
                        Item = remainderId,
                        Quantity = definition.RemainderQuantity
                    });
                    if (transformed.IsFailure)
                        return Result<IReadOnlyList<IDomainEvent>>.Failure(transformed.Error!);
                }
                else
                {
                    var taken = InventoryOperations.Extract(transactionStore, context.Actor,
                        target, definition.Resource!.Value, definition.Quantity);
                    if (taken.IsFailure)
                        return Result<IReadOnlyList<IDomainEvent>>.Failure(taken.Error!);
                }
                return RiskEvents(context, definition, attemptId, true);
            });
    }

    private static ActivityResult Butcher(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid? correlationId,
        ContentId? era)
    {
        if (context.Target is not { } target || target == context.Actor)
            return Refused(MakeError("activity.target_required",
                "depecer exige une proie abattue distincte de l'acteur."));
        var nodeResult = ReadNode(store, target);
        if (nodeResult.IsFailure)
            return Refused(nodeResult.Error!);
        var node = nodeResult.Value;
        if (node.Item != definition.Resource || node.Quantity != 1)
            return Refused(MakeError("activity.resource_mismatch",
                "depecer attend une seule proie de la ressource déclarée."));
        if (definition.Output is not { } output)
            return Refused(MakeError("activity.invalid_definition",
                "depecer n'a pas de produit principal valide."));

        var reach = ReadInteractionReach(catalog, era);
        if (reach.IsFailure)
            return Refused(reach.Error!);
        var physical = ValidatePhysicalTarget(store, catalog, context, target, reach.Value);
        if (physical.IsFailure)
            return Refused(physical.Error!);

        return ExecuteTransactional(store, context, definition, correlationId, transactionStore =>
        {
            var added = Stocks.Add(transactionStore, context.Actor, output,
                definition.OutputQuantity);
            if (added.IsFailure)
                return Result.Failure(added.Error!);
            if (definition.Byproduct is { } byproduct)
            {
                var secondary = Stocks.Add(transactionStore, context.Actor, byproduct,
                    definition.ByproductQuantity);
                if (secondary.IsFailure)
                    return Result.Failure(secondary.Error!);
            }
            var removed = transactionStore.Remove(target);
            return removed.IsSuccess ? Result.Success() : Result.Failure(removed.Error!);
        });
    }

    private static ActivityResult SortByState(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid? correlationId)
    {
        if (context.Target is not null)
            return Refused(MakeError("activity.target_forbidden",
                "trier_par_etat porte sur le stock de l'acteur, pas sur une cible."));
        return ExecuteTransactional(store, context, definition, correlationId,
            transactionStore => InventoryOperations.SortByState(
                transactionStore, context.Actor, resource => ReadSortKey(catalog, resource)));
    }

    private static ActivityResult Store(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid? correlationId,
        ContentId? era)
    {
        if (context.Target is not { } target || target == context.Actor)
            return Refused(MakeError("activity.target_required",
                "ranger exige un objet ou un gisement distinct de l'acteur."));

        var nodeResult = store.Get<ResourceNode>(target);
        var stockResult = store.Get<Stock>(target);
        var infoResult = store.GetEntity(target);
        if (infoResult.IsFailure)
            return Refused(infoResult.Error!);

        ContentId resource;
        int quantity;
        if (nodeResult.IsSuccess)
        {
            if (stockResult.IsSuccess)
                return Refused(MakeError("activity.ranger_invalid_target",
                    "Une cible ne peut pas être à la fois un gisement et un stock."));
            var validation = ResourceNode.Validate(nodeResult.Value);
            if (validation.IsFailure)
                return Refused(validation.Error!);

            // Without a resource/quantity pair, ranger takes the whole node.
            // With a pair, it takes only that declared amount.
            resource = definition.Resource ?? nodeResult.Value.Item;
            quantity = definition.Resource is null
                ? nodeResult.Value.Quantity
                : definition.Quantity;
            if (nodeResult.Value.Item != resource || nodeResult.Value.Quantity < quantity)
                return Refused(MakeError("activity.resource_mismatch",
                    "Le gisement ne contient pas la ressource et la quantité demandées."));
        }
        else if (nodeResult.Error?.Code != "entity.component_missing")
        {
            return Refused(nodeResult.Error!);
        }
        else
        {
            if (stockResult.IsSuccess)
                return Refused(MakeError("activity.ranger_invalid_target",
                    "ranger transfère un objet ou un gisement, pas un inventaire conteneur."));
            if (stockResult.Error?.Code != "entity.component_missing")
                return Refused(stockResult.Error!);
            if (infoResult.Value.DefinitionId is not { } definitionId)
                return Refused(MakeError("activity.ranger_invalid_target",
                    "Un objet simple doit avoir une définition d'objet."));
            if (definition.Resource is not null && definition.Quantity != 1)
                return Refused(MakeError("activity.ranger_invalid_target",
                    "Un objet simple ne peut être rangé que comme une unité."));

            resource = definition.Resource ?? definitionId;
            quantity = 1;
            var item = catalog.Get(definitionId);
            if (item.IsFailure || item.Value.Category != ContentCategory.Item
                || definitionId != resource)
                return Refused(MakeError("activity.resource_mismatch",
                    "L'objet ciblé ne correspond pas à la ressource déclarée."));
        }

        var reach = ReadInteractionReach(catalog, era);
        if (reach.IsFailure)
            return Refused(reach.Error!);
        var physical = ValidatePhysicalTarget(store, catalog, context, target, reach.Value);
        if (physical.IsFailure)
            return Refused(physical.Error!);

        return ExecuteTransactional(store, context, definition, correlationId, transactionStore =>
        {
            if (nodeResult.IsSuccess)
            {
                var taken = InventoryOperations.Extract(transactionStore, context.Actor,
                    target, resource, quantity);
                return taken.IsSuccess ? Result.Success() : Result.Failure(taken.Error!);
            }

            var added = Stocks.Add(transactionStore, context.Actor, resource, quantity);
            if (added.IsFailure)
                return Result.Failure(added.Error!);
            var removed = transactionStore.Remove(target);
            return removed.IsSuccess ? Result.Success() : Result.Failure(removed.Error!);
        });
    }

    private static Result<ResourceNode> ReadNode(EntityStore store, EntityId target)
    {
        var node = store.Get<ResourceNode>(target);
        if (node.IsFailure)
            return Result<ResourceNode>.Failure(node.Error!);
        var validation = ResourceNode.Validate(node.Value);
        return validation.IsFailure
            ? Result<ResourceNode>.Failure(validation.Error!)
            : Result<ResourceNode>.Success(node.Value);
    }

    private static Result ValidateRiskPreconditions(
        EntityStore store,
        ActivityContext context,
        ContentActivityDefinition definition)
    {
        if (definition.Tool is { } tool)
        {
            var available = Stocks.Quantity(store, context.Actor, tool);
            if (available.IsFailure)
                return Result.Failure(available.Error!);
            if (available.Value < 1)
                return Result.Failure(MakeError("activity.tool_required",
                    $"L'acteur doit posséder l'outil '{tool}'."));
        }

        if (definition.Consumable is { } consumable)
        {
            // If the same item is both tool and bait, one unit must remain as
            // the tool while one unit is consumed by the attempt.
            var required = definition.Tool == consumable ? 2 : 1;
            var available = Stocks.Quantity(store, context.Actor, consumable);
            if (available.IsFailure)
                return Result.Failure(available.Error!);
            if (available.Value < required)
                return Result.Failure(MakeError("activity.consumable_required",
                    $"L'acteur doit posséder au moins {required} unité(s) de '{consumable}'."));
        }
        return Result.Success();
    }

    private static Result ValidatePhysicalTarget(
        EntityStore store,
        ContentCatalog catalog,
        ActivityContext context,
        EntityId target,
        long reach)
    {
        var actorLocation = store.Get<Location>(context.Actor);
        if (actorLocation.IsFailure)
            return Result.Failure(actorLocation.Error!);
        var targetLocation = store.Get<Location>(target);
        if (targetLocation.IsFailure)
            return Result.Failure(targetLocation.Error!);

        var carried = store.Get<CarriedBy>(target);
        if (carried.IsSuccess && store.Contains(carried.Value.Carrier))
        {
            if (carried.Value.Carrier != context.Actor)
                return Result.Failure(MakeError("world.carried_object_already_carried",
                    "Un autre acteur porte déjà cet objet."));
            return Result.Success();
        }
        if (carried.IsFailure && carried.Error?.Code != "entity.component_missing")
            return Result.Failure(carried.Error!);

        return Interest.IsNear(actorLocation.Value.Position, targetLocation.Value.Position, reach)
            ? Result.Success()
            : Result.Failure(MakeError("world.out_of_reach",
                "La cible est hors de portée de l'acteur."));
    }

    private static Result<InventorySortKey> ReadSortKey(
        ContentCatalog catalog, ContentId resource)
    {
        var item = catalog.Get(resource);
        if (item.IsFailure)
            return Result<InventorySortKey>.Failure(item.Error!);
        if (item.Value.Category != ContentCategory.Item)
            return Result<InventorySortKey>.Failure(MakeError("content.incompatible_content",
                $"'{resource}' n'est pas un objet."));

        var state = "utilisable";
        if (item.Value.Parameter("state") is { IsSuccess: true } stateParameter)
        {
            if (stateParameter.Value.Text is not { } rawState)
                return Result<InventorySortKey>.Failure(MakeError("content.invalid_parameter",
                    $"L'état de '{resource}' doit être textuel."));
            state = rawState.Trim().ToLowerInvariant();
            if (state is not ("utilisable" or "degrade"))
                return Result<InventorySortKey>.Failure(MakeError("content.invalid_parameter",
                    $"L'état de '{resource}' doit être 'utilisable' ou 'degrade'."));
        }

        var quality = 0m;
        if (item.Value.Parameter("quality") is { IsSuccess: true } qualityParameter)
        {
            if (qualityParameter.Value.Number is not { } rawQuality
                || rawQuality < 0 || rawQuality > 100)
                return Result<InventorySortKey>.Failure(MakeError("content.invalid_parameter",
                    $"La qualité de '{resource}' doit être comprise entre 0 et 100."));
            quality = rawQuality;
        }
        return Result<InventorySortKey>.Success(new InventorySortKey(state, quality));
    }

    private static Result<IReadOnlyList<IDomainEvent>> RiskEvents(
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid attemptId,
        bool success)
        => Result<IReadOnlyList<IDomainEvent>>.Success(new IDomainEvent[]
        {
            ContentActivityEvents.RiskResolved(context, definition, attemptId, success),
            ContentActivityEvents.Executed(context, definition, attemptId)
        });

    private static class ActivityRisk
    {
        public static bool Succeeds(
            ActivityContext context,
            ContentActivityDefinition definition,
            Guid attemptId,
            ulong sessionSeed)
        {
            // This is a pure draw, not a mutable global stream. The persisted
            // session seed, correlation id, definition, actor, target and
            // application instant therefore reproduce the same attempt without
            // consuming randomness during a refused transaction or a replay.
            var streamName = $"{context.Definition.Id.Value}:{definition.Action}:"
                + $"{attemptId:D}:{context.Actor.Value:D}:{context.Target?.Value:D}:"
                + $"{context.Instant.Ticks}";
            var roll = SimulationRandomStream.Derive(sessionSeed, streamName).NextDouble();
            return roll < (double)(definition.SuccessChance ?? 0m);
        }
    }

    private static ulong SessionSeed(Libert.Core.Identity.SessionId sessionId)
        => BinaryPrimitives.ReadUInt64LittleEndian(sessionId.Value.ToByteArray());

    private static ActivityResult ExecuteTransactionalWithEvents(
        EntityStore store,
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid correlationId,
        Func<EntityStore, Result<IReadOnlyList<IDomainEvent>>> operation)
    {
        var transaction = StoreTransaction.Capture(store);
        if (transaction.IsFailure)
            return ActivityResult.Failed(transaction.Error!);

        try
        {
            var outcome = operation(transaction.Value.Store);
            if (outcome.IsFailure)
                return Refused(outcome.Error!);

            var completed = ActivityResult.Completed(outcome.Value);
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
