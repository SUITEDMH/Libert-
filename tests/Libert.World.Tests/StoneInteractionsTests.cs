using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.World;
using Xunit;

namespace Libert.World.Tests;

public sealed class StoneInteractionsTests
{
    private static (EntityStore Store, EntityId Player, EntityId Stone) World()
    {
        var store = new EntityStore();
        var player = store.Create().Value;
        Assert.True(store.Set(player,
            new Location(new WorldPosition(50, 50))).IsSuccess);
        var stone = store.Create().Value;
        Assert.True(store.Set(stone,
            new Location(new WorldPosition(52, 52))).IsSuccess);
        return (store, player, stone);
    }

    private static void Carry(EntityStore store, EntityId player, EntityId stone)
        => Assert.True(store.Set(stone, new CarriedBy(player)).IsSuccess);

    [Fact]
    public void PickUp_AtTheInclusiveChebyshevBoundary_MovesAndPersistsTheCarrier()
    {
        var (store, player, stone) = World();

        var result = StoneInteractions.TryPickUp(store, player, stone,
            new WorldPosition(50, 50), reachCells: 2);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(StoneInteractionStatus.PickedUp, result.Value);
        Assert.Equal(new WorldPosition(50, 50),
            store.Get<Location>(stone).Value.Position);
        Assert.True(StoneInteractions.IsCarriedBy(store, stone, player).Value);
    }

    [Fact]
    public void PickUp_OutsideReach_IsRefusedWithoutMovingTheStone()
    {
        var (store, player, stone) = World();

        var result = StoneInteractions.TryPickUp(store, player, stone,
            new WorldPosition(50, 50), reachCells: 1);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(StoneInteractionStatus.OutOfReach, result.Value);
        Assert.Equal(new WorldPosition(52, 52),
            store.Get<Location>(stone).Value.Position);
        Assert.False(StoneInteractions.IsCarriedBy(store, stone).Value);
    }

    [Fact]
    public void PickUp_WithExtremeCoordinates_DoesNotOverflow()
    {
        var (store, player, stone) = World();
        Assert.True(store.Set(stone, new Location(new WorldPosition(
            long.MaxValue, long.MinValue))).IsSuccess);

        var result = StoneInteractions.TryPickUp(store, player, stone,
            new WorldPosition(long.MinValue, long.MaxValue), reachCells: 10);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(StoneInteractionStatus.OutOfReach, result.Value);
        Assert.Equal(new WorldPosition(long.MaxValue, long.MinValue),
            store.Get<Location>(stone).Value.Position);
    }

    [Fact]
    public void PickUp_WithoutAStoneLocation_ReturnsTheStoreError()
    {
        var (store, player, stone) = World();
        Assert.True(store.RemoveComponent<Location>(stone).IsSuccess);

        var result = StoneInteractions.TryPickUp(store, player, stone,
            new WorldPosition(52, 52), reachCells: 2);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.component_missing", result.Error?.Code);
    }

    [Fact]
    public void PickUp_WithAnUnknownPlayer_IsRefusedWithoutMovingTheStone()
    {
        var (store, _, stone) = World();
        var unknownPlayer = EntityId.New();

        var result = StoneInteractions.TryPickUp(store, unknownPlayer, stone,
            new WorldPosition(52, 52), reachCells: 2);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.unknown", result.Error?.Code);
        Assert.Equal(new WorldPosition(52, 52),
            store.Get<Location>(stone).Value.Position);
        Assert.False(StoneInteractions.IsCarriedBy(store, stone).Value);
    }

    [Fact]
    public void PickUp_ByAnotherCarrier_IsRefusedWithoutStealingTheStone()
    {
        var (store, player, stone) = World();
        var other = store.Create().Value;
        Carry(store, other, stone);

        var result = StoneInteractions.TryPickUp(store, player, stone,
            new WorldPosition(52, 52), reachCells: 2);

        Assert.True(result.IsFailure);
        Assert.Equal("world.stone_already_carried", result.Error?.Code);
        Assert.Equal(new WorldPosition(52, 52),
            store.Get<Location>(stone).Value.Position);
        Assert.True(StoneInteractions.IsCarriedBy(store, stone, other).Value);
    }

    [Fact]
    public void PickUp_ByTheSameCarrier_IsIdempotentAndDoesNotMoveTheStone()
    {
        var (store, player, stone) = World();
        Carry(store, player, stone);

        var result = StoneInteractions.TryPickUp(store, player, stone,
            new WorldPosition(50, 50), reachCells: 0);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(StoneInteractionStatus.PickedUp, result.Value);
        Assert.Equal(new WorldPosition(52, 52),
            store.Get<Location>(stone).Value.Position);
        Assert.True(StoneInteractions.IsCarriedBy(store, stone, player).Value);
    }

    [Fact]
    public void Drop_WhenCarried_PlacesTheStoneAndRemovesTheCarrier()
    {
        var (store, player, stone) = World();
        Carry(store, player, stone);

        var result = StoneInteractions.TryDrop(store, player, stone,
            new WorldPosition(60, 61));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(StoneInteractionStatus.Dropped, result.Value);
        Assert.Equal(new WorldPosition(60, 61),
            store.Get<Location>(stone).Value.Position);
        Assert.False(StoneInteractions.IsCarriedBy(store, stone).Value);
    }

    [Fact]
    public void Drop_WhenNotCarried_IsRefusedWithoutMovingTheStone()
    {
        var (store, player, stone) = World();

        var result = StoneInteractions.TryDrop(store, player, stone,
            new WorldPosition(60, 61));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(StoneInteractionStatus.NotCarried, result.Value);
        Assert.Equal(new WorldPosition(52, 52),
            store.Get<Location>(stone).Value.Position);
    }

    [Fact]
    public void Drop_ByAnotherPlayer_DoesNotDropOrMoveAnotherCarriersStone()
    {
        var (store, player, stone) = World();
        var other = store.Create().Value;
        Carry(store, other, stone);

        var result = StoneInteractions.TryDrop(store, player, stone,
            new WorldPosition(60, 61));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(StoneInteractionStatus.NotCarried, result.Value);
        Assert.Equal(new WorldPosition(52, 52),
            store.Get<Location>(stone).Value.Position);
        Assert.True(StoneInteractions.IsCarriedBy(store, stone, other).Value);
    }

    [Fact]
    public void Drop_WithoutAStoneLocation_ReturnsTheStoreError()
    {
        var (store, player, stone) = World();
        Carry(store, player, stone);
        Assert.True(store.RemoveComponent<Location>(stone).IsSuccess);

        var result = StoneInteractions.TryDrop(store, player, stone,
            new WorldPosition(60, 61));

        Assert.True(result.IsFailure);
        Assert.Equal("entity.component_missing", result.Error?.Code);
    }

    [Fact]
    public void Drop_WhenNotCarriedWithoutAStoneLocation_ReturnsNotCarried()
    {
        var (store, player, stone) = World();
        Assert.True(store.RemoveComponent<Location>(stone).IsSuccess);

        var result = StoneInteractions.TryDrop(store, player, stone,
            new WorldPosition(60, 61));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(StoneInteractionStatus.NotCarried, result.Value);
        Assert.False(StoneInteractions.IsCarriedBy(store, stone).Value);
    }

    [Fact]
    public void FollowPlayer_WhenCarriedAndMoved_UpdatesTheStoneAndReturnsItsPosition()
    {
        var (store, player, stone) = World();
        Carry(store, player, stone);

        var result = StoneInteractions.FollowPlayer(store, player, stone,
            new WorldPosition(53, 52));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(new WorldPosition(53, 52), result.Value);
        Assert.Equal(new WorldPosition(53, 52),
            store.Get<Location>(stone).Value.Position);
    }

    [Fact]
    public void FollowPlayer_WhenNotCarried_DoesNotMoveTheStone()
    {
        var (store, player, stone) = World();

        var result = StoneInteractions.FollowPlayer(store, player, stone,
            new WorldPosition(53, 52));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(new WorldPosition(52, 52), result.Value);
        Assert.Equal(new WorldPosition(52, 52),
            store.Get<Location>(stone).Value.Position);
    }

    [Fact]
    public void FollowPlayer_ByAnotherCarrier_DoesNotMoveTheStone()
    {
        var (store, player, stone) = World();
        var other = store.Create().Value;
        Carry(store, other, stone);

        var result = StoneInteractions.FollowPlayer(store, player, stone,
            new WorldPosition(53, 52));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(new WorldPosition(52, 52), result.Value);
        Assert.Equal(new WorldPosition(52, 52),
            store.Get<Location>(stone).Value.Position);
    }

    [Fact]
    public void FollowPlayer_WithoutAStoneLocation_ReturnsTheStoreError()
    {
        var (store, player, stone) = World();
        Carry(store, player, stone);
        Assert.True(store.RemoveComponent<Location>(stone).IsSuccess);

        var result = StoneInteractions.FollowPlayer(store, player, stone,
            new WorldPosition(53, 52));

        Assert.True(result.IsFailure);
        Assert.Equal("entity.component_missing", result.Error?.Code);
    }

    [Fact]
    public void PickUp_WithADanglingCarrier_TreatsTheStoneAsGround()
    {
        var (store, player, stone) = World();
        var missingCarrier = EntityId.New();
        Carry(store, missingCarrier, stone);

        Assert.False(StoneInteractions.IsCarriedBy(store, stone).Value);
        var result = StoneInteractions.TryPickUp(store, player, stone,
            new WorldPosition(50, 50), reachCells: 2);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(StoneInteractionStatus.PickedUp, result.Value);
        Assert.True(StoneInteractions.IsCarriedBy(store, stone, player).Value);
        Assert.Equal(player, store.Get<CarriedBy>(stone).Value.Carrier);
    }

    [Fact]
    public void Drop_WithADanglingCarrier_ReturnsNotCarried()
    {
        var (store, player, stone) = World();
        Carry(store, EntityId.New(), stone);

        var result = StoneInteractions.TryDrop(store, player, stone,
            new WorldPosition(60, 61));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(StoneInteractionStatus.NotCarried, result.Value);
        Assert.False(StoneInteractions.IsCarriedBy(store, stone).Value);
    }
}
