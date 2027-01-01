using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Economy;

/// <summary>
/// One-to-one exchange of resources between two entities. The rules
/// validate both stocks and the destination capacity before moving units:
/// an anticipated refusal leaves both stocks and their versions untouched,
/// and the giver can never go negative.
///
/// When either endpoint is a family, the actor-aware overload requires the
/// Head authorization for that family. The no-actor overload refuses family
/// endpoints instead of providing a bypass.
/// </summary>
public static class Trades
{
    /// <summary>
    /// Gives units from one entity to another. Refuses unknown or equal
    /// partners, empty resources, non-positive quantities and a giver
    /// that holds too few.
    /// </summary>
    public static Result Give(
        EntityStore store, EntityId from, EntityId to,
        ContentId resource, long quantity)
        => GiveCore(store, null, from, to, resource, quantity);

    /// <summary>Gives units after checking family authority on both endpoints.</summary>
    public static Result Give(
        EntityStore store, EntityId actor, EntityId from, EntityId to,
        ContentId resource, long quantity)
        => GiveCore(store, actor, from, to, resource, quantity);

    private static Result GiveCore(
        EntityStore store, EntityId? actor, EntityId from, EntityId to,
        ContentId resource, long quantity)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (from == to)
            return Failure("trade.same_partners",
                "An entity cannot trade with itself.");
        if (!store.Contains(from))
            return Failure("entity.unknown",
                $"Entity '{from}' does not exist.");
        if (!store.Contains(to))
            return Failure("entity.unknown",
                $"Entity '{to}' does not exist.");
        if (string.IsNullOrWhiteSpace(resource.Value))
            return Failure("economy.invalid_resource",
                "The resource id cannot be empty.");
        if (quantity < 1)
            return Failure("economy.invalid_quantity",
                "A trade only accepts a positive quantity.");

        var fromIsFamily = FamilyPatrimony.IsFamily(store, from);
        var toIsFamily = FamilyPatrimony.IsFamily(store, to);
        if (fromIsFamily || toIsFamily)
        {
            if (actor is not { } authorizedActor)
                return Failure("family.patrimony_write_denied",
                    "An authorized family Head is required for this transfer.");
            if (fromIsFamily)
            {
                var sourceAccess = FamilyPatrimony.AuthorizeWrite(
                    store, authorizedActor, from);
                if (sourceAccess.IsFailure)
                    return sourceAccess;
            }
            if (toIsFamily)
            {
                var destinationAccess = FamilyPatrimony.AuthorizeWrite(
                    store, authorizedActor, to);
                if (destinationAccess.IsFailure)
                    return destinationAccess;
            }
        }

        var held = Stocks.QuantityCore(store, from, resource);
        if (held.IsFailure)
            return Result.Failure(held.Error!);
        if (held.Value < quantity)
            return Failure("economy.insufficient",
                $"'{from}' holds {held.Value} of '{resource}',"
                + $" cannot give {quantity}.");

        // Check the destination before removing anything. Quantity also
        // validates the complete stored shape, so malformed lines cannot be
        // discovered only after the source has already been changed.
        var destinationCheck = Stocks.QuantityCore(store, to, resource);
        if (destinationCheck.IsFailure)
            return Result.Failure(destinationCheck.Error!);

        // In particular, an overflow must be a refusal without even advancing
        // the store version; removing first and adding it back would change the
        // source line order and leave observable mutations behind.
        var destination = store.Get<Stock>(to);
        if (destination.IsFailure
            && destination.Error?.Code != "entity.component_missing")
            return Result.Failure(destination.Error!);
        if (destination.IsSuccess)
        {
            foreach (var line in destination.Value.Lines)
            {
                if (line.Resource == resource
                    && line.Quantity > long.MaxValue - quantity)
                    return Failure("economy.quantity_overflow",
                        $"'{to}' cannot hold more than {long.MaxValue} of '{resource}'.");
            }
        }

        var sourceBefore = store.Get<Stock>(from);
        if (sourceBefore.IsFailure)
            return Result.Failure(sourceBefore.Error!);

        var removed = Stocks.RemoveCore(store, from, resource, quantity);
        if (removed.IsFailure)
            return removed;
        var added = Stocks.AddCore(store, to, resource, quantity);
        if (added.IsFailure)
        {
            // The expected validation failures are refused above. Keep an
            // exact snapshot fallback for an unexpected store failure rather
            // than destroying units or changing the source line order.
            var restored = store.Set(from, sourceBefore.Value);
            if (restored.IsFailure)
                return Result.Failure(Error.Combine(
                    "trade.rollback_failed",
                    "The trade failed and the source stock could not be restored",
                    ErrorSeverity.Critical, added.Error!, restored.Error!));
            return added;
        }

        return Result.Success();
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
