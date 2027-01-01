using Libert.Characters;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Activities;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;
using Libert.Economy;
using Libert.Simulation.Activities;
using Libert.Simulation.Entities;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

public sealed class ActivityRuntimeTests
{
    private const string Document = """
        {
          "version": 1,
          "date": "2026-12-30",
          "contents": [
            { "id": "test.item.fruit", "category": "item" },
            {
              "id": "test.job.gatherer",
              "category": "job",
              "parameters": { "produces": { "value": "test.item.fruit" } }
            },
            {
              "id": "test.activity.harvest",
              "category": "activity",
              "parameters": {
                "action": { "value": "harvest" },
                "resource": { "value": "test.item.fruit" },
                "quantity": { "value": 1 }
              }
            },
            {
              "id": "test.activity.assign",
              "category": "activity",
              "parameters": {
                "action": { "value": "assign_job" },
                "job": { "value": "test.job.gatherer" }
              }
            },
            {
              "id": "test.activity.stock",
              "category": "activity",
              "parameters": {
                "action": { "value": "add_stock" },
                "resource": { "value": "test.item.fruit" },
                "quantity": { "value": 2 }
              }
            },
            {
              "id": "test.activity.harvest_many",
              "category": "activity",
              "parameters": {
                "action": { "value": "harvest" },
                "resource": { "value": "test.item.fruit" },
                "quantity": { "value": 2 }
              }
            }
          ]
        }
        """;

    [Fact]
    public void ZeroDelay_IsPersistedThenAppliedOnceOnADueTick()
    {
        var world = CreateWorld(nodeQuantity: 3);
        var events = new DomainEventDispatcher();
        var observed = new List<ContentActivityExecuted>();
        using var subscription = events.Subscribe<ContentActivityExecuted>(
            "activity-runtime-test", 0, observed.Add);
        var runtime = new ActivityRuntime(world.Store, world.Catalog, events);

        var scheduled = runtime.Schedule(Context(
            world, "test.activity.harvest", world.Actor, world.Node, 10),
            SimulationDuration.Zero);

        Assert.True(scheduled.IsSuccess, scheduled.Error?.Message);
        Assert.Equal(1, runtime.PendingCount);
        Assert.Equal(3, NodeQuantity(world.Store, world.Node));
        Assert.Equal(0, Stock(world));

        Assert.Equal(SystemExecutionStatus.Completed,
            runtime.Execute(Step(world.Session, 9)).Status);
        Assert.Equal(1, runtime.PendingCount);
        Assert.Equal(3, NodeQuantity(world.Store, world.Node));

        Assert.Equal(SystemExecutionStatus.Completed,
            runtime.Execute(Step(world.Session, 10)).Status);
        Assert.Equal(0, runtime.PendingCount);
        Assert.Equal(2, NodeQuantity(world.Store, world.Node));
        Assert.Equal(1, Stock(world));
        Assert.Equal(1, world.Store.Get<CareerProgress>(world.Actor).Value.XpFor(
            ContentId.Parse("test.job.gatherer")));

        events.DispatchPending();
        var executed = Assert.Single(observed);
        Assert.Equal(10, executed.OccurredAt.Ticks);
        Assert.Equal(world.Actor, executed.Actor);
        Assert.Equal(world.Node, executed.Target);
        Assert.Equal(scheduled.Value.CorrelationId, executed.CorrelationId);

        Assert.Equal(SystemExecutionStatus.Completed,
            runtime.Execute(Step(world.Session, 11)).Status);
        events.DispatchPending();
        Assert.Single(observed);
        Assert.Equal(2, NodeQuantity(world.Store, world.Node));
    }

    [Fact]
    public void BusinessRefusal_LeavesStoreVersionAndPendingQueueUntouched()
    {
        var world = CreateWorld(nodeQuantity: 3, assignJob: false);
        var runtime = new ActivityRuntime(world.Store, world.Catalog);
        Assert.True(runtime.Schedule(Context(
            world, "test.activity.harvest", world.Actor, world.Node, 10),
            SimulationDuration.Zero).IsSuccess);
        var before = Capture(world.Store);
        var beforeVersion = world.Store.StateVersion;

        var result = runtime.Execute(Step(world.Session, 10));

        Assert.Equal(SystemExecutionStatus.Skipped, result.Status);
        Assert.Equal("activity.job_required", runtime.LastError?.Code);
        Assert.Equal(1, runtime.PendingCount);
        Assert.Equal(before, Capture(world.Store));
        Assert.Equal(beforeVersion, world.Store.StateVersion);
        Assert.Equal(3, NodeQuantity(world.Store, world.Node));
        Assert.Equal(0, Stock(world));
    }

    [Fact]
    public void MissingApplier_DoesNotConsumeOrMutateTheEffect()
    {
        var world = CreateWorld(nodeQuantity: 3);
        var registry = new DeferredActivityEffectApplierRegistry();
        var runtime = new ActivityRuntime(
            world.Store, world.Catalog, applierFactory: _ => registry);
        Assert.True(runtime.Schedule(Context(
            world, "test.activity.harvest", world.Actor, world.Node, 10),
            SimulationDuration.Zero).IsSuccess);
        var before = Capture(world.Store);
        var beforeVersion = world.Store.StateVersion;

        var result = runtime.Execute(Step(world.Session, 10));

        Assert.Equal(SystemExecutionStatus.Failed, result.Status);
        Assert.Equal("activity.effect_applier_missing", result.Error?.Code);
        Assert.Equal(1, runtime.PendingCount);
        Assert.Equal(before, Capture(world.Store));
        Assert.Equal(beforeVersion, world.Store.StateVersion);
    }

    [Fact]
    public void ALaterRefusal_RollsBackEarlierDueEffectsAsOneBatch()
    {
        var world = CreateWorld(nodeQuantity: 1);
        var runtime = new ActivityRuntime(world.Store, world.Catalog);
        Assert.True(runtime.Schedule(Context(
            world, "test.activity.harvest", world.Actor, world.Node, 10),
            SimulationDuration.Zero).IsSuccess);
        Assert.True(runtime.Schedule(Context(
            world, "test.activity.harvest_many", world.Actor, world.Node, 11),
            SimulationDuration.Zero).IsSuccess);
        var before = Capture(world.Store);
        var beforeVersion = world.Store.StateVersion;

        var result = runtime.Execute(Step(world.Session, 11));

        Assert.Equal(SystemExecutionStatus.Skipped, result.Status);
        Assert.Equal("entity.unknown", runtime.LastError?.Code);
        Assert.Equal(2, runtime.PendingCount);
        Assert.Equal(before, Capture(world.Store));
        Assert.Equal(beforeVersion, world.Store.StateVersion);
        Assert.Equal(1, NodeQuantity(world.Store, world.Node));
    }

    [Fact]
    public void PendingQueue_SurvivesCaptureRestoreAndAppliesAtItsDeadline()
    {
        var world = CreateWorld(nodeQuantity: 3);
        var runtime = new ActivityRuntime(world.Store, world.Catalog);
        Assert.True(runtime.Schedule(Context(
            world, "test.activity.harvest", world.Actor, world.Node, 10),
            new SimulationDuration(5)).IsSuccess);
        var captured = new EntityStoreSystem(
            world.Store, SessionCodecs.Build()).CaptureState();
        Assert.NotNull(captured);

        var restoredStore = new EntityStore();
        var restoredSystem = new EntityStoreSystem(
            restoredStore, SessionCodecs.Build());
        Assert.True(restoredSystem.RestoreState(captured).IsSuccess,
            restoredSystem.ReadCapturedState(captured).Error?.Message);
        var restoredRuntime = new ActivityRuntime(restoredStore, world.Catalog);

        Assert.Equal(1, restoredRuntime.PendingCount);
        Assert.Equal(SystemExecutionStatus.Completed,
            restoredRuntime.Execute(Step(world.Session, 14)).Status);
        Assert.Equal(1, restoredRuntime.PendingCount);
        Assert.Equal(SystemExecutionStatus.Completed,
            restoredRuntime.Execute(Step(world.Session, 15)).Status);
        Assert.Equal(0, restoredRuntime.PendingCount);
        Assert.Equal(2, NodeQuantity(restoredStore, world.Node));
        Assert.Equal(1, Stocks.Quantity(restoredStore, world.Actor,
            ContentId.Parse("test.item.fruit")).Value);
    }

    [Fact]
    public async Task SessionCaptureRestore_PreservesQueueAndRuntimeRegistration()
    {
        var world = CreateWorld(nodeQuantity: 3);
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(
            new EntityStoreSystem(world.Store, SessionCodecs.Build())).IsSuccess);
        var runtime = new ActivityRuntime(world.Store, world.Catalog);
        Assert.True(scheduler.Register(runtime).IsSuccess);
        var session = new SessionCoordinator(
            world.Session, scheduler, timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100));
        Assert.True((await session.InitializeAsync()).IsSuccess);
        Assert.True(runtime.Schedule(Context(
            world, "test.activity.harvest", world.Actor, world.Node, 0),
            new SimulationDuration(5)).IsSuccess);

        var captured = session.CaptureNow();
        Assert.True(captured.IsSuccess, captured.Error?.Message);
        Assert.Contains(captured.Value.Systems, entry =>
            entry.SystemId == ContentId.Parse(ActivityRuntimeComposition.SystemId));
        Assert.True((await session.StopAsync()).IsSuccess);

        var restoredStore = new EntityStore();
        var restoredScheduler = new SimulationScheduler();
        Assert.True(restoredScheduler.Register(
            new EntityStoreSystem(restoredStore, SessionCodecs.Build())).IsSuccess);
        var restoredRuntime = new ActivityRuntime(restoredStore, world.Catalog);
        Assert.True(restoredScheduler.Register(restoredRuntime).IsSuccess);
        var restored = new SessionCoordinator(
            world.Session, restoredScheduler, timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100));
        var restoredOpen = await restored.InitializeRestoredAsync(captured.Value);
        Assert.True(restoredOpen.IsSuccess, restoredOpen.Error?.Message);

        Assert.Equal(1, restoredRuntime.PendingCount);
        Assert.Equal(3, NodeQuantity(restoredStore, world.Node));
        Assert.Equal(SystemExecutionStatus.Completed,
            restoredRuntime.Execute(Step(world.Session, 4)).Status);
        Assert.Equal(1, restoredRuntime.PendingCount);
        Assert.Equal(SystemExecutionStatus.Completed,
            restoredRuntime.Execute(Step(world.Session, 5)).Status);
        Assert.Equal(0, restoredRuntime.PendingCount);
        Assert.Equal(2, NodeQuantity(restoredStore, world.Node));
        Assert.Equal(1, Stocks.Quantity(restoredStore, world.Actor,
            ContentId.Parse("test.item.fruit")).Value);
        Assert.True((await restored.StopAsync()).IsSuccess);
    }

    [Fact]
    public async Task SqliteSaveRestore_PreservesDeferredQueue()
    {
        await using var database = new TestDatabase();
        var world = CreateWorld(nodeQuantity: 3);
        SessionCapture capture;

        await using (var snapshotStore = await database.OpenStoreAsync())
        {
            var writer = new SqliteSessionCaptureWriter(snapshotStore);
            var scheduler = new SimulationScheduler();
            Assert.True(scheduler.Register(
                new EntityStoreSystem(world.Store, SessionCodecs.Build())).IsSuccess);
            var runtime = new ActivityRuntime(world.Store, world.Catalog);
            Assert.True(scheduler.Register(runtime).IsSuccess);
            var session = new SessionCoordinator(
                world.Session, scheduler, timeSource: new FrozenTimeSource(),
                loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
                saveOptions: new SessionSaveOptions(writer, automaticInterval: null));
            Assert.True((await session.InitializeAsync()).IsSuccess);
            Assert.True(runtime.Schedule(Context(
                world, "test.activity.harvest", world.Actor, world.Node, 0),
                new SimulationDuration(5)).IsSuccess);

            Assert.True((await session.SaveAsync()).IsSuccess);
            var saved = await snapshotStore.LoadLatestAsync(session.Id);
            Assert.True(saved.IsSuccess, saved.Error?.Message);
            var decoded = SqliteSessionCaptureWriter.ReadCapture(saved.Value!);
            Assert.True(decoded.IsSuccess, decoded.Error?.Message);
            capture = decoded.Value;
            Assert.True((await session.StopAsync()).IsSuccess);
        }

        await using var reopened = await database.OpenStoreAsync();
        var loaded = await new SqliteSessionLoader(reopened).LoadLatestAsync(capture.SessionId);
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        var restoredStore = new EntityStore();
        var restoredScheduler = new SimulationScheduler();
        Assert.True(restoredScheduler.Register(
            new EntityStoreSystem(restoredStore, SessionCodecs.Build())).IsSuccess);
        var restoredRuntime = new ActivityRuntime(restoredStore, world.Catalog);
        Assert.True(restoredScheduler.Register(restoredRuntime).IsSuccess);
        var restored = new SessionCoordinator(
            capture.SessionId, restoredScheduler, timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100));
        var restoredOpen = await restored.InitializeRestoredAsync(loaded.Value);
        Assert.True(restoredOpen.IsSuccess, restoredOpen.Error?.Message);

        Assert.Equal(1, restoredRuntime.PendingCount);
        Assert.Equal(3, NodeQuantity(restoredStore, world.Node));
        Assert.Equal(SystemExecutionStatus.Completed,
            restoredRuntime.Execute(Step(capture.SessionId, 4)).Status);
        Assert.Equal(1, restoredRuntime.PendingCount);
        Assert.Equal(SystemExecutionStatus.Completed,
            restoredRuntime.Execute(Step(capture.SessionId, 5)).Status);
        Assert.Equal(0, restoredRuntime.PendingCount);
        Assert.Equal(2, NodeQuantity(restoredStore, world.Node));
        Assert.Equal(1, Stocks.Quantity(restoredStore, world.Actor,
            ContentId.Parse("test.item.fruit")).Value);
        Assert.True((await restored.StopAsync()).IsSuccess);
    }

    [Fact]
    public void AssignJob_UsesOneSimulatedSecondDefaultDelay()
    {
        var world = CreateWorld(nodeQuantity: 3, assignJob: false);
        var runtime = new ActivityRuntime(world.Store, world.Catalog);
        var dueTicks = 10 + ActivityRuntimeComposition.DefaultDelay.Ticks;

        var scheduled = runtime.Schedule(Context(
            world, "test.activity.assign", world.Actor, null, 10),
            ActivityRuntimeComposition.DefaultDelay);

        Assert.True(scheduled.IsSuccess, scheduled.Error?.Message);
        Assert.Equal(dueTicks, scheduled.Value.DueAt.Ticks);
        Assert.Equal(SystemExecutionStatus.Completed,
            runtime.Execute(Step(world.Session, dueTicks - 1)).Status);
        Assert.Equal(1, runtime.PendingCount);
        Assert.True(world.Store.Get<Occupation>(world.Actor).IsFailure);

        Assert.Equal(SystemExecutionStatus.Completed,
            runtime.Execute(Step(world.Session, dueTicks)).Status);
        Assert.Equal(0, runtime.PendingCount);
        Assert.Equal(ContentId.Parse("test.job.gatherer"),
            world.Store.Get<Occupation>(world.Actor).Value.Job);
    }

    [Fact]
    public void AddStock_UsesOneSimulatedSecondDefaultDelay()
    {
        var world = CreateWorld(nodeQuantity: 3, assignJob: false);
        var runtime = new ActivityRuntime(world.Store, world.Catalog);
        var dueTicks = 10 + ActivityRuntimeComposition.DefaultDelay.Ticks;

        var scheduled = runtime.Schedule(Context(
            world, "test.activity.stock", world.Actor, null, 10),
            ActivityRuntimeComposition.DefaultDelay);

        Assert.True(scheduled.IsSuccess, scheduled.Error?.Message);
        Assert.Equal(dueTicks, scheduled.Value.DueAt.Ticks);
        Assert.Equal(SystemExecutionStatus.Completed,
            runtime.Execute(Step(world.Session, dueTicks - 1)).Status);
        Assert.Equal(0, Stock(world));

        Assert.Equal(SystemExecutionStatus.Completed,
            runtime.Execute(Step(world.Session, dueTicks)).Status);
        Assert.Equal(0, runtime.PendingCount);
        Assert.Equal(2, Stock(world));
    }

    [Fact]
    public void RegionReferences_IncludeQueueActorAndTarget()
    {
        var world = CreateWorld(nodeQuantity: 3);
        var effect = new DeferredActivityEffect(
            EventId.New(), 1,
            Context(world, "test.activity.harvest", world.Actor, world.Node, 10),
            new SimulationInstant(10), Guid.NewGuid(),
            ActivityRuntime.HarvestEffectId);
        var queue = DeferredActivityEffectQueue.Empty.Add(effect);

        var references = WorldRegionRestore.References([queue]).ToArray();

        Assert.Contains(world.Actor, references);
        Assert.Contains(world.Node, references);
    }

    private static World CreateWorld(int nodeQuantity, bool assignJob = true)
    {
        var catalog = Catalog();
        var store = new EntityStore();
        var session = SessionId.New();
        var actor = CharacterFactory.Create(
            store, "Ada", new SimulationInstant(0)).Value;
        var node = store.Create().Value;
        Assert.True(store.Add(node, new ResourceNode(
            ContentId.Parse("test.item.fruit"), nodeQuantity, nodeQuantity)).IsSuccess);
        var world = new World(store, catalog, session, actor, node);
        if (assignJob)
        {
            var assigned = ContentActivityExecutor.Execute(store, catalog, Context(
                world, "test.activity.assign", actor, null, 0));
            Assert.Equal(ActivityResultStatus.Completed, assigned.Status);
        }
        return world;
    }

    private static ContentCatalog Catalog()
    {
        var loaded = ContentCatalog.Load(Document);
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        var semantic = ContentSemanticValidator.Validate(loaded.Value);
        Assert.True(semantic.IsSuccess, semantic.Error?.Message);
        return loaded.Value;
    }

    private static ActivityContext Context(
        World world, string id, EntityId actor, EntityId? target, long instant)
    {
        var entry = world.Catalog.Get(ContentId.Parse(id));
        Assert.True(entry.IsSuccess, entry.Error?.Message);
        return new ActivityContext(
            new ActivityDefinition(entry.Value.Id,
                entry.Value.Metadata?.Version ?? world.Catalog.Version),
            world.Session, actor, new SimulationInstant(instant), target);
    }

    private static SimulationStepContext Step(SessionId session, long instant)
        => new(session, instant, new SimulationInstant(instant), new SimulationDuration(1));

    private static int NodeQuantity(EntityStore store, EntityId node)
        => store.Get<ResourceNode>(node).Value.Quantity;

    private static long Stock(World world)
        => Stocks.Quantity(world.Store, world.Actor,
            ContentId.Parse("test.item.fruit")).Value;

    private static string Capture(EntityStore store)
        => new EntityStoreSystem(store, SessionCodecs.Build()).CaptureState() ?? "empty";

    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }

    private sealed record World(
        EntityStore Store,
        ContentCatalog Catalog,
        SessionId Session,
        EntityId Actor,
        EntityId Node);
}
