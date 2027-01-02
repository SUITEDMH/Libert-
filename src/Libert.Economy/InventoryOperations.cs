using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Economy;

/// <summary>The content-owned ordering key used by the J06 state sort.</summary>
public readonly record struct InventorySortKey(string State, decimal Quality);

/// <summary>
/// The inventory gestures shared by direct interactions and content activities.
/// Extraction keeps the node/stock distinction: units leave a <see
/// cref="ResourceNode"/> and enter the actor's <see cref="Stock"/> in one call.
/// Sorting changes only the canonical line order, never a quantity.
/// </summary>
public static class InventoryOperations
{
    /// <summary>Takes units from a node into an entity's stock.</summary>
    public static Result<ContentId> Extract(
        EntityStore store,
        EntityId actor,
        EntityId node,
        ContentId expectedResource,
        int quantity)
    {
        ArgumentNullException.ThrowIfNull(store);
        var resource = store.Get<ResourceNode>(node);
        if (resource.IsFailure)
            return Result<ContentId>.Failure(resource.Error!);
        if (resource.Value.Item != expectedResource)
            return Failure<ContentId>("economy.resource_mismatch",
                $"The node does not contain '{expectedResource}'.");
        return Harvesting.Take(store, actor, node, quantity);
    }

    /// <summary>
    /// Sorts stock lines by their stable content id, using ordinal ordering.
    /// A missing stock is an empty inventory and is a no-op. An already sorted
    /// stock is left untouched, including its component version.
    /// </summary>
    public static Result Sort(EntityStore store, EntityId holder)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!store.Contains(holder))
            return Failure("entity.unknown", $"Entity '{holder}' does not exist.");

        var current = store.Get<Stock>(holder);
        if (current.IsFailure)
        {
            if (current.Error?.Code == "entity.component_missing")
                return Result.Success();
            return Result.Failure(current.Error!);
        }

        var validation = Stocks.Validate(current.Value);
        if (validation.IsFailure)
            return validation;

        var sorted = current.Value.Lines
            .OrderBy(line => line.Resource.Value, StringComparer.Ordinal)
            .ToImmutableArray();
        if (sorted.SequenceEqual(current.Value.Lines))
            return Result.Success();

        var stored = store.Set(holder, new Stock(sorted));
        return stored.IsSuccess ? Result.Success() : Result.Failure(stored.Error!);
    }

    /// <summary>
    /// Orders stock lines by content-owned state and quality without changing
    /// any quantity. Usable lines precede degraded lines; quality is descending
    /// inside each group and the canonical resource id is the final tie-breaker.
    /// The key reader can refuse an unknown item or an invalid state before any
    /// write, just like <see cref="Sort"/> refuses a malformed stock.
    /// </summary>
    public static Result SortByState(
        EntityStore store,
        EntityId holder,
        Func<ContentId, Result<InventorySortKey>> keyReader)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(keyReader);
        if (!store.Contains(holder))
            return Failure("entity.unknown", $"Entity '{holder}' does not exist.");

        var current = store.Get<Stock>(holder);
        if (current.IsFailure)
        {
            if (current.Error?.Code == "entity.component_missing")
                return Result.Success();
            return Result.Failure(current.Error!);
        }

        var validation = Stocks.Validate(current.Value);
        if (validation.IsFailure)
            return validation;

        var keyed = new List<(StockLine Line, InventorySortKey Key)>(current.Value.Lines.Length);
        foreach (var line in current.Value.Lines)
        {
            var key = keyReader(line.Resource);
            if (key.IsFailure)
                return Result.Failure(key.Error!);
            keyed.Add((line, key.Value));
        }

        var sorted = keyed
            .OrderBy(entry => StateRank(entry.Key.State))
            .ThenByDescending(entry => entry.Key.Quality)
            .ThenBy(entry => entry.Line.Resource.Value, StringComparer.Ordinal)
            .Select(entry => entry.Line)
            .ToImmutableArray();
        if (sorted.SequenceEqual(current.Value.Lines))
            return Result.Success();

        var stored = store.Set(holder, new Stock(sorted));
        return stored.IsSuccess ? Result.Success() : Result.Failure(stored.Error!);
    }

    private static int StateRank(string? state)
        => string.Equals(state, "utilisable", StringComparison.OrdinalIgnoreCase) ? 0
            : string.Equals(state, "degrade", StringComparison.OrdinalIgnoreCase) ? 1
            : 2;

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));
}
