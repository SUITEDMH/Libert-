using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Tests.Scheduling;
using Libert.Simulation.Time;

namespace Libert.Simulation.Tests.Sessions;

public sealed class SessionCoordinatorTests
{
    [Theory]
    [InlineData(SessionState.Created, SessionState.Initializing, true)]
    [InlineData(SessionState.Initializing, SessionState.Running, true)]
    [InlineData(SessionState.Initializing, SessionState.Faulted, true)]
    [InlineData(SessionState.Running, SessionState.Paused, true)]
    [InlineData(SessionState.Running, SessionState.Stopping, true)]
    [InlineData(SessionState.Running, SessionState.Faulted, true)]
    [InlineData(SessionState.Paused, SessionState.Running, true)]
    [InlineData(SessionState.Paused, SessionState.Stopping, true)]
    [InlineData(SessionState.Paused, SessionState.Faulted, true)]
    [InlineData(SessionState.Stopping, SessionState.Stopped, true)]
    [InlineData(SessionState.Stopping, SessionState.Faulted, true)]
    [InlineData(SessionState.Faulted, SessionState.Stopping, true)]
    [InlineData(SessionState.Created, SessionState.Running, false)]
    [InlineData(SessionState.Stopped, SessionState.Running, false)]
    [InlineData(SessionState.Faulted, SessionState.Running, false)]
    public void Lifecycle_ValidatesTransitions(
        SessionState current,
        SessionState next,
        bool expected)
        => Assert.Equal(expected, SessionLifecycle.CanTransition(current, next));

    [Fact]
    public async Task InitializePauseResume_DoesNotReinitializeSystems()
    {
        var system = CreateSystem("test.lifecycle");
        var coordinator = CreateCoordinator(system);

        Assert.Equal(SessionState.Created, coordinator.State);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);
        Assert.Equal(SessionState.Running, coordinator.State);
        Assert.Equal(1, system.InitializeCount);

        Assert.True((await coordinator.PauseAsync()).IsSuccess);
        Assert.Equal(SessionState.Paused, coordinator.State);
        Assert.True((await coordinator.ResumeAsync()).IsSuccess);
        Assert.Equal(SessionState.Running, coordinator.State);
        Assert.Equal(1, system.InitializeCount);
    }

    [Fact]
    public async Task PauseAndResume_RejectInvalidStatesWithoutChangingState()
    {
        var coordinator = CreateCoordinator();

        var pause = await coordinator.PauseAsync();
        var resume = await coordinator.ResumeAsync();

        Assert.True(pause.IsFailure);
        Assert.True(resume.IsFailure);
        Assert.Equal(SessionState.Created, coordinator.State);
    }

    [Fact]
    public async Task ExecuteTick_RequiresRunningSessionAndMatchingContext()
    {
        var coordinator = CreateCoordinator(CreateSystem("test.context"));
        var beforeInitialization = coordinator.ExecuteTick(Context(coordinator.Id));
        Assert.True(beforeInitialization.IsFailure);
        Assert.Equal("session.not_running", beforeInitialization.Error?.Code);

        Assert.True((await coordinator.InitializeAsync()).IsSuccess);
        var wrongSession = coordinator.ExecuteTick(Context(SessionId.New()));

        Assert.True(wrongSession.IsFailure);
        Assert.Equal("session.context_mismatch", wrongSession.Error?.Code);
        Assert.Equal(SessionState.Running, coordinator.State);
    }

    [Fact]
    public async Task ExecuteTick_IsRejectedWhilePausedAndAllowedAfterResume()
    {
        var system = CreateSystem("test.pause-execution");
        var coordinator = CreateCoordinator(system);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);
        Assert.True((await coordinator.PauseAsync()).IsSuccess);

        var pausedResult = coordinator.ExecuteTick(Context(coordinator.Id));
        Assert.True(pausedResult.IsFailure);
        Assert.Equal(0, system.ExecuteCount);

        Assert.True((await coordinator.ResumeAsync()).IsSuccess);
        var resumedResult = coordinator.ExecuteTick(Context(coordinator.Id));

        Assert.True(resumedResult.IsSuccess);
        Assert.Equal(1, system.ExecuteCount);
    }

    [Fact]
    public async Task CriticalSystemFailure_FaultsSessionAndPreventsFurtherTicks()
    {
        var failure = new Error("test.critical_failure", "Critical failure.", ErrorSeverity.Critical);
        var system = CreateSystem("test.critical", priority: SystemPriority.High, isCritical: true,
            execute: _ => SystemExecutionResult.Failed(failure));
        var following = CreateSystem("test.must-not-run");
        var coordinator = CreateCoordinator(system, following);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        var result = coordinator.ExecuteTick(Context(coordinator.Id));
        var next = coordinator.ExecuteTick(Context(coordinator.Id));

        Assert.True(result.IsFailure);
        Assert.Equal(failure, coordinator.FailureReason);
        Assert.Equal(SessionState.Faulted, coordinator.State);
        Assert.Equal(0, following.ExecuteCount);
        Assert.True(next.IsFailure);
        Assert.Equal("session.not_running", next.Error?.Code);
    }

    [Fact]
    public async Task SecondarySystemFailure_DoesNotFaultSession()
    {
        var failure = new Error("test.secondary_failure", "Secondary failure.", ErrorSeverity.Error);
        var secondary = CreateSystem("test.secondary", priority: SystemPriority.High,
            execute: _ => SystemExecutionResult.Failed(failure));
        var following = CreateSystem("test.following");
        var coordinator = CreateCoordinator(secondary, following);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        var result = coordinator.ExecuteTick(Context(coordinator.Id));

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value.Count);
        Assert.Equal(SessionState.Running, coordinator.State);
        Assert.Null(coordinator.FailureReason);
    }

    [Fact]
    public async Task InitializationFailure_FaultsSessionAndCleansUpInitializedSystem()
    {
        var failed = CreateSystem("test.init-failure", isCritical: true,
            initialize: _ => Result.Failure(new Error(
                "test.init_failure", "Initialization failed.", ErrorSeverity.Error)));
        var coordinator = CreateCoordinator(failed);

        var result = await coordinator.InitializeAsync();

        Assert.True(result.IsFailure);
        Assert.Equal("test.init_failure", result.Error?.Code);
        Assert.Equal(SessionState.Faulted, coordinator.State);
        Assert.Equal(1, failed.StopCount);
    }

    [Fact]
    public async Task InitializationFailure_ReportsCleanupFailureAlongsideOriginalFailure()
    {
        var failed = CreateSystem("test.init-primary-failure", isCritical: true,
            initialize: _ => Result.Failure(new Error(
                "test.init_failure", "Initialization failed.", ErrorSeverity.Error)));
        var cleanupFailure = new Error(
            "test.cleanup_failure", "Cleanup failed.", ErrorSeverity.Error);
        var cleanup = CreateSystem("test.init-cleanup-failure",
            stop: _ => Result.Failure(cleanupFailure));
        var coordinator = CreateCoordinator(failed, cleanup);

        var result = await coordinator.InitializeAsync();

        Assert.True(result.IsFailure);
        Assert.Equal("session.initialization_cleanup_failed", result.Error?.Code);
        Assert.Contains("test.init_failure", result.Error?.Message);
        Assert.Contains("test.cleanup_failure", result.Error?.Message);
        Assert.Equal(result.Error, coordinator.FailureReason);
        Assert.Equal(SessionState.Faulted, coordinator.State);
        Assert.Equal(1, cleanup.StopCount);
    }

    [Fact]
    public async Task InitializationFailure_ReportsUnexpectedCleanupException()
    {
        var failed = CreateSystem("test.init-primary-exception", isCritical: true,
            initialize: _ => Result.Failure(new Error(
                "test.init_failure", "Initialization failed.", ErrorSeverity.Error)));
        var cleanup = CreateSystem("test.init-cleanup-exception",
            stop: _ => throw new InvalidOperationException("Unexpected cleanup exception."));
        var coordinator = CreateCoordinator(failed, cleanup);

        var result = await coordinator.InitializeAsync();

        Assert.True(result.IsFailure);
        Assert.Equal("session.initialization_cleanup_failed", result.Error?.Code);
        Assert.Contains("test.init_failure", result.Error?.Message);
        Assert.Contains("Unexpected cleanup exception.", result.Error?.Message);
        Assert.Equal(result.Error, coordinator.FailureReason);
        Assert.Equal(SessionState.Faulted, coordinator.State);
        Assert.Equal(1, cleanup.StopCount);
    }

    [Fact]
    public async Task SecondaryInitializationFailure_LeavesTheSessionRunningAndIsVisible()
    {
        var failure = new Error("test.init_failure", "Initialization failed.", ErrorSeverity.Error);
        var failed = CreateSystem("test.a-failed", initialize: _ => Result.Failure(failure));
        var healthy = CreateSystem("test.b-healthy");
        var coordinator = CreateCoordinator(failed, healthy);

        Assert.True((await coordinator.InitializeAsync()).IsSuccess);
        Assert.True(coordinator.Update(TimeSpan.FromSeconds(1)).IsSuccess);

        Assert.Equal(SessionState.Running, coordinator.State);
        Assert.Null(coordinator.FailureReason);
        Assert.Equal((0, 1), (failed.ExecuteCount, healthy.ExecuteCount));
        Assert.Equal(failure, Assert.Single(coordinator.SystemFailures).Value);
    }

    [Fact]
    public async Task SecondaryFailureDuringAnUpdate_IsVisibleOnTheSession()
    {
        var failure = new Error("test.secondary_failure", "Secondary failure.", ErrorSeverity.Error);
        var failed = CreateSystem("test.failed", execute: _ => SystemExecutionResult.Failed(failure));
        var coordinator = CreateCoordinator(failed);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);
        Assert.Empty(coordinator.SystemFailures);

        Assert.True(coordinator.Update(TimeSpan.FromSeconds(1)).IsSuccess);

        Assert.Equal(failure, coordinator.SystemFailures[failed.Descriptor.Id]);
    }

    [Fact]
    public async Task CancelledInitialization_IsReportedAsSuchAndCleansUp()
    {
        using var cancellation = new CancellationTokenSource();
        var system = CreateSystem("test.cancelled", initialize: token =>
        {
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            return Result.Success();
        });
        var coordinator = CreateCoordinator(system);

        var result = await coordinator.InitializeAsync(cancellation.Token);

        Assert.Equal("session.initialization_cancelled", result.Error?.Code);
        Assert.Equal(ErrorSeverity.Warning, result.Error?.Severity);
        Assert.Equal(result.Error, coordinator.FailureReason);
        Assert.Empty(coordinator.SystemFailures);
        Assert.Equal(1, system.StopCount);
    }

    [Fact]
    public async Task UnexpectedInitializationException_FaultsTheSessionAndStopsWhatHadStarted()
    {
        var isBroken = false;
        var started = new FakeSystem("test.a-started")
        {
            OnInitialize = _ =>
            {
                isBroken = true;
                return ValueTask.FromResult(Result.Success());
            }
        };
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(started).IsSuccess);
        Assert.True(scheduler.Register(new UnreadableSystem("test.b-unreadable", () => isBroken)).IsSuccess);
        var coordinator = new SessionCoordinator(SessionId.New(), scheduler);

        var result = await coordinator.InitializeAsync();

        Assert.Equal("session.initialization_exception", result.Error?.Code);
        Assert.Equal(result.Error, coordinator.FailureReason);
        Assert.Equal(SessionState.Faulted, coordinator.State);
        Assert.Equal(1, started.StopCount);
    }

    [Fact]
    public async Task Pause_RequestedDuringInitialization_IsAppliedOnceTheSessionRuns()
    {
        var loading = new TaskCompletionSource<Result>();
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(new FakeSystem("test.loading")
        {
            OnInitialize = _ => new ValueTask<Result>(loading.Task)
        }).IsSuccess);
        var coordinator = new SessionCoordinator(SessionId.New(), scheduler);

        var initialization = coordinator.InitializeAsync().AsTask();
        var pause = coordinator.PauseAsync().AsTask();
        Assert.False(pause.IsCompleted);
        loading.SetResult(Result.Success());

        Assert.True((await initialization).IsSuccess);
        Assert.True((await pause).IsSuccess);
        Assert.Equal(SessionState.Paused, coordinator.State);
    }

    [Fact]
    public async Task FailedStop_KeepsTheOriginalFailureAndCanBeRetried()
    {
        var failure = new Error("test.failure", "Failure.", ErrorSeverity.Critical);
        var stopFailure = new Error("test.stop_failure", "Stop failure.", ErrorSeverity.Error);
        var canStop = false;
        var system = CreateSystem("test.failing", isCritical: true,
            execute: _ => SystemExecutionResult.Failed(failure),
            stop: _ => canStop ? Result.Success() : Result.Failure(stopFailure));
        var coordinator = CreateCoordinator(system);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);
        Assert.Equal(failure, coordinator.Update(TimeSpan.FromSeconds(1)).Error);

        var firstStop = await coordinator.StopAsync();

        Assert.Equal(stopFailure, firstStop.Error);
        Assert.Equal(failure, coordinator.FailureReason);
        Assert.Equal(SessionState.Faulted, coordinator.State);

        canStop = true;
        Assert.True((await coordinator.StopAsync()).IsSuccess);
        Assert.Equal(SessionState.Stopped, coordinator.State);
        Assert.Equal(2, system.StopCount);
    }

    [Fact]
    public async Task FailedStopOfAHealthySession_IsTheFailureReason()
    {
        var stopFailure = new Error("test.stop_failure", "Stop failure.", ErrorSeverity.Error);
        var coordinator = CreateCoordinator(
            CreateSystem("test.failing", stop: _ => Result.Failure(stopFailure)));
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        Assert.Equal(stopFailure, (await coordinator.StopAsync()).Error);

        Assert.Equal(stopFailure, coordinator.FailureReason);
        Assert.Equal(SessionState.Faulted, coordinator.State);
    }

    [Fact]
    public async Task StopFromPaused_IsTerminalAndStopsSystemsOnce()
    {
        var system = CreateSystem("test.stop");
        var coordinator = CreateCoordinator(system);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);
        Assert.True((await coordinator.PauseAsync()).IsSuccess);

        Assert.True((await coordinator.StopAsync()).IsSuccess);
        var secondStop = await coordinator.StopAsync();
        var resume = await coordinator.ResumeAsync();

        Assert.True(secondStop.IsFailure);
        Assert.True(resume.IsFailure);
        Assert.Equal(SessionState.Stopped, coordinator.State);
        Assert.Equal(1, system.StopCount);
    }

    [Fact]
    public async Task StopFromFaulted_CleansUpRemainingSystems()
    {
        var system = CreateSystem("test.faulted-stop", isCritical: true,
            execute: _ => SystemExecutionResult.Failed(new Error(
                "test.failure", "Failure.", ErrorSeverity.Critical)));
        var coordinator = CreateCoordinator(system);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);
        coordinator.ExecuteTick(Context(coordinator.Id));

        var result = await coordinator.StopAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal(SessionState.Stopped, coordinator.State);
        Assert.Equal(1, system.StopCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopRequestedByASystem_IsRefusedAndTheTickRunsToItsEnd(bool isCriticalAndFails)
    {
        SessionCoordinator? coordinator = null;
        ValueTask<Result> stop = default;
        var failure = new Error("test.failure", "Failure.", ErrorSeverity.Critical);
        var stopping = CreateSystem("test.a-stopping", isCritical: isCriticalAndFails, execute: _ =>
        {
            stop = coordinator!.StopAsync();
            return isCriticalAndFails
                ? SystemExecutionResult.Failed(failure)
                : SystemExecutionResult.Completed();
        });
        var following = CreateSystem("test.b-following");
        coordinator = CreateCoordinator(stopping, following);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        var tick = coordinator.ExecuteTick(Context(coordinator.Id));

        Assert.Equal("session.tick_in_progress", (await stop).Error?.Code);
        Assert.Equal(0, stopping.StopCount);
        if (isCriticalAndFails)
        {
            Assert.Equal(failure, tick.Error);
            Assert.Equal(SessionState.Faulted, coordinator.State);
        }
        else
        {
            Assert.Equal(2, tick.Value.Count);
            Assert.Equal(1, following.ExecuteCount);
            Assert.Equal(SessionState.Running, coordinator.State);
        }

        Assert.True((await coordinator.StopAsync()).IsSuccess);
        Assert.Equal(1, stopping.StopCount);
        Assert.Equal(1, following.StopCount);
    }

    [Fact]
    public async Task TickRequestedByASystem_IsRefused()
    {
        SessionCoordinator? coordinator = null;
        Error? nestedTick = null;
        Error? nestedUpdate = null;
        var system = CreateSystem("test.reentrant", execute: _ =>
        {
            nestedTick = coordinator!.ExecuteTick(Context(coordinator.Id)).Error;
            nestedUpdate = coordinator.Update(TimeSpan.FromSeconds(1)).Error;
            return SystemExecutionResult.Completed();
        });
        coordinator = CreateCoordinator(system);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        Assert.True(coordinator.ExecuteTick(Context(coordinator.Id)).IsSuccess);

        Assert.Equal("session.tick_in_progress", nestedTick?.Code);
        Assert.Equal("session.tick_in_progress", nestedUpdate?.Code);
        Assert.Equal(1, system.ExecuteCount);
    }

    [Fact]
    public async Task StateAndFailureReason_AreReadableWhileATickIsRunning()
    {
        using var tickStarted = new ManualResetEventSlim();
        using var finishTick = new ManualResetEventSlim();
        var system = CreateSystem("test.long-tick", execute: _ =>
        {
            tickStarted.Set();
            finishTick.Wait();
            return SystemExecutionResult.Completed();
        });
        var coordinator = CreateCoordinator(system);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        var tick = RunOnOwnThread(() => coordinator.ExecuteTick(Context(coordinator.Id)));
        try
        {
            Assert.True(tickStarted.Wait(Timeout));

            var read = RunOnOwnThread(() => (coordinator.State, coordinator.FailureReason));

            Assert.Equal((SessionState.Running, null), await read.WaitAsync(Timeout));
        }
        finally
        {
            finishTick.Set();
        }

        Assert.True((await tick.WaitAsync(Timeout)).IsSuccess);
    }

    [Fact]
    public void Constructor_RejectsEmptySessionId()
    {
        Assert.Throws<ArgumentException>(() =>
            new SessionCoordinator(default, new SimulationScheduler()));
    }

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static Task<T> RunOnOwnThread<T>(Func<T> action)
        => Task.Factory.StartNew(action, CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static SessionCoordinator CreateCoordinator(params TestSystem[] systems)
    {
        var scheduler = new SimulationScheduler();
        foreach (var system in systems)
            Assert.True(scheduler.Register(system).IsSuccess);

        // A frozen time source keeps the loop's work budget from depending on
        // the real time spent by this test run: with the default 4 ms budget,
        // a loaded machine could defer the first tick and Update would
        // succeed without executing any system.
        return new SessionCoordinator(
            SessionId.New(), scheduler, timeSource: new FakeMonotonicTimeSource());
    }

    private static SimulationStepContext Context(SessionId id)
        => new(id, 0, SimulationInstant.Zero, SimulationDuration.Zero);

    private static TestSystem CreateSystem(
        string id,
        SystemPriority priority = SystemPriority.Normal,
        bool isCritical = false,
        Func<SimulationStepContext, SystemExecutionResult>? execute = null,
        Func<CancellationToken, Result>? initialize = null,
        Func<CancellationToken, Result>? stop = null)
        => new(
            new SystemDescriptor(ContentId.Parse(id), 1, SimulationPhase.ScheduledSystems,
                priority, SimulationDuration.Zero, isCritical: isCritical),
            execute,
            initialize,
            stop);

    /// <summary>
    /// Frozen monotonic source: the loop never observes work time, so its
    /// budget never defers a tick. Same approach as SessionCoordinatorLoopTests.
    /// </summary>
    private sealed class FakeMonotonicTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }

    /// <summary>Throws outside the methods whose exceptions the scheduler converts.</summary>
    private sealed class UnreadableSystem(string id, Func<bool> isBroken) : ISimulationSystem
    {
        private readonly FakeSystem _inner = new(id);

        public SystemDescriptor Descriptor
            => isBroken() ? throw new InvalidOperationException("Broken.") : _inner.Descriptor;

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
            => _inner.InitializeAsync(cancellationToken);

        public SystemExecutionResult Execute(in SimulationStepContext context)
            => _inner.Execute(in context);

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => _inner.StopAsync(cancellationToken);
    }

    private sealed class TestSystem(
        SystemDescriptor descriptor,
        Func<SimulationStepContext, SystemExecutionResult>? execute,
        Func<CancellationToken, Result>? initialize,
        Func<CancellationToken, Result>? stop) : ISimulationSystem
    {
        public SystemDescriptor Descriptor { get; } = descriptor;
        public int InitializeCount { get; private set; }
        public int ExecuteCount { get; private set; }
        public int StopCount { get; private set; }

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
        {
            InitializeCount++;
            return ValueTask.FromResult(initialize?.Invoke(cancellationToken) ?? Result.Success());
        }

        public SystemExecutionResult Execute(in SimulationStepContext context)
        {
            ExecuteCount++;
            return execute?.Invoke(context) ?? SystemExecutionResult.Completed();
        }

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
        {
            StopCount++;
            return ValueTask.FromResult(stop?.Invoke(cancellationToken) ?? Result.Success());
        }
    }
}
