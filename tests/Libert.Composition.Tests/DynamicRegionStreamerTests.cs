using Libert.AI;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Simulation.Entities;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class DynamicRegionStreamerTests
{
    [Fact]
    public void Update_LoadsNearRegionAndFreezesDistantRegion()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();

        var updated = streamer.Update();

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.Equal(0, updated.Value.LoadedEntities);
        Assert.Equal(3, updated.Value.UnloadedEntities);
        Assert.True(world.Store.Contains(world.NearRegion));
        Assert.True(world.Store.Contains(world.NearZone));
        Assert.True(world.Store.Contains(world.NearNpc));
        Assert.True(world.Store.Contains(world.Player));
        Assert.True(world.Store.Contains(world.Outside));
        Assert.True(world.Store.Contains(world.Climate));
        Assert.False(world.Store.Contains(world.FarRegion));
        Assert.False(world.Store.Contains(world.FarZone));
        Assert.False(world.Store.Contains(world.FarNpc));
        Assert.True(streamer.ArchiveStore.Contains(world.FarRegion));
        Assert.True(streamer.ArchiveStore.Contains(world.FarZone));
        Assert.True(streamer.ArchiveStore.Contains(world.FarNpc));
        Assert.Equal(6, updated.Value.ActiveEntities);
        Assert.Equal(9, updated.Value.ArchivedEntities);
    }

    [Fact]
    public void Update_ReloadsTheExactArchivedStateAndFreezesItAgain()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);

        Assert.True(world.Store.Set(world.Player,
            new Location(new WorldPosition(105, 105))).IsSuccess);
        Assert.True(streamer.Update().IsSuccess);
        Assert.False(world.Store.Contains(world.NearNpc));
        Assert.True(world.Store.Contains(world.FarNpc));

        Assert.True(world.Store.Set(world.FarNpc,
            new Location(new WorldPosition(106, 106))).IsSuccess);
        Assert.True(world.Store.Set(world.Player,
            new Location(new WorldPosition(5, 5))).IsSuccess);
        Assert.True(streamer.Update().IsSuccess);
        Assert.False(world.Store.Contains(world.FarNpc));
        Assert.Equal(new WorldPosition(106, 106),
            streamer.ArchiveStore.Get<Location>(world.FarNpc).Value.Position);

        Assert.True(world.Store.Set(world.Player,
            new Location(new WorldPosition(105, 105))).IsSuccess);
        Assert.True(streamer.Update().IsSuccess);
        Assert.True(world.Store.Contains(world.FarNpc));
        Assert.Equal(new WorldPosition(106, 106),
            world.Store.Get<Location>(world.FarNpc).Value.Position);
    }

    [Fact]
    public void CaptureState_PersistsTheCompleteArchiveAndRestoresOrdinarily()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);
        Assert.False(world.Store.Contains(world.FarNpc));

        var saved = streamer.CaptureState();
        Assert.NotNull(saved);
        var reader = new EntityStoreSystem(new EntityStore(), SessionCodecs.Build());
        var decoded = reader.ReadCapturedState(saved);
        Assert.True(decoded.IsSuccess, decoded.Error?.Message);
        Assert.Contains(world.FarNpc, decoded.Value.Entities.Select(entity => entity.Info.Id));

        var ordinaryStore = new EntityStore();
        var ordinary = new EntityStoreSystem(ordinaryStore, SessionCodecs.Build());
        Assert.True(ordinary.RestoreState(saved).IsSuccess);
        Assert.True(ordinaryStore.Contains(world.FarRegion));
        Assert.True(ordinaryStore.Contains(world.FarNpc));
        Assert.Equal(new WorldPosition(105, 105),
            ordinaryStore.Get<Location>(world.FarNpc).Value.Position);

        var restoredStore = new EntityStore();
        var restored = new DynamicRegionStreamer(
            restoredStore, SessionCodecs.Build(),
            focusProvider: () => world.Player, radiusCells: 12);
        Assert.True(restored.RestoreState(saved).IsSuccess);
        Assert.True(restored.Update().IsSuccess);
        Assert.False(restoredStore.Contains(world.FarNpc));
        Assert.Equal(saved, restored.CaptureState());
    }

    [Fact]
    public void CaptureActiveState_WritesOnlyTheProjectionAndKeepsTheCompleteArchive()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);
        var activeBeforeCapture = world.Store.All().ToArray();

        var active = streamer.CaptureActiveState();
        Assert.Equal(activeBeforeCapture, world.Store.All().ToArray());
        Assert.True(active.IsSuccess, active.Error?.Message);
        var reader = new EntityStoreSystem(new EntityStore(), SessionCodecs.Build());
        var decoded = reader.ReadCapturedState(active.Value);
        Assert.True(decoded.IsSuccess, decoded.Error?.Message);
        var activeIds = decoded.Value.Entities.Select(entity => entity.Info.Id).ToHashSet();
        Assert.Contains(world.NearRegion, activeIds);
        Assert.Contains(world.NearZone, activeIds);
        Assert.Contains(world.NearNpc, activeIds);
        Assert.Contains(world.Player, activeIds);
        Assert.Contains(world.Outside, activeIds);
        Assert.Contains(world.Climate, activeIds);
        Assert.DoesNotContain(world.FarRegion, activeIds);
        Assert.DoesNotContain(world.FarZone, activeIds);
        Assert.DoesNotContain(world.FarNpc, activeIds);

        var ordinaryStore = new EntityStore();
        var ordinary = new EntityStoreSystem(ordinaryStore, SessionCodecs.Build());
        Assert.True(ordinary.RestoreState(active.Value).IsSuccess);
        Assert.Equal(activeIds, ordinaryStore.All().ToHashSet());

        var complete = streamer.CaptureState();
        var completeDecoded = reader.ReadCapturedState(complete);
        Assert.True(completeDecoded.IsSuccess, completeDecoded.Error?.Message);
        Assert.Contains(world.FarNpc,
            completeDecoded.Value.Entities.Select(entity => entity.Info.Id));
    }

    [Fact]
    public void CaptureRegionState_ReadsAFrozenRegionWithoutChangingTheProjection()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);
        var activeBefore = world.Store.All().ToArray();

        var captured = streamer.CaptureRegionState(world.FarRegion);

        Assert.True(captured.IsSuccess, captured.Error?.Message);
        var reader = new EntityStoreSystem(new EntityStore(), SessionCodecs.Build());
        var decoded = reader.ReadCapturedState(captured.Value);
        Assert.True(decoded.IsSuccess, decoded.Error?.Message);
        var ids = decoded.Value.Entities.Select(entity => entity.Info.Id).ToHashSet();
        Assert.Contains(world.FarRegion, ids);
        Assert.Contains(world.FarZone, ids);
        Assert.Contains(world.FarNpc, ids);
        Assert.DoesNotContain(world.NearRegion, ids);
        Assert.DoesNotContain(world.NearZone, ids);
        Assert.DoesNotContain(world.NearNpc, ids);
        Assert.DoesNotContain(world.Player, ids);
        Assert.DoesNotContain(world.Outside, ids);
        Assert.DoesNotContain(world.Climate, ids);
        Assert.Equal(activeBefore, world.Store.All());

        var restoredStore = new EntityStore();
        var restored = new EntityStoreSystem(restoredStore, SessionCodecs.Build());
        Assert.True(WorldRegionRestore.RestoreRegion(
            restored, captured.Value, world.FarRegion).IsSuccess);
        Assert.True(restoredStore.Contains(world.FarRegion));
        Assert.True(restoredStore.Contains(world.FarZone));
        Assert.True(restoredStore.Contains(world.FarNpc));
        Assert.False(restoredStore.Contains(world.NearRegion));
    }

    [Fact]
    public void CaptureRegionState_RejectsAMissingRegionWithoutChangingEitherStore()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);
        var activeBefore = world.Store.All().ToArray();
        var archiveBefore = streamer.CaptureState();

        var captured = streamer.CaptureRegionState(EntityId.New());

        Assert.True(captured.IsFailure);
        Assert.Equal("world.region_not_found", captured.Error?.Code);
        Assert.Equal(activeBefore, world.Store.All());
        Assert.Equal(archiveBefore, streamer.CaptureState());
    }

    [Fact]
    public void CaptureActiveState_InvalidatesAfterAnActiveComponentWrite()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);
        var beforeActive = streamer.CaptureActiveState();
        var beforeComplete = streamer.CaptureState();
        Assert.True(beforeActive.IsSuccess, beforeActive.Error?.Message);
        Assert.NotNull(beforeComplete);

        Assert.True(world.Store.Set(world.NearNpc, new Needs(12, 34)).IsSuccess);

        var afterActive = streamer.CaptureActiveState();
        var afterComplete = streamer.CaptureState();
        Assert.True(afterActive.IsSuccess, afterActive.Error?.Message);
        Assert.NotNull(afterComplete);
        Assert.NotEqual(beforeActive.Value, afterActive.Value);
        Assert.NotEqual(beforeComplete, afterComplete);

        var reader = new EntityStoreSystem(new EntityStore(), SessionCodecs.Build());
        var decoded = reader.ReadCapturedState(afterActive.Value);
        Assert.True(decoded.IsSuccess, decoded.Error?.Message);
        var npc = decoded.Value.Entities.Single(entity => entity.Info.Id == world.NearNpc);
        var needs = Assert.IsType<Needs>(npc.Components.Single(
            component => component.Value is Needs).Value);
        Assert.Equal(new Needs(12, 34), needs);
    }

    [Fact]
    public void Update_WithAStableProjectionDoesNotChangeStoreVersions()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);
        var orderVersion = world.Store.OrderVersion;
        var stateVersion = world.Store.StateVersion;
        var archiveOrderVersion = streamer.ArchiveStore.OrderVersion;
        var archiveStateVersion = streamer.ArchiveStore.StateVersion;

        for (var iteration = 0; iteration < 3; iteration++)
            Assert.True(streamer.Update().IsSuccess);

        Assert.Equal(orderVersion, world.Store.OrderVersion);
        Assert.Equal(stateVersion, world.Store.StateVersion);
        Assert.Equal(archiveOrderVersion, streamer.ArchiveStore.OrderVersion);
        Assert.Equal(archiveStateVersion, streamer.ArchiveStore.StateVersion);
    }

    [Fact]
    public void CaptureState_ReusesTheCompleteArchiveAcrossProjectionOnlyChanges()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);
        var before = streamer.CaptureState();
        Assert.NotNull(before);

        // An explicit focus changes the selected projection without writing a
        // new focus location into either store.
        Assert.True(streamer.Update(new WorldPosition(105, 105)).IsSuccess);
        var after = streamer.CaptureState();

        Assert.Same(before, after);
        var decoded = new EntityStoreSystem(
            new EntityStore(), SessionCodecs.Build()).ReadCapturedState(after);
        Assert.True(decoded.IsSuccess, decoded.Error?.Message);
        Assert.Equal(streamer.ArchiveStore.Count, decoded.Value.Entities.Count);
        Assert.Contains(world.NearNpc,
            decoded.Value.Entities.Select(entity => entity.Info.Id));
        Assert.Contains(world.FarNpc,
            decoded.Value.Entities.Select(entity => entity.Info.Id));
    }

    [Fact]
    public void CaptureActiveState_InvalidatesWhenTheFocusLocationChanges()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);
        var before = streamer.CaptureActiveState();
        Assert.True(before.IsSuccess, before.Error?.Message);

        Assert.True(world.Store.Set(world.Player,
            new Location(new WorldPosition(6, 6))).IsSuccess);
        var after = streamer.CaptureActiveState();

        Assert.True(after.IsSuccess, after.Error?.Message);
        Assert.NotEqual(before.Value, after.Value);
        var decoded = new EntityStoreSystem(
            new EntityStore(), SessionCodecs.Build()).ReadCapturedState(after.Value);
        Assert.True(decoded.IsSuccess, decoded.Error?.Message);
        var player = decoded.Value.Entities.Single(entity =>
            entity.Info.Id == world.Player);
        var location = Assert.IsType<Location>(player.Components.Single(
            component => component.Value is Location).Value);
        Assert.Equal(new WorldPosition(6, 6), location.Position);
    }

    [Fact]
    public void Update_WithoutAReadableFocusRestoresEveryArchivedEntity()
    {
        var world = new WorldFixture();
        var canonicalZoneOrder = world.Store.With<Zone>().ToArray();
        EntityId? focus = world.Player;
        var streamer = world.Streamer(() => focus);
        Assert.True(streamer.Update().IsSuccess);
        Assert.False(world.Store.Contains(world.FarNpc));

        focus = null;
        var updated = streamer.Update();

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.Equal(3, updated.Value.LoadedEntities);
        Assert.Equal(0, updated.Value.UnloadedEntities);
        Assert.True(world.Store.Contains(world.FarRegion));
        Assert.True(world.Store.Contains(world.FarZone));
        Assert.True(world.Store.Contains(world.FarNpc));
        Assert.Equal(canonicalZoneOrder, world.Store.With<Zone>().ToArray());
    }

    [Fact]
    public void IntentionalDeletion_IsNotResurrectedFromTheArchive()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);
        Assert.True(world.Store.Remove(world.NearNpc).IsSuccess);

        Assert.True(streamer.Update().IsSuccess);

        Assert.False(world.Store.Contains(world.NearNpc));
        Assert.False(streamer.ArchiveStore.Contains(world.NearNpc));
        var saved = streamer.CaptureState();
        var decoded = new EntityStoreSystem(
            new EntityStore(), SessionCodecs.Build()).ReadCapturedState(saved);
        Assert.True(decoded.IsSuccess, decoded.Error?.Message);
        Assert.DoesNotContain(world.NearNpc,
            decoded.Value.Entities.Select(entity => entity.Info.Id));
    }

    [Fact]
    public void InvalidRegion_RefusesWithoutChangingTheActiveStore()
    {
        var world = new WorldFixture();
        var invalid = new WorldRegion("near invalid", new ZoneBounds(0, 0, 5, 5))
        {
            Zones = [world.NearZone]
        };
        Assert.True(world.Store.Set(world.NearRegion, invalid).IsSuccess);
        var streamer = world.Streamer();
        var before = world.Store.All().ToArray();

        var updated = streamer.Update();

        Assert.True(updated.IsFailure);
        Assert.Equal("world.region_zone_outside", updated.Error?.Code);
        Assert.Equal(before, world.Store.All().ToArray());
        Assert.True(world.Store.Contains(world.FarNpc));
        Assert.True(streamer.ArchiveStore.Contains(world.FarNpc));
    }

    [Fact]
    public void InvalidDistantRegion_IsRefusedAtActivationWithoutChangingEitherProjection()
    {
        var world = new WorldFixture();
        Assert.True(world.Store.Set(world.FarZone,
            new Zone("far invalid", new ZoneBounds(200, 200, 210, 210), null)).IsSuccess);
        var streamer = world.Streamer();
        var initial = streamer.Update();
        Assert.True(initial.IsSuccess, initial.Error?.Message);
        Assert.False(world.Store.Contains(world.FarRegion));
        Assert.True(streamer.ArchiveStore.Contains(world.FarRegion));

        Assert.True(world.Store.Set(world.Player,
            new Location(new WorldPosition(105, 105))).IsSuccess);
        var activeBefore = world.Store.All().ToArray();
        var archiveBefore = streamer.CaptureState();
        Assert.NotNull(archiveBefore);

        var refused = streamer.Update();

        Assert.True(refused.IsFailure);
        Assert.Equal("world.region_zone_outside", refused.Error?.Code);
        Assert.Equal(activeBefore, world.Store.All().ToArray());
        Assert.Equal(archiveBefore, streamer.CaptureState());
        Assert.False(world.Store.Contains(world.FarRegion));
        Assert.True(streamer.ArchiveStore.Contains(world.FarRegion));
        Assert.False(world.Store.Contains(world.FarNpc));
        Assert.True(streamer.ArchiveStore.Contains(world.FarNpc));

        Assert.True(world.Store.Set(world.Player,
            new Location(new WorldPosition(5, 5))).IsSuccess);
        var retry = streamer.Update();
        Assert.True(retry.IsSuccess, retry.Error?.Message);
        Assert.True(world.Store.Contains(world.NearRegion));
        Assert.False(world.Store.Contains(world.FarRegion));
        Assert.True(streamer.ArchiveStore.Contains(world.FarRegion));
    }

    [Fact]
    public void Update_WithOverlappingZonesAcrossNearRegions_RefusesWithoutMutation()
    {
        var world = new WorldFixture();
        var overlappingZone = Entity(world.Store, Guid.NewGuid(),
            new Zone("overlap", new ZoneBounds(5, 5, 15, 15), null));
        _ = Entity(world.Store, Guid.NewGuid(),
            new WorldRegion("overlap region", new ZoneBounds(5, 5, 15, 15))
            {
                Zones = [overlappingZone]
            });
        var streamer = world.Streamer();
        var before = world.Store.All().ToArray();

        var updated = streamer.Update();

        Assert.True(updated.IsFailure);
        Assert.Equal("world.overlapping_zone", updated.Error?.Code);
        Assert.Equal(before, world.Store.All().ToArray());
    }

    [Fact]
    public void Update_WithMultipleDisjointNearRegions_LoadsTheirCombinedClosure()
    {
        var world = new WorldFixture();
        var streamer = new DynamicRegionStreamer(world.Store, SessionCodecs.Build(),
            focus: world.Player, radiusCells: long.MaxValue);

        var updated = streamer.Update();

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.Equal(9, updated.Value.ActiveEntities);
        Assert.Equal(2, updated.Value.ActiveRegions.Count);
        Assert.True(world.Store.Contains(world.NearRegion));
        Assert.True(world.Store.Contains(world.FarRegion));
        Assert.True(world.Store.Contains(world.NearNpc));
        Assert.True(world.Store.Contains(world.FarNpc));
    }

    [Fact]
    public void LegacyWorldWithoutRegions_RemainsFullyActive()
    {
        var store = new EntityStore();
        var player = Entity(store, Guid.NewGuid(), new Location(new WorldPosition(5, 5)));
        var zone = Entity(store, Guid.NewGuid(), new Zone("legacy", new ZoneBounds(0, 0, 10, 10), null));
        var npc = Entity(store, Guid.NewGuid(), new Location(new WorldPosition(100, 100)));
        var streamer = new DynamicRegionStreamer(
            store, SessionCodecs.Build(), focus: player, radiusCells: 0);

        var updated = streamer.Update();

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.True(store.Contains(zone));
        Assert.True(store.Contains(npc));
        Assert.Equal(3, updated.Value.ActiveEntities);
        Assert.Equal(3, updated.Value.ArchivedEntities);
    }

    [Fact]
    public async Task SessionCaptureAndRestore_PreserveFrozenEntities()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(streamer).IsSuccess);
        var sessionId = SessionId.New();
        var session = new SessionCoordinator(
            sessionId, scheduler, timeSource: new StillTime(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 10));
        Assert.True((await session.InitializeAsync()).IsSuccess);
        Assert.True(session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.False(world.Store.Contains(world.FarNpc));

        var captured = session.CaptureNow();
        Assert.True(captured.IsSuccess, captured.Error?.Message);
        var entityState = captured.Value.Systems.Single(entry =>
            entry.SystemId == ContentId.Parse("simulation.entities")).State;
        Assert.NotNull(entityState);
        Assert.Contains(world.FarNpc.Value.ToString("D"), entityState);
        Assert.True((await session.StopAsync()).IsSuccess);

        var restoredStore = new EntityStore();
        var restoredStreamer = new DynamicRegionStreamer(
            restoredStore, SessionCodecs.Build(),
            focusProvider: () => world.Player, radiusCells: 12);
        var restoredScheduler = new SimulationScheduler();
        Assert.True(restoredScheduler.Register(restoredStreamer).IsSuccess);
        var restored = new SessionCoordinator(
            sessionId, restoredScheduler, timeSource: new StillTime(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 10));
        Assert.True((await restored.InitializeRestoredAsync(captured.Value)).IsSuccess);
        Assert.True(restoredStreamer.Update().IsSuccess);

        Assert.False(restoredStore.Contains(world.FarNpc));
        Assert.True(restoredStreamer.ArchiveStore.Contains(world.FarNpc));
        var recaptured = restored.CaptureNow();
        Assert.True(recaptured.IsSuccess, recaptured.Error?.Message);
        Assert.Equal(entityState, recaptured.Value.Systems.Single(entry =>
            entry.SystemId == ContentId.Parse("simulation.entities")).State);
        Assert.True((await restored.StopAsync()).IsSuccess);
    }

    [Fact]
    public async Task FrozenRegion_DoesNotAdvanceNeedsUntilItReloads()
    {
        var world = new WorldFixture();
        Assert.True(world.Store.Add(world.FarNpc, Needs.Fresh).IsSuccess);
        var streamer = world.Streamer();
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(streamer).IsSuccess);
        Assert.True(scheduler.Register(new NeedsSystem(world.Store)).IsSuccess);
        var session = new SessionCoordinator(
            SessionId.New(), scheduler, timeSource: new StillTime(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 10));
        Assert.True((await session.InitializeAsync()).IsSuccess);

        Assert.True(session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.False(world.Store.Contains(world.FarNpc));
        _ = streamer.CaptureState();
        Assert.Equal(Needs.Fresh,
            streamer.ArchiveStore.Get<Needs>(world.FarNpc).Value);

        Assert.True(world.Store.Set(world.Player,
            new Location(new WorldPosition(105, 105))).IsSuccess);
        Assert.True(session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.True(world.Store.Contains(world.FarNpc));
        _ = streamer.CaptureState();
        Assert.Equal(new Needs(1, 99),
            streamer.ArchiveStore.Get<Needs>(world.FarNpc).Value);

        Assert.True(world.Store.Set(world.Player,
            new Location(new WorldPosition(5, 5))).IsSuccess);
        Assert.True(session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.False(world.Store.Contains(world.FarNpc));
        _ = streamer.CaptureState();
        Assert.Equal(new Needs(1, 99),
            streamer.ArchiveStore.Get<Needs>(world.FarNpc).Value);
        Assert.True((await session.StopAsync()).IsSuccess);
    }

    [Fact]
    public void Update_WithExplicitFocus_UsesThatPositionInsteadOfTheStoredFocusLocation()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);
        Assert.True(world.Store.Contains(world.NearRegion));
        Assert.False(world.Store.Contains(world.FarRegion));

        var updated = streamer.Update(new WorldPosition(105, 105));

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.True(world.Store.Contains(world.Player));
        Assert.True(world.Store.Contains(world.FarRegion));
        Assert.False(world.Store.Contains(world.NearRegion));
        Assert.True(streamer.ArchiveStore.Contains(world.NearRegion));
        Assert.False(world.Store.Contains(world.NearNpc));
        Assert.True(world.Store.Contains(world.FarNpc));
    }

    [Fact]
    public void Update_WithAnUnreadableFocusFailsOpenWithoutLosingArchivedEntities()
    {
        var world = new WorldFixture();
        EntityId? focus = world.Player;
        var streamer = world.Streamer(() => focus);
        Assert.True(streamer.Update().IsSuccess);
        Assert.False(world.Store.Contains(world.FarNpc));

        focus = EntityId.New();
        var updated = streamer.Update();

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.True(world.Store.Contains(world.FarNpc));
        Assert.Equal(streamer.ArchiveStore.All().ToArray(), world.Store.All().ToArray());
    }

    [Fact]
    public void Update_WithMissingReferenceOnReload_LeavesThePreviousProjectionUntouched()
    {
        var world = new WorldFixture();
        Assert.True(world.Store.Add(world.FarNpc,
            new CarriedBy(EntityId.New())).IsSuccess);
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);
        Assert.False(world.Store.Contains(world.FarNpc));

        Assert.True(world.Store.Set(world.Player,
            new Location(new WorldPosition(105, 105))).IsSuccess);
        var beforeActive = world.Store.All().ToArray();
        var beforeArchive = streamer.CaptureState();
        Assert.NotNull(beforeArchive);

        var updated = streamer.Update();

        Assert.True(updated.IsFailure);
        Assert.Equal("world.restore_missing_reference", updated.Error?.Code);
        Assert.Equal(beforeActive, world.Store.All().ToArray());
        Assert.Equal(new WorldPosition(105, 105),
            world.Store.Get<Location>(world.Player).Value.Position);
        Assert.False(world.Store.Contains(world.FarNpc));
        Assert.True(world.Store.Contains(world.NearRegion));
        Assert.Equal(beforeArchive, streamer.CaptureState());
    }

    [Fact]
    public void RestoreState_WithMalformedInput_LeavesBothStoresUntouched()
    {
        var world = new WorldFixture();
        var source = world.Streamer();
        Assert.True(source.Update().IsSuccess);
        var saved = source.CaptureState();
        Assert.NotNull(saved);
        var targetStore = new EntityStore();
        var target = new DynamicRegionStreamer(targetStore, SessionCodecs.Build(),
            focus: world.Player, radiusCells: 12);

        var malformed = target.RestoreState("not json");

        Assert.True(malformed.IsFailure);
        Assert.Equal("entity.restore_invalid_state", malformed.Error?.Code);
        Assert.Empty(targetStore.All());
        Assert.Empty(target.ArchiveStore.All());

        Assert.True(target.RestoreState(saved).IsSuccess);
        var before = target.CaptureState();
        var second = target.RestoreState(saved);
        Assert.True(second.IsFailure);
        Assert.Equal("entity.restore_invalid_state", second.Error?.Code);
        Assert.Equal(before, target.CaptureState());
    }

    [Fact]
    public void RestoreState_DoesNotReuseCaptureFromPreviousArchiveInstance()
    {
        var world = new WorldFixture();
        var source = world.Streamer();
        Assert.True(source.Update().IsSuccess);
        var first = source.CaptureState();
        Assert.NotNull(first);
        Assert.True(world.Store.Set(world.NearNpc, new Needs(88, 99)).IsSuccess);
        var second = source.CaptureState();
        Assert.NotNull(second);
        Assert.NotEqual(first, second);

        var targetStore = new EntityStore();
        var target = new DynamicRegionStreamer(targetStore, SessionCodecs.Build(),
            focus: world.Player, radiusCells: 12);
        Assert.True(target.RestoreState(first).IsSuccess);
        Assert.Equal(first, target.CaptureState());

        foreach (var id in targetStore.All().ToArray())
            Assert.True(targetStore.Remove(id).IsSuccess);
        foreach (var id in target.ArchiveStore.All().ToArray())
            Assert.True(target.ArchiveStore.Remove(id).IsSuccess);

        Assert.True(target.RestoreState(second).IsSuccess);
        Assert.Equal(second, target.CaptureState());
        var decoded = new EntityStoreSystem(
            new EntityStore(), SessionCodecs.Build()).ReadCapturedState(second);
        Assert.True(decoded.IsSuccess, decoded.Error?.Message);
        var npc = decoded.Value.Entities.Single(entity => entity.Info.Id == world.NearNpc);
        Assert.Equal(new Needs(88, 99), npc.Components.Single(
            component => component.Value is Needs).Value);
    }

    [Fact]
    public void Update_WithExtremeCoordinates_UsesDecimalDistanceWithoutOverflow()
    {
        var world = new WorldFixture();
        var focus = new WorldPosition(long.MinValue + 1, long.MinValue + 1);
        Assert.True(world.Store.Set(world.Player, new Location(focus)).IsSuccess);
        var streamer = new DynamicRegionStreamer(world.Store, SessionCodecs.Build(),
            focus: world.Player, radiusCells: long.MaxValue);

        var updated = streamer.Update();

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.True(world.Store.Contains(world.NearRegion));
        Assert.False(world.Store.Contains(world.FarRegion));
        Assert.True(world.Store.Contains(world.Player));
    }

    [Fact]
    public void RepeatedTransitions_PreserveCanonicalOrderAndCapture()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);
        var archiveOrder = streamer.ArchiveStore.All().ToArray();
        var zoneOrder = streamer.ArchiveStore.With<Zone>().ToArray();
        var baseline = streamer.CaptureState();
        Assert.NotNull(baseline);

        for (var cycle = 0; cycle < 3; cycle++)
        {
            Assert.True(world.Store.Set(world.Player,
                new Location(new WorldPosition(105, 105))).IsSuccess);
            Assert.True(streamer.Update().IsSuccess);
            Assert.True(world.Store.Contains(world.FarRegion));
            Assert.False(world.Store.Contains(world.NearRegion));
            Assert.Equal(archiveOrder, streamer.ArchiveStore.All().ToArray());
            Assert.Equal(zoneOrder, streamer.ArchiveStore.With<Zone>().ToArray());

            Assert.True(world.Store.Set(world.Player,
                new Location(new WorldPosition(5, 5))).IsSuccess);
            Assert.True(streamer.Update().IsSuccess);
            Assert.True(world.Store.Contains(world.NearRegion));
            Assert.False(world.Store.Contains(world.FarRegion));
            Assert.Equal(archiveOrder, streamer.ArchiveStore.All().ToArray());
            Assert.Equal(zoneOrder, streamer.ArchiveStore.With<Zone>().ToArray());
        }

        Assert.Equal(baseline, streamer.CaptureState());
    }

    [Fact]
    public void IntentionalDeletionAfterReload_IsNotResurrectedOnLaterProjection()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);
        Assert.True(world.Store.Set(world.Player,
            new Location(new WorldPosition(105, 105))).IsSuccess);
        Assert.True(streamer.Update().IsSuccess);
        Assert.True(world.Store.Contains(world.FarNpc));
        Assert.True(world.Store.Remove(world.FarNpc).IsSuccess);

        Assert.True(world.Store.Set(world.Player,
            new Location(new WorldPosition(5, 5))).IsSuccess);
        Assert.True(streamer.Update().IsSuccess);
        Assert.False(streamer.ArchiveStore.Contains(world.FarNpc));

        Assert.True(world.Store.Set(world.Player,
            new Location(new WorldPosition(105, 105))).IsSuccess);
        Assert.True(streamer.Update().IsSuccess);
        Assert.False(world.Store.Contains(world.FarNpc));
        Assert.False(streamer.ArchiveStore.Contains(world.FarNpc));
    }

    [Fact]
    public void CaptureRawState_RemainsStableAfterProjectionChanges()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);
        var raw = streamer.CaptureRawState();
        Assert.NotNull(raw);
        var encoded = streamer.EncodeState(raw!);

        Assert.True(world.Store.Set(world.Player,
            new Location(new WorldPosition(105, 105))).IsSuccess);
        Assert.True(streamer.Update().IsSuccess);
        Assert.True(world.Store.Set(world.FarNpc,
            new Location(new WorldPosition(106, 106))).IsSuccess);

        Assert.Equal(encoded, streamer.EncodeState(raw!));
        Assert.NotEqual(encoded, streamer.CaptureState());
    }

    [Fact]
    public async Task SessionRestore_PreservesFrozenNeedsUntilReload()
    {
        var world = new WorldFixture();
        Assert.True(world.Store.Add(world.FarNpc, Needs.Fresh).IsSuccess);
        var streamer = world.Streamer();
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(streamer).IsSuccess);
        Assert.True(scheduler.Register(new NeedsSystem(world.Store)).IsSuccess);
        var sessionId = SessionId.New();
        var session = new SessionCoordinator(
            sessionId, scheduler, timeSource: new StillTime(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 10));
        Assert.True((await session.InitializeAsync()).IsSuccess);
        Assert.True(session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.False(world.Store.Contains(world.FarNpc));
        Assert.Equal(Needs.Fresh,
            streamer.ArchiveStore.Get<Needs>(world.FarNpc).Value);
        var captured = session.CaptureNow();
        Assert.True(captured.IsSuccess, captured.Error?.Message);
        Assert.True((await session.StopAsync()).IsSuccess);

        var restoredStore = new EntityStore();
        var restoredStreamer = new DynamicRegionStreamer(
            restoredStore, SessionCodecs.Build(),
            focusProvider: () => world.Player, radiusCells: 12);
        var restoredScheduler = new SimulationScheduler();
        Assert.True(restoredScheduler.Register(restoredStreamer).IsSuccess);
        Assert.True(restoredScheduler.Register(new NeedsSystem(restoredStore)).IsSuccess);
        var restored = new SessionCoordinator(
            sessionId, restoredScheduler, timeSource: new StillTime(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 10));
        Assert.True((await restored.InitializeRestoredAsync(captured.Value)).IsSuccess);
        Assert.True(restoredStreamer.Update().IsSuccess);
        Assert.False(restoredStore.Contains(world.FarNpc));
        Assert.Equal(Needs.Fresh,
            restoredStreamer.ArchiveStore.Get<Needs>(world.FarNpc).Value);

        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.Equal(Needs.Fresh,
            restoredStreamer.ArchiveStore.Get<Needs>(world.FarNpc).Value);

        Assert.True(restoredStore.Set(world.Player,
            new Location(new WorldPosition(105, 105))).IsSuccess);
        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.True(restoredStore.Contains(world.FarNpc));
        _ = restoredStreamer.CaptureState();
        Assert.Equal(new Needs(1, 99),
            restoredStreamer.ArchiveStore.Get<Needs>(world.FarNpc).Value);

        Assert.True(restoredStore.Set(world.Player,
            new Location(new WorldPosition(5, 5))).IsSuccess);
        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.False(restoredStore.Contains(world.FarNpc));
        _ = restoredStreamer.CaptureState();
        Assert.Equal(new Needs(1, 99),
            restoredStreamer.ArchiveStore.Get<Needs>(world.FarNpc).Value);
        Assert.True((await restored.StopAsync()).IsSuccess);
    }

    private sealed class StillTime : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }

    private static EntityId Entity(
        EntityStore store, Guid id, params IEntityComponent[] components)
    {
        var entity = new EntityId(id);
        Assert.True(store.AddEntity(entity).IsSuccess);
        foreach (var component in components)
            Assert.True(store.AddComponent(entity, component.GetType(), component).IsSuccess);
        return entity;
    }

    private sealed class WorldFixture
    {
        public WorldFixture()
        {
            NearZone = Entity(Store, Guid.NewGuid(),
                new Zone("near", new ZoneBounds(0, 0, 10, 10), null));
            FarZone = Entity(Store, Guid.NewGuid(),
                new Zone("far", new ZoneBounds(100, 100, 110, 110), null));
            NearRegion = Entity(Store, Guid.NewGuid(),
                new WorldRegion("near region", new ZoneBounds(0, 0, 10, 10))
                {
                    Zones = [NearZone]
                });
            FarRegion = Entity(Store, Guid.NewGuid(),
                new WorldRegion("far region", new ZoneBounds(100, 100, 110, 110))
                {
                    Zones = [FarZone]
                });
            Player = Entity(Store, Guid.NewGuid(),
                new Location(new WorldPosition(5, 5)));
            NearNpc = Entity(Store, Guid.NewGuid(),
                new Location(new WorldPosition(6, 6)));
            FarNpc = Entity(Store, Guid.NewGuid(),
                new Location(new WorldPosition(105, 105)));
            Outside = Entity(Store, Guid.NewGuid(),
                new Location(new WorldPosition(500, 500)));
            Climate = Entity(Store, Guid.NewGuid(),
                new Climate(Season.Spring, WeatherKind.Clear));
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

        public DynamicRegionStreamer Streamer(Func<EntityId?>? focusProvider = null)
            => new(Store, SessionCodecs.Build(),
                focusProvider: focusProvider ?? (() => Player), radiusCells: 12);
    }
}
