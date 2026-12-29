using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

public sealed class FamilyRestoreTests
{
    [Fact]
    public async Task Restore_KeepsTheFamilyAndTheLineage()
    {
        await using var database = new TestDatabase();
        SessionCapture capture;
        EntityId motherId;
        EntityId childId;
        EntityId familyId;
        EntityId otherFamilyId;
        EntityId thirdFamilyId;

        // A mother, her child, a family they both belong to: save and stop.
        await using (var store = await database.OpenStoreAsync())
        {
            var writer = new SqliteSessionCaptureWriter(store);
            var randomness = new SimulationRandomness(42);
            var entitySystem = NewEntitySystem(randomness);
            var scheduler = new SimulationScheduler();
            Assert.True(scheduler.Register(entitySystem).IsSuccess);
            var session = new SessionCoordinator(SessionId.New(), scheduler,
                timeSource: new FrozenTimeSource(),
                loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
                saveOptions: new SessionSaveOptions(writer, automaticInterval: null),
                randomness: randomness);
            Assert.True((await session.InitializeAsync()).IsSuccess);

            motherId = CharacterFactory.Create(entitySystem.Store, "Nara",
                new SimulationInstant(1 * TimeSpan.TicksPerSecond)).Value;
            childId = CharacterFactory.Create(entitySystem.Store, "Ayla",
                new SimulationInstant(2 * TimeSpan.TicksPerSecond)).Value;
            familyId = Families.Create(entitySystem.Store, "Dawn").Value;
            otherFamilyId = Families.Create(entitySystem.Store, "Dusk").Value;
            thirdFamilyId = Families.Create(entitySystem.Store, "Ember").Value;
            Assert.True(Lineage.AddParent(
                entitySystem.Store, childId, motherId).IsSuccess);
            Assert.True(Families.Join(
                entitySystem.Store, childId, familyId, FamilyRole.Head).IsSuccess);
            Assert.True(Families.Join(
                entitySystem.Store, motherId, familyId).IsSuccess);
            var designation = Succession.Designate(
                entitySystem.Store, familyId, motherId,
                new SimulationInstant(3 * TimeSpan.TicksPerSecond));
            Assert.True(designation.IsSuccess, designation.Error?.Message);
            var alliance = Alliances.Form(
                entitySystem.Store, familyId, otherFamilyId,
                new SimulationInstant(4 * TimeSpan.TicksPerSecond));
            Assert.True(alliance.IsSuccess, alliance.Error?.Message);
            var conflict = Conflicts.Declare(
                entitySystem.Store, otherFamilyId, thirdFamilyId,
                new SimulationInstant(5 * TimeSpan.TicksPerSecond));
            Assert.True(conflict.IsSuccess, conflict.Error?.Message);
            var save = await session.SaveAsync();
            Assert.True(save.IsSuccess, $"save failed: {save.Error}");

            var saved = await store.LoadLatestAsync(session.Id);
            Assert.True(saved.IsSuccess, $"load failed: {saved.Error}");
            capture = SqliteSessionCaptureWriter.ReadCapture(saved.Value!).Value;
            Assert.True((await session.StopAsync()).IsSuccess);
        }

        // Restore in a brand-new session: the family and the parentage are there.
        await using var reopened = await database.OpenStoreAsync();
        var loaded = await reopened.LoadLatestAsync(capture.SessionId);
        Assert.True(loaded.IsSuccess, $"reload failed: {loaded.Error}");
        var restoredCapture = SqliteSessionCaptureWriter.ReadCapture(loaded.Value!).Value;

        var restoredRandomness = new SimulationRandomness();
        var restoredSystem = NewEntitySystem(restoredRandomness);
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

        Assert.Equal(5, restoredSystem.Store.Count);
        Assert.True(Conflicts.AreInConflict(
            restoredSystem.Store, otherFamilyId, thirdFamilyId).Value);
        Assert.Equal([thirdFamilyId], Conflicts.ConflictPartners(
            restoredSystem.Store, otherFamilyId).Value.ToArray());
        Assert.True(Alliances.AreAllied(
            restoredSystem.Store, familyId, otherFamilyId).Value);
        Assert.Equal([otherFamilyId], Alliances.Allies(
            restoredSystem.Store, familyId).Value.ToArray());
        Assert.Equal("Dawn",
            restoredSystem.Store.Get<Family>(familyId).Value.Name);
        Assert.Equal(new[] { motherId, childId },
            Families.Members(restoredSystem.Store, familyId).Value.ToArray());
        Assert.Equal(FamilyRole.Head,
            Families.Membership(restoredSystem.Store, childId).Value.Role);
        var restoredDesignation = Succession.Designation(
            restoredSystem.Store, familyId);
        Assert.True(restoredDesignation.IsSuccess, restoredDesignation.Error?.Message);
        Assert.Equal(motherId, restoredDesignation.Value!.Heir);
        Assert.Equal(new SimulationInstant(3 * TimeSpan.TicksPerSecond),
            restoredDesignation.Value.DesignatedAt);
        var parent = Assert.Single(
            Lineage.Parents(restoredSystem.Store, childId).Value);
        Assert.Equal(motherId, parent.Parent);
        Assert.Equal(ParentKind.Biological, parent.Kind);
        Assert.Equal(new[] { childId },
            Lineage.Children(restoredSystem.Store, motherId).Value.ToArray());
    }

    /// <summary>Frozen monotonic source: the loop's work budget never defers a tick.</summary>
    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }

    private static EntityStoreSystem NewEntitySystem(
        SimulationRandomness randomness)
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new CharacterIdentityCodec()).IsSuccess);
        Assert.True(codecs.Register(new VitalAttributesCodec()).IsSuccess);
        Assert.True(codecs.Register(new ParentageCodec()).IsSuccess);
        Assert.True(codecs.Register(new HistoryCodec()).IsSuccess);
        Assert.True(codecs.Register(new FamilyCodec()).IsSuccess);
        Assert.True(codecs.Register(new FamilyMembershipCodec()).IsSuccess);
        Assert.True(codecs.Register(new FamilySuccessionCodec()).IsSuccess);
        Assert.True(codecs.Register(new FamilyAlliancesCodec()).IsSuccess);
        Assert.True(codecs.Register(new FamilyConflictsCodec()).IsSuccess);
        return new EntityStoreSystem(
            new EntityStore(randomness.CreateEntityIdFactory()), codecs);
    }
}
