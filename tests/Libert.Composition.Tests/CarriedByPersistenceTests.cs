using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Entities;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class CarriedByPersistenceTests
{
    [Fact]
    public Task CarriedBy_RoundTripsThroughSqliteAndRestoresCarrier()
        => RoundTripAsync(carried: true);

    [Fact]
    public Task LegacyCapture_WithoutCarriedByComponent_RestoresStoneOnGround()
        => RoundTripAsync(carried: false);

    private static async Task RoundTripAsync(bool carried)
    {
        await using var database = new TestDatabase();
        var sessionId = SessionId.New();
        EntityId player;
        EntityId stone;

        // Write a real snapshot and close its store before reading it again.
        await using (var snapshots = await database.OpenStoreAsync())
        {
            var world = NewWorld();
            var session = NewSession(sessionId, world, snapshots);
            Assert.True((await session.InitializeAsync()).IsSuccess);

            player = world.Store.Create().Value;
            stone = world.Store.Create().Value;
            Assert.True(world.Store.Set(player,
                new Location(new WorldPosition(10, 10))).IsSuccess);
            Assert.True(world.Store.Set(stone,
                new Location(new WorldPosition(10, 10))).IsSuccess);

            if (carried)
            {
                var picked = StoneInteractions.TryPickUp(world.Store, player, stone,
                    new WorldPosition(10, 10), reachCells: 0);
                Assert.True(picked.IsSuccess, picked.Error?.Message);
                Assert.Equal(StoneInteractionStatus.PickedUp, picked.Value);
            }

            Assert.True((await session.SaveAsync()).IsSuccess);
            Assert.True((await session.StopAsync()).IsSuccess);
        }

        // Reopen the database: the carrier must come from SQLite, not from the
        // source store that is still in memory.
        await using var reopened = await database.OpenStoreAsync();
        var loaded = await reopened.LoadLatestAsync(sessionId);
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        Assert.NotNull(loaded.Value);

        var read = SqliteSessionCaptureWriter.ReadCapture(loaded.Value!);
        Assert.True(read.IsSuccess, read.Error?.Message);
        var capture = read.Value;
        var entityState = Assert.Single(capture.Systems);
        Assert.Equal(ContentId.Parse("simulation.entities"), entityState.SystemId);
        Assert.NotNull(entityState.State);
        if (carried)
            Assert.Contains("\"world.carried_by\"", entityState.State);
        else
            Assert.DoesNotContain("\"world.carried_by\"", entityState.State);

        var restoredWorld = NewWorld();
        var restored = NewSession(sessionId, restoredWorld);
        Assert.True((await restored.InitializeRestoredAsync(capture)).IsSuccess);

        var restoredCarrier = StoneInteractions.IsCarriedBy(
            restoredWorld.Store, stone, player);
        Assert.True(restoredCarrier.IsSuccess, restoredCarrier.Error?.Message);
        Assert.Equal(carried, restoredCarrier.Value);
        Assert.Equal(new WorldPosition(10, 10),
            restoredWorld.Store.Get<Location>(stone).Value.Position);

        if (carried)
            Assert.Equal(player,
                restoredWorld.Store.Get<CarriedBy>(stone).Value.Carrier);
        else
            Assert.False(restoredWorld.Store.Get<CarriedBy>(stone).IsSuccess);

        Assert.True((await restored.StopAsync()).IsSuccess);
    }

    private static EntityStoreSystem NewWorld()
        => new(new EntityStore(), SessionCodecs.Build());

    private static SessionCoordinator NewSession(
        SessionId sessionId,
        EntityStoreSystem world,
        SqliteSessionSnapshotStore? snapshots = null)
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(world).IsSuccess);
        return new SessionCoordinator(
            sessionId,
            scheduler,
            timeSource: new FrozenTimeSource(),
            saveOptions: snapshots is null
                ? null
                : new SessionSaveOptions(
                    new SqliteSessionCaptureWriter(snapshots), automaticInterval: null));
    }

    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }
}
