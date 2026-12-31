using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class DynamicRegionTransitionBudgetTests
{
    [Fact]
    public void EntityBudget_DefersTheWholeTransitionAndAllowsASafeLaterProjection()
    {
        var world = new WorldFixture();
        EntityId? focus = null;
        var streamer = world.Streamer(
            () => focus, new DynamicRegionTransitionOptions(maxEntities: 3));

        // No focus fails open, so the initial update is a no-op and establishes
        // the complete projection before the budget is exercised.
        Assert.True(streamer.Update().IsSuccess);
        var activeBefore = world.Store.All().ToArray();
        var archiveBefore = streamer.ArchiveStore.All().ToArray();

        focus = world.Player;
        var deferred = streamer.Update();

        Assert.True(deferred.IsSuccess, deferred.Error?.Message);
        Assert.True(deferred.Value.Deferred);
        Assert.True(deferred.Value.BudgetExceeded);
        Assert.Equal(0, deferred.Value.LoadedEntities);
        Assert.Equal(0, deferred.Value.UnloadedEntities);
        Assert.Equal(0, deferred.Value.PendingLoadedEntities);
        Assert.Equal(4, deferred.Value.PendingUnloadedEntities);
        Assert.Equal(activeBefore, world.Store.All());
        Assert.Equal(archiveBefore, streamer.ArchiveStore.All());

        // An explicit distant focus is a new atomic request. Its smaller
        // unload fits the same budget; the earlier request is not lost silently.
        var applied = streamer.Update(new WorldPosition(105, 105));

        Assert.True(applied.IsSuccess, applied.Error?.Message);
        Assert.False(applied.Value.Deferred);
        Assert.True(applied.Value.SupersededPendingTransition);
        Assert.True(world.Store.Contains(world.FarNpc));
        Assert.False(world.Store.Contains(world.NearNpc));
        Assert.True(streamer.ArchiveStore.Contains(world.NearNpc));
    }

    [Fact]
    public void DurationBudget_UsesAnEstimateBeforeMutationAndRetriesWithoutLoss()
    {
        var world = new WorldFixture();
        EntityId? focus = null;
        var estimate = TimeSpan.FromMilliseconds(10);
        var streamer = world.Streamer(
            () => focus,
            new DynamicRegionTransitionOptions(
                maxDuration: TimeSpan.FromMilliseconds(1),
                estimateDuration: _ => estimate));
        Assert.True(streamer.Update().IsSuccess);
        var activeBefore = world.Store.All().ToArray();

        focus = world.Player;
        var deferred = streamer.Update();

        Assert.True(deferred.IsSuccess, deferred.Error?.Message);
        Assert.True(deferred.Value.Deferred);
        Assert.Equal(estimate, deferred.Value.EstimatedDuration);
        Assert.Equal(activeBefore, world.Store.All());
        Assert.True(world.Store.Contains(world.FarNpc));

        estimate = TimeSpan.Zero;
        var applied = streamer.Update();

        Assert.True(applied.IsSuccess, applied.Error?.Message);
        Assert.False(applied.Value.Deferred);
        Assert.False(applied.Value.SupersededPendingTransition);
        Assert.False(world.Store.Contains(world.FarNpc));
        Assert.True(streamer.ArchiveStore.Contains(world.FarNpc));
    }

    [Fact]
    public void RestoreState_ClearsDeferredTransitionFromPreviousArchive()
    {
        var world = new WorldFixture();
        EntityId? focus = null;
        var streamer = world.Streamer(
            () => focus, new DynamicRegionTransitionOptions(maxEntities: 3));
        Assert.True(streamer.Update().IsSuccess);
        var saved = streamer.CaptureState();
        Assert.NotNull(saved);

        focus = world.Player;
        var deferred = streamer.Update();
        Assert.True(deferred.IsSuccess, deferred.Error?.Message);
        Assert.True(deferred.Value.Deferred);

        // RestoreState is also used after an explicitly emptied target. The old
        // deferred request belongs to the replaced archive, not to this restore.
        foreach (var id in world.Store.All().ToArray())
            Assert.True(world.Store.Remove(id).IsSuccess);
        foreach (var id in streamer.ArchiveStore.All().ToArray())
            Assert.True(streamer.ArchiveStore.Remove(id).IsSuccess);
        Assert.True(streamer.RestoreState(saved).IsSuccess);

        var updated = streamer.Update(new WorldPosition(105, 105));
        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.False(updated.Value.SupersededPendingTransition);
    }

    [Fact]
    public void BudgetEstimatorFailure_DoesNotApplyAPartialTransition()
    {
        var world = new WorldFixture();
        EntityId? focus = null;
        var streamer = world.Streamer(
            () => focus,
            new DynamicRegionTransitionOptions(
                maxDuration: TimeSpan.FromMilliseconds(1),
                estimateDuration: _ => throw new InvalidOperationException("probe")));
        Assert.True(streamer.Update().IsSuccess);
        var activeBefore = world.Store.All().ToArray();
        focus = world.Player;

        var refused = streamer.Update();

        Assert.True(refused.IsFailure);
        Assert.Equal("world.dynamic_transition_budget_failed", refused.Error?.Code);
        Assert.Equal(activeBefore, world.Store.All());
        Assert.True(world.Store.Contains(world.FarNpc));
    }

    private sealed class WorldFixture
    {
        public WorldFixture()
        {
            NearZone = Entity(Store, new Zone(
                "near", new ZoneBounds(0, 0, 10, 10), null));
            FarZone = Entity(Store, new Zone(
                "far", new ZoneBounds(100, 100, 110, 110), null));
            NearRegion = Entity(Store, new WorldRegion(
                "near region", new ZoneBounds(0, 0, 10, 10)) { Zones = [NearZone] });
            FarRegion = Entity(Store, new WorldRegion(
                "far region", new ZoneBounds(100, 100, 110, 110)) { Zones = [FarZone] });
            Player = Entity(Store, new Location(new WorldPosition(5, 5)));
            NearNpc = Entity(Store, new Location(new WorldPosition(6, 6)));
            FarNpc = Entity(Store, new Location(new WorldPosition(105, 105)));
            FarNpc2 = Entity(Store, new Location(new WorldPosition(106, 106)));
            Outside = Entity(Store, new Location(new WorldPosition(500, 500)));
        }

        public EntityStore Store { get; } = new();
        public EntityId NearZone { get; }
        public EntityId FarZone { get; }
        public EntityId NearRegion { get; }
        public EntityId FarRegion { get; }
        public EntityId Player { get; }
        public EntityId NearNpc { get; }
        public EntityId FarNpc { get; }
        public EntityId FarNpc2 { get; }
        public EntityId Outside { get; }

        public DynamicRegionStreamer Streamer(
            Func<EntityId?> focusProvider,
            DynamicRegionTransitionOptions options)
            => new(Store, SessionCodecs.Build(), focusProvider: focusProvider,
                radiusCells: 12, transitionOptions: options);

        private static EntityId Entity(
            EntityStore store, params IEntityComponent[] components)
        {
            var id = store.Create().Value;
            foreach (var component in components)
                Assert.True(store.AddComponent(id, component.GetType(), component).IsSuccess);
            return id;
        }
    }
}
