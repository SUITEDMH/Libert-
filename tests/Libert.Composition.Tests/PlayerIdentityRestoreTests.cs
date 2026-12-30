using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

/// <summary>
/// The player marker is part of the same entity-state payload as every other
/// component. These tests use the real SQLite writer/loader, not a name lookup
/// or a hand-built restore, so a same-named NPC cannot hide a wrong player.
/// </summary>
public sealed class PlayerIdentityRestoreTests
{
    [Fact]
    public async Task ModernSave_RestoresTheMarkedPlayerWhenTwoNamesMatch()
    {
        await using var database = new TestDatabase();
        var saved = await SaveAsync(database, legacy: false, duplicateName: true);

        await using var reopened = await database.OpenStoreAsync();
        var restored = await RestoreAsync(reopened, saved.Capture);

        var resolved = CharacterLookup.Player(restored.Store);
        Assert.True(resolved.IsSuccess, resolved.Error?.Message);
        Assert.Equal(saved.PlayerId, resolved.Value);
        Assert.Equal("character.name_ambiguous",
            CharacterLookup.Named(restored.Store, "habitant").Error?.Code);
        Assert.Equal(2, restored.Store.With<CharacterIdentity>().Length);

        Assert.True((await restored.Session.StopAsync()).IsSuccess);
    }

    [Fact]
    public async Task LegacySave_UniqueNameCanBeMigratedAndSavedAgain()
    {
        await using var database = new TestDatabase();
        var saved = await SaveAsync(database, legacy: true, duplicateName: false);

        await using var reopened = await database.OpenStoreAsync();
        var restored = await RestoreAsync(reopened, saved.Capture);
        var resolved = CharacterLookup.PlayerOrLegacyName(
            restored.Store, "habitant", out var usedLegacyName);

        Assert.True(resolved.IsSuccess, resolved.Error?.Message);
        Assert.True(usedLegacyName);
        Assert.Equal(saved.PlayerId, resolved.Value);
        Assert.Empty(restored.Store.With<PlayerCharacter>());
        Assert.True(restored.Store.Add(resolved.Value, new PlayerCharacter()).IsSuccess);

        var savedAgain = await restored.Session.SaveAsync();
        Assert.True(savedAgain.IsSuccess, savedAgain.Error?.Message);
        Assert.True((await restored.Session.StopAsync()).IsSuccess);

        var latest = await reopened.LoadLatestAsync(saved.Capture.SessionId);
        Assert.True(latest.IsSuccess, latest.Error?.Message);
        var modernCapture = SqliteSessionCaptureWriter.ReadCapture(latest.Value!).Value;
        var second = await RestoreAsync(reopened, modernCapture);
        var modern = CharacterLookup.Player(second.Store);
        Assert.True(modern.IsSuccess, modern.Error?.Message);
        Assert.Equal(saved.PlayerId, modern.Value);
        Assert.True((await second.Session.StopAsync()).IsSuccess);
    }

    [Fact]
    public async Task LegacySave_AmbiguousNameIsRefusedWithoutChoosing()
    {
        await using var database = new TestDatabase();
        var saved = await SaveAsync(database, legacy: true, duplicateName: true);

        await using var reopened = await database.OpenStoreAsync();
        var restored = await RestoreAsync(reopened, saved.Capture);
        var resolved = CharacterLookup.PlayerOrLegacyName(
            restored.Store, "habitant", out var usedLegacyName);

        Assert.True(resolved.IsFailure);
        Assert.Equal("character.name_ambiguous", resolved.Error?.Code);
        Assert.False(usedLegacyName);
        Assert.Empty(restored.Store.With<PlayerCharacter>());
        Assert.True((await restored.Session.StopAsync()).IsSuccess);
    }

    private static async Task<(SessionCapture Capture, EntityId PlayerId)> SaveAsync(
        TestDatabase database, bool legacy, bool duplicateName)
    {
        await using var store = await database.OpenStoreAsync();
        var randomness = new SimulationRandomness(42);
        var system = new EntityStoreSystem(
            new EntityStore(randomness.CreateEntityIdFactory()), SessionCodecs.Build());
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(system).IsSuccess);
        var session = new SessionCoordinator(SessionId.New(), scheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(
                new SqliteSessionCaptureWriter(store), automaticInterval: null),
            randomness: randomness);
        Assert.True((await session.InitializeAsync()).IsSuccess);

        var player = CharacterFactory.Create(system.Store, "habitant",
            new SimulationInstant(0), isPlayer: !legacy);
        Assert.True(player.IsSuccess, player.Error?.Message);
        _ = CharacterFactory.Create(system.Store,
            duplicateName ? "habitant" : "autre", new SimulationInstant(0));

        var saved = await session.SaveAsync();
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        var snapshot = await store.LoadLatestAsync(session.Id);
        Assert.True(snapshot.IsSuccess, snapshot.Error?.Message);
        var capture = SqliteSessionCaptureWriter.ReadCapture(snapshot.Value!).Value;
        Assert.True((await session.StopAsync()).IsSuccess);
        return (capture, player.Value);
    }

    private static async Task<(EntityStore Store, SessionCoordinator Session)> RestoreAsync(
        SqliteSessionSnapshotStore store, SessionCapture capture)
    {
        var randomness = new SimulationRandomness();
        var system = new EntityStoreSystem(
            new EntityStore(randomness.CreateEntityIdFactory()), SessionCodecs.Build());
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(system).IsSuccess);
        var session = new SessionCoordinator(capture.SessionId, scheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(
                new SqliteSessionCaptureWriter(store), automaticInterval: null),
            randomness: randomness);
        var opened = await session.InitializeRestoredAsync(capture);
        Assert.True(opened.IsSuccess, opened.Error?.Message);
        return (system.Store, session);
    }

    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }
}
