using Libert.Core.Time;

namespace Libert.Core.Tests.Time;

public sealed class SimulationTimeTests
{
    [Fact]
    public void AddingDuration_AdvancesInstant()
    {
        var result = SimulationInstant.Zero + new SimulationDuration(12);

        Assert.Equal(12, result.Ticks);
    }

    [Fact]
    public void AddingNegativeDuration_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => _ = SimulationInstant.Zero + new SimulationDuration(-1));
    }

    [Fact]
    public void AddingPastTheLastInstant_IsRejectedInsteadOfGoingBackInTime()
    {
        Assert.Throws<OverflowException>(
            () => _ = new SimulationInstant(long.MaxValue) + new SimulationDuration(1));
    }

    [Fact]
    public void SubtractingEarlierInstant_ReturnsDuration()
    {
        var result = new SimulationInstant(20) - new SimulationInstant(5);

        Assert.Equal(15, result.Ticks);
    }

    [Fact]
    public void SubtractingLaterFromEarlier_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => _ = new SimulationInstant(5) - new SimulationInstant(20));
    }
}
