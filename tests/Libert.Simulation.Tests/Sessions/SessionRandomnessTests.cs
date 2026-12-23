using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Tests.Scheduling;
using Libert.Simulation.Time;

namespace Libert.Simulation.Tests.Sessions;

public sealed class SessionRandomnessTests
{
    [Fact]
    public async Task Save_CapturesTheSeedAndTheTouchedStreams()
    {
        var randomness = new SimulationRandomness(7);
        var writer = new FakeCaptureWriter();
        var (session, _) = CreateSession(SessionId.New(), writer, randomness);
        Assert.True((await session.InitializeAsync()).IsSuccess);
        var id = ContentId.Parse("test.roll");
        var stream = randomness.ForSystem(id);
        _ = stream.NextUInt64();

        Assert.True((await session.SaveAsync()).IsSuccess);

        var capture = Assert.Single(writer.Received);
        Assert.NotNull(capture.Randomness);
        Assert.Equal(7ul, capture.Randomness!.SessionSeed);
        var entry = Assert.Single(capture.Randomness.Streams);
        Assert.Equal("test.roll", entry.StreamId.Value);
        var (state0, state1, state2, state3) = stream.GetState();
        Assert.Equal((state0, state1, state2, state3),
            (entry.State0, entry.State1, entry.State2, entry.State3));
    }

    [Fact]
    public async Task Save_WithoutRandomness_CapturesNone()
    {
        var writer = new FakeCaptureWriter();
        var (session, _) = CreateSession(SessionId.New(), writer, randomness: null);
        Assert.True((await session.InitializeAsync()).IsSuccess);

        Assert.True((await session.SaveAsync()).IsSuccess);

        Assert.Null(Assert.Single(writer.Received).Randomness);
    }

    [Fact]
    public async Task Restore_ACaptureWithRandomnessWithoutAGenerator_IsRefused()
    {
        var capture = await SaveWithRandomnessAsync();
        var (restored, _) = CreateSession(
            capture.SessionId, new FakeCaptureWriter(), randomness: null);

        var result = await restored.InitializeRestoredAsync(capture);

        Assert.True(result.IsFailure);
        Assert.Equal("session.randomness_mismatch", result.Error?.Code);
        Assert.Equal(SessionState.Created, restored.State);
    }

    [Fact]
    public async Task Restore_ACaptureWithoutRandomnessWithAGenerator_IsRefused()
    {
        var capture = await SaveWithRandomnessAsync();
        var captureWithoutRandomness = capture with { Randomness = null };
        var (restored, _) = CreateSession(
            capture.SessionId, new FakeCaptureWriter(), new SimulationRandomness(1));

        var result = await restored.InitializeRestoredAsync(captureWithoutRandomness);

        Assert.True(result.IsFailure);
        Assert.Equal("session.randomness_mismatch", result.Error?.Code);
        Assert.Equal(SessionState.Created, restored.State);
    }

    [Fact]
    public async Task Restore_KeepsTheRandomStreamsGoing()
    {
        var capture = await SaveWithRandomnessAsync();
        var targetRandomness = new SimulationRandomness();
        var (restored, _) = CreateSession(
            capture.SessionId, new FakeCaptureWriter(), targetRandomness);
        var id = ContentId.Parse("test.roll");

        // The save caught the stream after its first number; the next one must
        // be the second of the very same sequence.
        var source = new SimulationRandomness(42);
        var sourceStream = source.ForSystem(id);
        _ = sourceStream.NextUInt64();
        var expectedNext = sourceStream.NextUInt64();

        Assert.True((await restored.InitializeRestoredAsync(capture)).IsSuccess);

        Assert.Equal(42ul, targetRandomness.SessionSeed);
        Assert.Equal(expectedNext, targetRandomness.ForSystem(id).NextUInt64());
    }

    /// <summary>Session with randomness, one number drawn, saved and stopped.</summary>
    private static async Task<SessionCapture> SaveWithRandomnessAsync()
    {
        var randomness = new SimulationRandomness(42);
        var writer = new FakeCaptureWriter();
        var (session, _) = CreateSession(SessionId.New(), writer, randomness);
        Assert.True((await session.InitializeAsync()).IsSuccess);
        _ = randomness.ForSystem(ContentId.Parse("test.roll")).NextUInt64();
        Assert.True((await session.SaveAsync()).IsSuccess);
        var capture = Assert.Single(writer.Received);
        Assert.True((await session.StopAsync()).IsSuccess);
        return capture;
    }

    private static (SessionCoordinator Session, ISimulationSystem System) CreateSession(
        SessionId id,
        FakeCaptureWriter writer,
        SimulationRandomness? randomness)
    {
        var scheduler = new SimulationScheduler();
        var system = new FakeSystem("test.first", isCritical: true);
        Assert.True(scheduler.Register(system).IsSuccess);
        var session = new SessionCoordinator(id, scheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null),
            randomness: randomness);
        return (session, system);
    }

    /// <summary>Frozen monotonic source: the loop's work budget never defers a tick.</summary>
    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }
}
