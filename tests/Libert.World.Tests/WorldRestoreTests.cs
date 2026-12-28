using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Entities;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.World.Tests;

public sealed class WorldRestoreTests
{
    [Fact]
    public async Task SaveAndRestore_KeepsTheZonesAndTheLocations()
    {
        // Source session: a valley with a hamlet inside, a mover standing there.
        var writer = new RecordingWriter();
        var store = new EntityStore();
        var entitySystem = new EntityStoreSystem(store, CodecsWithWorld());
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(entitySystem).IsSuccess);
        var session = new SessionCoordinator(SessionId.New(), scheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null));
        Assert.True((await session.InitializeAsync()).IsSuccess);

        var valley = Zones.Create(store, "Valley",
            new ZoneBounds(0, 0, 100, 100), scale: Scale(2)).Value;
        var hamlet = Zones.Create(store, "Hamlet",
            new ZoneBounds(10, 10, 40, 40), valley, scale: Scale(0.5m)).Value;
        var mover = store.Create().Value;
        Assert.True(store.Set(mover,
            new Location(new WorldPosition(20, 20))).IsSuccess);

        Assert.True((await session.SaveAsync()).IsSuccess);
        var capture = writer.Last;
        Assert.NotNull(capture);
        Assert.True((await session.StopAsync()).IsSuccess);

        // Brand-new session: the map comes back whole.
        var restoredStore = new EntityStore();
        var restoredSystem =
            new EntityStoreSystem(restoredStore, CodecsWithWorld());
        var restoredScheduler = new SimulationScheduler();
        Assert.True(restoredScheduler.Register(restoredSystem).IsSuccess);
        var restored = new SessionCoordinator(capture!.SessionId, restoredScheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(
                new RecordingWriter(), automaticInterval: null));
        var restore = await restored.InitializeRestoredAsync(capture);
        Assert.True(restore.IsSuccess, $"restore failed: {restore.Error}");

        Assert.Equal(3, restoredStore.Count);
        var restoredHamlet = restoredStore.Get<Zone>(hamlet).Value;
        Assert.Equal("Hamlet", restoredHamlet.Name);
        Assert.Equal(new ZoneBounds(10, 10, 40, 40), restoredHamlet.Bounds);
        Assert.Equal(valley, restoredHamlet.Parent);
        Assert.Equal(Scale(2), restoredStore.Get<Zone>(valley).Value.Scale);
        Assert.Equal(Scale(0.5m), restoredHamlet.Scale);
        Assert.Equal(new[] { valley }.ToArray(),
            Zones.Ancestors(restoredStore, hamlet).Value.ToArray());
        Assert.Equal(hamlet,
            Zones.At(restoredStore, new WorldPosition(20, 20)).Value);
        Assert.Equal(valley,
            Zones.At(restoredStore, new WorldPosition(75, 75)).Value);
        Assert.Equal("world.no_zone",
            Zones.At(restoredStore, new WorldPosition(-5, -5)).Error?.Code);
        Assert.Equal(new WorldPosition(20, 20),
            restoredStore.Get<Location>(mover).Value.Position);
    }

    private static ZoneScale Scale(decimal value)
    {
        var result = ZoneScale.Create(value);
        Assert.True(result.IsSuccess, result.Error?.Message);
        return result.Value;
    }

    private static ComponentCodecRegistry CodecsWithWorld()
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new ZoneCodec()).IsSuccess);
        Assert.True(codecs.Register(new LocationCodec()).IsSuccess);
        return codecs;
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
