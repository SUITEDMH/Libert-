using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.World;
using Xunit;

namespace Libert.World.Tests;

public sealed class PlayerStepsTests
{
    private static (EntityStore Store, EntityId Player, EntityId Stone) World()
    {
        var store = new EntityStore();
        Assert.True(Zones.Create(store, "plaine", new ZoneBounds(0, 0, 100, 100)).IsSuccess);

        var player = store.Create().Value;
        Assert.True(store.Set(player, new Location(new WorldPosition(50, 50))).IsSuccess);

        var stone = store.Create().Value;
        Assert.True(store.Set(stone, new Location(new WorldPosition(60, 60))).IsSuccess);
        return (store, player, stone);
    }

    [Fact]
    public void AFreeStep_MovesThePlayerAndPersistsTheLocation()
    {
        var (store, player, stone) = World();
        var next = new WorldPosition(51, 50);

        var result = PlayerSteps.TryStep(store, player, stone, next);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(PlayerStepStatus.Moved, result.Value);
        Assert.Equal(next, store.Get<Location>(player).Value.Position);
    }

    [Fact]
    public void ABlockingCell_IsACollisionAndDoesNotMoveThePlayer()
    {
        var (store, player, stone) = World();
        var plain = Zones.Named(store, "plaine");
        Assert.True(Zones.Create(store, "eau", new ZoneBounds(51, 50, 51, 50),
            plain.Value, blocksMovement: true).IsSuccess);

        var result = PlayerSteps.TryStep(store, player, stone,
            new WorldPosition(51, 50));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(PlayerStepStatus.Collision, result.Value);
        Assert.Equal(new WorldPosition(50, 50), store.Get<Location>(player).Value.Position);
    }

    [Fact]
    public void AStoneOnTheDestination_IsRefusedWithoutMovingThePlayer()
    {
        var (store, player, stone) = World();
        Assert.True(store.Set(stone, new Location(new WorldPosition(51, 50))).IsSuccess);

        var result = PlayerSteps.TryStep(store, player, stone,
            new WorldPosition(51, 50));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(PlayerStepStatus.StoneBlocked, result.Value);
        Assert.Equal(new WorldPosition(50, 50), store.Get<Location>(player).Value.Position);
    }

    [Fact]
    public void AStoneCarriedByThePlayer_DoesNotBlockTheDestination()
    {
        var (store, player, stone) = World();
        Assert.True(store.Set(stone, new Location(new WorldPosition(51, 50))).IsSuccess);
        Assert.True(store.Set(stone, new CarriedBy(player)).IsSuccess);

        var result = PlayerSteps.TryStep(store, player, stone,
            new WorldPosition(51, 50));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(PlayerStepStatus.Moved, result.Value);
    }

    [Fact]
    public void AStoneCarriedByAnotherPlayer_DoesNotBlockAsAGroundObstacle()
    {
        var (store, player, stone) = World();
        var other = store.Create().Value;
        Assert.True(store.Set(stone, new Location(new WorldPosition(51, 50))).IsSuccess);
        Assert.True(store.Set(stone, new CarriedBy(other)).IsSuccess);

        var result = PlayerSteps.TryStep(store, player, stone,
            new WorldPosition(51, 50));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(PlayerStepStatus.Moved, result.Value);
        Assert.Equal(new WorldPosition(51, 50), store.Get<Location>(player).Value.Position);
    }

    [Fact]
    public void AnUnknownStone_DoesNotBlockTheStep()
    {
        var (store, player, _) = World();

        var result = PlayerSteps.TryStep(store, player, EntityId.New(),
            new WorldPosition(51, 50));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(PlayerStepStatus.Moved, result.Value);
        Assert.Equal(new WorldPosition(51, 50), store.Get<Location>(player).Value.Position);
    }

    [Fact]
    public void AnIllegalJump_ReturnsTheWorldRuleErrorAndDoesNotMoveThePlayer()
    {
        var (store, player, stone) = World();

        var result = PlayerSteps.TryStep(store, player, stone,
            new WorldPosition(52, 50));

        Assert.True(result.IsFailure);
        Assert.Equal("world.step_too_far", result.Error?.Code);
        Assert.Equal(new WorldPosition(50, 50), store.Get<Location>(player).Value.Position);
    }

    [Fact]
    public void AKnownStoneWithoutALocation_IsRefusedInsteadOfBeingIgnored()
    {
        var (store, player, stone) = World();
        Assert.True(store.RemoveComponent<Location>(stone).IsSuccess);
        var before = store.StateVersion;

        var result = PlayerSteps.TryStep(store, player, stone,
            new WorldPosition(51, 50));

        Assert.True(result.IsFailure);
        Assert.Equal("entity.component_missing", result.Error?.Code);
        Assert.Equal(new WorldPosition(50, 50), store.Get<Location>(player).Value.Position);
        Assert.Equal(before, store.StateVersion);
    }

    [Fact]
    public void Reconcile_AllowsAFreeDestinationWithoutApplyingTheOneCellRule()
    {
        var (store, player, stone) = World();
        var destination = new WorldPosition(75, 80);

        var result = PlayerSteps.Reconcile(store, player, stone, destination);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(PlayerStepStatus.Moved, result.Value);
        Assert.Equal(destination, store.Get<Location>(player).Value.Position);
    }

    [Fact]
    public void Reconcile_RefusesCollisionAndStoneWithoutMutation()
    {
        var (store, player, stone) = World();
        var plain = Zones.Named(store, "plaine");
        Assert.True(Zones.Create(store, "eau", new ZoneBounds(51, 50, 51, 50),
            plain.Value, blocksMovement: true).IsSuccess);
        var before = store.StateVersion;

        var collision = PlayerSteps.Reconcile(store, player, stone,
            new WorldPosition(51, 50));
        Assert.True(collision.IsSuccess, collision.Error?.Message);
        Assert.Equal(PlayerStepStatus.Collision, collision.Value);
        Assert.Equal(new WorldPosition(50, 50), store.Get<Location>(player).Value.Position);
        Assert.Equal(before, store.StateVersion);

        Assert.True(store.Set(stone, new Location(new WorldPosition(52, 50))).IsSuccess);
        before = store.StateVersion;
        var stoneBlocked = PlayerSteps.Reconcile(store, player, stone,
            new WorldPosition(52, 50));
        Assert.True(stoneBlocked.IsSuccess, stoneBlocked.Error?.Message);
        Assert.Equal(PlayerStepStatus.StoneBlocked, stoneBlocked.Value);
        Assert.Equal(new WorldPosition(50, 50), store.Get<Location>(player).Value.Position);
        Assert.Equal(before, store.StateVersion);
    }

    [Fact]
    public void Reconcile_RefusesAMalformedGroundStoneWithoutMovingThePlayer()
    {
        var (store, player, stone) = World();
        Assert.True(store.RemoveComponent<Location>(stone).IsSuccess);
        var before = store.StateVersion;

        var result = PlayerSteps.Reconcile(store, player, stone,
            new WorldPosition(52, 50));

        Assert.True(result.IsFailure);
        Assert.Equal("entity.component_missing", result.Error?.Code);
        Assert.Equal(new WorldPosition(50, 50), store.Get<Location>(player).Value.Position);
        Assert.Equal(before, store.StateVersion);
    }
}
