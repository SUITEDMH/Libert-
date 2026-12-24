using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;
using Libert.World;

namespace Libert.AI.Tests;

public sealed class SessionWanderRestoreTests
{
    [Fact]
    public async Task SaveAndRestore_KeepsTheWalkerOnItsPath()
    {
        // Source session: a walker reaches its goal on tick four, draws a
        // new target from the stream, and walks on for one more tick.
        var writer = new RecordingWriter();
        var (source, sourceStore) = BuildSession(writer, seed: 7);
        Assert.True((await source.InitializeAsync()).IsSuccess);
        var npc = CreateWalker(sourceStore);

        Assert.True(source.Update(TimeSpan.FromSeconds(5)).IsSuccess);
        var savedLocation = sourceStore.Get<Location>(npc).Value.Position;
        var savedWalker = sourceStore.Get<Walker>(npc).Value;
        Assert.True((await source.SaveAsync()).IsSuccess);
        var capture = writer.Last;
        Assert.NotNull(capture);
        Assert.NotNull(capture!.Randomness);
        Assert.True((await source.StopAsync()).IsSuccess);

        // A fresh host that chose another seed: the restore must replace it
        // with the captured seed and stream states, not keep the host's.
        var (restored, restoredStore) = BuildSession(
            new RecordingWriter(), seed: 999, capture.SessionId);
        var restoredInit = await restored.InitializeRestoredAsync(capture);
        Assert.True(restoredInit.IsSuccess, restoredInit.Error?.Message);
        Assert.Equal(savedLocation,
            restoredStore.Get<Location>(npc).Value.Position);
        Assert.Equal(savedWalker, restoredStore.Get<Walker>(npc).Value);
        Assert.True((await restored.ResumeAsync()).IsSuccess);
        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);

        // A third session replaying all six seconds from the same seed must
        // land on the exact same walker: restore resumed the stream, it did
        // not restart it and did not keep the host's seed.
        var (replay, replayStore) = BuildSession(
            new RecordingWriter(), seed: 7);
        Assert.True((await replay.InitializeAsync()).IsSuccess);
        var replayNpc = CreateWalker(replayStore);
        Assert.True(replay.Update(TimeSpan.FromSeconds(6)).IsSuccess);

        Assert.Equal(replayStore.Get<Location>(replayNpc).Value.Position,
            restoredStore.Get<Location>(npc).Value.Position);
        Assert.Equal(replayStore.Get<Walker>(replayNpc).Value,
            restoredStore.Get<Walker>(npc).Value);
    }

    private static (SessionCoordinator Session, EntityStore Store)
        BuildSession(RecordingWriter writer, ulong seed,
            SessionId? sessionId = null)
    {
        var randomness = new SimulationRandomness(seed);
        var store = new EntityStore();
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new LocationCodec()).IsSuccess);
        Assert.True(codecs.Register(new ZoneCodec()).IsSuccess);
        Assert.True(codecs.Register(new WalkerCodec()).IsSuccess);

        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(
            new EntityStoreSystem(store, codecs)).IsSuccess);
        Assert.True(scheduler.Register(
            new WanderSystem(store, randomness)).IsSuccess);

        var session = new SessionCoordinator(
            sessionId ?? SessionId.New(), scheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(writer,
                automaticInterval: null),
            randomness: randomness);
        return (session, store);
    }

    /// <summary>
    /// The map and its one walker, created after the session started: an
    /// arrival on tick four needs a path of about 35 units at 10 per second.
    /// </summary>
    private static EntityId CreateWalker(EntityStore store)
    {
        Assert.True(Zones.Create(store, "plain",
            new ZoneBounds(0, 0, 100, 100)).IsSuccess);
        var npc = store.Create().Value;
        Assert.True(store.Set(npc, new Location(new WorldPosition(0, 0)))
            .IsSuccess);
        Assert.True(store.Set(npc, new Walker(
                new WorldPosition(25, 25), SpeedPerSecond: 10,
                CarryUnitTicks: 0)).IsSuccess);
        return npc;
    }

    private sealed class RecordingWriter : ISessionCaptureWriter
    {
        public SessionCapture? Last { get; private set; }

        public ValueTask<Result> WriteAsync(
            SessionCapture capture, CancellationToken cancellationToken)
        {
            Last = capture;
            return ValueTask.FromResult(Result.Success());
        }
    }

    /// <summary>Frozen monotonic source: the loop's work budget never defers a tick.</summary>
    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }
}
