namespace Libert.World.Tests;

public sealed class WorldCoordinatesTests
{
    [Fact]
    public void IdentityScale_RoundTripsWorldPosition()
    {
        var world = new WorldPosition(12, -7);

        var local = WorldCoordinates.FromWorld(world, ZoneScale.Identity);
        Assert.True(local.IsSuccess, local.Error?.Message);
        Assert.Equal(new ScalePosition(12, -7), local.Value);

        var roundTrip = WorldCoordinates.ToWorld(local.Value, ZoneScale.Identity);
        Assert.True(roundTrip.IsSuccess, roundTrip.Error?.Message);
        Assert.Equal(world, roundTrip.Value);
    }

    [Fact]
    public void ToWorld_UsesWorldUnitsPerCell()
    {
        var scale = Scale(2);

        var world = WorldCoordinates.ToWorld(new ScalePosition(3, -4), scale);
        Assert.True(world.IsSuccess, world.Error?.Message);
        Assert.Equal(new WorldPosition(6, -8), world.Value);

        var local = WorldCoordinates.FromWorld(world.Value, scale);
        Assert.True(local.IsSuccess, local.Error?.Message);
        Assert.Equal(new ScalePosition(3, -4), local.Value);
    }

    [Fact]
    public void ExactFractionalLocalPosition_CanRoundTrip()
    {
        var scale = Scale(2);
        var local = new ScalePosition(0.5m, -1.5m);

        var world = WorldCoordinates.ToWorld(local, scale);
        Assert.True(world.IsSuccess, world.Error?.Message);
        Assert.Equal(new WorldPosition(1, -3), world.Value);

        var projected = WorldCoordinates.FromWorld(world.Value, scale);
        Assert.True(projected.IsSuccess, projected.Error?.Message);
        Assert.Equal(local, projected.Value);
    }

    [Fact]
    public void FineScale_RoundTripsExactWorldPosition()
    {
        var scale = Scale(0.5m);
        var world = new WorldPosition(2, -4);

        var local = WorldCoordinates.FromWorld(world, scale);
        Assert.True(local.IsSuccess, local.Error?.Message);
        Assert.Equal(new ScalePosition(4, -8), local.Value);

        var roundTrip = WorldCoordinates.ToWorld(local.Value, scale);
        Assert.True(roundTrip.IsSuccess, roundTrip.Error?.Message);
        Assert.Equal(world, roundTrip.Value);
    }

    [Fact]
    public void NonWholeWorldResult_IsRefusedWithoutRounding()
    {
        var result = WorldCoordinates.ToWorld(new ScalePosition(0.5m, 0), Scale(3));

        Assert.True(result.IsFailure);
        Assert.Equal("world.coordinate_not_representable", result.Error?.Code);
    }

    [Fact]
    public void LossyInverseProjection_IsRefused()
    {
        // One third cannot be stored as an exact decimal and multiplied back
        // to the original world position without a rounding error.
        var result = WorldCoordinates.FromWorld(new WorldPosition(1, 0), Scale(3));

        Assert.True(result.IsFailure);
        Assert.Equal("world.coordinate_not_representable", result.Error?.Code);
    }

    [Fact]
    public void WorldResultOutsideInt64_IsRefusedAsOverflow()
    {
        var result = WorldCoordinates.ToWorld(
            new ScalePosition(long.MaxValue, 0), Scale(2));

        Assert.True(result.IsFailure);
        Assert.Equal("world.coordinate_overflow", result.Error?.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_RefusesNonPositiveScale(int value)
    {
        var result = ZoneScale.Create(value);

        Assert.True(result.IsFailure);
        Assert.Equal("world.invalid_scale", result.Error?.Code);
    }

    private static ZoneScale Scale(decimal value)
    {
        var result = ZoneScale.Create(value);
        Assert.True(result.IsSuccess, result.Error?.Message);
        return result.Value;
    }
}
