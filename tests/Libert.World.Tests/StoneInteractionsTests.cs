using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.World;
using Xunit;

namespace Libert.World.Tests;

public sealed class StoneInteractionsTests
{
    private static (EntityStore Store, EntityId Stone) World()
    {
        var store = new EntityStore();
        var stone = store.Create().Value;
        Assert.True(store.Set(stone,
            new Location(new WorldPosition(52, 52))).IsSuccess);
        return (store, stone);
    }

    [Fact]
    public void PickUp_AtTheInclusiveChebyshevBoundary_MovesTheStoneToThePlayer()
    {
        var (store, stone) = World();

        var result = StoneInteractions.TryPickUp(store, stone,
            new WorldPosition(50, 50), reachCells: 2);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(StoneInteractionStatus.PickedUp, result.Value);
        Assert.Equal(new WorldPosition(50, 50),
            store.Get<Location>(stone).Value.Position);
    }

    [Fact]
    public void PickUp_OutsideReach_IsRefusedWithoutMovingTheStone()
    {
        var (store, stone) = World();

        var result = StoneInteractions.TryPickUp(store, stone,
            new WorldPosition(50, 50), reachCells: 1);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(StoneInteractionStatus.OutOfReach, result.Value);
        Assert.Equal(new WorldPosition(52, 52),
            store.Get<Location>(stone).Value.Position);
    }

    [Fact]
    public void PickUp_WithExtremeCoordinates_DoesNotOverflow()
    {
        var (store, stone) = World();
        Assert.True(store.Set(stone, new Location(new WorldPosition(
            long.MaxValue, long.MinValue))).IsSuccess);

        var result = StoneInteractions.TryPickUp(store, stone,
            new WorldPosition(long.MinValue, long.MaxValue), reachCells: 10);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(StoneInteractionStatus.OutOfReach, result.Value);
        Assert.Equal(new WorldPosition(long.MaxValue, long.MinValue),
            store.Get<Location>(stone).Value.Position);
    }

    [Fact]
    public void PickUp_WithoutAStoneLocation_ReturnsTheStoreError()
    {
        var (store, stone) = World();
        Assert.True(store.RemoveComponent<Location>(stone).IsSuccess);

        var result = StoneInteractions.TryPickUp(store, stone,
            new WorldPosition(52, 52), reachCells: 2);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.component_missing", result.Error?.Code);
    }

    [Fact]
    public void Drop_WhenCarried_PlacesTheStoneAtTheEffectivePlayerPosition()
    {
        var (store, stone) = World();

        var result = StoneInteractions.TryDrop(store, stone,
            new WorldPosition(60, 61), stoneCarried: true);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(StoneInteractionStatus.Dropped, result.Value);
        Assert.Equal(new WorldPosition(60, 61),
            store.Get<Location>(stone).Value.Position);
    }

    [Fact]
    public void Drop_WhenNotCarried_IsRefusedWithoutMovingTheStone()
    {
        var (store, stone) = World();

        var result = StoneInteractions.TryDrop(store, stone,
            new WorldPosition(60, 61), stoneCarried: false);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(StoneInteractionStatus.NotCarried, result.Value);
        Assert.Equal(new WorldPosition(52, 52),
            store.Get<Location>(stone).Value.Position);
    }

    [Fact]
    public void Drop_WithoutAStoneLocation_ReturnsTheStoreError()
    {
        var (store, stone) = World();
        Assert.True(store.RemoveComponent<Location>(stone).IsSuccess);

        var result = StoneInteractions.TryDrop(store, stone,
            new WorldPosition(60, 61), stoneCarried: true);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.component_missing", result.Error?.Code);
    }

    [Fact]
    public void FollowPlayer_WhenCarriedAndMoved_UpdatesTheStoneAndReturnsItsPosition()
    {
        var (store, stone) = World();

        var result = StoneInteractions.FollowPlayer(store, stone,
            new WorldPosition(53, 52), stoneCarried: true);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(new WorldPosition(53, 52), result.Value);
        Assert.Equal(new WorldPosition(53, 52),
            store.Get<Location>(stone).Value.Position);
    }

    [Fact]
    public void FollowPlayer_WhenNotCarried_DoesNotMoveTheStone()
    {
        var (store, stone) = World();

        var result = StoneInteractions.FollowPlayer(store, stone,
            new WorldPosition(53, 52), stoneCarried: false);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(new WorldPosition(52, 52), result.Value);
        Assert.Equal(new WorldPosition(52, 52),
            store.Get<Location>(stone).Value.Position);
    }

    [Fact]
    public void FollowPlayer_WithoutAStoneLocation_ReturnsTheStoreError()
    {
        var (store, stone) = World();
        Assert.True(store.RemoveComponent<Location>(stone).IsSuccess);

        var result = StoneInteractions.FollowPlayer(store, stone,
            new WorldPosition(53, 52), stoneCarried: true);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.component_missing", result.Error?.Code);
    }
}
