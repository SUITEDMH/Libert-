using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Tests.Scheduling;
using Libert.Simulation.Time;

namespace Libert.Simulation.Tests.Sessions;

public sealed class SessionRestoreTests
{
    [Fact]
    public async Task Restore_EndsRunning_WithTheCapturedTimeAndNoTick()
    {
        var capture = await SaveAndStopAsync();

        var system = new FakeSystem("test.first", isCritical: true);
        var (restored, _) = CreateSession(capture.SessionId, system);
        Assert.True((await restored.InitializeRestoredAsync(capture)).IsSuccess);

        Assert.Equal(SessionState.Running, restored.State);
        Assert.Equal(capture.Instant, restored.Clock.CurrentInstant);
        Assert.Equal(capture.PendingDuration, restored.Clock.PendingDuration);
        Assert.Equal(capture.PendingFractionalTicks, restored.Clock.PendingFractionalTicks);
        Assert.Equal(capture.Speed, restored.Clock.Speed);
        Assert.Equal(capture.LastCompletedTickIndex, restored.LastCompletedTickIndex);
        Assert.Empty(system.Contexts);
        Assert.Equal(1, system.InitializeCount);
    }

    [Fact]
    public async Task Restore_IsImmediatelyRunnable_WithoutAResumeCall()
    {
        var capture = await SaveAndStopAsync();
        var (restored, _) = CreateSession(
            capture.SessionId, new FakeSystem("test.first", isCritical: true));
        Assert.True((await restored.InitializeRestoredAsync(capture)).IsSuccess);

        // The restore lands Running: the host never has to resume for the
        // next update to be accepted.
        Assert.Equal(SessionState.Running, restored.State);
        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.NotEqual(capture.Instant, restored.Clock.CurrentInstant);
    }

    [Fact]
    public async Task Restore_PausedCapture_ActivatesRunningWithoutAResumeCall()
    {
        var capture = (await SaveAndStopAsync()) with { State = SessionState.Paused };
        var system = new FakeSystem("test.first", isCritical: true);
        var (restored, _) = CreateSession(capture.SessionId, system);

        Assert.True((await restored.InitializeRestoredAsync(capture)).IsSuccess);

        Assert.Equal(SessionState.Running, restored.State);
        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.NotEqual(capture.Instant, restored.Clock.CurrentInstant);
    }

    [Fact]
    public async Task Restore_ContinuesWhereTheSaveLeftOff()
    {
        var capture = await SaveAndStopAsync();
        var system = new FakeSystem("test.first", isCritical: true);
        var (restored, _) = CreateSession(capture.SessionId, system);
        Assert.True((await restored.InitializeRestoredAsync(capture)).IsSuccess);

        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);

        Assert.Equal(Seconds(3), restored.Clock.CurrentInstant);
        Assert.Equal(2, restored.LastCompletedTickIndex);
        var context = Assert.Single(system.Contexts);
        Assert.Equal(2, context.TickIndex);
        Assert.Equal(Seconds(2), context.Instant);
        Assert.Equal(new SimulationDuration(TimeSpan.TicksPerSecond), context.Delta);
    }

    [Fact]
    public async Task Restore_WithMaximumCompletedTickIndex_IsRefusedBeforeInitialization()
    {
        var capture = CaptureWith() with { LastCompletedTickIndex = long.MaxValue };
        var system = new FakeSystem("test.first", isCritical: true);
        var (restored, _) = CreateSession(capture.SessionId, system);

        var result = await restored.InitializeRestoredAsync(capture);

        Assert.True(result.IsFailure);
        Assert.Equal("session.invalid_capture", result.Error?.Code);
        Assert.Equal(SessionState.Created, restored.State);
        Assert.Equal(0, system.InitializeCount);
    }

    [Fact]
    public async Task Restore_WithTimeBeyondRemainingTimeline_IsRefusedBeforeInitialization()
    {
        var capture = (await SaveAndStopAsync()) with
        {
            Instant = new SimulationInstant(long.MaxValue - 5),
            PendingDuration = new SimulationDuration(6),
            PendingFractionalTicks = 0m
        };
        var system = new FakeSystem("test.first", isCritical: true);
        var (restored, _) = CreateSession(capture.SessionId, system);

        var result = await restored.InitializeRestoredAsync(capture);

        Assert.True(result.IsFailure);
        Assert.Equal("session.invalid_capture", result.Error?.Code);
        Assert.Equal(SessionState.Created, restored.State);
        Assert.Equal(0, system.InitializeCount);
    }

    [Fact]
    public async Task Restore_RejectsACaptureOfAnotherSession()
    {
        var capture = await SaveAndStopAsync();
        var system = new FakeSystem("test.first", isCritical: true);
        var (restored, _) = CreateSession(SessionId.New(), system);

        var result = await restored.InitializeRestoredAsync(capture);

        Assert.True(result.IsFailure);
        Assert.Equal("session.capture_mismatch", result.Error?.Code);
        Assert.Equal(SessionState.Created, restored.State);
        Assert.Equal(0, system.InitializeCount);
    }

    [Theory]
    [InlineData(SessionState.Stopping)]
    [InlineData(SessionState.Stopped)]
    [InlineData(SessionState.Faulted)]
    public async Task Restore_OnlyAcceptsCapturesTakenWhileRunningOrPaused(SessionState state)
    {
        var capture = CaptureWith(state: state);
        var (restored, _) = CreateSession(
            capture.SessionId, new FakeSystem("test.first", isCritical: true));

        var result = await restored.InitializeRestoredAsync(capture);

        Assert.True(result.IsFailure);
        Assert.Equal("session.invalid_capture", result.Error?.Code);
        Assert.Equal(SessionState.Created, restored.State);
    }

    [Fact]
    public async Task Restore_RefusesADifferentSimulationStep()
    {
        var capture = CaptureWith(
            step: new SimulationDuration(2 * TimeSpan.TicksPerSecond));
        var (restored, _) = CreateSession(
            capture.SessionId, new FakeSystem("test.first", isCritical: true));

        var result = await restored.InitializeRestoredAsync(capture);

        Assert.True(result.IsFailure);
        Assert.Equal("session.capture_step_mismatch", result.Error?.Code);
        Assert.Equal(SessionState.Created, restored.State);
    }

    [Fact]
    public async Task Restore_WithDifferentSystems_FaultsAndReleasesTheSystems()
    {
        var capture = await SaveAndStopAsync();
        var other = new FakeSystem("test.other", isCritical: true);
        var (restored, _) = CreateSession(capture.SessionId, other);

        var result = await restored.InitializeRestoredAsync(capture);

        Assert.True(result.IsFailure);
        Assert.Equal(SessionState.Faulted, restored.State);
        Assert.Equal("scheduler.restore_unknown_system", restored.FailureReason?.Code);
        Assert.Equal(1, other.StopCount);
    }

    [Fact]
    public async Task Restore_GivesTheSystemsTheirSavedStateAndCarriesOn()
    {
        var writer = new FakeCaptureWriter();
        var sourceSystem = new CountingSystem();
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(sourceSystem).IsSuccess);
        var source = new SessionCoordinator(SessionId.New(), scheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null));
        Assert.True((await source.InitializeAsync()).IsSuccess);
        Assert.True(source.Update(TimeSpan.FromSeconds(2.5)).IsSuccess);
        Assert.Equal(2, sourceSystem.Count);
        Assert.True((await source.SaveAsync()).IsSuccess);
        var capture = Assert.Single(writer.Received);
        Assert.Equal("{\"count\":2}", Assert.Single(capture.Systems).State);
        Assert.True((await source.StopAsync()).IsSuccess);

        var restoredSystem = new CountingSystem();
        var (restored, _) = CreateSession(capture.SessionId, restoredSystem);
        Assert.True((await restored.InitializeRestoredAsync(capture)).IsSuccess);
        Assert.Equal("{\"count\":2}", restoredSystem.ReceivedState);
        Assert.Equal(2, restoredSystem.Count);

        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);

        Assert.Equal(3, restoredSystem.Count);
        Assert.Equal("{\"count\":3}", restoredSystem.CaptureState());
        Assert.Equal(Seconds(3), restored.Clock.CurrentInstant);
    }

    [Fact]
    public async Task Restore_WithMalformedCaptureCollections_IsRefusedBeforeInitialization()
    {
        for (var variant = 0; variant < 4; variant++)
        {
            var capture = CaptureWith();
            capture = variant switch
            {
                0 => capture with { Systems = default },
                1 => capture with { Systems = [null!] },
                2 => capture with { Randomness = new RandomnessCapture(42, default) },
                _ => capture with { Randomness = new RandomnessCapture(42, [null!]) }
            };
            var system = new FakeSystem("test.first", isCritical: true);
            var (restored, _) = CreateSession(capture.SessionId, system,
                variant >= 2 ? new SimulationRandomness() : null);

            var result = await restored.InitializeRestoredAsync(capture);

            Assert.True(result.IsFailure, $"variant {variant}");
            Assert.Equal("session.invalid_capture", result.Error?.Code);
            Assert.Equal(SessionState.Created, restored.State);
            Assert.Equal(0, system.InitializeCount);
        }
    }

    private static SessionCapture CaptureWith(
        SessionState state = SessionState.Running,
        SimulationDuration? step = null,
        SessionId? sessionId = null)
        => new(sessionId ?? SessionId.New(), SnapshotKind.Manual, state,
            Seconds(2), 1, step ?? SimulationClock.DefaultStep, SimulationSpeed.Normal,
            SimulationDuration.Zero, 0m);

    /// <summary>Session of two completed ticks whose capture is saved, then stopped.</summary>
    private static async Task<SessionCapture> SaveAndStopAsync()
    {
        var writer = new FakeCaptureWriter();
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(
            new FakeSystem("test.first", isCritical: true)).IsSuccess);
        var session = new SessionCoordinator(SessionId.New(), scheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null));
        Assert.True((await session.InitializeAsync()).IsSuccess);
        Assert.True(session.Update(TimeSpan.FromSeconds(2.5)).IsSuccess);
        Assert.True((await session.SaveAsync()).IsSuccess);
        var capture = Assert.Single(writer.Received);
        Assert.True((await session.StopAsync()).IsSuccess);
        return capture;
    }

    private static (SessionCoordinator Session, ISimulationSystem System) CreateSession(
        SessionId id, ISimulationSystem system, SimulationRandomness? randomness = null)
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(system).IsSuccess);
        var session = new SessionCoordinator(id, scheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(new FakeCaptureWriter(), null),
            randomness: randomness);
        return (session, system);
    }

    private static SimulationInstant Seconds(long seconds)
        => new(seconds * TimeSpan.TicksPerSecond);

    /// <summary>Frozen monotonic source: the loop's work budget never defers a tick.</summary>
    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }

    /// <summary>Counter whose JSON state must survive a save and a restore.</summary>
    private sealed class CountingSystem : ISimulationSystem, IStatefulSimulationSystem
    {
        public SystemDescriptor Descriptor { get; } = new(
            ContentId.Parse("test.counter"), 1, SimulationPhase.ScheduledSystems,
            SystemPriority.Normal, SimulationDuration.Zero);

        public int Count { get; private set; }
        public string? ReceivedState { get; private set; }

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public SystemExecutionResult Execute(in SimulationStepContext context)
        {
            Count++;
            return SystemExecutionResult.Completed();
        }

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public string? CaptureState() => Count == 0 ? null : $"{{\"count\":{Count}}}";

        public Result RestoreState(string? state)
        {
            ReceivedState = state;
            if (state is null)
            {
                Count = 0;
                return Result.Success();
            }

            try
            {
                Count = System.Text.Json.JsonDocument.Parse(state)
                    .RootElement.GetProperty("count").GetInt32();
                return Result.Success();
            }
            catch (Exception exception) when (exception is System.Text.Json.JsonException
                or InvalidOperationException or FormatException)
            {
                return Result.Failure(new Error("test.invalid_state",
                    "The state is not a valid count.", ErrorSeverity.Error));
            }
        }
    }
}
