using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.AI.Tests;

public sealed class SessionNeedsTests
{
    [Fact]
    public async Task SaveAndRestore_KeepsTheNeedsEvolving()
    {
        // Source session: a character with needs grows hungry for 2.5 s.
        var writer = new RecordingWriter();
        var store = new EntityStore();
        var entitySystem = new EntityStoreSystem(store, CodecsWithNeeds());
        var needsSystem = new NeedsSystem(store);
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(entitySystem).IsSuccess);
        Assert.True(scheduler.Register(needsSystem).IsSuccess);
        var session = new SessionCoordinator(SessionId.New(), scheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null));
        Assert.True((await session.InitializeAsync()).IsSuccess);
        var id = store.Create().Value;
        Assert.True(store.Set(id, Needs.Fresh).IsSuccess);

        Assert.True(session.Update(TimeSpan.FromSeconds(2.5)).IsSuccess);
        Assert.Equal(new Needs(2, 98), store.Get<Needs>(id).Value);

        Assert.True((await session.SaveAsync()).IsSuccess);
        var capture = writer.Last;
        Assert.NotNull(capture);
        Assert.Contains(capture!.Systems, entry =>
            entry.SystemId == ContentId.Parse("ai.needs")
            && entry.State is null);
        Assert.True((await session.StopAsync()).IsSuccess);

        // Brand-new session: the needs come back and keep evolving from there.
        var restoredStore = new EntityStore();
        var restoredEntitySystem =
            new EntityStoreSystem(restoredStore, CodecsWithNeeds());
        var restoredNeedsSystem = new NeedsSystem(restoredStore);
        var restoredScheduler = new SimulationScheduler();
        Assert.True(restoredScheduler.Register(restoredEntitySystem).IsSuccess);
        Assert.True(restoredScheduler.Register(restoredNeedsSystem).IsSuccess);
        var restored = new SessionCoordinator(capture.SessionId, restoredScheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(
                new RecordingWriter(), automaticInterval: null));
        Assert.True((await restored.InitializeRestoredAsync(capture)).IsSuccess);

        // Nothing moved while the game was closed.
        Assert.Equal(new Needs(2, 98), restoredStore.Get<Needs>(id).Value);

        Assert.True((await restored.ResumeAsync()).IsSuccess);
        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.Equal(new Needs(3, 97), restoredStore.Get<Needs>(id).Value);
    }

    private static ComponentCodecRegistry CodecsWithNeeds()
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new NeedsCodec()).IsSuccess);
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
