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

    [Theory]
    [InlineData(-0.01)]
    [InlineData(100.01)]
    public void Constructor_RejectsFactorsOutsideSupportedRange(double factor)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SimulationSpeed((decimal)factor));
    }

    [Fact]
    public void Constructor_AllowsCustomFactorWithinSupportedRange()
    {
        var speed = new SimulationSpeed(2.5m);

        Assert.Equal(2.5m, speed.Factor);
    }
}
