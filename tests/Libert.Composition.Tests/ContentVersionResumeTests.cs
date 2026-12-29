using Libert.AI;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;
using Xunit;

namespace Libert.Composition.Tests;

public sealed class ContentVersionResumeTests
{
    private static readonly ContentId Stone = ContentId.Parse("prehistoire.item.stone");

    private static SessionCapture Capture()
        => new(
            SessionId.New(), SnapshotKind.Manual, SessionState.Running,
            new SimulationInstant(20), 1, new SimulationDuration(10),
            new SimulationSpeed(1m), new SimulationDuration(0), 0m);

    [Fact]
    public async Task DecideAsync_WithMatchingContentVersions_IsResumable()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var versions = new Dictionary<ContentId, int> { [Stone] = 3 };
        var writer = new SqliteSessionCaptureWriter(store, contentVersions: versions);
        Assert.True((await writer.WriteAsync(Capture())).IsSuccess);

        var decision = await SessionResume.DecideAsync(store, versions);

        Assert.Equal(ResumeOutcome.Resumable, decision.Outcome);
        Assert.Equal(3, decision.Capture?.ContentVersions?[Stone]);
    }

    [Fact]
    public async Task DecideAsync_WithDifferentContentVersions_IsRefused()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store,
            contentVersions: new Dictionary<ContentId, int> { [Stone] = 1 });
        Assert.True((await writer.WriteAsync(Capture())).IsSuccess);

        var decision = await SessionResume.DecideAsync(store,
            new Dictionary<ContentId, int> { [Stone] = 2 });

        Assert.Equal(ResumeOutcome.Refused, decision.Outcome);
        Assert.Equal("composition.content_version_mismatch", decision.Reason?.Code);
        Assert.Null(decision.Capture);
    }

    [Fact]
    public async Task DecideAsync_WithAdditiveContentVersions_IsResumableAndUpgraded()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var oldVersions = new Dictionary<ContentId, int> { [Stone] = 3 };
        var writer = new SqliteSessionCaptureWriter(store, contentVersions: oldVersions);
        Assert.True((await writer.WriteAsync(Capture())).IsSuccess);
        var expected = new Dictionary<ContentId, int>
        {
            [Stone] = 3,
            [ContentId.Parse("prehistoire.item.fruit")] = 1
        };

        var decision = await SessionResume.DecideAsync(store, expected);

        Assert.Equal(ResumeOutcome.Resumable, decision.Outcome);
        Assert.Equal(expected.Count, decision.Capture?.ContentVersions?.Count);
        Assert.Equal(1, decision.Capture?.ContentVersions?[ContentId.Parse("prehistoire.item.fruit")]);
        Assert.True((await new SqliteSessionCaptureWriter(store,
            contentVersions: expected).WriteAsync(decision.Capture!)).IsSuccess);
    }

    [Fact]
    public async Task DecideAsync_WithUnknownContentVersion_IsStillRefused()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var oldVersions = new Dictionary<ContentId, int>
        {
            [Stone] = 3,
            [ContentId.Parse("prehistoire.item.removed")] = 1
        };
        Assert.True((await new SqliteSessionCaptureWriter(store,
            contentVersions: oldVersions).WriteAsync(Capture())).IsSuccess);

        var decision = await SessionResume.DecideAsync(store,
            new Dictionary<ContentId, int> { [Stone] = 3 });

        Assert.Equal(ResumeOutcome.Refused, decision.Outcome);
        Assert.Equal("composition.content_version_mismatch", decision.Reason?.Code);
        Assert.Null(decision.Capture);
    }

    [Fact]
    public async Task DecideAsync_WithoutDeclaredVersions_KeepsLegacySaveReadable()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        Assert.True((await writer.WriteAsync(Capture())).IsSuccess);

        var decision = await SessionResume.DecideAsync(store,
            new Dictionary<ContentId, int> { [Stone] = 3 });

        Assert.Equal(ResumeOutcome.Resumable, decision.Outcome);
        Assert.Null(decision.Capture?.ContentVersions);
    }

    [Fact]
    public async Task LegacySqliteCapture_RestoresHealthAndNextSaveDeclaresIt()
    {
        await using var database = new TestDatabase();
        SessionId sessionId;
        EntityId entityId;

        // This is the shape of the old save: no contentVersions field and no
        // ai.health entry, while the entity state itself is present.
        await using (var store = await database.OpenStoreAsync())
        {
            var entityStore = new EntityStore();
            var scheduler = HealthScheduler(entityStore, includeHealth: false);
            var session = new SessionCoordinator(SessionId.New(), scheduler,
                timeSource: new FrozenTimeSource(),
                loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
                saveOptions: new SessionSaveOptions(
                    new SqliteSessionCaptureWriter(store), automaticInterval: null));
            sessionId = session.Id;
            Assert.True((await session.InitializeAsync()).IsSuccess);
            entityId = entityStore.Create().Value;
            Assert.True(entityStore.Set(entityId, new VitalAttributes(80)).IsSuccess);
            Assert.True(entityStore.Set(entityId, new Needs(99, 1)).IsSuccess);
            Assert.True(session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
            Assert.True((await session.SaveAsync()).IsSuccess);
            Assert.True((await session.StopAsync()).IsSuccess);
        }

        await using var reopened = await database.OpenStoreAsync();
        var versions = new Dictionary<ContentId, int> { [Stone] = 3 };
        var decision = await SessionResume.DecideAsync(reopened, versions);
        Assert.Equal(ResumeOutcome.Resumable, decision.Outcome);
        var legacy = decision.Capture!;
        Assert.Null(legacy.ContentVersions);
        Assert.DoesNotContain(legacy.Systems, entry =>
            entry.SystemId == ContentId.Parse("ai.health"));

        var restoredStore = new EntityStore();
        var restoredScheduler = HealthScheduler(restoredStore, includeHealth: true);
        var restored = new SessionCoordinator(legacy.SessionId, restoredScheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(
                new SqliteSessionCaptureWriter(reopened, contentVersions: versions),
                automaticInterval: null));
        var opened = await restored.InitializeRestoredAsync(legacy);
        Assert.True(opened.IsSuccess, opened.Error?.Message);
        Assert.Equal(80, restoredStore.Get<VitalAttributes>(entityId).Value.Health);
        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.Equal(79, restoredStore.Get<VitalAttributes>(entityId).Value.Health);
        Assert.True((await restored.SaveAsync()).IsSuccess);
        Assert.True((await restored.StopAsync()).IsSuccess);

        // The next save is modern again: it carries both the catalog versions
        // and the health system, so a later restore remains fully strict.
        var next = await SessionResume.DecideAsync(reopened, versions);
        Assert.Equal(ResumeOutcome.Resumable, next.Outcome);
        Assert.NotNull(next.Capture?.ContentVersions);
        Assert.Contains(next.Capture!.Systems, entry =>
            entry.SystemId == ContentId.Parse("ai.health"));
        Assert.Equal(sessionId, next.Capture.SessionId);
    }

    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }

    private static SimulationScheduler HealthScheduler(
        EntityStore store, bool includeHealth)
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(
            new EntityStoreSystem(store, SessionCodecs.Build())).IsSuccess);
        Assert.True(scheduler.Register(new NeedsSystem(store)).IsSuccess);
        if (includeHealth)
            Assert.True(scheduler.Register(new HealthSystem(store)).IsSuccess);
        return scheduler;
    }
}
