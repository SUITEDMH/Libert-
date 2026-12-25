using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Economy;

/// <summary>
/// One-to-one exchange of resources between two entities. The rules
/// check everything first, then move the units: a refused trade leaves
/// both stocks untouched, and the giver can never go negative.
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

        var held = Stocks.Quantity(store, from, resource);
        if (held.IsFailure)
            return Result.Failure(held.Error!);
        if (held.Value < quantity)
            return Failure("economy.insufficient",
                $"'{from}' holds {held.Value} of '{resource}',"
                + $" cannot give {quantity}.");

        var removed = Stocks.Remove(store, from, resource, quantity);
        if (removed.IsFailure)
            return removed;
        var added = Stocks.Add(store, to, resource, quantity);
        if (added.IsFailure)
        {
            // The partners were validated above, so this cannot normally
            // fail; put the units back rather than destroying them.
            _ = Stocks.Add(store, from, resource, quantity);
            return added;
        }

        return Result.Success();
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
