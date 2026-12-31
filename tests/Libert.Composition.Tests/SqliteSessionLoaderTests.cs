using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

public sealed class SqliteSessionLoaderTests
{
    [Fact]
    public async Task LoadLatest_ReadsBackWhatTheWriterSaved()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();

        var session = NewSession(new CounterSystem(), store);
        Assert.True((await session.InitializeAsync()).IsSuccess);
        Assert.True(session.Update(TimeSpan.FromSeconds(2.5)).IsSuccess);
        Assert.True((await session.SaveAsync()).IsSuccess);
        Assert.True((await session.StopAsync()).IsSuccess);

        var loaded = await new SqliteSessionLoader(store)
            .LoadLatestAsync(session.Id);

        Assert.True(loaded.IsSuccess, $"load failed: {loaded.Error}");
        Assert.Equal(session.Id, loaded.Value.SessionId);
        var state = loaded.Value.Systems.Single(
            system => system.SystemId.Value == "test.counter").State;
        Assert.NotNull(state);
        Assert.Equal(2, System.Text.Json.JsonDocument.Parse(state!)
            .RootElement.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task LoadLatest_WithoutAnySave_FailsWithNoSnapshot()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();

        var loaded = await new SqliteSessionLoader(store)
            .LoadLatestAsync(SessionId.New());

        Assert.True(loaded.IsFailure);
        Assert.Equal("composition.no_snapshot", loaded.Error?.Code);
    }

    [Fact]
    public async Task LoadLatest_WithATamperedPayload_Fails()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var sessionId = SessionId.New();

        var written = await store.SaveAsync(new SessionSnapshot(
            SnapshotId.New(), sessionId, SnapshotKind.Automatic,
            SessionSnapshot.CurrentFormatVersion, new SimulationInstant(10),
            DateTimeOffset.UtcNow, "{}",
            "test", null, SessionSnapshot.IntegrityStatusComplete));
        Assert.True(written.IsSuccess, $"save failed: {written.Error}");

        var loaded = await new SqliteSessionLoader(store)
            .LoadLatestAsync(sessionId);

        Assert.True(loaded.IsFailure);
        Assert.Equal("composition.invalid_capture_payload",
            loaded.Error?.Code);
    }

    [Fact]
    public async Task RestoreLatest_PutsAFreshCoordinatorBackInTheGame()
    {
        await using var database = new TestDatabase();
        SessionId sessionId;
        SimulationInstant savedInstant;

        // Play and save, then close everything.
        await using (var store = await database.OpenStoreAsync())
        {
            var session = NewSession(new CounterSystem(), store);
            Assert.True((await session.InitializeAsync()).IsSuccess);
            Assert.True(session.Update(TimeSpan.FromSeconds(2.5)).IsSuccess);
            sessionId = session.Id;
            savedInstant = session.Clock.CurrentInstant;
            Assert.True((await session.SaveAsync()).IsSuccess);
            Assert.True((await session.StopAsync()).IsSuccess);
        }

        // Reopen the file: a new coordinator is restored in one call.
        await using var reopened = await database.OpenStoreAsync();
        var restoredSystem = new CounterSystem();
        var restored = NewSession(restoredSystem, reopened, sessionId);
        var restore = await new SqliteSessionLoader(reopened)
            .RestoreLatestAsync(restored);

        Assert.True(restore.IsSuccess, $"restore failed: {restore.Error}");
        Assert.Equal(SessionState.Running, restored.State);
        Assert.Equal(2, restoredSystem.Count);
        Assert.Equal(savedInstant, restored.Clock.CurrentInstant);

        // The restored schedule keeps counting from where it stopped.
        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.Equal(3, restoredSystem.Count);
    }

    [Fact]
    public async Task RestoreLatest_OnAnAlreadyStartedSession_Fails()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();

        var session = NewSession(new CounterSystem(), store);
        Assert.True((await session.InitializeAsync()).IsSuccess);
        Assert.True(session.Update(TimeSpan.FromSeconds(1)).IsSuccess);
        Assert.True((await session.SaveAsync()).IsSuccess);

        var restore = await new SqliteSessionLoader(store)
            .RestoreLatestAsync(session);

        Assert.True(restore.IsFailure);
        Assert.Equal("session.invalid_state", restore.Error?.Code);
    }

    [Fact]
    public async Task LoadLatest_AfterTheStoreClosed_PropagatesTheFailure()
    {
        await using var database = new TestDatabase();
        var store = await database.OpenStoreAsync();
        await store.DisposeAsync();

        var loaded = await new SqliteSessionLoader(store)
            .LoadLatestAsync(SessionId.New());

        Assert.True(loaded.IsFailure);
        Assert.NotNull(loaded.Error);
    }

    [Fact]
    public async Task LoadSnapshot_InAnotherSlot_IsRefused()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var slot = SaveSlotId.Parse("slot-b");
        var snapshot = new SessionSnapshot(
            SnapshotId.New(), SessionId.New(), SnapshotKind.Manual,
            SessionSnapshot.CurrentFormatVersion, new SimulationInstant(10),
            DateTimeOffset.UtcNow, "{}", "test", null,
            SessionSnapshot.IntegrityStatusComplete, slot);
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        var wrongSlot = await store.LoadAsync(snapshot.Id, SaveSlotId.Default);
        Assert.True(wrongSlot.IsSuccess, wrongSlot.Error?.Message);
        Assert.Null(wrongSlot.Value);

        var loader = new SqliteSessionLoader(store);
        var refused = await loader.LoadSnapshotAsync(snapshot.Id, SaveSlotId.Default);
        Assert.True(refused.IsFailure);
        Assert.Equal("composition.no_snapshot", refused.Error?.Code);

        var emptySlot = await loader.LoadSnapshotAsync(snapshot.Id, default(SaveSlotId));
        Assert.True(emptySlot.IsFailure);
        Assert.Equal("persistence.invalid_slot_id", emptySlot.Error?.Code);

        var loaded = await loader.LoadSnapshotAsync(snapshot.Id, slot);
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        Assert.Equal(slot, loaded.Value.SlotId);
    }

    private static SessionCoordinator NewSession(
        ISimulationSystem system, SqliteSessionSnapshotStore store,
        SessionId? id = null)
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(system).IsSuccess);
        return new SessionCoordinator(id ?? SessionId.New(), scheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(
                new SqliteSessionCaptureWriter(store), automaticInterval: null));
    }

    /// <summary>Frozen monotonic source: the loop's work budget never defers a tick.</summary>
    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }

    private sealed class CounterSystem : ISimulationSystem, IStatefulSimulationSystem
    {
        public SystemDescriptor Descriptor { get; } = new(
            ContentId.Parse("test.counter"), 1, SimulationPhase.ScheduledSystems,
            SystemPriority.Normal, SimulationDuration.Zero);

        public int Count { get; private set; }

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public SystemExecutionResult Execute(in SimulationStepContext context)
        {
            Count++;
            return SystemExecutionResult.Completed();
        }

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public string? CaptureState() => Count == 0 ? null : $"{{\"count\":{Count}}}";

        public Result RestoreState(string? state)
        {
            if (state is null)
            {
                Count = 0;
                return Result.Success();
            }

            try
            {
                Count = System.Text.Json.JsonDocument.Parse(state)
                    .RootElement.GetProperty("count").GetInt32();
                return Result.Success();
            }
            catch (Exception exception) when (exception is System.Text.Json.JsonException
                or InvalidOperationException or FormatException)
            {
                return Result.Failure(new Error("test.invalid_state",
                    "The state is not a valid count.", ErrorSeverity.Error));
            }
        }
    }
}
