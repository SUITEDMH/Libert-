using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Tests.Systems;

public sealed class SimulationStepContextTests
{
    [Fact]
    public void Constructor_StoresStepValues()
    {
        var session = SessionId.New();
        var context = new SimulationStepContext(
            session, 12, new SimulationInstant(100), new SimulationDuration(5));

        Assert.Equal(session, context.SessionId);
        Assert.Equal(12, context.TickIndex);
        Assert.Equal(100, context.Instant.Ticks);
        Assert.Equal(5, context.Delta.Ticks);
    }

    [Fact]
    public void Constructor_RejectsInvalidValues()
    {
        Assert.Throws<ArgumentException>(() =>
            new SimulationStepContext(default, 0, SimulationInstant.Zero, SimulationDuration.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SimulationStepContext(SessionId.New(), -1, SimulationInstant.Zero, SimulationDuration.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SimulationStepContext(SessionId.New(), 0, SimulationInstant.Zero, new SimulationDuration(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SimulationStepContext(SessionId.New(), 0, new SimulationInstant(-1), SimulationDuration.Zero));
    }
}
