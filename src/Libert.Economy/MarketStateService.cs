using System.Collections.Immutable;
using System.Numerics;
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
        return CreateWithState(store, MarketState.ForRules(rules));
    }

    /// <summary>
    /// Explicitly creates a legacy market state with a complete photograph of
    /// the stocks already present in the store. The photograph is a baseline,
    /// not a production or consumption event.
    /// </summary>
    public static Result<EntityId> CreateLegacy(EntityStore store, MarketRuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(rules);
        var validation = rules.Validate();
        if (validation.IsFailure)
            return Result<EntityId>.Failure(validation.Error!);

        var reference = CaptureStockReference(store, rules);
        if (reference.IsFailure)
            return Result<EntityId>.Failure(reference.Error!);
        return CreateWithReference(store, rules, reference.Value);
    }

    /// <summary>
    /// Explicitly initializes an existing technical entity, or validates its
    /// restored state. An old save is never migrated silently: the caller must
    /// choose this operation and supply the era rules. If a restored state
    /// predates <see cref="MarketState.StockReference"/>, this explicit call
    /// backfills the reference from the current complete store.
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
            if (stateValidation.IsFailure)
                return Result<MarketState>.Failure(stateValidation.Error!);
            if (current.Value.StockReference is not null)
                return Result<MarketState>.Success(current.Value);

            var reference = CaptureStockReference(store, rules);
            if (reference.IsFailure)
                return Result<MarketState>.Failure(reference.Error!);
            var initialized = current.Value with { StockReference = reference.Value };
            var initializedValidation = Market.ValidateForRules(initialized, rules);
            if (initializedValidation.IsFailure)
                return Result<MarketState>.Failure(initializedValidation.Error!);
            var written = store.Set(marketEntity, initialized);
            return written.IsFailure
                ? Result<MarketState>.Failure(written.Error!)
                : Result<MarketState>.Success(initialized);
        }
        if (current.Error?.Code != "entity.component_missing")
            return Result<MarketState>.Failure(current.Error!);

        var initialReference = CaptureStockReference(store, rules);
        if (initialReference.IsFailure)
            return Result<MarketState>.Failure(initialReference.Error!);
        var initial = MarketState.ForRules(rules, initialReference.Value);
        var initialValidation = Market.ValidateForRules(initial, rules);
        if (initialValidation.IsFailure)
            return Result<MarketState>.Failure(initialValidation.Error!);
        var added = store.Add(marketEntity, initial);
        return added.IsFailure
            ? Result<MarketState>.Failure(added.Error!)
            : Result<MarketState>.Success(initial);
    }

    /// <summary>
    /// Sums every valid <see cref="Stock"/> component in the complete store.
    /// Family patrimony and personal stocks are both included exactly once.
    /// Resources outside the era's market rules are valid stock data but do not
    /// belong to this market's reference table. No component is mutated.
    /// </summary>
    public static Result<ImmutableDictionary<ContentId, long>> CaptureStockReference(
        EntityStore store, MarketRuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(rules);
        var validation = rules.Validate();
        if (validation.IsFailure)
            return Result<ImmutableDictionary<ContentId, long>>.Failure(validation.Error!);

        var totals = rules.Resources.Keys.ToImmutableDictionary(
            resource => resource, _ => 0L).ToBuilder();
        foreach (var entity in store.All())
        {
            var stock = store.Get<Stock>(entity);
            if (stock.IsFailure)
            {
                if (stock.Error?.Code == "entity.component_missing")
                    continue;
                return Result<ImmutableDictionary<ContentId, long>>.Failure(stock.Error!);
            }
            var stockValidation = Stocks.Validate(stock.Value);
            if (stockValidation.IsFailure)
                return Result<ImmutableDictionary<ContentId, long>>.Failure(stockValidation.Error!);

            foreach (var line in stock.Value.Lines)
            {
                if (!totals.TryGetValue(line.Resource, out var current))
                    continue;
                var sum = (BigInteger)current + line.Quantity;
                if (sum > long.MaxValue)
                    return Result<ImmutableDictionary<ContentId, long>>.Failure(
                        new Error("economy.quantity_overflow",
                            $"The total stock of '{line.Resource}' exceeds a long can count.",
                            ErrorSeverity.Error));
                totals[line.Resource] = (long)sum;
            }
        }
        return Result<ImmutableDictionary<ContentId, long>>.Success(totals.ToImmutable());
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

    private static Result<EntityId> CreateWithReference(
        EntityStore store, MarketRuleSet rules,
        IReadOnlyDictionary<ContentId, long> stockReference)
    {
        var initial = MarketState.ForRules(rules, stockReference);
        var validation = Market.ValidateForRules(initial, rules);
        if (validation.IsFailure)
            return Result<EntityId>.Failure(validation.Error!);

        return CreateWithState(store, initial);
    }

    private static Result<EntityId> CreateWithState(
        EntityStore store, MarketState initial)
    {
        var created = store.Create();
        if (created.IsFailure)
            return Result<EntityId>.Failure(created.Error!);
        var entity = created.Value;
        var added = store.Add(entity, initial);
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
