using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Economy.Tests;

/// <summary>
/// The base stock rules: positive quantities, one line per resource,
/// merges on add, and removals that never dip below zero or leave a
/// half-written stock behind.
/// </summary>
public sealed class StocksTests
{
    private static readonly ContentId Fruit =
        ContentId.Parse("prehistoire.item.fruit");

    private static readonly ContentId Meat =
        ContentId.Parse("prehistoire.item.meat");

    [Fact]
    public void Quantity_WithoutAComponent_IsZero()
    {
        var store = new EntityStore();
        var holder = store.Create().Value;

        Assert.Equal(0, Stocks.Quantity(store, holder, Fruit).Value);
    }

    [Fact]
    public void Add_MergesIntoOneLinePerResource()
    {
        var store = new EntityStore();
        var holder = store.Create().Value;

        Assert.True(Stocks.Add(store, holder, Fruit, 3).IsSuccess);
        Assert.True(Stocks.Add(store, holder, Fruit, 2).IsSuccess);
        Assert.True(Stocks.Add(store, holder, Meat, 1).IsSuccess);

        Assert.Equal(5, Stocks.Quantity(store, holder, Fruit).Value);
        Assert.Equal(1, Stocks.Quantity(store, holder, Meat).Value);
        var stock = store.Get<Stock>(holder).Value;
        Assert.Equal(2, stock.Lines.Length);
    }

    [Fact]
    public void Add_WithZeroOrNegativeQuantity_IsRefused()
    {
        var store = new EntityStore();
        var holder = store.Create().Value;

        Assert.Equal("economy.invalid_quantity",
            Stocks.Add(store, holder, Fruit, 0).Error?.Code);
        Assert.Equal("economy.invalid_quantity",
            Stocks.Add(store, holder, Fruit, -3).Error?.Code);
        Assert.Equal(0, store.Get<Stock>(holder).Error?.Code is null
            ? -1
            : 0);
    }

    [Fact]
    public void Add_AnUnknownHolderOrResource_IsRefused()
    {
        var store = new EntityStore();
        var holder = store.Create().Value;

        Assert.Equal("entity.unknown",
            Stocks.Add(store, EntityId.New(), Fruit, 1).Error?.Code);
        Assert.Equal("economy.invalid_resource",
            Stocks.Add(store, holder, default, 1).Error?.Code);
    }

    [Fact]
    public void Remove_TakesUnitsAndDropsEmptyLines()
    {
        var store = new EntityStore();
        var holder = store.Create().Value;
        Assert.True(Stocks.Add(store, holder, Fruit, 3).IsSuccess);
        Assert.True(Stocks.Add(store, holder, Meat, 1).IsSuccess);

        Assert.True(Stocks.Remove(store, holder, Fruit, 3).IsSuccess);

        Assert.Equal(0, Stocks.Quantity(store, holder, Fruit).Value);
        var stock = store.Get<Stock>(holder).Value;
        Assert.Single(stock.Lines);
        Assert.Equal(Meat, stock.Lines[0].Resource);
    }

    [Fact]
    public void Remove_WithTooFewUnits_LeavesTheStockUntouched()
    {
        var store = new EntityStore();
        var holder = store.Create().Value;
        Assert.True(Stocks.Add(store, holder, Fruit, 2).IsSuccess);

        var refused = Stocks.Remove(store, holder, Fruit, 5);

        Assert.Equal("economy.insufficient", refused.Error?.Code);
        Assert.Equal(2, Stocks.Quantity(store, holder, Fruit).Value);
    }

    [Fact]
    public void Remove_WithoutTheResource_IsRefused()
    {
        var store = new EntityStore();
        var holder = store.Create().Value;

        Assert.Equal("economy.insufficient",
            Stocks.Remove(store, holder, Fruit, 1).Error?.Code);
        Assert.Equal("economy.invalid_quantity",
            Stocks.Remove(store, holder, Fruit, 0).Error?.Code);
    }
}

public sealed class StocksOverflowTests
{
    [Fact]
    public void Add_PastTheLongMaxValue_IsRefusedInsteadOfThrowing()
    {
        var store = new EntityStore();
        var holder = store.Create().Value;
        var fruit = ContentId.Parse("prehistoire.item.fruit");
        Assert.True(Stocks.Add(store, holder, fruit, long.MaxValue).IsSuccess);

        var refused = Stocks.Add(store, holder, fruit, 1);

        Assert.True(refused.IsFailure);
        Assert.Equal("economy.quantity_overflow", refused.Error?.Code);
        Assert.Equal(long.MaxValue,
            Stocks.Quantity(store, holder, fruit).Value);
    }
}
