using System.Collections.Immutable;
using Libert.Characters;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Randomness;
using Libert.Simulation.Entities;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class SocialRestoreTests
{
    [Fact]
    public async Task MaterializedRelations_SurviveSqliteRestoreAndKeepTheirInvariants()
    {
        await using var database = new TestDatabase();
        SessionCapture capture;
        EntityId playerId;
        EntityId familyA;
        EntityId familyB;
        EntityId familyC;

        await using (var store = await database.OpenStoreAsync())
        {
            var writer = new SqliteSessionCaptureWriter(store);
            var randomness = new SimulationRandomness(42);
            var system = new EntityStoreSystem(
                new EntityStore(randomness.CreateEntityIdFactory()), SessionCodecs.Build());
            var scheduler = new SimulationScheduler();
            Assert.True(scheduler.Register(system).IsSuccess);
            var session = new SessionCoordinator(SessionId.New(), scheduler,
                timeSource: new FrozenTimeSource(),
                loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
                saveOptions: new SessionSaveOptions(writer, automaticInterval: null),
                randomness: randomness);
            Assert.True((await session.InitializeAsync()).IsSuccess);

            _ = Zones.Create(system.Store, "plain", new ZoneBounds(0, 0, 100, 100));
            playerId = CharacterFactory.Create(
                system.Store, "player", new SimulationInstant(0)).Value;
            var world = World();
            var materialized = SocialContentFactory.Materialize(
                system.Store, world, playerId, new SimulationInstant(0),
                definitionVersion: 3, walkerSpeed: 8);
            Assert.True(materialized.IsSuccess, materialized.Error?.Message);
            familyA = materialized.Value.Families[Id("test.family.a")];
            familyB = materialized.Value.Families[Id("test.family.b")];
            familyC = materialized.Value.Families[Id("test.family.c")];
            Assert.True(Alliances.Form(system.Store, familyA, familyB,
                new SimulationInstant(10)).IsSuccess);
            Assert.True(Conflicts.Declare(system.Store, familyA, familyC,
                new SimulationInstant(20)).IsSuccess);
            Assert.True(Conflicts.Escalate(system.Store, familyA, familyC,
                new SimulationInstant(30)).IsSuccess);

            var save = await session.SaveAsync();
            Assert.True(save.IsSuccess, $"save failed: {save.Error}");
            var saved = await store.LoadLatestAsync(session.Id);
            Assert.True(saved.IsSuccess, $"load failed: {saved.Error}");
            capture = SqliteSessionCaptureWriter.ReadCapture(saved.Value!).Value;
            Assert.True((await session.StopAsync()).IsSuccess);
        }

        await using var reopened = await database.OpenStoreAsync();
        var loaded = await reopened.LoadLatestAsync(capture.SessionId);
        Assert.True(loaded.IsSuccess, $"reload failed: {loaded.Error}");
        var restoredCapture = SqliteSessionCaptureWriter.ReadCapture(loaded.Value!).Value;
        var restoredRandomness = new SimulationRandomness();
        var restoredSystem = new EntityStoreSystem(
            new EntityStore(restoredRandomness.CreateEntityIdFactory()), SessionCodecs.Build());
        var restoredScheduler = new SimulationScheduler();
        Assert.True(restoredScheduler.Register(restoredSystem).IsSuccess);
        var restored = new SessionCoordinator(restoredCapture.SessionId, restoredScheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(
                new SqliteSessionCaptureWriter(reopened), automaticInterval: null),
            randomness: restoredRandomness);
        var restore = await restored.InitializeRestoredAsync(restoredCapture);
        Assert.True(restore.IsSuccess, $"restore failed: {restore.Error}");

        var storeAfter = restoredSystem.Store;
        Assert.Equal(5, storeAfter.Count);
        Assert.Equal(FamilyRole.Member, Families.Membership(storeAfter, playerId).Value.Role);
        Assert.Equal(familyA, Families.Membership(storeAfter, playerId).Value.Family);
        Assert.True(Alliances.AreAllied(storeAfter, familyA, familyB).Value);
        Assert.True(Conflicts.AreInConflict(storeAfter, familyA, familyC).Value);
        var conflict = storeAfter.Get<FamilyConflicts>(familyA).Value.Links
            .Single(link => link.OtherFamily == familyC);
        Assert.Equal(FamilyConflictLevel.Rivalry, conflict.Level);
        Assert.Equal(Id("test.family.a"), storeAfter.GetEntity(familyA).Value.DefinitionId);
        Assert.Equal(3, storeAfter.GetEntity(familyA).Value.DefinitionVersion);

        Assert.Equal("alliance.exists", Alliances.Form(storeAfter, familyB, familyA,
            new SimulationInstant(40)).Error?.Code);
        Assert.Equal("conflict.allied", Conflicts.Declare(storeAfter, familyA, familyB,
            new SimulationInstant(40)).Error?.Code);
        Assert.Equal("conflict.exists", Conflicts.Declare(storeAfter, familyC, familyA,
            new SimulationInstant(40)).Error?.Code);
        Assert.Equal("alliance.conflict", Alliances.Form(storeAfter, familyA, familyC,
            new SimulationInstant(40)).Error?.Code);
        Assert.True((await restored.StopAsync()).IsSuccess);
    }

    private static WorldContentDefinitions World()
        => new(ImmutableArray<WorldScaleDefinition>.Empty,
            ImmutableArray<WorldZoneDefinition>.Empty,
            ImmutableArray<WorldRegionDefinition>.Empty)
        {
            Families = [
                new WorldFamilyDefinition(Id("test.family.a"), "A", []),
                new WorldFamilyDefinition(Id("test.family.b"), "B", []),
                new WorldFamilyDefinition(Id("test.family.c"), "C", [])
            ],
            PlayerFamily = Id("test.family.a"),
            PlayerRole = FamilyRole.Member
        };

    private static ContentId Id(string value) => ContentId.Parse(value);

    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }
}
