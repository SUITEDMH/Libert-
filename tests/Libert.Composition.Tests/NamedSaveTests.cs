using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

public sealed class NamedSaveTests
{
    [Fact]
    public async Task NamedWrite_PersistsTheNameButNotTheCapturePayload()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        var capture = Capture();

        Assert.True((await writer.WriteAsync(capture, "Avant la chasse")).IsSuccess);

        var loaded = (await store.LoadLatestAsync(capture.SessionId)).Value!;
        Assert.Equal("Avant la chasse", loaded.Name?.Value);
        Assert.Equal(SessionCapturePayload.ToJson(capture), loaded.PayloadJson);
        Assert.Equal(capture, SqliteSessionCaptureWriter.ReadCapture(loaded).Value);
    }

    [Fact]
    public async Task NamedWrite_RejectsEveryInvalidNameWithoutWriting()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        var capture = Capture();

        foreach (var invalid in new[]
                 {
                     "", "   ", "ligne\nbreak", new string('x', SaveName.MaxLength + 1)
                 })
        {
            var result = await writer.WriteAsync(capture, invalid);
            Assert.Equal("persistence.invalid_save_name", result.Error?.Code);
        }

        Assert.Empty((await store.ListAsync()).Value);
    }

    [Fact]
    public async Task Coordinator_SaveNamedAsync_TransportsTheNameThroughTheSaveQueue()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var coordinator = NewCoordinator(store);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        Assert.True((await coordinator.SaveNamedAsync(SnapshotKind.Manual, "Ma partie")).IsSuccess);

        var loaded = (await store.LoadLatestAsync(coordinator.Id)).Value!;
        Assert.Equal("Ma partie", loaded.Name?.Value);
        Assert.Equal(SnapshotKind.Manual, loaded.Kind);
    }

    [Fact]
    public async Task Coordinator_UnnamedSaveAfterANamedOneDoesNotInheritTheName()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var coordinator = NewCoordinator(store);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        Assert.True((await coordinator.SaveNamedAsync(SnapshotKind.Manual, "Nommée")).IsSuccess);
        Assert.True((await coordinator.SaveAsync(SnapshotKind.Automatic)).IsSuccess);

        var saves = (await store.ListAsync(coordinator.Id)).Value;
        Assert.Equal("Nommée", saves.Single(save => save.Kind == SnapshotKind.Manual).Name?.Value);
        Assert.Null(saves.Single(save => save.Kind == SnapshotKind.Automatic).Name);
    }

    [Fact]
    public async Task Rename_DoesNotChangeTheExactResumeDecision()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var coordinator = NewCoordinator(store);
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);
        Assert.True((await coordinator.SaveNamedAsync(SnapshotKind.Manual, "initiale")).IsSuccess);
        var before = Assert.Single((await store.ListAsync(coordinator.Id)).Value);
        var payload = (await store.LoadAsync(before.Id, before.SlotId)).Value!.PayloadJson;

        Assert.True((await store.RenameAsync(before.Id, before.SlotId, "renommée")).IsSuccess);

        var decision = await SessionResume.DecideAsync(store, before.SlotId);
        Assert.Equal(ResumeOutcome.Resumable, decision.Outcome);
        Assert.Equal(before.Id, decision.Source?.Id);
        Assert.Equal(before.SlotId, decision.Source?.SlotId);
        Assert.Equal("renommée", decision.Source?.Name?.Value);
        Assert.Equal(payload, (await store.LoadAsync(before.Id, before.SlotId)).Value?.PayloadJson);
    }

    private static SessionCoordinator NewCoordinator(SqliteSessionSnapshotStore store)
        => new(
            SessionId.New(),
            new SimulationScheduler(),
            saveOptions: new SessionSaveOptions(new SqliteSessionCaptureWriter(store), null));

    private static SessionCapture Capture()
        => new(
            SessionId.New(),
            SnapshotKind.Manual,
            SessionState.Running,
            new SimulationInstant(1),
            LastCompletedTickIndex: null,
            new SimulationDuration(TimeSpan.TicksPerSecond),
            new SimulationSpeed(1m),
            SimulationDuration.Zero,
            PendingFractionalTicks: 0m)
        {
            Systems = ImmutableArray<SystemStateCapture>.Empty
        };
}
