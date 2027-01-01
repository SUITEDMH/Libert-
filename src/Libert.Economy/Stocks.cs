using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Economy;

/// <summary>
/// Adds and removes resources on an entity's stock. Quantities are
/// strictly positive whole units, one line per resource, and a removal
/// never dips below zero: the rules check before they write, so a refused
/// call leaves the stock exactly as it was. A malformed stored stock is
/// refused with `economy.stock_invalid`.
///
/// Family entities use the actor-aware overloads: reading requires a family
/// member and writing requires its Head. The core methods are internal so the
/// inheritance and atomic trade transactions cannot bypass those checks.
/// </summary>
public static class Stocks
{
    /// <summary>Units held of one resource; no component means zero.</summary>
    public static Result<long> Quantity(
        EntityStore store, EntityId holder, ContentId resource)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!string.IsNullOrWhiteSpace(resource.Value)
            && FamilyPatrimony.IsFamily(store, holder))
            return Result<long>.Failure(FamilyPatrimony.ReadDenied());
        return QuantityCore(store, holder, resource);
    }

    /// <summary>Reads a stock after checking the viewer's family rights.</summary>
    public static Result<long> Quantity(
        EntityStore store, EntityId viewer, EntityId holder, ContentId resource)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!string.IsNullOrWhiteSpace(resource.Value)
            && FamilyPatrimony.IsFamily(store, holder))
        {
            var access = FamilyPatrimony.AuthorizeRead(store, viewer, holder);
            if (access.IsFailure)
                return Result<long>.Failure(access.Error!);
        }
        return QuantityCore(store, holder, resource);
    }

    internal static Result<long> QuantityCore(
        EntityStore store, EntityId holder, ContentId resource)
    {
        if (string.IsNullOrWhiteSpace(resource.Value))
            return Result<long>.Failure(Err("economy.invalid_resource",
                "The resource id cannot be empty."));

        var stock = store.Get<Stock>(holder);
        if (stock.IsFailure)
        {
            if (stock.Error?.Code == "entity.component_missing")
                return Result<long>.Success(0);
            return Result<long>.Failure(stock.Error!);
        }

        var validation = Validate(stock.Value);
        if (validation.IsFailure)
            return Result<long>.Failure(validation.Error!);

        foreach (var line in stock.Value.Lines)
        {
            if (line.Resource == resource)
                return Result<long>.Success(line.Quantity);
        }

        return Result<long>.Success(0);
    }

    /// <summary>Adds units, merging into the existing line.</summary>
    public static Result Add(
        EntityStore store, EntityId holder, ContentId resource, long quantity)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (HasValidWriteRequest(store, holder, resource, quantity)
            && FamilyPatrimony.IsFamily(store, holder))
            return Result.Failure(FamilyPatrimony.WriteDenied());
        return AddCore(store, holder, resource, quantity);
    }

    /// <summary>Adds units after checking the actor's family write rights.</summary>
    public static Result Add(
        EntityStore store, EntityId actor, EntityId holder,
        ContentId resource, long quantity)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (HasValidWriteRequest(store, holder, resource, quantity)
            && FamilyPatrimony.IsFamily(store, holder))
        {
            var access = FamilyPatrimony.AuthorizeWrite(store, actor, holder);
            if (access.IsFailure)
                return access;
        }
        return AddCore(store, holder, resource, quantity);
    }

    internal static Result AddCore(
        EntityStore store, EntityId holder, ContentId resource, long quantity)
    {
        if (!store.Contains(holder))
            return Result.Failure(Err("entity.unknown",
                $"Entity '{holder}' does not exist."));
        if (string.IsNullOrWhiteSpace(resource.Value))
            return Result.Failure(Err("economy.invalid_resource",
                "The resource id cannot be empty."));
        if (quantity < 1)
            return Result.Failure(Err("economy.invalid_quantity",
                "A stock only accepts a positive quantity."));

        var current = store.Get<Stock>(holder);
        if (current.IsFailure
            && current.Error?.Code != "entity.component_missing")
            return Result.Failure(current.Error!);

        if (current.IsSuccess)
        {
            var validation = Validate(current.Value);
            if (validation.IsFailure)
                return Result.Failure(validation.Error!);
        }

        var lines = current.IsSuccess
            ? current.Value.Lines
            : ImmutableArray<StockLine>.Empty;
        var merged = false;
        var rebuilt = ImmutableArray.CreateBuilder<StockLine>();
        foreach (var line in lines)
        {
            if (line.Resource != resource)
            {
                rebuilt.Add(line);
                continue;
            }

            if (line.Quantity > long.MaxValue - quantity)
                return Result.Failure(Err("economy.quantity_overflow",
                    "The stock would hold more than a long can count."));
            rebuilt.Add(new StockLine(resource,
                line.Quantity + quantity));
            merged = true;
        }

        if (!merged)
            rebuilt.Add(new StockLine(resource, quantity));

        var stored = store.Set(holder, new Stock(rebuilt.ToImmutable()));
        return stored.IsSuccess
            ? Result.Success()
            : Result.Failure(stored.Error!);
    }

    /// <summary>Removes units; refuses when the stock holds too few.</summary>
    public static Result Remove(
        EntityStore store, EntityId holder, ContentId resource, long quantity)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (HasValidWriteRequest(store, holder, resource, quantity)
            && FamilyPatrimony.IsFamily(store, holder))
            return Result.Failure(FamilyPatrimony.WriteDenied());
        return RemoveCore(store, holder, resource, quantity);
    }

    /// <summary>Removes units after checking the actor's family write rights.</summary>
    public static Result Remove(
        EntityStore store, EntityId actor, EntityId holder,
        ContentId resource, long quantity)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (HasValidWriteRequest(store, holder, resource, quantity)
            && FamilyPatrimony.IsFamily(store, holder))
        {
            var access = FamilyPatrimony.AuthorizeWrite(store, actor, holder);
            if (access.IsFailure)
                return access;
        }
        return RemoveCore(store, holder, resource, quantity);
    }

    internal static Result RemoveCore(
        EntityStore store, EntityId holder, ContentId resource, long quantity)
    {
        if (!store.Contains(holder))
            return Result.Failure(Err("entity.unknown",
                $"Entity '{holder}' does not exist."));
        if (string.IsNullOrWhiteSpace(resource.Value))
            return Result.Failure(Err("economy.invalid_resource",
                "The resource id cannot be empty."));
        if (quantity < 1)
            return Result.Failure(Err("economy.invalid_quantity",
                "A stock only accepts a positive quantity."));

        var current = store.Get<Stock>(holder);
        if (current.IsFailure)
            return Result.Failure(Err("economy.insufficient",
                $"'{holder}' holds no '{resource}'."));
        var validation = Validate(current.Value);
        if (validation.IsFailure)
            return Result.Failure(validation.Error!);

        var rebuilt = ImmutableArray.CreateBuilder<StockLine>();
        var found = false;
        foreach (var line in current.Value.Lines)
        {
            if (line.Resource != resource)
            {
                rebuilt.Add(line);
                continue;
            }

            if (line.Quantity < quantity)
                return Result.Failure(Err("economy.insufficient",
                    $"'{holder}' holds {line.Quantity} of '{resource}',"
                    + $" cannot remove {quantity}."));
            found = true;
            var rest = line.Quantity - quantity;
            if (rest > 0)
                rebuilt.Add(new StockLine(resource, rest));
        }

        if (!found)
            return Result.Failure(Err("economy.insufficient",
                $"'{holder}' holds no '{resource}'."));

        var stored = store.Set(holder, new Stock(rebuilt.ToImmutable()));
        return stored.IsSuccess
            ? Result.Success()
            : Result.Failure(stored.Error!);
    }

    private static bool HasValidWriteRequest(
        EntityStore store, EntityId holder, ContentId resource, long quantity)
        => store.Contains(holder)
            && !string.IsNullOrWhiteSpace(resource.Value)
            && quantity >= 1;

    internal static Result Validate(Stock stock)
    {
        if (stock.Lines.IsDefault)
            return Result.Failure(Err("economy.stock_invalid",
                "The stored stock has no valid lines array."));

        var seen = new HashSet<ContentId>();
        foreach (var line in stock.Lines)
        {
            if (line.Quantity < 1
                || !ContentId.TryParse(line.Resource.Value, out var resource)
                || resource != line.Resource
                || !seen.Add(resource))
                return Result.Failure(Err("economy.stock_invalid",
                    "The stored stock must contain positive quantities and unique valid resources."));
        }

        return Result.Success();
    }

    private static Error Err(string code, string message)
        => new(code, message, ErrorSeverity.Error);
}
