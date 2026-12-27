using System.Collections.Immutable;
using Libert.Characters;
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

public sealed class SessionHealthRestoreTests
{
    [Fact]
    public async Task SaveAndRestore_KeepsTheCoupledHealth()
    {
        // Source session: a starving character loses health for 2.5 s.
        var writer = new RecordingWriter();
        var store = new EntityStore();
        var entitySystem = new EntityStoreSystem(store, CodecsWithNeedsAndVitals());
        var needsSystem = new NeedsSystem(store);
        var healthSystem = new HealthSystem(store);
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(entitySystem).IsSuccess);
        Assert.True(scheduler.Register(needsSystem).IsSuccess);
        Assert.True(scheduler.Register(healthSystem).IsSuccess);
        var session = new SessionCoordinator(SessionId.New(), scheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null));
        Assert.True((await session.InitializeAsync()).IsSuccess);
        var id = store.Create().Value;
        Assert.True(store.Set(id, new VitalAttributes(80)).IsSuccess);
        Assert.True(store.Set(id, new Needs(99, 1)).IsSuccess);

        Assert.True(session.Update(TimeSpan.FromSeconds(2.5)).IsSuccess);
        Assert.Equal(new Needs(Needs.MaxValue, 0),
            store.Get<Needs>(id).Value);
        Assert.Equal(78, store.Get<VitalAttributes>(id).Value.Health);

        Assert.True((await session.SaveAsync()).IsSuccess);
        var capture = writer.Last;
        Assert.NotNull(capture);
        Assert.Contains(capture!.Systems, entry =>
            entry.SystemId == ContentId.Parse("ai.health")
            && entry.State is null);
        Assert.True((await session.StopAsync()).IsSuccess);

        // Brand-new session: the health comes back and keeps draining.
        var restoredStore = new EntityStore();
        var restoredEntitySystem =
            new EntityStoreSystem(restoredStore, CodecsWithNeedsAndVitals());
        var restoredNeedsSystem = new NeedsSystem(restoredStore);
        var restoredHealthSystem = new HealthSystem(restoredStore);
        var restoredScheduler = new SimulationScheduler();
        Assert.True(restoredScheduler.Register(restoredEntitySystem).IsSuccess);
        Assert.True(restoredScheduler.Register(restoredNeedsSystem).IsSuccess);
        Assert.True(restoredScheduler.Register(restoredHealthSystem).IsSuccess);
        var restored = new SessionCoordinator(capture.SessionId, restoredScheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(
                new RecordingWriter(), automaticInterval: null));
        Assert.True((await restored.InitializeRestoredAsync(capture)).IsSuccess);

        // Nothing moved while the game was closed.
        Assert.Equal(78, restoredStore.Get<VitalAttributes>(id).Value.Health);
        Assert.Equal(new Needs(Needs.MaxValue, 0),
            restoredStore.Get<Needs>(id).Value);

        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.Equal(77, restoredStore.Get<VitalAttributes>(id).Value.Health);
    }

    [Fact]
    public async Task LegacyCaptureWithoutHealth_ResumesAndNextSaveIncludesIt()
    {
        var sourceWriter = new RecordingWriter();
        var sourceStore = new EntityStore();
        var source = NewSession(
            SessionId.New(), BuildScheduler(sourceStore, includeHealth: false), sourceWriter);
        Assert.True((await source.InitializeAsync()).IsSuccess);
        var id = sourceStore.Create().Value;
        Assert.True(sourceStore.Set(id, new VitalAttributes(80)).IsSuccess);
        Assert.True(sourceStore.Set(id, new Needs(99, 1)).IsSuccess);
        Assert.True(source.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.True((await source.SaveAsync()).IsSuccess);

        var legacy = sourceWriter.Last!;
        Assert.Null(legacy.ContentVersions);
        Assert.DoesNotContain(legacy.Systems, entry =>
            entry.SystemId == ContentId.Parse("ai.health"));
        Assert.True((await source.StopAsync()).IsSuccess);

        var restoredStore = new EntityStore();
        var restoredWriter = new RecordingWriter();
        var restored = NewSession(
            legacy.SessionId, BuildScheduler(restoredStore, includeHealth: true), restoredWriter);
        var restoredResult = await restored.InitializeRestoredAsync(legacy);

        Assert.True(restoredResult.IsSuccess, restoredResult.Error?.Message);
        Assert.Equal(80, restoredStore.Get<VitalAttributes>(id).Value.Health);
        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.Equal(79, restoredStore.Get<VitalAttributes>(id).Value.Health);
        Assert.True((await restored.SaveAsync()).IsSuccess);
        Assert.Contains(restoredWriter.Last!.Systems, entry =>
            entry.SystemId == ContentId.Parse("ai.health"));
        Assert.True((await restored.StopAsync()).IsSuccess);

        // The same incomplete capture is not accepted once it declares the
        // current content versions: legacy compatibility must not become a
        // general permission to drop a system from a modern save.
        var modernCapture = legacy with
        {
            ContentVersions = ImmutableDictionary<ContentId, int>.Empty.Add(
                ContentId.Parse("prehistoire.item.stone"), 1)
        };
        var modernStore = new EntityStore();
        var modernSession = NewSession(
            modernCapture.SessionId, BuildScheduler(modernStore, includeHealth: true),
            new RecordingWriter());
        var refused = await modernSession.InitializeRestoredAsync(modernCapture);

        Assert.True(refused.IsFailure);
        Assert.Equal("scheduler.restore_missing_system", refused.Error?.Code);
    }

    [Fact]
    public async Task HealthDepletion_PausesTheSessionOnce()
    {
        var writer = new RecordingWriter();
        var store = new EntityStore();
        var entitySystem = new EntityStoreSystem(store, CodecsWithNeedsAndVitals());
        var needsSystem = new NeedsSystem(store);
        var healthSystem = new HealthSystem(store);
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(entitySystem).IsSuccess);
        Assert.True(scheduler.Register(needsSystem).IsSuccess);
        Assert.True(scheduler.Register(healthSystem).IsSuccess);
        var session = new SessionCoordinator(SessionId.New(), scheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null));
        Assert.True((await session.InitializeAsync()).IsSuccess);
        var id = store.Create().Value;
        Assert.True(store.Set(id, new VitalAttributes(1)).IsSuccess);
        Assert.True(store.Set(id, new Needs(Needs.MaxValue, 50)).IsSuccess);

        // The first tick drops the last point: the request pauses the session
        // right after that tick, and the rest of the elapsed time stays pending.
        var paused = session.Update(TimeSpan.FromSeconds(2.5));

        Assert.True(paused.IsSuccess, paused.Error?.Message);
        Assert.Equal(1, paused.Value.TicksExecuted);
        Assert.Equal(SessionState.Paused, session.State);
        Assert.Equal(0, store.Get<VitalAttributes>(id).Value.Health);
        Assert.Equal(new Needs(Needs.MaxValue, 49),
            store.Get<Needs>(id).Value);
        Assert.Equal(TimeSpan.FromSeconds(1.5).Ticks,
            session.Clock.PendingDuration.Ticks);

        // Resuming does not re-pause: the character stays at zero, but the
        // crossing to zero happened only once.
        Assert.True((await session.ResumeAsync()).IsSuccess);
        var resumed = session.Update(TimeSpan.FromSeconds(1));

        Assert.True(resumed.IsSuccess, resumed.Error?.Message);
        Assert.Equal(SessionState.Running, session.State);
        // 1.5 s were still pending, plus the second given: two ticks, no
        // second pause — the character simply stays at zero.
        Assert.Equal(2, resumed.Value.TicksExecuted);
        Assert.Equal(0, store.Get<VitalAttributes>(id).Value.Health);
        Assert.Equal(new Needs(Needs.MaxValue, 47),
            store.Get<Needs>(id).Value);
    }

    private static SimulationScheduler BuildScheduler(
        EntityStore store, bool includeHealth)
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(
            new EntityStoreSystem(store, CodecsWithNeedsAndVitals())).IsSuccess);
        Assert.True(scheduler.Register(new NeedsSystem(store)).IsSuccess);
        if (includeHealth)
            Assert.True(scheduler.Register(new HealthSystem(store)).IsSuccess);
        return scheduler;
    }

    private static SessionCoordinator NewSession(
        SessionId id, SimulationScheduler scheduler, RecordingWriter writer)
        => new(id, scheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null));

    private static ComponentCodecRegistry CodecsWithNeedsAndVitals()
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new NeedsCodec()).IsSuccess);
        Assert.True(codecs.Register(new VitalAttributesCodec()).IsSuccess);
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
