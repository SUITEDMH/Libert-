namespace Libert.World.Tests;

/// <summary>
/// Adversarial boundaries for exact coordinate conversion. The sweep accepts
/// either an exact success or an explicit refusal, but never a lossy success.
/// </summary>
public sealed class WorldCoordinatesAdversarialTests
{
    [Fact]
    public void IdentityScale_AcceptsInt64BoundariesWithoutOverflow()
    {
        foreach (var value in new[] { long.MinValue, -1, 0, 1, long.MaxValue })
        {
            var world = new WorldPosition(value, value);
            var local = WorldCoordinates.FromWorld(world, ZoneScale.Identity);
            Assert.True(local.IsSuccess, local.Error?.Message);

            var roundTrip = WorldCoordinates.ToWorld(local.Value, ZoneScale.Identity);
            Assert.True(roundTrip.IsSuccess, roundTrip.Error?.Message);
            Assert.Equal(world, roundTrip.Value);
        }
    }

    [Fact]
    public void DecimalMultiplicationOverflow_ReturnsOverflowInsteadOfThrowing()
    {
        var result = WorldCoordinates.ToWorld(
            new ScalePosition(decimal.MaxValue, 0), Scale(decimal.MaxValue));

        Assert.True(result.IsFailure);
        Assert.Equal("world.coordinate_overflow", result.Error?.Code);
    }

    [Fact]
    public void DecimalDivisionOverflow_ReturnsOverflowInsteadOfThrowing()
    {
        var tinyScale = Scale(0.0000000000000000000000000001m);
        var result = WorldCoordinates.FromWorld(
            new WorldPosition(long.MaxValue, 0), tinyScale);

        Assert.True(result.IsFailure);
        Assert.Equal("world.coordinate_overflow", result.Error?.Code);
    }

    [Fact]
    public void RepeatingDecimalProjection_IsRefusedAtLargeMagnitude()
    {
        var result = WorldCoordinates.FromWorld(
            new WorldPosition(10, -10), Scale(3));

        Assert.True(result.IsFailure);
        Assert.Equal("world.coordinate_not_representable", result.Error?.Code);
    }

    [Fact]
    public void DeterministicSweep_NeverReturnsALossySuccess()
    {
        var scales = new[] { Scale(0.5m), Scale(1), Scale(2), Scale(3), Scale(10) };
        var positions = new[]
        {
            new WorldPosition(0, 0),
            new WorldPosition(1, -1),
            new WorldPosition(10, -10),
            new WorldPosition(long.MinValue, long.MaxValue),
        };

        foreach (var scale in scales)
        {
            foreach (var position in positions)
            {
                var local = WorldCoordinates.FromWorld(position, scale);
                if (local.IsFailure)
                {
                    Assert.NotNull(local.Error);
                    Assert.True(local.Error.Code is
                        "world.coordinate_not_representable" or
                        "world.coordinate_overflow");
                    continue;
                }

                var roundTrip = WorldCoordinates.ToWorld(local.Value, scale);
                Assert.True(roundTrip.IsSuccess, roundTrip.Error?.Message);
                Assert.Equal(position, roundTrip.Value);
            }
        }
    }

    private static ZoneScale Scale(decimal value)
    {
        var result = ZoneScale.Create(value);
        Assert.True(result.IsSuccess, result.Error?.Message);
        return result.Value;
    }
}
