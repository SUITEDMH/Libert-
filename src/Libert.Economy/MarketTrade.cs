using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Economy;

/// <summary>The quantities actually transferred by one barter.</summary>
public sealed record BarterReceipt(
    EntityId Giver,
    EntityId Receiver,
    ContentId GivenResource,
    ContentId ReceivedResource,
    long QuantityGiven,
    long QuantityReceived);

/// <summary>
/// Atomic two-party barter. No coin, inventory, family or inheritance rule is
/// changed. A barter is a transfer, not a production or consumption flow, so it
/// deliberately leaves <see cref="MarketState"/> untouched.
/// </summary>
public static class MarketTrade
{
    /// <summary>
    /// Quotes from one immutable market snapshot and commits both stocks only
    /// after every validation succeeds. If a store write unexpectedly fails,
    /// every captured stock is restored, including a previously absent one.
    /// Family endpoints require the authorized actor named by <paramref name="actor"/>.
    /// </summary>
    public static Result<BarterReceipt> Exchange(
        EntityStore store,
        MarketRuleSet rules,
        MarketState market,
        EntityId giver,
        EntityId receiver,
        ContentId givenResource,
        ContentId receivedResource,
        long quantityGiven,
        string? season = null,
        string? eventId = null,
        EntityId? actor = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(market);
        if (giver == receiver)
            return Failure<BarterReceipt>("economy.barter_same_entity",
                "A barter needs two different entities.");
        if (!store.Contains(giver) || !store.Contains(receiver))
            return Failure<BarterReceipt>("entity.unknown",
                "Both barter entities must exist.");
        if (!IsValidResource(givenResource) || !IsValidResource(receivedResource))
            return Failure<BarterReceipt>("economy.invalid_resource",
                "Both resource ids must be valid.");
        if (givenResource == receivedResource)
            return Failure<BarterReceipt>("economy.barter_same_resource",
                "A barter must exchange two different resources.");
        if (quantityGiven < 1)
            return Failure<BarterReceipt>("economy.invalid_quantity",
                "A barter gives at least one unit.");

        var validation = Market.ValidateForRules(market, rules);
        if (validation.IsFailure)
            return Result<BarterReceipt>.Failure(validation.Error!);

        var giverStock = ReadStock(store, giver);
        var receiverStock = ReadStock(store, receiver);
        if (giverStock.IsFailure || receiverStock.IsFailure)
            return Result<BarterReceipt>.Failure(
                giverStock.Error ?? receiverStock.Error!);

        var access = Authorize(store, giver, receiver, actor);
        if (access.IsFailure)
            return Result<BarterReceipt>.Failure(access.Error!);

        var source = giverStock.Value;
        var sourceLine = source.Lines.FirstOrDefault(line => line.Resource == givenResource);
        if (sourceLine.Quantity < quantityGiven)
            return Failure<BarterReceipt>("economy.insufficient_stock",
                $"Entity '{giver}' does not have {quantityGiven} unit(s) of '{givenResource}'.");

        var quote = BarterPricing.Quote(
            rules, market, givenResource, receivedResource,
            quantityGiven, season, eventId);
        if (quote.IsFailure)
            return Result<BarterReceipt>.Failure(quote.Error!);
        var quantityReceived = quote.Value;

        var giverFinal = ReplaceStock(source, givenResource, -quantityGiven);
        var receiverFinal = ReplaceStock(receiverStock.Value, receivedResource, quantityReceived);
        if (giverFinal.IsFailure || receiverFinal.IsFailure)
            return Result<BarterReceipt>.Failure(
                giverFinal.Error ?? receiverFinal.Error!);

        var transaction = new BarterTransaction(store);
        var first = transaction.SetStock(giver, giverFinal.Value);
        if (first.IsFailure)
            return Abort<BarterReceipt>(transaction, first);
        var second = transaction.SetStock(receiver, receiverFinal.Value);
        if (second.IsFailure)
            return Abort<BarterReceipt>(transaction, second);

        return Result<BarterReceipt>.Success(new BarterReceipt(
            giver, receiver, givenResource, receivedResource,
            quantityGiven, quantityReceived));
    }

    private static bool IsValidResource(ContentId resource)
        => ContentId.TryParse(resource.Value, out var parsed) && parsed == resource;

    private static Result<Stock> ReadStock(EntityStore store, EntityId entity)
    {
        var current = store.Get<Stock>(entity);
        if (current.IsFailure)
        {
            return current.Error?.Code == "entity.component_missing"
                ? Result<Stock>.Success(Stock.Empty)
                : Result<Stock>.Failure(current.Error!);
        }
        var validation = Stocks.Validate(current.Value);
        return validation.IsFailure
            ? Result<Stock>.Failure(validation.Error!)
            : Result<Stock>.Success(current.Value);
    }

    private static Result Authorize(
        EntityStore store, EntityId giver, EntityId receiver, EntityId? actor)
    {
        var giverIsFamily = FamilyPatrimony.IsFamily(store, giver);
        var receiverIsFamily = FamilyPatrimony.IsFamily(store, receiver);
        if (!giverIsFamily && !receiverIsFamily)
            return Result.Success();
        if (actor is not { } authorizedActor)
            return Failure("family.patrimony_write_denied",
                "An authorized family Head is required for this barter.");
        if (giverIsFamily)
        {
            var sourceAccess = FamilyPatrimony.AuthorizeWrite(store, authorizedActor, giver);
            if (sourceAccess.IsFailure)
                return sourceAccess;
        }
        if (receiverIsFamily)
        {
            var destinationAccess = FamilyPatrimony.AuthorizeWrite(
                store, authorizedActor, receiver);
            if (destinationAccess.IsFailure)
                return destinationAccess;
        }
        return Result.Success();
    }

    private static Result<Stock> ReplaceStock(
        Stock stock, ContentId resource, long delta)
    {
        var lines = stock.Lines.ToList();
        var index = lines.FindIndex(line => line.Resource == resource);
        if (index < 0)
        {
            if (delta <= 0)
                return Failure<Stock>("economy.insufficient_stock",
                    "The given resource line is missing.");
            lines.Add(new StockLine(resource, delta));
        }
        else
        {
            var current = lines[index].Quantity;
            if (delta < 0 && current < -delta)
                return Failure<Stock>("economy.insufficient_stock",
                    "The barter would make a stock negative.");
            if (delta > 0 && current > long.MaxValue - delta)
                return Failure<Stock>("economy.quantity_overflow",
                    "The destination stock would exceed a long can count.");
            var next = current + delta;
            if (next == 0)
                lines.RemoveAt(index);
            else
                lines[index] = new StockLine(resource, next);
        }

        var result = new Stock(lines.ToImmutableArray());
        var validation = Stocks.Validate(result);
        return validation.IsFailure
            ? Result<Stock>.Failure(validation.Error!)
            : Result<Stock>.Success(result);
    }

    private static Result<T> Abort<T>(BarterTransaction transaction, Result failure)
    {
        var rollback = transaction.Rollback();
        return rollback.IsFailure
            ? Result<T>.Failure(Libert.Core.Results.Error.Combine(
                "economy.barter_rollback_failed",
                "The barter failed and a stock could not be restored",
                ErrorSeverity.Critical, failure.Error!, rollback.Error!))
            : Result<T>.Failure(failure.Error!);
    }

    private static Result Failure(string code, string message)
        => Result.Failure(MakeError(code, message));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(MakeError(code, message));

    private static Error MakeError(string code, string message)
        => new(code, message, ErrorSeverity.Error);

    private sealed class BarterTransaction
    {
        private readonly EntityStore _store;
        private readonly List<StockSnapshot> _undo = [];

        public BarterTransaction(EntityStore store) => _store = store;

        public Result SetStock(EntityId id, Stock value)
        {
            var captured = Capture(id);
            if (captured.IsFailure)
                return Result.Failure(captured.Error!);

            var version = _store.StateVersion;
            var written = _store.Set(id, value);
            // A failed write normally changes nothing. If a store implementation
            // ever mutates before reporting failure, retain the snapshot so the
            // rollback still restores the exact previous component.
            if (written.IsSuccess || _store.StateVersion != version)
                _undo.Add(captured.Value);
            return written;
        }

        public Result Rollback()
        {
            Result? failure = null;
            for (var index = _undo.Count - 1; index >= 0; index--)
            {
                var snapshot = _undo[index];
                var result = snapshot.Present
                    ? _store.Set(snapshot.Id, snapshot.Value!)
                    : RemoveIfPresent(snapshot.Id);
                if (result.IsFailure && failure is null)
                    failure = result;
            }
            _undo.Clear();
            return failure ?? Result.Success();
        }

        private Result<StockSnapshot> Capture(EntityId id)
        {
            var current = _store.Get<Stock>(id);
            if (current.IsSuccess)
                return Result<StockSnapshot>.Success(
                    new StockSnapshot(id, Present: true, current.Value));
            if (current.Error?.Code != "entity.component_missing")
                return Result<StockSnapshot>.Failure(current.Error!);
            return Result<StockSnapshot>.Success(
                new StockSnapshot(id, Present: false, null));
        }

        private Result RemoveIfPresent(EntityId id)
        {
            var existing = _store.Get<Stock>(id);
            if (existing.IsSuccess)
                return _store.RemoveComponent<Stock>(id);
            return existing.Error?.Code == "entity.component_missing"
                ? Result.Success()
                : Result.Failure(existing.Error!);
        }

        private readonly record struct StockSnapshot(
            EntityId Id, bool Present, Stock? Value);
    }
}
