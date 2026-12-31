using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;

namespace Libert.Simulation.Tests.Sessions;

public sealed class SessionSpeedTraceTests
{
    [Fact]
    public async Task SetSpeed_TraceIsStructuredAndBounded()
    {
        var session = new SessionCoordinator(SessionId.New(), new SimulationScheduler());
        Assert.True((await session.InitializeAsync()).IsSuccess);

        for (var index = 0; index < 401; index++)
        {
            var speed = index % 2 == 0 ? SimulationSpeed.Fast : SimulationSpeed.Normal;
            var result = session.SetSpeed(speed);
            Assert.True(result.IsSuccess, result.Error?.Message);
        }

        var trace = session.SpeedChangeTrace;
        Assert.Equal(400, trace.Count);
        Assert.Equal(SimulationSpeed.Normal, trace[0].Current);
        var last = trace[trace.Count - 1];
        Assert.Equal(session.Id, last.SessionId);
        Assert.Equal(SessionState.Running, last.State);
        Assert.Equal(SimulationInstant.Zero, last.Instant);
        Assert.Null(last.LastCompletedTickIndex);
        Assert.Equal(SimulationSpeed.Normal, last.Previous);
        Assert.Equal(SimulationSpeed.Fast, last.Current);

        var unchanged = session.SetSpeed(SimulationSpeed.Fast);
        Assert.True(unchanged.IsSuccess, unchanged.Error?.Message);
        Assert.Equal(400, session.SpeedChangeTrace.Count);
    }
}
