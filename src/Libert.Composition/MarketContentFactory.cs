using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Economy;

namespace Libert.Composition;

/// <summary>The market rules and technical entity materialized for one era.</summary>
public sealed record MarketMaterialization(
    EntityId? Entity,
    MarketRuleSet? Rules,
    MarketState? State);

/// <summary>
/// Materializes the optional market block of an era. Legacy eras produce no
/// entity. Market eras reuse exactly one state for that era, or explicitly
/// create one when <paramref name="allowCreate"/> is true.
/// </summary>
public static class MarketContentFactory
{
    public static Result<MarketMaterialization> Materialize(
        EntityStore store,
        ContentCatalog catalog,
        ContentId eraId,
        bool allowCreate)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(catalog);
        var semantic = ContentSemanticValidator.Validate(catalog);
        if (semantic.IsFailure)
            return Result<MarketMaterialization>.Failure(semantic.Error!);

        var parsed = MarketContentRules.FromEra(catalog, eraId);
        if (parsed.IsFailure)
            return Result<MarketMaterialization>.Failure(parsed.Error!);
        if (parsed.Value is not { } rules)
            return Result<MarketMaterialization>.Success(
                new MarketMaterialization(null, null, null));

        EntityId? existing = null;
        MarketState? existingState = null;
        foreach (var entity in store.All())
        {
            var component = store.Get<MarketState>(entity);
            if (component.IsFailure)
            {
                if (component.Error?.Code == "entity.component_missing")
                    continue;
                return Result<MarketMaterialization>.Failure(component.Error!);
            }
            if (component.Value.Era != eraId)
            {
                return Failure("economy.market_state_invalid",
                    $"The store contains a market state for era '{component.Value.Era}' "
                    + $"while '{eraId}' was requested.");
            }
            if (existing is not null)
                return Failure("economy.market_state_ambiguous",
                    $"Several market entities declare era '{eraId}'.");

            var read = MarketStateService.Read(store, entity, rules);
            if (read.IsFailure)
                return Result<MarketMaterialization>.Failure(read.Error!);
            existing = entity;
            existingState = read.Value;
        }

        if (existing is { } entityId)
            return Result<MarketMaterialization>.Success(
                new MarketMaterialization(entityId, rules, existingState));
        if (!allowCreate)
            return Failure("economy.market_state_missing",
                $"Era '{eraId}' has no market state; explicit initialization is required.");

        var created = MarketStateService.Create(store, rules);
        if (created.IsFailure)
            return Result<MarketMaterialization>.Failure(created.Error!);
        var state = MarketState.ForRules(rules);
        return Result<MarketMaterialization>.Success(
            new MarketMaterialization(created.Value, rules, state));
    }

    private static Result<MarketMaterialization> Failure(string code, string message)
        => Result<MarketMaterialization>.Failure(new Error(
            code, message, ErrorSeverity.Error));
}
