using Libert.Core.Time;

namespace Libert.AI.Tests;

public sealed class NpcSimulationTimeAdapterTests
{
    [Fact]
    public void OneEngineSecond_IsExactlySixtyLogicalTicks()
    {
        var converted = NpcSimulationTimeAdapter.Convert(
            new SimulationDuration(TimeSpan.TicksPerSecond), remainder: 0);

        Assert.True(converted.IsSuccess);
        Assert.Equal(60, converted.Value.LogicalTicks);
        Assert.Equal(0, converted.Value.Remainder);
    }

    [Fact]
    public void Fraction_IsCarriedAsAnExactNumerator()
    {
        var first = NpcSimulationTimeAdapter.Convert(
            new SimulationDuration(166_667), remainder: 0);
        var second = NpcSimulationTimeAdapter.Convert(
            new SimulationDuration(166_667), first.Value.Remainder);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(1, first.Value.LogicalTicks);
        Assert.Equal(20, first.Value.Remainder);
        Assert.Equal(1, second.Value.LogicalTicks);
        Assert.Equal(40, second.Value.Remainder);

        var total = (Int128)2 * 166_667 * NpcSimulationCadence.TicksPerSecond;
        Assert.Equal((long)(total / TimeSpan.TicksPerSecond),
            first.Value.LogicalTicks + second.Value.LogicalTicks);
        Assert.Equal((long)(total % TimeSpan.TicksPerSecond), second.Value.Remainder);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(0, 10_000_000)]
    public void InvalidDurationsAndRemainders_AreRefused(long delta, long remainder)
    {
        var converted = NpcSimulationTimeAdapter.Convert(
            new SimulationDuration(delta), remainder);

        Assert.True(converted.IsFailure);
    }
}
