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
