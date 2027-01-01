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

        var existing = FindExisting(store, eraId, rules);
        if (existing.IsFailure)
            return Result<MarketMaterialization>.Failure(existing.Error!);
        if (existing.Value.Entity is { } entityId)
            return Result<MarketMaterialization>.Success(
                new MarketMaterialization(entityId, rules, existing.Value.State));
        if (!allowCreate)
            return Failure<MarketMaterialization>("economy.market_state_missing",
                $"Era '{eraId}' has no market state; explicit initialization is required.");

        return CreateMaterialization(store, rules, initializeLegacy: false);
    }

    /// <summary>
    /// Explicitly initializes a restored legacy world. The caller must choose
    /// this operation; ordinary resume uses <see cref="Materialize"/> with
    /// creation disabled and therefore still refuses a missing state. Existing
    /// demand is preserved, while a missing stock reference is backfilled from
    /// the complete store. <paramref name="isComplete"/> must describe a full
    /// capture, never a regional projection. No stock, transfer or inheritance
    /// component is changed.
    /// </summary>
    public static Result<MarketMaterialization> InitializeLegacy(
        EntityStore store,
        ContentCatalog catalog,
        ContentId eraId,
        bool isComplete)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(catalog);
        if (!isComplete)
            return Failure<MarketMaterialization>("economy.market_flow_incomplete",
                "Legacy market initialization requires a complete, comparable store.");
        var semantic = ContentSemanticValidator.Validate(catalog);
        if (semantic.IsFailure)
            return Result<MarketMaterialization>.Failure(semantic.Error!);

        var parsed = MarketContentRules.FromEra(catalog, eraId);
        if (parsed.IsFailure)
            return Result<MarketMaterialization>.Failure(parsed.Error!);
        if (parsed.Value is not { } rules)
            return Result<MarketMaterialization>.Success(
                new MarketMaterialization(null, null, null));

        var existing = FindExisting(store, eraId, rules);
        if (existing.IsFailure)
            return Result<MarketMaterialization>.Failure(existing.Error!);
        if (existing.Value.Entity is { } entityId)
        {
            var initialized = MarketStateService.Initialize(store, entityId, rules);
            if (initialized.IsFailure)
                return Result<MarketMaterialization>.Failure(initialized.Error!);
            return Result<MarketMaterialization>.Success(
                new MarketMaterialization(entityId, rules, initialized.Value));
        }

        return CreateMaterialization(store, rules, initializeLegacy: true);
    }

    private static Result<MarketMaterialization> CreateMaterialization(
        EntityStore store, MarketRuleSet rules, bool initializeLegacy)
    {
        var created = initializeLegacy
            ? MarketStateService.CreateLegacy(store, rules)
            : MarketStateService.Create(store, rules);
        if (created.IsFailure)
            return Result<MarketMaterialization>.Failure(created.Error!);

        var read = MarketStateService.Read(store, created.Value, rules);
        if (read.IsSuccess)
            return Result<MarketMaterialization>.Success(
                new MarketMaterialization(created.Value, rules, read.Value));

        // Create and Read are both expected to succeed for a newly created
        // entity. If a future store implementation violates that contract,
        // remove the new entity rather than leaving a half-materialized market.
        var removed = store.Remove(created.Value);
        return removed.IsFailure
            ? Result<MarketMaterialization>.Failure(Libert.Core.Results.Error.Combine(
                "economy.market_init_failed",
                "The market entity could not be initialized or removed",
                ErrorSeverity.Critical, read.Error!, removed.Error!))
            : Result<MarketMaterialization>.Failure(read.Error!);
    }

    private static Result<ExistingMarket> FindExisting(
        EntityStore store, ContentId eraId, MarketRuleSet rules)
    {
        EntityId? existing = null;
        MarketState? existingState = null;
        foreach (var entity in store.All())
        {
            var component = store.Get<MarketState>(entity);
            if (component.IsFailure)
            {
                if (component.Error?.Code == "entity.component_missing")
                    continue;
                return Result<ExistingMarket>.Failure(component.Error!);
            }
            if (component.Value.Era != eraId)
                return Failure<ExistingMarket>("economy.market_state_invalid",
                    $"The store contains a market state for era '{component.Value.Era}' "
                    + $"while '{eraId}' was requested.");
            if (existing is not null)
                return Failure<ExistingMarket>("economy.market_state_ambiguous",
                    $"Several market entities declare era '{eraId}'.");

            var read = MarketStateService.Read(store, entity, rules);
            if (read.IsFailure)
                return Result<ExistingMarket>.Failure(read.Error!);
            existing = entity;
            existingState = read.Value;
        }
        return Result<ExistingMarket>.Success(new ExistingMarket(existing, existingState));
    }

    private sealed record ExistingMarket(EntityId? Entity, MarketState? State);

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));
}
