using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Economy;
using Xunit;

namespace Libert.Economy.Tests;

/// <summary>
/// Gathering: one gesture, two writes that must not disagree. The refusals matter most,
/// because a half harvest empties the ground and gives nothing.
/// </summary>
public sealed class HarvestingTests
{
    private static readonly ContentId Fruit = ContentId.Parse("prehistoire.item.fruit");

    private static (EntityStore Store, EntityId Player, EntityId Bush) Bush(int quantity)
    {
        var store = new EntityStore();
        var player = store.Create();
        var bush = store.Create();
        Assert.True(player.IsSuccess);
        Assert.True(bush.IsSuccess);
        Assert.True(store.Set(bush.Value, new ResourceNode(Fruit, quantity)).IsSuccess);
        return (store, player.Value, bush.Value);
    }

    [Fact]
    public void TakingOne_FeedsTheHarvesterAndLeavesTheRest()
    {
        var (store, player, bush) = Bush(3);

        var taken = Harvesting.Take(store, player, bush, 2);

        Assert.True(taken.IsSuccess, taken.Error?.Message);
        Assert.Equal(Fruit, taken.Value);
        Assert.Equal(1, Harvesting.Remaining(store, bush));
        Assert.Equal(2, Stocks.Quantity(store, player, Fruit).Value);
    }

    [Fact]
    public void TakingTheLastUnits_RemovesTheNode()
    {
        var (store, player, bush) = Bush(2);

        Assert.True(Harvesting.Take(store, player, bush, 2).IsSuccess);

        Assert.False(store.Contains(bush));
        Assert.Equal(2, Stocks.Quantity(store, player, Fruit).Value);
    }

    /// <summary>
    /// More than what is left: refused, and neither side moved.
    /// </summary>
    [Fact]
    public void TakingMoreThanIsLeft_ChangesNothing()
    {
        var (store, player, bush) = Bush(1);

        var taken = Harvesting.Take(store, player, bush, 2);

        Assert.True(taken.IsFailure);
        Assert.Equal("economy.depleted", taken.Error?.Code);
        Assert.Equal(1, Harvesting.Remaining(store, bush));
        Assert.Equal(0, Stocks.Quantity(store, player, Fruit).Value);
    }

    [Fact]
    public void TakingWhenTheStockWouldOverflow_LeavesTheNodeAndStockUntouched()
    {
        var (store, player, bush) = Bush(3);
        Assert.True(Stocks.Add(store, player, Fruit, long.MaxValue).IsSuccess);

        var taken = Harvesting.Take(store, player, bush);

        Assert.True(taken.IsFailure);
        Assert.Equal("economy.quantity_overflow", taken.Error?.Code);
        Assert.Equal(3, Harvesting.Remaining(store, bush));
        Assert.Equal(long.MaxValue, Stocks.Quantity(store, player, Fruit).Value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void TakingNothing_IsRefused(int amount)
    {
        var (store, player, bush) = Bush(3);

        var taken = Harvesting.Take(store, player, bush, amount);

        Assert.True(taken.IsFailure);
        Assert.Equal("economy.invalid_amount", taken.Error?.Code);
        Assert.Equal(3, Harvesting.Remaining(store, bush));
    }

    [Fact]
    public void GatheringFromYourself_IsRefusedAndChangesNothing()
    {
        var store = new EntityStore();
        var self = store.Create().Value;
        Assert.True(store.Set(self, new ResourceNode(Fruit, 1, 1)).IsSuccess);

        var taken = Harvesting.Take(store, self, self);

        Assert.True(taken.IsFailure);
        Assert.Equal("economy.self_harvest", taken.Error?.Code);
        Assert.True(store.Contains(self));
        Assert.Equal(1, Harvesting.Remaining(store, self));
        Assert.Equal(0, Stocks.Quantity(store, self, Fruit).Value);
    }

    [Fact]
    public void GatheringFromSomethingThatIsNotANode_IsRefused()
    {
        var store = new EntityStore();
        var player = store.Create();
        var stone = store.Create();
        Assert.True(player.IsSuccess && stone.IsSuccess);

        var taken = Harvesting.Take(store, player.Value, stone.Value);

        Assert.True(taken.IsFailure);
        Assert.Equal("economy.not_a_resource", taken.Error?.Code);
    }

    [Fact]
    public void GatheringForSomebodyWhoIsNotThere_IsRefused()
    {
        var (store, _, bush) = Bush(3);

        var taken = Harvesting.Take(store, new EntityId(Guid.NewGuid()), bush);

        Assert.True(taken.IsFailure);
        Assert.Equal("entity.unknown", taken.Error?.Code);
        Assert.Equal(3, Harvesting.Remaining(store, bush));
    }

    [Fact]
    public void GatheringFromAnEmptySpace_IsRefused()
    {
        var (store, player, _) = Bush(3);

        var taken = Harvesting.Take(store, player, new EntityId(Guid.NewGuid()));

        Assert.True(taken.IsFailure);
        Assert.Equal("entity.unknown", taken.Error?.Code);
    }

    /// <summary>A node gathered out is gone: a second attempt must not find it.</summary>
    [Fact]
    public void GatheringTwiceFromAOneUnitNode_IsRefusedTheSecondTime()
    {
        var (store, player, bush) = Bush(1);

        Assert.True(Harvesting.Take(store, player, bush).IsSuccess);
        var second = Harvesting.Take(store, player, bush);

        Assert.True(second.IsFailure);
        Assert.Equal("entity.unknown", second.Error?.Code);
        Assert.Equal(1, Stocks.Quantity(store, player, Fruit).Value);
    }
}
