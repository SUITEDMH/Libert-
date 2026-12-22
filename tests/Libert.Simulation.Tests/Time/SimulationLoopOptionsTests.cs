using Libert.Simulation.Time;

namespace Libert.Simulation.Tests.Time;

public sealed class SimulationLoopOptionsTests
{
    [Fact]
    public void Defaults_ProvideConservativePerUpdateLimits()
    {
        var options = new SimulationLoopOptions();

        Assert.Equal(8, options.MaxTicksPerUpdate);
        Assert.Equal(TimeSpan.FromMilliseconds(4), options.MaxUpdateDuration);
    }

    [Fact]
    public void Constructor_RejectsNonPositiveTickLimit()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SimulationLoopOptions(maxTicksPerUpdate: 0));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SimulationLoopOptions(maxTicksPerUpdate: -1));
    }

    [Fact]
    public void Constructor_RejectsNonPositiveTimeBudget()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SimulationLoopOptions(maxUpdateDuration: TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SimulationLoopOptions(maxUpdateDuration: TimeSpan.FromTicks(-1)));
    }
}
