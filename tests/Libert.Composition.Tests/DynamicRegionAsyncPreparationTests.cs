using System.Collections.Concurrent;
using System.Text.Json;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Threading;
using Libert.Economy;
using Libert.Simulation.Entities;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class DynamicRegionAsyncPreparationTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Prepare_UsesADetachedSnapshotAndRunsCodecWorkOnWorkers()
    {
        var applicationThreadId = Environment.CurrentManagedThreadId;
        var world = new WorldFixture();
        using var probe = new ProbeProbe();
        var mainCodecs = BuildCodecs(null);
        var source = new EntityStoreSystem(world.Store, mainCodecs);
        var raw = source.CaptureRawState();
        var request = new DynamicRegionPreparationRequest(
            1, raw, world.Store.StateVersion, world.Store.StateVersion,
            world.Player, new WorldPosition(5, 5), 12, true, world.Store.Count);
        var service = new DynamicRegionPreparationService(
            new DynamicRegionAsyncOptions(
                () => BuildCodecs(probe), workerCount: 1, maxQueuedItems: 2));
        try
        {
            var enqueued = service.Enqueue(request);
            Assert.True(enqueued.IsSuccess, enqueued.Error?.Message);
            Assert.True(await probe.ReadStarted.WaitAsync(Patience),
                "The worker codec was not called.");

            // Replacing an immutable component after the fast capture must not
            // alter the snapshot being prepared by the worker.
            Assert.True(world.Store.Set(world.Probe, new ProbeComponent(99)).IsSuccess);
            probe.AllowRead.Set();
            var prepared = await enqueued.Value.Completion.WaitAsync(Patience);

            Assert.True(prepared.IsSuccess, prepared.Error?.Message);
            var probeEntity = Assert.Single(prepared.Value.Capture.Entities,
                entity => entity.Info.Id == world.Probe);
            var component = Assert.IsType<ProbeComponent>(
                Assert.Single(probeEntity.Components).Value);
            Assert.Equal(7, component.Value);
            Assert.Equal(99, world.Store.Get<ProbeComponent>(world.Probe).Value.Value);
            Assert.Contains("test.probe", prepared.Value.SelectedJson);
            Assert.Contains(prepared.Value.DesiredEntityIds, id => id == world.NearNpc);
            Assert.DoesNotContain(prepared.Value.DesiredEntityIds, id => id == world.FarNpc);
            Assert.NotEmpty(probe.ReadThreads);
            Assert.NotEmpty(probe.WriteThreads);
            Assert.All(probe.ReadThreads, thread => Assert.NotEqual(
                applicationThreadId, thread));
            Assert.All(probe.WriteThreads, thread => Assert.NotEqual(
                applicationThreadId, thread));
        }
        finally
        {
            probe.AllowRead.Set();
            await service.StopAsync().WaitAsync(Patience);
        }
    }

    [Fact]
    public async Task Prepare_CancellationLeavesTheSourceStoreUntouched()
    {
        var world = new WorldFixture();
        using var probe = new ProbeProbe();
        var source = new EntityStoreSystem(world.Store, BuildCodecs(null));
        var request = new DynamicRegionPreparationRequest(
            1, source.CaptureRawState(), world.Store.StateVersion,
            world.Store.StateVersion, world.Player, new WorldPosition(5, 5), 12, true,
            world.Store.Count);
        var service = new DynamicRegionPreparationService(
            new DynamicRegionAsyncOptions(
                () => BuildCodecs(probe), workerCount: 1, maxQueuedItems: 2));
        var before = world.Store.All().ToArray();
        try
        {
            var enqueued = service.Enqueue(request);
            Assert.True(enqueued.IsSuccess, enqueued.Error?.Message);
            Assert.True(await probe.ReadStarted.WaitAsync(Patience),
                "The worker codec was not called.");
            enqueued.Value.Cancel();
            probe.AllowRead.Set();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await enqueued.Value.Completion.WaitAsync(Patience));
            Assert.Equal(before, world.Store.All());
        }
        finally
        {
            probe.AllowRead.Set();
            await service.StopAsync().WaitAsync(Patience);
        }
    }

    [Fact]
    public async Task Prepare_RefusesOversizedArchiveWithoutStartingAWorker()
    {
        var world = new WorldFixture();
        using var probe = new ProbeProbe();
        var source = new EntityStoreSystem(world.Store, BuildCodecs(null));
        var request = new DynamicRegionPreparationRequest(
            1, source.CaptureRawState(), world.Store.StateVersion,
            world.Store.StateVersion, world.Player, new WorldPosition(5, 5), 12, true,
            world.Store.Count);
        var service = new DynamicRegionPreparationService(
            new DynamicRegionAsyncOptions(
                () => BuildCodecs(probe), workerCount: 1,
                maxQueuedItems: 2, maxEntitiesPerPreparation: 1));

        var enqueued = service.Enqueue(request);

        Assert.True(enqueued.IsFailure);
        Assert.Equal("world.dynamic_preparation_too_large", enqueued.Error?.Code);
        Assert.Empty(probe.ReadThreads);
        await service.StopAsync().WaitAsync(Patience);
    }

    [Fact]
    public async Task Streamer_PreparationDoesNotBlockUpdateAndCommitsOnTheOwnerThread()
    {
        var world = new WorldFixture();
        using var probe = new ProbeProbe();
        var streamer = CreateAsyncStreamer(world, probe);
        try
        {
            var first = streamer.Update();
            Assert.True(first.IsSuccess, first.Error?.Message);
            Assert.True(await probe.ReadStarted.WaitAsync(Patience),
                "Preparation did not start.");
            Assert.Equal(0, streamer.LastPreparedApplicationThreadId);

            // A blocked worker must not make the ordinary synchronous update
            // wait. This call also exercises the documented fallback path.
            var duringPreparation = await Task.Run(() => streamer.Update())
                .WaitAsync(Patience);
            Assert.True(duringPreparation.IsSuccess, duringPreparation.Error?.Message);
            Assert.Equal(0, streamer.LastPreparedApplicationThreadId);

            probe.AllowRead.Set();
            var applied = false;
            var updateThreadId = 0;
            for (var attempt = 0; attempt < 100; attempt++)
            {
                updateThreadId = Environment.CurrentManagedThreadId;
                var updated = streamer.Update();
                Assert.True(updated.IsSuccess, updated.Error?.Message);
                if (streamer.LastPreparedApplicationThreadId != 0)
                {
                    applied = true;
                    break;
                }
                await Task.Delay(10);
            }

            Assert.True(applied, "The prepared projection was never applied.");
            Assert.Equal(updateThreadId,
                streamer.LastPreparedApplicationThreadId);
        }
        finally
        {
            probe.AllowRead.Set();
            var stopped = await streamer.StopAsync(CancellationToken.None).AsTask().WaitAsync(Patience);
            Assert.True(stopped.IsSuccess, stopped.Error?.Message);
        }
    }

    [Fact]
    public async Task Streamer_AsyncBudgetDefersPreparedTransitionAndRetriesWithoutDuplicatePreparation()
    {
        var world = new WorldFixture();
        using var probe = new ProbeProbe();
        var estimate = TimeSpan.FromMilliseconds(10);
        var factoryCalls = 0;
        var streamer = CreateBudgetedAsyncStreamer(
            world, probe, () => world.Player,
            new DynamicRegionTransitionOptions(
                maxDuration: TimeSpan.FromMilliseconds(1),
                estimateDuration: _ => estimate),
            () => Interlocked.Increment(ref factoryCalls));
        try
        {
            var activeBefore = world.Store.All().ToArray();
            var archiveBefore = streamer.ArchiveStore.All().ToArray();
            var deferred = streamer.Update();

            Assert.True(deferred.IsSuccess, deferred.Error?.Message);
            Assert.True(deferred.Value.Deferred);
            Assert.True(deferred.Value.PendingLoadedEntities
                + deferred.Value.PendingUnloadedEntities > 0);
            Assert.Equal(activeBefore, world.Store.All());
            Assert.Equal(archiveBefore, streamer.ArchiveStore.All());

            var preparation = streamer.PendingPreparationCompletion;
            Assert.NotNull(preparation);
            Assert.True(await probe.ReadStarted.WaitAsync(Patience),
                "The budgeted preparation did not start.");
            Assert.Equal(1, factoryCalls);

            // The synchronous fallback can retry while the worker is blocked,
            // but it must not create another identical preparation.
            var retryWhilePreparing = streamer.Update();
            Assert.True(retryWhilePreparing.IsSuccess,
                retryWhilePreparing.Error?.Message);
            Assert.True(retryWhilePreparing.Value.Deferred);
            Assert.Equal(activeBefore, world.Store.All());
            Assert.Equal(1, factoryCalls);

            probe.AllowRead.Set();
            await preparation.WaitAsync(Patience);

            // The completed result is now the exact proposed transition. Keep
            // it across repeated budget refusals instead of dropping or repeating it.
            var preparedDeferred = streamer.Update();
            Assert.True(preparedDeferred.IsSuccess, preparedDeferred.Error?.Message);
            Assert.True(preparedDeferred.Value.Deferred);
            Assert.Equal(activeBefore, world.Store.All());
            Assert.Equal(archiveBefore, streamer.ArchiveStore.All());
            Assert.Equal(1, factoryCalls);

            var repeatedDeferred = streamer.Update();
            Assert.True(repeatedDeferred.IsSuccess, repeatedDeferred.Error?.Message);
            Assert.True(repeatedDeferred.Value.Deferred);
            Assert.Equal(activeBefore, world.Store.All());
            Assert.Equal(1, factoryCalls);

            estimate = TimeSpan.Zero;
            var updateThreadId = Environment.CurrentManagedThreadId;
            var applied = streamer.Update();
            Assert.True(applied.IsSuccess, applied.Error?.Message);
            Assert.False(applied.Value.Deferred);
            Assert.Equal(updateThreadId,
                streamer.LastPreparedApplicationThreadId);
            Assert.True(world.Store.Contains(world.NearNpc));
            Assert.False(world.Store.Contains(world.FarNpc));
        }
        finally
        {
            probe.AllowRead.Set();
            var stopped = await streamer.StopAsync(CancellationToken.None)
                .AsTask().WaitAsync(Patience);
            Assert.True(stopped.IsSuccess, stopped.Error?.Message);
        }
    }

    [Fact]
    public async Task Streamer_AsyncBudgetReplacementSupersedesDeferredRequestWithoutPartialCommit()
    {
        var world = new WorldFixture();
        using var probe = new ProbeProbe();
        var estimate = TimeSpan.FromMilliseconds(10);
        var factoryCalls = 0;
        var streamer = CreateBudgetedAsyncStreamer(
            world, probe, () => world.Player,
            new DynamicRegionTransitionOptions(
                maxDuration: TimeSpan.FromMilliseconds(1),
                estimateDuration: _ => estimate),
            () => Interlocked.Increment(ref factoryCalls));
        try
        {
            var first = streamer.Update();
            Assert.True(first.IsSuccess, first.Error?.Message);
            Assert.True(first.Value.Deferred);
            var firstPreparation = streamer.PendingPreparationCompletion;
            Assert.NotNull(firstPreparation);
            Assert.True(await probe.ReadStarted.WaitAsync(Patience),
                "The first budgeted preparation did not start.");
            probe.AllowRead.Set();
            await firstPreparation.WaitAsync(Patience);

            // Consume the first prepared result as a budget deferral. It stays
            // pending and is explicitly superseded by a different focus below.
            var preparedDeferred = streamer.Update();
            Assert.True(preparedDeferred.IsSuccess, preparedDeferred.Error?.Message);
            Assert.True(preparedDeferred.Value.Deferred);
            var activeBefore = world.Store.All().ToArray();

            var replaced = streamer.Update(new WorldPosition(105, 105));
            Assert.True(replaced.IsSuccess, replaced.Error?.Message);
            Assert.True(replaced.Value.Deferred);
            Assert.True(replaced.Value.SupersededPendingTransition);
            Assert.Equal(activeBefore, world.Store.All());

            var replacementPreparation = streamer.PendingPreparationCompletion;
            Assert.NotNull(replacementPreparation);
            Assert.NotSame(firstPreparation, replacementPreparation);
            await replacementPreparation.WaitAsync(Patience);
            Assert.Equal(2, factoryCalls);

            // Retry the replacement from its own completed preparation, again
            // without enqueueing a duplicate worker.
            var replacementDeferred = streamer.Update(new WorldPosition(105, 105));
            Assert.True(replacementDeferred.IsSuccess,
                replacementDeferred.Error?.Message);
            Assert.True(replacementDeferred.Value.Deferred);
            Assert.Equal(activeBefore, world.Store.All());
            Assert.Equal(2, factoryCalls);

            estimate = TimeSpan.Zero;
            var updateThreadId = Environment.CurrentManagedThreadId;
            var applied = streamer.Update(new WorldPosition(105, 105));
            Assert.True(applied.IsSuccess, applied.Error?.Message);
            Assert.False(applied.Value.Deferred);
            Assert.Equal(updateThreadId,
                streamer.LastPreparedApplicationThreadId);
            Assert.False(world.Store.Contains(world.NearNpc));
            Assert.False(world.Store.Contains(world.NearRegion));
            Assert.True(world.Store.Contains(world.FarRegion));
        }
        finally
        {
            probe.AllowRead.Set();
            var stopped = await streamer.StopAsync(CancellationToken.None)
                .AsTask().WaitAsync(Patience);
            Assert.True(stopped.IsSuccess, stopped.Error?.Message);
        }
    }

    [Fact]
    public async Task Streamer_ResourceProjectionStatesFollowADeferredAsyncTransition()
    {
        var world = new WorldFixture();
        using var probe = new ProbeProbe();
        var fruit = ContentId.Parse("test.item.fruit");
        Assert.True(world.Store.Set(world.NearNpc,
            new ResourceNode(fruit, Quantity: 1, Capacity: 3)).IsSuccess);
        Assert.True(world.Store.Set(world.FarNpc,
            new ResourceNode(fruit, Quantity: 1, Capacity: 3)).IsSuccess);
        var estimate = TimeSpan.Zero;
        var streamer = CreateBudgetedAsyncStreamer(
            world, probe, () => world.Player,
            new DynamicRegionTransitionOptions(
                maxDuration: TimeSpan.FromMilliseconds(1),
                estimateDuration: _ => estimate),
            () => { });
        try
        {
            var initial = streamer.Update();
            Assert.True(initial.IsSuccess, initial.Error?.Message);
            Assert.False(initial.Value.Deferred);
            Assert.True(world.Store.Contains(world.NearNpc));
            Assert.False(world.Store.Contains(world.FarNpc));
            Assert.True(await probe.ReadStarted.WaitAsync(Patience),
                "The initial preparation did not start.");
            probe.AllowRead.Set();
            var initialPreparation = streamer.PendingPreparationCompletion;
            Assert.NotNull(initialPreparation);
            await initialPreparation.WaitAsync(Patience);

            Assert.Equal(ResourceNodeProjectionState.Active,
                ResourceState(streamer, world.NearNpc));
            Assert.Equal(ResourceNodeProjectionState.Archived,
                ResourceState(streamer, world.FarNpc));

            // Keep the first projection intact while a newer focus is refused
            // by the transition budget. The next worker is deliberately blocked
            // so the projection read cannot depend on a completed preparation.
            probe.ReadStarted.Reset();
            probe.AllowRead.Reset();
            estimate = TimeSpan.FromMilliseconds(10);
            Assert.True(world.Store.Set(world.Player,
                new Location(new WorldPosition(105, 105))).IsSuccess);
            var deferred = streamer.Update();
            Assert.True(deferred.IsSuccess, deferred.Error?.Message);
            Assert.True(deferred.Value.Deferred);
            Assert.True(await probe.ReadStarted.WaitAsync(Patience),
                "The deferred preparation did not start.");
            Assert.True(world.Store.Contains(world.NearNpc));
            Assert.False(world.Store.Contains(world.FarNpc));
            Assert.Equal(ResourceNodeProjectionState.PendingUnload,
                ResourceState(streamer, world.NearNpc));
            Assert.Equal(ResourceNodeProjectionState.PendingLoad,
                ResourceState(streamer, world.FarNpc));

            var activeBefore = world.Store.All().ToArray();
            var archiveBefore = streamer.ArchiveStore.All().ToArray();
            var states = streamer.GetResourceNodeProjectionStates();
            Assert.True(states.IsSuccess, states.Error?.Message);
            Assert.Equal(ResourceNodeProjectionState.PendingUnload,
                states.Value[world.NearNpc]);
            Assert.Equal(ResourceNodeProjectionState.PendingLoad,
                states.Value[world.FarNpc]);
            Assert.Equal(activeBefore, world.Store.All());
            Assert.Equal(archiveBefore, streamer.ArchiveStore.All());

            var deferredPreparation = streamer.PendingPreparationCompletion;
            Assert.NotNull(deferredPreparation);
            probe.AllowRead.Set();
            await deferredPreparation.WaitAsync(Patience);
            estimate = TimeSpan.Zero;
            var applied = streamer.Update();
            Assert.True(applied.IsSuccess, applied.Error?.Message);
            Assert.False(applied.Value.Deferred);
            Assert.False(world.Store.Contains(world.NearNpc));
            Assert.True(world.Store.Contains(world.FarNpc));
            Assert.Equal(ResourceNodeProjectionState.Archived,
                ResourceState(streamer, world.NearNpc));
            Assert.Equal(ResourceNodeProjectionState.Active,
                ResourceState(streamer, world.FarNpc));
            Assert.Equal(1, streamer.ArchiveStore.Get<ResourceNode>(
                world.NearNpc).Value.Quantity);
            Assert.Equal(1, world.Store.Get<ResourceNode>(
                world.FarNpc).Value.Quantity);
        }
        finally
        {
            probe.AllowRead.Set();
            var stopped = await streamer.StopAsync(CancellationToken.None)
                .AsTask().WaitAsync(Patience);
            Assert.True(stopped.IsSuccess, stopped.Error?.Message);
        }
    }

    private static ResourceNodeProjectionState ResourceState(
        DynamicRegionStreamer streamer, EntityId id)
    {
        var state = streamer.GetResourceNodeProjectionState(id);
        Assert.True(state.IsSuccess, state.Error?.Message);
        return state.Value;
    }

    [Fact]
    public async Task Streamer_StalePreparationDoesNotRestoreOrAdvanceResources()
    {
        var world = new WorldFixture();
        using var probe = new ProbeProbe();
        var fruit = ContentId.Parse("test.item.fruit");
        Assert.True(world.Store.Set(world.NearNpc,
            new ResourceNode(fruit, Quantity: 1, Capacity: 3)).IsSuccess);
        Assert.True(world.Store.Set(world.FarNpc,
            new ResourceNode(fruit, Quantity: 1, Capacity: 3)).IsSuccess);
        Assert.True(world.Store.Set(world.Outside,
            new ResourceNode(fruit, Quantity: 1, Capacity: 3)).IsSuccess);
        var streamer = CreateAsyncStreamer(world, probe);
        try
        {
            var initial = streamer.Update();
            Assert.True(initial.IsSuccess, initial.Error?.Message);
            Assert.True(await probe.ReadStarted.WaitAsync(Patience),
                "The initial preparation did not start.");
            probe.AllowRead.Set();
            var preparation = streamer.PendingPreparationCompletion;
            Assert.NotNull(preparation);
            await preparation.WaitAsync(Patience);

            // These writes happen after the detached snapshot was produced.
            // The next update must reject that snapshot before using its capture.
            Assert.True(Harvesting.Take(
                world.Store, world.Player, world.NearNpc).IsSuccess);
            Assert.Equal(SystemExecutionStatus.Completed,
                new RegrowthSystem(world.Store).Execute(
                    new SimulationStepContext()).Status);
            Assert.Equal(2, world.Store.Get<ResourceNode>(
                world.Outside).Value.Quantity);

            var retried = streamer.Update();
            Assert.True(retried.IsSuccess, retried.Error?.Message);
            Assert.False(world.Store.Contains(world.NearNpc));
            Assert.False(streamer.ArchiveStore.Contains(world.NearNpc));
            Assert.Equal(ResourceNodeProjectionState.Missing,
                ResourceState(streamer, world.NearNpc));
            Assert.Equal(2, streamer.ArchiveStore.Get<ResourceNode>(
                world.Outside).Value.Quantity);
            Assert.Equal(1, streamer.ArchiveStore.Get<ResourceNode>(
                world.FarNpc).Value.Quantity);

            // A later reload restores the distant node at its frozen quantity,
            // never the depleted active node from the obsolete preparation.
            Assert.True(world.Store.Set(world.Player,
                new Location(new WorldPosition(105, 105))).IsSuccess);
            var reloaded = streamer.Update();
            Assert.True(reloaded.IsSuccess, reloaded.Error?.Message);
            Assert.True(world.Store.Contains(world.FarNpc));
            Assert.False(world.Store.Contains(world.NearNpc));
            Assert.False(streamer.ArchiveStore.Contains(world.NearNpc));
            Assert.Equal(1, world.Store.Get<ResourceNode>(
                world.FarNpc).Value.Quantity);
            Assert.Equal(ResourceNodeProjectionState.Missing,
                ResourceState(streamer, world.NearNpc));
        }
        finally
        {
            probe.AllowRead.Set();
            var stopped = await streamer.StopAsync(CancellationToken.None)
                .AsTask().WaitAsync(Patience);
            Assert.True(stopped.IsSuccess, stopped.Error?.Message);
        }
    }

    [Fact]
    public void PreparationProjects_DoNotReferenceGodot()
    {
        var assemblies = new[]
        {
            typeof(BoundedBackgroundWorkerPool).Assembly,
            typeof(DynamicRegionStreamer).Assembly,
        };

        foreach (var assembly in assemblies)
        {
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(),
                name => name.Name == "GodotSharp");
        }
    }

    [Fact]
    public void Streamer_WithoutAsyncOptions_KeepsTheOrdinarySynchronousPath()
    {
        var world = new WorldFixture();
        var streamer = new DynamicRegionStreamer(
            world.Store, BuildCodecs(null), focusProvider: () => world.Player,
            radiusCells: 12);

        var updated = streamer.Update();

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.Equal(0, streamer.LastPreparedApplicationThreadId);
        Assert.False(world.Store.Contains(world.FarNpc));
    }

    private static DynamicRegionStreamer CreateBudgetedAsyncStreamer(
        WorldFixture world, ProbeProbe probe, Func<EntityId?> focusProvider,
        DynamicRegionTransitionOptions transitionOptions, Action codecFactoryCalled)
        => new(world.Store, BuildCodecs(null), focusProvider: focusProvider,
            radiusCells: 12,
            asyncOptions: new DynamicRegionAsyncOptions(
                () =>
                {
                    codecFactoryCalled();
                    return BuildCodecs(probe);
                },
                workerCount: 1, maxQueuedItems: 4),
            transitionOptions: transitionOptions);

    private static DynamicRegionStreamer CreateAsyncStreamer(
        WorldFixture world, ProbeProbe probe)
        => new(world.Store, BuildCodecs(null), focusProvider: () => world.Player,
            radiusCells: 12,
            asyncOptions: new DynamicRegionAsyncOptions(
                () => BuildCodecs(probe), workerCount: 1, maxQueuedItems: 4));

    private static ComponentCodecRegistry BuildCodecs(ProbeProbe? probe)
    {
        var codecs = SessionCodecs.Build();
        var registered = codecs.Register(new ProbeCodec(probe));
        if (registered.IsFailure)
            throw new InvalidOperationException(
                $"Could not register the probe codec: {registered.Error?.Message}");
        return codecs;
    }

    private static EntityId Entity(
        EntityStore store, params IEntityComponent[] components)
    {
        var entity = new EntityId(Guid.NewGuid());
        Assert.True(store.AddEntity(entity).IsSuccess);
        foreach (var component in components)
            Assert.True(store.AddComponent(entity, component.GetType(), component).IsSuccess);
        return entity;
    }

    private sealed record ProbeComponent(int Value) : IEntityComponent;

    private sealed class AsyncManualResetEvent
    {
        private readonly object _sync = new();
        private TaskCompletionSource<bool> _completion = NewCompletion();

        public void Set()
        {
            lock (_sync)
                _completion.TrySetResult(true);
        }

        public void Reset()
        {
            lock (_sync)
            {
                if (_completion.Task.IsCompleted)
                    _completion = NewCompletion();
            }
        }

        public async Task<bool> WaitAsync(TimeSpan timeout)
        {
            Task<bool> completion;
            lock (_sync)
                completion = _completion.Task;
            try
            {
                await completion.WaitAsync(timeout).ConfigureAwait(false);
                return true;
            }
            catch (TimeoutException)
            {
                return false;
            }
        }

        private static TaskCompletionSource<bool> NewCompletion()
            => new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class ProbeProbe : IDisposable
    {
        public AsyncManualResetEvent ReadStarted { get; } = new();
        public ManualResetEventSlim AllowRead { get; } = new();
        public ConcurrentBag<int> ReadThreads { get; } = [];
        public ConcurrentBag<int> WriteThreads { get; } = [];

        public void Dispose()
        {
            AllowRead.Dispose();
        }
    }

    private sealed class ProbeCodec(ProbeProbe? probe) : IComponentCodec<ProbeComponent>
    {
        public ContentId Key { get; } = ContentId.Parse("test.probe");

        public string Write(ProbeComponent component)
        {
            probe?.WriteThreads.Add(Environment.CurrentManagedThreadId);
            return $"{{\"value\":{component.Value}}}";
        }

        public Result<ProbeComponent> Read(string json)
        {
            probe?.ReadThreads.Add(Environment.CurrentManagedThreadId);
            probe?.ReadStarted.Set();
            if (probe is not null && !probe.AllowRead.Wait(Patience))
                throw new TimeoutException("The test did not release the probe codec.");

            using var document = JsonDocument.Parse(json);
            return Result<ProbeComponent>.Success(new ProbeComponent(
                document.RootElement.GetProperty("value").GetInt32()));
        }
    }

    private sealed class WorldFixture
    {
        public WorldFixture()
        {
            NearZone = Entity(Store,
                new Zone("near", new ZoneBounds(0, 0, 10, 10), null));
            FarZone = Entity(Store,
                new Zone("far", new ZoneBounds(100, 100, 110, 110), null));
            NearRegion = Entity(Store,
                new WorldRegion("near region", new ZoneBounds(0, 0, 10, 10))
                {
                    Zones = [NearZone]
                });
            FarRegion = Entity(Store,
                new WorldRegion("far region", new ZoneBounds(100, 100, 110, 110))
                {
                    Zones = [FarZone]
                });
            Player = Entity(Store, new Location(new WorldPosition(5, 5)));
            NearNpc = Entity(Store, new Location(new WorldPosition(6, 6)));
            FarNpc = Entity(Store, new Location(new WorldPosition(105, 105)));
            Outside = Entity(Store, new Location(new WorldPosition(500, 500)));
            Climate = Entity(Store, new Climate(Season.Spring, WeatherKind.Clear));
            Probe = Entity(Store, new ProbeComponent(7));
        }

        public EntityStore Store { get; } = new();
        public EntityId NearZone { get; }
        public EntityId FarZone { get; }
        public EntityId NearRegion { get; }
        public EntityId FarRegion { get; }
        public EntityId Player { get; }
        public EntityId NearNpc { get; }
        public EntityId FarNpc { get; }
        public EntityId Outside { get; }
        public EntityId Climate { get; }
        public EntityId Probe { get; }
    }
}
