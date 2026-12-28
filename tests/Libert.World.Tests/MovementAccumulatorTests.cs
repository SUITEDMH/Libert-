using Libert.World;
using Xunit;

namespace Libert.World.Tests;

public sealed class MovementAccumulatorTests
{
    [Fact]
    public void SubCellFramesAccumulateUntilAWholeCellIsReached()
    {
        var accumulator = new MovementAccumulator();
        var position = new WorldPosition(20, 20);

        // At 60 FPS and 30 cells/s, each frame supplies half a cell.
        var first = accumulator.Advance(position, 1, 0, 0.5);
        Assert.Null(first.Next);
        Assert.Equal(0.5, first.Fraction.X, 3);

        var second = accumulator.Advance(position, 1, 0, 0.5);
        Assert.Equal(new WorldPosition(21, 20), second.Next);
        Assert.Equal(0, second.Fraction.X, 3);
    }

    [Fact]
    public void ReleasingTheDirectionDiscardsThePendingFraction()
    {
        var accumulator = new MovementAccumulator();
        var position = new WorldPosition(20, 20);
        Assert.Null(accumulator.Advance(position, 1, 0, 0.5).Next);

        var released = accumulator.Advance(position, 0, 0, 0.5);

        Assert.Null(released.Next);
        Assert.Equal(0, released.Fraction.X, 3);
        Assert.Equal(0, released.Fraction.Y, 3);
    }

    [Fact]
    public void ASlowFrameStillRequestsOnlyOneAdjacentCell()
    {
        var accumulator = new MovementAccumulator();
        var position = new WorldPosition(20, 20);

        var advance = accumulator.Advance(position, 1, 1, 10);

        Assert.Equal(new WorldPosition(21, 21), advance.Next);
        Assert.True(advance.Fraction.X > 1);
        Assert.True(advance.Fraction.Y > 1);
    }
}
