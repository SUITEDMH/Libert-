using Libert.Simulation.Time;

namespace Libert.Simulation.Tests.Time;

public sealed class SimulationSpeedTests
{
    [Fact]
    public void StandardProfiles_ExposeApprovedExactFactors()
    {
        Assert.Equal(0m, SimulationSpeed.Paused.Factor);
        Assert.Equal(0.25m, SimulationSpeed.Quarter.Factor);
        Assert.Equal(1m, SimulationSpeed.Normal.Factor);
        Assert.Equal(5m, SimulationSpeed.Fast.Factor);
        Assert.Equal(20m, SimulationSpeed.VeryFast.Factor);
        Assert.Equal(100m, SimulationSpeed.Accelerated.Factor);
    }

    [Fact]
    public void Constructor_RejectsNegativeFactor()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SimulationSpeed(-0.01m));
    }

    [Fact]
    public void Constructor_AllowsCustomFactorAboveInitialProfiles()
    {
        var speed = new SimulationSpeed(125.5m);

        Assert.Equal(125.5m, speed.Factor);
    }
}
