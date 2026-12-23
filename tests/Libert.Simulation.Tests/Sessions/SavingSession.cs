using Libert.Core.Identity;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Tests.Scheduling;
using Libert.Simulation.Time;

namespace Libert.Simulation.Tests.Sessions;

/// <summary>Running session with a one-second step, whose time and saves the test controls.</summary>
internal sealed class SavingSession : IMonotonicTimeSource
{
    /// <summary>Longest wait for a result, so that a blocked test fails instead of hanging.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    public FakeCaptureWriter Writer { get; } = new();
    public FakeSystem System { get; }
    public SessionCoordinator Coordinator { get; }

    /// <summary>Called during each tick.</summary>
    public Func<SimulationStepContext, SystemExecutionResult> OnTick { get; set; }
        = _ => SystemExecutionResult.Completed();

    /// <summary>Real time, which only moves when the test changes it.</summary>
    public TimeSpan Now { get; set; }

    private SavingSession(TimeSpan? automaticInterval)
    {
        System = new FakeSystem("test.first", isCritical: true) { OnExecute = context => OnTick(context) };
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(System).IsSuccess);
        Coordinator = new SessionCoordinator(SessionId.New(), scheduler, timeSource: this,
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(Writer, automaticInterval));
    }

    public static async Task<SavingSession> StartAsync(TimeSpan? automaticInterval = null)
    {
        var session = new SavingSession(automaticInterval);
        Assert.True((await session.Coordinator.InitializeAsync()).IsSuccess);
        return session;
    }

    public void Play(double seconds)
    {
        var result = Coordinator.Update(TimeSpan.FromSeconds(seconds));
        Assert.True(result.IsSuccess, result.Error?.Message);
    }

    long IMonotonicTimeSource.GetTimestamp() => Now.Ticks;

    TimeSpan IMonotonicTimeSource.GetElapsedTime(long startingTimestamp, long endingTimestamp)
        => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
}
