using System.Collections.Concurrent;
using System.Text.Json;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Threading;
using Libert.Simulation.Entities;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class DynamicRegionAsyncPreparationTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Prepare_UsesADetachedSnapshotAndRunsCodecWorkOnWorkers()
    {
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
            Assert.True(probe.ReadStarted.Wait(Patience), "The worker codec was not called.");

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
                Environment.CurrentManagedThreadId, thread));
            Assert.All(probe.WriteThreads, thread => Assert.NotEqual(
                Environment.CurrentManagedThreadId, thread));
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
            Assert.True(probe.ReadStarted.Wait(Patience), "The worker codec was not called.");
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
            Assert.True(probe.ReadStarted.Wait(Patience), "Preparation did not start.");
            Assert.Equal(0, streamer.LastPreparedApplicationThreadId);

            // A blocked worker must not make the ordinary synchronous update
            // wait. This call also exercises the documented fallback path.
            var duringPreparation = await Task.Run(() => streamer.Update())
                .WaitAsync(Patience);
            Assert.True(duringPreparation.IsSuccess, duringPreparation.Error?.Message);
            Assert.Equal(0, streamer.LastPreparedApplicationThreadId);

            probe.AllowRead.Set();
            var applied = false;
            for (var attempt = 0; attempt < 100; attempt++)
            {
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
            Assert.Equal(Environment.CurrentManagedThreadId,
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

    private sealed class ProbeProbe : IDisposable
    {
        public ManualResetEventSlim ReadStarted { get; } = new();
        public ManualResetEventSlim AllowRead { get; } = new();
        public ConcurrentBag<int> ReadThreads { get; } = [];
        public ConcurrentBag<int> WriteThreads { get; } = [];

        public void Dispose()
        {
            ReadStarted.Dispose();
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
