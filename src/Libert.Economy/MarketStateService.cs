using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Economy;

/// <summary>Persistence and flow updates for the dedicated technical market entity.</summary>
public static class MarketStateService
{
    /// <summary>Creates a dedicated entity carrying the initial demand of one era.</summary>
    public static Result<EntityId> Create(EntityStore store, MarketRuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(rules);
        var validation = rules.Validate();
        if (validation.IsFailure)
            return Result<EntityId>.Failure(validation.Error!);

        var created = store.Create();
        if (created.IsFailure)
            return Result<EntityId>.Failure(created.Error!);
        var entity = created.Value;
        var added = store.Add(entity, MarketState.ForRules(rules));
        if (added.IsSuccess)
            return Result<EntityId>.Success(entity);

        var removed = store.Remove(entity);
        return removed.IsFailure
            ? Result<EntityId>.Failure(Libert.Core.Results.Error.Combine(
                "economy.market_init_failed",
                "The market entity could not be initialized or removed",
                ErrorSeverity.Critical, added.Error!, removed.Error!))
            : Result<EntityId>.Failure(added.Error!);
    }

    /// <summary>
    /// Explicitly initializes an existing technical entity, or validates its
    /// restored state. An old save is never migrated silently: the caller must
    /// choose this operation and supply the era rules.
    /// </summary>
    public static Result<MarketState> Initialize(
        EntityStore store, EntityId marketEntity, MarketRuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(rules);
        var technical = RequireTechnicalEntity(store, marketEntity);
        if (technical.IsFailure)
            return Result<MarketState>.Failure(technical.Error!);
        var validation = rules.Validate();
        if (validation.IsFailure)
            return Result<MarketState>.Failure(validation.Error!);

        var current = store.Get<MarketState>(marketEntity);
        if (current.IsSuccess)
        {
            var stateValidation = Market.ValidateForRules(current.Value, rules);
            return stateValidation.IsFailure
                ? Result<MarketState>.Failure(stateValidation.Error!)
                : Result<MarketState>.Success(current.Value);
        }
        if (current.Error?.Code != "entity.component_missing")
            return Result<MarketState>.Failure(current.Error!);

        var initial = MarketState.ForRules(rules);
        var added = store.Add(marketEntity, initial);
        return added.IsFailure
            ? Result<MarketState>.Failure(added.Error!)
            : Result<MarketState>.Success(initial);
    }

    public static Result<MarketState> Read(
        EntityStore store, EntityId marketEntity, MarketRuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(rules);
        var technical = RequireTechnicalEntity(store, marketEntity);
        if (technical.IsFailure)
            return Result<MarketState>.Failure(technical.Error!);
        var current = store.Get<MarketState>(marketEntity);
        if (current.IsFailure)
            return current.Error?.Code == "entity.component_missing"
                ? Failure<MarketState>("economy.market_state_missing",
                    "The technical market entity has no demand state.")
                : Result<MarketState>.Failure(current.Error!);
        var validation = Market.ValidateForRules(current.Value, rules);
        return validation.IsFailure
            ? Result<MarketState>.Failure(validation.Error!)
            : Result<MarketState>.Success(current.Value);
    }

    /// <summary>Applies one complete production/consumption observation atomically.</summary>
    public static Result<MarketState> UpdateFlows(
        EntityStore store,
        EntityId marketEntity,
        MarketRuleSet rules,
        MarketFlow flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        var current = Read(store, marketEntity, rules);
        if (current.IsFailure)
            return Result<MarketState>.Failure(current.Error!);
        var updated = Market.UpdateDemand(current.Value, rules, flow);
        if (updated.IsFailure)
            return Result<MarketState>.Failure(updated.Error!);
        var written = store.Set(marketEntity, updated.Value);
        return written.IsFailure
            ? Result<MarketState>.Failure(written.Error!)
            : Result<MarketState>.Success(updated.Value);
    }

    private static Result RequireTechnicalEntity(EntityStore store, EntityId marketEntity)
    {
        if (!store.Contains(marketEntity))
            return Failure("entity.unknown",
                $"Market entity '{marketEntity}' does not exist.");
        if (store.Get<CharacterIdentity>(marketEntity).IsSuccess
            || store.Get<Family>(marketEntity).IsSuccess)
            return Failure("economy.market_state_invalid",
                "The market state must be carried by a dedicated technical entity, "
                + "never by a character or a family.");
        return Result.Success();
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));
}
