using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Economy;

/// <summary>
/// Gathering from a node into a character's stock. The whole gesture is one call so
    /// that it either happens or does not: no half harvest where the ground is emptied and
    /// the stock never grows. An entity cannot be both the harvester and the node.
    /// </summary>
public static class Harvesting
{
    /// <summary>
    /// Takes <paramref name="amount"/> units from a node and puts them in the
    /// harvester's stock. The node is removed from the store once it is empty, so a
    /// gathered-out bush leaves nothing behind to gather again.
    /// </summary>
    /// <returns>The item that was gathered, refused when nothing could be.</returns>
    public static Result<ContentId> Take(
        EntityStore store,
        EntityId harvester,
        EntityId node,
        int amount = 1)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (amount <= 0)
            return Failure("economy.invalid_amount",
                "A harvest takes at least one unit.");
        if (!store.Contains(harvester))
            return Failure("entity.unknown", "The harvester is not in the store.");
        if (!store.Contains(node))
            return Failure("entity.unknown", "The node is not in the store.");
        if (harvester == node)
            return Failure("economy.self_harvest",
                "An entity cannot harvest itself.");

        var resource = store.Get<ResourceNode>(node);
        if (resource.IsFailure)
            return Failure("economy.not_a_resource",
                "That entity holds nothing to gather.");
        var validation = ResourceNode.Validate(resource.Value);
        if (validation.IsFailure)
            return Result<ContentId>.Failure(validation.Error!);
        if (resource.Value.Quantity < amount)
            return Failure("economy.depleted",
                $"Only {resource.Value.Quantity} unit(s) left on that node.");

        // The stock comes first: if it refuses, the node is untouched and the
        // character has not lost anything either.
        var stocked = Stocks.Add(store, harvester, resource.Value.Item, amount);
        if (stocked.IsFailure)
            return Result<ContentId>.Failure(stocked.Error!);

        var left = resource.Value.Quantity - amount;
        if (left == 0)
        {
            var removed = store.Remove(node);
            if (removed.IsFailure)
                return Result<ContentId>.Failure(removed.Error!);
        }
        else
        {
            var kept = store.Set(node, resource.Value with { Quantity = left });
            if (kept.IsFailure)
                return Result<ContentId>.Failure(kept.Error!);
        }

        return Result<ContentId>.Success(resource.Value.Item);
    }

    /// <summary>How much is left on a node, or zero when it is not one.</summary>
    public static int Remaining(EntityStore store, EntityId node)
    {
        ArgumentNullException.ThrowIfNull(store);
        var resource = store.Get<ResourceNode>(node);
        return resource.IsSuccess ? resource.Value.Quantity : 0;
    }

    private static Result<ContentId> Failure(string code, string message)
        => Result<ContentId>.Failure(new Error(code, message, ErrorSeverity.Error));
}
