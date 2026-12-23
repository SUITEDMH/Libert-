using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

public sealed class SessionRestoreRoundTripTests
{
    [Fact]
    public async Task SaveStopRestoreResume_RoundTripsThroughSqlite()
    {
        await using var database = new TestDatabase();
        SessionCapture capture;

        // Play, save and stop the first session; its store closes with it.
        await using (var store = await database.OpenStoreAsync())
        {
            var writer = new SqliteSessionCaptureWriter(store);
            var system = new CounterSystem();
            var scheduler = new SimulationScheduler();
            Assert.True(scheduler.Register(system).IsSuccess);
            var session = new SessionCoordinator(SessionId.New(), scheduler,
                timeSource: new FrozenTimeSource(),
                loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
                saveOptions: new SessionSaveOptions(writer, automaticInterval: null));
            Assert.True((await session.InitializeAsync()).IsSuccess);
            Assert.True(session.Update(TimeSpan.FromSeconds(2.5)).IsSuccess);
            Assert.Equal(2, system.Count);
            Assert.True((await session.SaveAsync()).IsSuccess);

            var saved = await store.LoadLatestAsync(session.Id);
            Assert.True(saved.IsSuccess);
            capture = SqliteSessionCaptureWriter.ReadCapture(saved.Value!).Value;
            Assert.True((await session.StopAsync()).IsSuccess);
        }

        // Restore in a brand-new session, from a brand-new store on the same file.
        await using var reopened = await database.OpenStoreAsync();
        var loaded = await reopened.LoadLatestAsync(capture.SessionId);
        Assert.True(loaded.IsSuccess);
        var restoredCapture = SqliteSessionCaptureWriter.ReadCapture(loaded.Value!).Value;
        Assert.Equal(
            capture with { Systems = ImmutableArray<SystemStateCapture>.Empty },
            restoredCapture with { Systems = ImmutableArray<SystemStateCapture>.Empty });
        Assert.Equal(capture.Systems.ToArray(), restoredCapture.Systems.ToArray());

        var restoredSystem = new CounterSystem();
        var restoredScheduler = new SimulationScheduler();
        Assert.True(restoredScheduler.Register(restoredSystem).IsSuccess);
        var restored = new SessionCoordinator(restoredCapture.SessionId, restoredScheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(
                new SqliteSessionCaptureWriter(reopened), automaticInterval: null));
        Assert.True((await restored.InitializeRestoredAsync(restoredCapture)).IsSuccess);

        // The saved state is applied, and no time passed while the game was closed.
        Assert.Equal(SessionState.Paused, restored.State);
        Assert.Equal(2, restoredSystem.Count);
        Assert.Equal(capture.Instant, restored.Clock.CurrentInstant);
        Assert.Equal(capture.LastCompletedTickIndex, restored.LastCompletedTickIndex);

        Assert.True((await restored.ResumeAsync()).IsSuccess);
        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);

        Assert.Equal(3, restoredSystem.Count);
        Assert.Equal(new SimulationInstant(3 * TimeSpan.TicksPerSecond),
            restored.Clock.CurrentInstant);
        Assert.Equal(2, restored.LastCompletedTickIndex);
    }

    [Fact]
    public void Payload_RoundTripsTheStateOfTheSystems()
    {
        var capture = CaptureWith(
            new SystemStateCapture(ContentId.Parse("test.counter"), 2,
                "{\"count\":3}",
                new SimulationInstant(4 * TimeSpan.TicksPerSecond),
                new SimulationInstant(2 * TimeSpan.TicksPerSecond)),
            new SystemStateCapture(ContentId.Parse("test.plain"), 1, null, null, null));

        var restored = SessionCapturePayload.FromJson(
            SessionCapturePayload.ToJson(capture));

        Assert.True(restored.IsSuccess);
        Assert.Equal(
            capture with { Systems = ImmutableArray<SystemStateCapture>.Empty },
            restored.Value with { Systems = ImmutableArray<SystemStateCapture>.Empty });
        Assert.Equal(capture.Systems.ToArray(), restored.Value.Systems.ToArray());
    }

    [Fact]
    public void Payload_RejectsAnUnknownFieldOfASystem()
    {
        var payload = SessionCapturePayload.ToJson(CaptureWith(
                new SystemStateCapture(ContentId.Parse("test.counter"), 1, null, null, null)))
            .Replace("\"contractVersion\":1", "\"contractVersion\":1,\"bogus\":2");

        var result = SessionCapturePayload.FromJson(payload);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture_payload", result.Error?.Code);
    }

    [Fact]
    public void Payload_RejectsTheSameSystemTwice()
    {
        var system = new SystemStateCapture(
            ContentId.Parse("test.counter"), 1, null, null, null);

        var result = SessionCapturePayload.FromJson(
            SessionCapturePayload.ToJson(CaptureWith(system, system)));

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture_payload", result.Error?.Code);
    }

    [Fact]
    public void Payload_RoundTripsTheRandomness()
    {
        var capture = CaptureWith() with
        {
            Randomness = new RandomnessCapture(
                42,
                [new RandomStateCapture(
                    ContentId.Parse("test.roll"),
                    SimulationRandomStream.AlgorithmName,
                    SimulationRandomStream.AlgorithmVersion,
                    1, 2, 3, 4)])
        };

        var restored = SessionCapturePayload.FromJson(
            SessionCapturePayload.ToJson(capture));

        Assert.True(restored.IsSuccess);
        Assert.Equal(capture.Randomness!.SessionSeed, restored.Value.Randomness!.SessionSeed);
        Assert.Equal(capture.Randomness.Streams.ToArray(),
            restored.Value.Randomness.Streams.ToArray());
    }

    [Fact]
    public void Payload_RejectsADuplicateRandomStream()
    {
        var stream = new RandomStateCapture(
            ContentId.Parse("test.roll"),
            SimulationRandomStream.AlgorithmName,
            SimulationRandomStream.AlgorithmVersion,
            1, 2, 3, 4);
        var capture = CaptureWith() with
        {
            Randomness = new RandomnessCapture(42, [stream, stream])
        };

        var result = SessionCapturePayload.FromJson(
            SessionCapturePayload.ToJson(capture));

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture_payload", result.Error?.Code);
    }

    [Fact]
    public async Task WriteAsync_RejectsADuplicateRandomStream()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        var stream = new RandomStateCapture(
            ContentId.Parse("test.roll"),
            SimulationRandomStream.AlgorithmName,
            SimulationRandomStream.AlgorithmVersion,
            1, 2, 3, 4);
        var capture = CaptureWith() with
        {
            Randomness = new RandomnessCapture(42, [stream, stream])
        };

        var result = await writer.WriteAsync(capture);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture", result.Error?.Code);
        Assert.Empty((await store.ListAsync()).Value);
    }

    [Fact]
    public async Task WriteAsync_RejectsTheSameSystemTwice()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        var system = new SystemStateCapture(
            ContentId.Parse("test.counter"), 1, null, null, null);

        var result = await writer.WriteAsync(CaptureWith(system, system));

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture", result.Error?.Code);
        Assert.Empty((await store.ListAsync()).Value);
    }

    private static SessionCapture CaptureWith(params SystemStateCapture[] systems)
        => new(SessionId.New(), SnapshotKind.Manual, SessionState.Running,
            new SimulationInstant(2 * TimeSpan.TicksPerSecond), 1,
            new SimulationDuration(TimeSpan.TicksPerSecond), SimulationSpeed.Normal,
            new SimulationDuration(TimeSpan.TicksPerSecond / 2), 0.25m)
        {
            Systems = [.. systems]
        };



    /// <summary>Frozen monotonic source: the loop's work budget never defers a tick.</summary>
    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }

    /// <summary>Counter whose JSON state must survive a save and a restore.</summary>
    private sealed class CounterSystem : ISimulationSystem, IStatefulSimulationSystem
    {
        public SystemDescriptor Descriptor { get; } = new(
            ContentId.Parse("test.counter"), 1, SimulationPhase.ScheduledSystems,
            SystemPriority.Normal, SimulationDuration.Zero);

        public int Count { get; private set; }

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
