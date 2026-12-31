using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Economy.Tests;

/// <summary>
/// One-to-one exchanges: the giver never goes negative, refused trades
/// leave both stocks untouched, and unknown or equal partners are
/// refused before anything moves.
/// </summary>
public sealed class TradesTests
{
    private static readonly ContentId Fruit =
        ContentId.Parse("prehistoire.item.fruit");

    [Fact]
    public void Give_MovesTheUnitsBetweenBothStocks()
    {
        var store = new EntityStore();
        var from = store.Create().Value;
        var to = store.Create().Value;
        Assert.True(Stocks.Add(store, from, Fruit, 4).IsSuccess);

        Assert.True(Trades.Give(store, from, to, Fruit, 3).IsSuccess);

        Assert.Equal(1, Stocks.Quantity(store, from, Fruit).Value);
        Assert.Equal(3, Stocks.Quantity(store, to, Fruit).Value);
    }

    [Fact]
    public void Give_WithTooFewUnits_LeavesBothStocksUntouched()
    {
        var store = new EntityStore();
        var from = store.Create().Value;
        var to = store.Create().Value;
        Assert.True(Stocks.Add(store, from, Fruit, 2).IsSuccess);

        var refused = Trades.Give(store, from, to, Fruit, 3);

        Assert.Equal("economy.insufficient", refused.Error?.Code);
        Assert.Equal(2, Stocks.Quantity(store, from, Fruit).Value);
        Assert.Equal(0, Stocks.Quantity(store, to, Fruit).Value);
    }

    [Fact]
    public void Give_LongAlternatingRunConservesUnitsAndStockShape()
    {
        var store = new EntityStore();
        var from = store.Create().Value;
        var to = store.Create().Value;
        Assert.True(Stocks.Add(store, from, Fruit, 1_000).IsSuccess);

        for (var iteration = 0; iteration < 10_000; iteration++)
        {
            var source = iteration % 2 == 0 ? from : to;
            var destination = iteration % 2 == 0 ? to : from;
            Assert.True(Trades.Give(store, source, destination, Fruit, 1).IsSuccess);
        }

        Assert.Equal(1_000, Stocks.Quantity(store, from, Fruit).Value
            + Stocks.Quantity(store, to, Fruit).Value);
        Assert.Equal(1_000, Stocks.Quantity(store, from, Fruit).Value);
        Assert.Equal(0, Stocks.Quantity(store, to, Fruit).Value);
        Assert.Single(store.Get<Stock>(from).Value.Lines);
        Assert.Empty(store.Get<Stock>(to).Value.Lines);
    }

    [Fact]
    public void Give_WhenDestinationOverflows_LeavesBothStocksExactlyUntouched()
    {
        var store = new EntityStore();
        var from = store.Create().Value;
        var to = store.Create().Value;
        var meat = ContentId.Parse("prehistoire.item.meat");
        Assert.True(store.Set(from, new Stock(
        [
            new StockLine(Fruit, 1),
            new StockLine(meat, 2),
        ])).IsSuccess);
        Assert.True(store.Set(to, new Stock(
        [
            new StockLine(Fruit, long.MaxValue),
        ])).IsSuccess);
        var fromBefore = store.Get<Stock>(from).Value.Lines.ToArray();
        var toBefore = store.Get<Stock>(to).Value.Lines.ToArray();
        var stateVersionBefore = store.StateVersion;

        var refused = Trades.Give(store, from, to, Fruit, 1);

        Assert.Equal("economy.quantity_overflow", refused.Error?.Code);
        Assert.Equal(fromBefore, store.Get<Stock>(from).Value.Lines.ToArray());
        Assert.Equal(toBefore, store.Get<Stock>(to).Value.Lines.ToArray());
        Assert.Equal(stateVersionBefore, store.StateVersion);
    }

    [Fact]
    public void Give_WithDuplicateSourceLines_RefusesWithoutMutation()
    {
        var store = new EntityStore();
        var from = store.Create().Value;
        var to = store.Create().Value;
        Assert.True(store.Set(from, new Stock(
        [
            new StockLine(Fruit, 2),
            new StockLine(Fruit, 3),
        ])).IsSuccess);
        var before = store.Get<Stock>(from).Value.Lines.ToArray();
        var versionBefore = store.StateVersion;

        var refused = Trades.Give(store, from, to, Fruit, 1);

        Assert.Equal("economy.stock_invalid", refused.Error?.Code);
        Assert.Equal(before, store.Get<Stock>(from).Value.Lines.ToArray());
        Assert.Equal(versionBefore, store.StateVersion);
        Assert.Equal(0, Stocks.Quantity(store, to, Fruit).Value);
    }

    [Fact]
    public void Give_WithDuplicateDestinationLines_RefusesWithoutMutation()
    {
        var store = new EntityStore();
        var from = store.Create().Value;
        var to = store.Create().Value;
        Assert.True(Stocks.Add(store, from, Fruit, 4).IsSuccess);
        Assert.True(store.Set(to, new Stock(
        [
            new StockLine(Fruit, 2),
            new StockLine(Fruit, 3),
        ])).IsSuccess);
        var fromBefore = store.Get<Stock>(from).Value.Lines.ToArray();
        var toBefore = store.Get<Stock>(to).Value.Lines.ToArray();
        var versionBefore = store.StateVersion;

        var refused = Trades.Give(store, from, to, Fruit, 1);

        Assert.Equal("economy.stock_invalid", refused.Error?.Code);
        Assert.Equal(fromBefore, store.Get<Stock>(from).Value.Lines.ToArray());
        Assert.Equal(toBefore, store.Get<Stock>(to).Value.Lines.ToArray());
        Assert.Equal(versionBefore, store.StateVersion);
    }

    [Fact]
    public void Give_BadPartnersOrQuantities_AreRefused()
    {
        var store = new EntityStore();
        var from = store.Create().Value;
        var to = store.Create().Value;
        Assert.True(Stocks.Add(store, from, Fruit, 4).IsSuccess);

        Assert.Equal("trade.same_partners",
            Trades.Give(store, from, from, Fruit, 1).Error?.Code);
        Assert.Equal("entity.unknown",
            Trades.Give(store, EntityId.New(), to, Fruit, 1).Error?.Code);
        Assert.Equal("entity.unknown",
            Trades.Give(store, from, EntityId.New(), Fruit, 1).Error?.Code);
        Assert.Equal("economy.invalid_quantity",
            Trades.Give(store, from, to, Fruit, 0).Error?.Code);
        Assert.Equal("economy.invalid_resource",
            Trades.Give(store, from, to, default, 1).Error?.Code);

        Assert.Equal(4, Stocks.Quantity(store, from, Fruit).Value);
        Assert.Equal(0, Stocks.Quantity(store, to, Fruit).Value);
    }
}
