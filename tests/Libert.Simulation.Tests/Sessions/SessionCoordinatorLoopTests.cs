using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Simulation.Tests.Sessions;

public sealed class SessionCoordinatorLoopTests
{
    [Fact]
    public async Task Update_AdvancesSessionClockOnlyAfterCompletedTicks()
    {
        var system = new RecordingSystem("test.session-loop");
        var coordinator = CreateCoordinator(system);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        var first = coordinator.Update(TimeSpan.FromMilliseconds(2500));

        Assert.True(first.IsSuccess);
        Assert.Equal(2, first.Value.TicksExecuted);
        Assert.Equal(TimeSpan.FromMilliseconds(500).Ticks,
            first.Value.PendingDuration.Ticks);
        Assert.Equal(2 * TimeSpan.TicksPerSecond, coordinator.Clock.CurrentInstant.Ticks);
        Assert.Equal(2, system.Contexts.Count);

        var second = coordinator.Update(TimeSpan.FromMilliseconds(500));

        Assert.True(second.IsSuccess);
        Assert.Equal(1, second.Value.TicksExecuted);
        Assert.Equal(3 * TimeSpan.TicksPerSecond, coordinator.Clock.CurrentInstant.Ticks);
        Assert.Equal(3, system.Contexts.Count);
        Assert.Equal(2, system.Contexts[2].TickIndex);
    }

    [Fact]
    public async Task Update_PausedSessionDoesNotAdvanceAnotherSession()
    {
        var pausedSystem = new RecordingSystem("test.paused-world");
        var activeSystem = new RecordingSystem("test.active-world");
        var paused = CreateCoordinator(pausedSystem);
        var active = CreateCoordinator(activeSystem);
        Assert.True((await paused.InitializeAsync()).IsSuccess);
        Assert.True((await active.InitializeAsync()).IsSuccess);
        Assert.True((await paused.PauseAsync()).IsSuccess);

        var update = active.Update(TimeSpan.FromSeconds(2));

        Assert.True(update.IsSuccess, update.Error?.Message);
        Assert.Equal(2, update.Value.TicksExecuted);
        Assert.Equal(2, activeSystem.Contexts.Count);
        Assert.Equal(2 * TimeSpan.TicksPerSecond, active.Clock.CurrentInstant.Ticks);
        Assert.Equal(SessionState.Paused, paused.State);
        Assert.Equal(SimulationInstant.Zero, paused.Clock.CurrentInstant);
        Assert.Empty(pausedSystem.Contexts);
        Assert.Equal("session.not_running", paused.Update(TimeSpan.FromSeconds(10)).Error?.Code);
        Assert.Equal(SimulationInstant.Zero, paused.Clock.CurrentInstant);
    }

    [Fact]
    public async Task Update_RejectsPausedSessionAndDoesNotAccumulatePausedElapsedTime()
    {
        var system = new RecordingSystem("test.session-pause-loop");
        var coordinator = CreateCoordinator(system);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        var beforePause = coordinator.Update(TimeSpan.FromMilliseconds(500));
        Assert.True(beforePause.IsSuccess);
        Assert.Equal(0, beforePause.Value.TicksExecuted);

        Assert.True((await coordinator.PauseAsync()).IsSuccess);
        var whilePaused = coordinator.Update(TimeSpan.FromSeconds(10));

        Assert.True(whilePaused.IsFailure);
        Assert.Equal("session.not_running", whilePaused.Error?.Code);
        Assert.Equal(TimeSpan.FromMilliseconds(500).Ticks,
            coordinator.Clock.PendingDuration.Ticks);

        Assert.True((await coordinator.ResumeAsync()).IsSuccess);
        var afterResume = coordinator.Update(TimeSpan.FromMilliseconds(500));

        Assert.True(afterResume.IsSuccess);
        Assert.Equal(1, afterResume.Value.TicksExecuted);
        Assert.Single(system.Contexts);
        Assert.Equal(0, system.Contexts[0].TickIndex);
    }

    [Fact]
    public async Task Update_PauseRequestedDuringATick_FinishesThatTickAndKeepsTheRest()
    {
        SessionCoordinator? coordinator = null;
        ValueTask<Result> pause = default;
        var system = new RecordingSystem("test.session-pauses", execute: context =>
        {
            if (context.TickIndex == 1)
                pause = coordinator!.PauseAsync();
            return SystemExecutionResult.Completed();
        });
        coordinator = CreateCoordinator(system);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        var paused = coordinator.Update(TimeSpan.FromSeconds(5));

        Assert.True(pause.IsCompleted);
        Assert.True((await pause).IsSuccess);
        Assert.True(paused.IsSuccess, paused.Error?.Message);
        Assert.Equal(2, paused.Value.TicksExecuted);
        Assert.Equal(SessionState.Paused, coordinator.State);
        Assert.Null(coordinator.FailureReason);
        Assert.Equal(2 * TimeSpan.TicksPerSecond, coordinator.Clock.CurrentInstant.Ticks);
        Assert.Equal(3 * TimeSpan.TicksPerSecond, coordinator.Clock.PendingDuration.Ticks);

        Assert.True((await coordinator.ResumeAsync()).IsSuccess);
        Assert.True(coordinator.Update(TimeSpan.Zero).IsSuccess);

        Assert.Equal([0, 1, 2, 3, 4], system.Contexts.Select(context => context.TickIndex));
    }

    [Fact]
    public async Task Update_PauseRequestedByAResult_PausesAfterThatTickAndKeepsTheRest()
    {
        Assert.False(SystemExecutionResult.Completed().PauseRequested);
        var system = new RecordingSystem("test.session-pause-by-result",
            execute: context => context.TickIndex == 1
                ? SystemExecutionResult.CompletedWithPauseRequest()
                : SystemExecutionResult.Completed());
        var coordinator = CreateCoordinator(system);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        var paused = coordinator.Update(TimeSpan.FromSeconds(5));

        Assert.True(paused.IsSuccess, paused.Error?.Message);
        Assert.Equal(2, paused.Value.TicksExecuted);
        Assert.Equal(SessionState.Paused, coordinator.State);
        Assert.Null(coordinator.FailureReason);
        Assert.Equal(2 * TimeSpan.TicksPerSecond,
            coordinator.Clock.CurrentInstant.Ticks);
        Assert.Equal(3 * TimeSpan.TicksPerSecond,
            coordinator.Clock.PendingDuration.Ticks);

        // The request was spent on that tick: resuming runs the following
        // ones without pausing again, because the system only asks on tick 1.
        Assert.True((await coordinator.ResumeAsync()).IsSuccess);
        var resumed = coordinator.Update(TimeSpan.FromSeconds(2));

        Assert.True(resumed.IsSuccess, resumed.Error?.Message);
        Assert.Equal(SessionState.Running, coordinator.State);
        Assert.True(resumed.Value.TicksExecuted > 0);
        Assert.Equal(2, system.Contexts[2].TickIndex);
    }

    [Fact]
    public async Task Pause_FromASystem_DoesNotWaitForARequestThatIsWaitingForTheTick()
    {
        SessionCoordinator? coordinator = null;
        ValueTask<Result> pause = default;
        Task<Result>? hostPause = null;
        var system = new RecordingSystem("test.session-pause-race", execute: _ =>
        {
            // The host's request holds the lifecycle gate and waits for this tick.
            using var hostIsAsking = new ManualResetEventSlim();
            hostPause = Task.Factory.StartNew(() =>
            {
                hostIsAsking.Set();
                return coordinator!.PauseAsync().AsTask();
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
            hostIsAsking.Wait();
            Thread.Sleep(50);

            pause = coordinator!.PauseAsync();
            return SystemExecutionResult.Completed();
        });
        coordinator = CreateCoordinator(system);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        var update = coordinator.Update(TimeSpan.FromSeconds(5));

        Assert.True(pause.IsCompletedSuccessfully);
        Assert.True((await pause).IsSuccess);
        Assert.Equal(1, update.Value.TicksExecuted);
        Assert.Equal(SessionState.Paused, coordinator.State);
        Assert.Equal("session.invalid_state",
            (await hostPause!.WaitAsync(TimeSpan.FromSeconds(10))).Error?.Code);
    }

    [Fact]
    public async Task CriticalTickFailure_FaultsSessionWithoutCommittingClockOrTickIndex()
    {
        var failure = new Error(
            "test.session-loop-critical", "Critical tick failure.", ErrorSeverity.Critical);
        var system = new RecordingSystem("test.session-loop-critical",
            isCritical: true,
            execute: _ => SystemExecutionResult.Failed(failure));
        var coordinator = CreateCoordinator(system);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        var result = coordinator.Update(TimeSpan.FromSeconds(2));

        Assert.True(result.IsFailure);
        Assert.Equal(failure, result.Error);
        Assert.Equal(SessionState.Faulted, coordinator.State);
        Assert.Equal(SimulationInstant.Zero, coordinator.Clock.CurrentInstant);
        Assert.Equal(2 * TimeSpan.TicksPerSecond,
            coordinator.Clock.PendingDuration.Ticks);
    }

    [Fact]
    public async Task Update_TimeOverflowFaultsSessionWithoutChangingClock()
    {
        var scheduler = new SimulationScheduler();
        var system = new RecordingSystem("test.session-time-overflow");
        Assert.True(scheduler.Register(system).IsSuccess);
        var clock = new SimulationClock(
            initialInstant: new SimulationInstant(long.MaxValue - 10));
        var coordinator = new SessionCoordinator(
            SessionId.New(),
            scheduler,
            clock,
            timeSource: new FakeMonotonicTimeSource());
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        var result = coordinator.Update(TimeSpan.FromSeconds(1));

        Assert.True(result.IsFailure);
        Assert.Equal("simulation_loop.time_overflow", result.Error?.Code);
        Assert.Equal(SessionState.Faulted, coordinator.State);
        Assert.Equal(long.MaxValue - 10, coordinator.Clock.CurrentInstant.Ticks);
        Assert.Equal(SimulationDuration.Zero, coordinator.Clock.PendingDuration);
        Assert.Empty(system.Contexts);
    }

    [Fact]
    public async Task Update_UnexpectedLoopExceptionFaultsSession()
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(new RecordingSystem("test.session-loop-exception")).IsSuccess);
        var coordinator = new SessionCoordinator(
            SessionId.New(), scheduler, timeSource: new BackwardTimeSource());
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        var result = coordinator.Update(TimeSpan.FromSeconds(1));

        Assert.True(result.IsFailure);
        Assert.Equal("session.loop_exception", result.Error?.Code);
        Assert.Equal(result.Error, coordinator.FailureReason);
        Assert.Equal(SessionState.Faulted, coordinator.State);
    }

    [Fact]
    public async Task ExecuteTick_UnexpectedSchedulerExceptionFaultsSession()
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(new RecordingSystem("test.session-tick-exception")).IsSuccess);
        var coordinator = new SessionCoordinator(SessionId.New(), scheduler);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);
        Assert.True((await scheduler.StopAsync()).IsSuccess);

        var result = coordinator.ExecuteTick(new SimulationStepContext(
            coordinator.Id, 0, SimulationInstant.Zero, SimulationClock.DefaultStep));

        Assert.True(result.IsFailure);
        Assert.Equal("session.tick_exception", result.Error?.Code);
        Assert.Equal(result.Error, coordinator.FailureReason);
        Assert.Equal(SessionState.Faulted, coordinator.State);
    }

    [Fact]
    public async Task Update_NegativeElapsedTimeIsACallerErrorAndLeavesSessionRunning()
    {
        var coordinator = CreateCoordinator(new RecordingSystem("test.session-negative-time"));
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => coordinator.Update(TimeSpan.FromTicks(-1)));

        Assert.Equal(SessionState.Running, coordinator.State);
        Assert.True(coordinator.Update(TimeSpan.FromSeconds(1)).IsSuccess);
    }

    [Fact]
    public async Task Update_UsesConfiguredSpeedForFutureElapsedTime()
    {
        var system = new RecordingSystem("test.session-speed");
        var coordinator = CreateCoordinator(system);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        coordinator.SetSpeed(SimulationSpeed.Quarter);
        var first = coordinator.Update(TimeSpan.FromSeconds(2));

        Assert.True(first.IsSuccess);
        Assert.Equal(0, first.Value.TicksExecuted);
        Assert.Equal(TimeSpan.FromMilliseconds(500).Ticks,
            coordinator.Clock.PendingDuration.Ticks);

        coordinator.SetSpeed(SimulationSpeed.Fast);
        var second = coordinator.Update(TimeSpan.FromMilliseconds(100));

        Assert.True(second.IsSuccess);
        Assert.Equal(1, second.Value.TicksExecuted);
        Assert.Equal(TimeSpan.TicksPerSecond, coordinator.Clock.CurrentInstant.Ticks);
    }

    private static SessionCoordinator CreateCoordinator(
        RecordingSystem system,
        SimulationLoopOptions? options = null)
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(system).IsSuccess);
        return new SessionCoordinator(
            SessionId.New(),
            scheduler,
            loopOptions: options,
            timeSource: new FakeMonotonicTimeSource());
    }

    private sealed class FakeMonotonicTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }

    private sealed class BackwardTimeSource : IMonotonicTimeSource
    {
        private long _timestamp;

        public long GetTimestamp() => _timestamp--;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }

    private sealed class RecordingSystem(
        string id,
        bool isCritical = false,
        Func<SimulationStepContext, SystemExecutionResult>? execute = null)
        : ISimulationSystem
    {
        public SystemDescriptor Descriptor { get; } = new(
            ContentId.Parse(id),
            1,
            SimulationPhase.ScheduledSystems,
            SystemPriority.Normal,
            SimulationDuration.Zero,
            isCritical: isCritical);

        public List<SimulationStepContext> Contexts { get; } = [];

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public SystemExecutionResult Execute(in SimulationStepContext context)
        {
            Contexts.Add(context);
            return execute?.Invoke(context) ?? SystemExecutionResult.Completed();
        }

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());
    }
}
