using Libert.Core.Entities;
using Libert.World;
using Xunit;

namespace Libert.World.Tests;

/// <summary>
/// One step, whole cell, with the refusals a player notices: a jump of several
/// cells, a diagonal squeezing between two blocked cells, an arrival cell that is
/// water. The host asks this rule instead of making its own.
/// </summary>
public sealed class StepsTests
{
    /// <summary>Plain 0..100, camp 10..40 inside, and a blocking strip at x=90..96.</summary>
    private static EntityStore StoreWithWater()
    {
        var store = new EntityStore();
        var plain = Zones.Create(store, "plaine", new ZoneBounds(0, 0, 100, 100));
        Assert.True(plain.IsSuccess);
        Assert.True(Zones.Create(store, "camp", new ZoneBounds(10, 10, 40, 40),
            plain.Value).IsSuccess);
        Assert.True(Zones.Create(store, "eau", new ZoneBounds(90, 20, 96, 80),
            plain.Value, blocksMovement: true).IsSuccess);

        // One blocking cell alone in the plain, so a corner can be blocked while both
        // the departure and the arrival are free.
        Assert.True(Zones.Create(store, "rocher", new ZoneBounds(60, 60, 60, 60),
            plain.Value, blocksMovement: true).IsSuccess);
        return store;
    }

    [Theory]
    [InlineData(50, 50, 51, 50)]
    [InlineData(50, 50, 49, 50)]
    [InlineData(50, 50, 50, 51)]
    [InlineData(50, 50, 50, 49)]
    public void AStraightStepOnFreeGround_IsAllowed(long x, long y, long toX, long toY)
        => Assert.True(Steps.IsAllowed(StoreWithWater(),
            new WorldPosition(x, y), new WorldPosition(toX, toY)).Value);

    [Theory]
    [InlineData(89, 50, 90, 50)]
    [InlineData(95, 19, 95, 20)]
    public void AStepIntoWater_IsRefused(long x, long y, long toX, long toY)
        => Assert.False(Steps.IsAllowed(StoreWithWater(),
            new WorldPosition(x, y), new WorldPosition(toX, toY)).Value);

    /// <summary>
    /// The bug this rule exists for: a slow frame used to compute the arrival cell
    /// several cells away, and the cells in between were never checked.
    /// </summary>
    [Theory]
    [InlineData(88, 50, 92, 50)]
    [InlineData(0, 0, 2, 0)]
    [InlineData(10, 10, 12, 10)]
    public void AStepOfMoreThanOneCell_IsRefused(long x, long y, long toX, long toY)
    {
        var step = Steps.IsAllowed(StoreWithWater(),
            new WorldPosition(x, y), new WorldPosition(toX, toY));

        Assert.True(step.IsFailure);
        Assert.Equal("world.step_too_far", step.Error?.Code);
    }

    [Fact]
    public void AnExtremeJump_IsRefusedWithoutOverflowing()
    {
        var step = Steps.IsAllowed(StoreWithWater(),
            new WorldPosition(long.MinValue, 0),
            new WorldPosition(long.MaxValue, 0));

        Assert.True(step.IsFailure);
        Assert.Equal("world.step_too_far", step.Error?.Code);
    }

    [Fact]
    public void AStepOntoTheSameCell_IsRefused()
    {
        var step = Steps.IsAllowed(StoreWithWater(),
            new WorldPosition(50, 50), new WorldPosition(50, 50));

        Assert.True(step.IsFailure);
        Assert.Equal("world.step_onto_itself", step.Error?.Code);
    }

    [Fact]
    public void ADiagonalStepOnFreeGround_IsAllowed()
    {
        var step = Steps.IsAllowed(StoreWithWater(),
            new WorldPosition(50, 50), new WorldPosition(51, 51));

        Assert.True(step.IsSuccess, step.Error?.Message);
        Assert.True(step.Value);
    }

    /// <summary>
    /// The corner: from free ground to free ground, but the two cells brushed on the
    /// way are water. Refused, with the cell named.
    /// </summary>
    [Fact]
    public void ADiagonalStepBetweenTwoBlockedCells_IsRefused()
    {
        // From (59, 60) to (60, 61): both free, and (60, 60) is the rock.
        var step = Steps.IsAllowed(StoreWithWater(),
            new WorldPosition(59, 60), new WorldPosition(60, 61));

        Assert.True(step.IsFailure);
        Assert.Equal("world.corner_blocked", step.Error?.Code);
    }

    [Fact]
    public void ADiagonalStepWithOnlyOneSideBlocked_IsRefusedToo()
    {
        // From (59, 60) to (60, 59): the rock is on one side only, which is enough.
        var step = Steps.IsAllowed(StoreWithWater(),
            new WorldPosition(59, 60), new WorldPosition(60, 59));

        Assert.True(step.IsFailure);
        Assert.Equal("world.corner_blocked", step.Error?.Code);
    }

    [Theory]
    [InlineData(10, 10, 20, 10, 11, 10)]
    [InlineData(10, 10, 10, 20, 10, 11)]
    [InlineData(10, 10, 20, 20, 11, 11)]
    [InlineData(10, 10, 0, 0, 9, 9)]
    public void OneStepTowards_TakesOneCellWhateverTheDistance(
        long x, long y, long targetX, long targetY, long expectedX, long expectedY)
    {
        var next = Steps.OneStepTowards(new WorldPosition(x, y), targetX, targetY);

        Assert.Equal(new WorldPosition(expectedX, expectedY), next);
    }

    [Fact]
    public void OneStepTowards_OnTheSpot_StaysPut()
    {
        var here = new WorldPosition(10, 10);
        Assert.Equal(here, Steps.OneStepTowards(here, 10, 10));
    }

    [Fact]
    public void OneStepTowards_ExtremeCoordinates_AdvanceOneCellWithoutOverflow()
    {
        var next = Steps.OneStepTowards(
            new WorldPosition(long.MinValue, long.MaxValue),
            long.MaxValue, long.MinValue);

        Assert.Equal(new WorldPosition(long.MinValue + 1, long.MaxValue - 1), next);
    }

    /// <summary>
    /// The whole point of the rule being in the engine: the same step, walked one cell
    /// at a time from far away, never crosses the water.
    /// </summary>
    [Fact]
    public void WalkingTowardsATargetOneCellAtATime_NeverCrossesTheWater()
    {
        var store = StoreWithWater();
        var position = new WorldPosition(85, 50);
        var crossed = 0;

        for (var step = 0; step < 40; step++)
        {
            var next = Steps.OneStepTowards(position, 100, 50);
            if (next == position)
                break;
            var allowed = Steps.IsAllowed(store, position, next);
            if (allowed.IsFailure || !allowed.Value)
                break;
            position = next;
            crossed++;
        }

        // It walks up to the water's edge and stops there: 85 to 89 is four steps,
        // and the fifth would be the water.
        Assert.Equal(89, position.X);
        Assert.Equal(4, crossed);
    }
}
