using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

public sealed class SqliteSessionCaptureWriterTests
{
    private static readonly DateTimeOffset SavedAt =
        new(2026, 12, 22, 20, 0, 0, TimeSpan.Zero);

    private static SessionCapture Capture(
        SessionId? sessionId = null,
        SnapshotKind kind = SnapshotKind.Manual,
        SessionState state = SessionState.Running,
        long instantTicks = 2 * TimeSpan.TicksPerSecond,
        long? lastCompletedTickIndex = 1,
        long stepTicks = TimeSpan.TicksPerSecond,
        decimal speedFactor = 1m,
        long pendingDurationTicks = TimeSpan.TicksPerSecond / 2,
        decimal pendingFractionalTicks = 0.25m)
        => new(
            sessionId ?? SessionId.New(),
            kind,
            state,
            new SimulationInstant(instantTicks),
            lastCompletedTickIndex,
            new SimulationDuration(stepTicks),
            new SimulationSpeed(speedFactor),
            new SimulationDuration(pendingDurationTicks),
            pendingFractionalTicks);

    [Fact]
    public async Task WriteAsync_RoundTripsCaptureThroughSqlite()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store, () => SavedAt);
        var capture = Capture();

        Assert.True((await writer.WriteAsync(capture)).IsSuccess);

        var loaded = await store.LoadLatestAsync(capture.SessionId);
        Assert.True(loaded.IsSuccess);
        Assert.NotNull(loaded.Value);
        Assert.Equal(capture.SessionId, loaded.Value!.SessionId);
        Assert.Equal(capture.Kind, loaded.Value.Kind);
        Assert.Equal(SessionSnapshot.CurrentFormatVersion, loaded.Value.FormatVersion);
        Assert.Equal(capture.Instant, loaded.Value.SimulationInstant);
        Assert.Equal(SavedAt, loaded.Value.SavedAtUtc);
        Assert.Equal(capture, SqliteSessionCaptureWriter.ReadCapture(loaded.Value).Value);
        Assert.Equal("unknown", loaded.Value.GameVersion);
        Assert.Null(loaded.Value.UniverseContext);
        Assert.Equal(SessionSnapshot.IntegrityStatusComplete, loaded.Value.IntegrityStatus);
    }

    [Fact]
    public async Task WriteAsync_StampsTheConfiguredGameVersionAndUniverse()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(
            store, () => SavedAt, gameVersion: "0.4.2", universeContext: "test.world");
        var capture = Capture();

        Assert.True((await writer.WriteAsync(capture)).IsSuccess);

        var loaded = (await store.LoadLatestAsync(capture.SessionId)).Value;
        Assert.Equal("0.4.2", loaded?.GameVersion);
        Assert.Equal("test.world", loaded?.UniverseContext);
        Assert.Equal(SessionSnapshot.IntegrityStatusComplete, loaded?.IntegrityStatus);
    }

    [Fact]
    public async Task WriteAsync_ProductionConfigurationStamps0_1_0()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(
            store, gameVersion: SqliteSessionCaptureWriter.ProductionGameVersion);
        var capture = Capture();

        Assert.Equal("0.1.0", SqliteSessionCaptureWriter.ProductionGameVersion);
        Assert.True((await writer.WriteAsync(capture)).IsSuccess);

        var loaded = (await store.LoadLatestAsync(capture.SessionId)).Value;
        Assert.Equal("0.1.0", loaded?.GameVersion);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Constructor_RejectsBlankGameVersion(string? gameVersion)
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();

        Assert.ThrowsAny<ArgumentException>(() =>
            new SqliteSessionCaptureWriter(store, gameVersion: gameVersion!));
    }

    [Fact]
    public async Task WriteAsync_StampsTheConfiguredSaveSlot()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var slot = SaveSlotId.Parse("slot-b");
        var writer = new SqliteSessionCaptureWriter(store, saveSlotId: slot);
        var capture = Capture();

        Assert.True((await writer.WriteAsync(capture)).IsSuccess);

        var loaded = (await store.LoadLatestAsync(capture.SessionId, slot)).Value;
        Assert.Equal(slot, loaded?.SlotId);
        Assert.Null((await store.LoadLatestAsync(capture.SessionId)).Value);
    }

    [Fact]
    public async Task WriteAsync_PreservesNullLastCompletedTickIndex()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        var capture = Capture(instantTicks: 0, lastCompletedTickIndex: null);

        Assert.True((await writer.WriteAsync(capture)).IsSuccess);

        var loaded = (await store.LoadLatestAsync(capture.SessionId)).Value!;
        Assert.Equal(capture, SqliteSessionCaptureWriter.ReadCapture(loaded).Value);
    }

    [Fact]
    public async Task WriteAsync_RejectsInvalidCaptureWithoutWriting()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);

        var result = await writer.WriteAsync(Capture(kind: (SnapshotKind)99));

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture", result.Error?.Code);
        Assert.Empty((await store.ListAsync()).Value);
    }

    [Fact]
    public async Task WriteAsync_RejectsMaximumTickIndexWithoutWriting()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);

        var result = await writer.WriteAsync(
            Capture(lastCompletedTickIndex: long.MaxValue));

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture", result.Error?.Code);
        Assert.Empty((await store.ListAsync()).Value);
    }

    [Fact]
    public async Task WriteAsync_RejectsTimeBeyondRemainingTimelineWithoutWriting()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        var capture = Capture(
            instantTicks: long.MaxValue - 5,
            pendingDurationTicks: 6,
            pendingFractionalTicks: 0m);

        var result = await writer.WriteAsync(capture);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture", result.Error?.Code);
        Assert.Empty((await store.ListAsync()).Value);
    }

    [Fact]
    public async Task WriteAsync_BeforeInitialize_PropagatesTheStoreFailure()
    {
        await using var database = new TestDatabase();
        await using var store = new SqliteSessionSnapshotStore(database.Path);
        var writer = new SqliteSessionCaptureWriter(store);

        var result = await writer.WriteAsync(Capture());

        Assert.True(result.IsFailure);
        Assert.Equal("persistence.not_initialized", result.Error?.Code);
    }

    [Fact]
    public async Task WriteAsync_RespectsTheAutomaticRetentionOfTheStore()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync(automaticSnapshotsToKeep: 2);
        var writer = new SqliteSessionCaptureWriter(store);
        var session = SessionId.New();

        for (var index = 0; index < 3; index++)
        {
            Assert.True((await writer.WriteAsync(Capture(
                session, SnapshotKind.Automatic,
                instantTicks: index * TimeSpan.TicksPerSecond,
                lastCompletedTickIndex: index == 0 ? null : index - 1))).IsSuccess);
        }

        var listed = (await store.ListAsync(session)).Value;
        Assert.Equal(2, listed.Count);
        Assert.Equal(2 * TimeSpan.TicksPerSecond,
            SqliteSessionCaptureWriter.ReadCapture(
                (await store.LoadLatestAsync(session)).Value!).Value.Instant.Ticks);
    }

    [Fact]
    public async Task ReadCapture_RejectsAPayloadThatDisagreesWithTheMetadata()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var payload = SessionCapturePayload.ToJson(Capture());
        var snapshot = new SessionSnapshot(
            SnapshotId.New(), SessionId.New(), SnapshotKind.Manual,
            SessionSnapshot.CurrentFormatVersion, new SimulationInstant(999), SavedAt, payload,
            "test", null, SessionSnapshot.IntegrityStatusComplete);

        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        var result = SqliteSessionCaptureWriter.ReadCapture(
            (await store.LoadAsync(snapshot.Id)).Value!);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.capture_mismatch", result.Error?.Code);
    }

    [Theory]
    [InlineData("{\"sessionId\":\"not-a-guid\",\"kind\":\"Manual\"}")]
    [InlineData("{\"sessionId\":\"00000000-0000-0000-0000-000000000001\",\"kind\":\"Manual\",\"state\":\"Running\",\"simulationInstantTicks\":0,\"lastCompletedTickIndex\":null,\"stepTicks\":10000000,\"speedFactor\":1,\"pendingDurationTicks\":0,\"pendingFractionalTicks\":0,\"extra\":1}")]
    [InlineData("{\"sessionId\":\"00000000-0000-0000-0000-000000000001\",\"kind\":\"Manual\",\"state\":\"Running\",\"simulationInstantTicks\":0,\"lastCompletedTickIndex\":null,\"stepTicks\":10000000,\"speedFactor\":1,\"pendingDurationTicks\":0}")]
    [InlineData("{\"sessionId\":\"00000000-0000-0000-0000-000000000001\",\"kind\":\"Nope\",\"state\":\"Running\",\"simulationInstantTicks\":0,\"lastCompletedTickIndex\":null,\"stepTicks\":10000000,\"speedFactor\":1,\"pendingDurationTicks\":0,\"pendingFractionalTicks\":0}")]
    public void FromJson_RejectsPayloadsThatAreNotCapturePayloads(string payloadJson)
    {
        var result = SessionCapturePayload.FromJson(payloadJson);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture_payload", result.Error?.Code);
    }

    [Fact]
    public void FromJson_RejectsFractionalTicksOutsideTheUnitInterval()
    {
        var payload = SessionCapturePayload.ToJson(Capture(pendingFractionalTicks: 0.25m))
            .Replace("\"pendingFractionalTicks\":0.25", "\"pendingFractionalTicks\":1");

        Assert.True(SessionCapturePayload.FromJson(payload).IsFailure);
    }

    [Fact]
    public void FromJson_RejectsMaximumTickIndex()
    {
        var payload = SessionCapturePayload.ToJson(Capture())
            .Replace("\"lastCompletedTickIndex\":1",
                "\"lastCompletedTickIndex\":9223372036854775807");

        var result = SessionCapturePayload.FromJson(payload);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture_payload", result.Error?.Code);
    }

    [Fact]
    public void FromJson_RejectsTimeBeyondRemainingTimeline()
    {
        var payload = SessionCapturePayload.ToJson(Capture(
            instantTicks: long.MaxValue - 5,
            pendingDurationTicks: 6,
            pendingFractionalTicks: 0m));

        var result = SessionCapturePayload.FromJson(payload);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture_payload", result.Error?.Code);
    }

    [Fact]
    public async Task Coordinator_SaveAsync_WritesTheCaptureToSqlite()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(new RecordingSystem("test.first")).IsSuccess);
        var coordinator = new SessionCoordinator(
            SessionId.New(),
            scheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(writer, automaticInterval: null));
        Assert.True((await coordinator.InitializeAsync()).IsSuccess);

        Assert.True(coordinator.Update(TimeSpan.FromSeconds(2.5)).IsSuccess);
        Assert.True((await coordinator.SaveAsync(SnapshotKind.Decisive)).IsSuccess);

        var loaded = (await store.LoadLatestAsync(coordinator.Id)).Value!;
        var capture = SqliteSessionCaptureWriter.ReadCapture(loaded).Value;
        Assert.Equal(SnapshotKind.Decisive, capture.Kind);
        Assert.Equal(2 * TimeSpan.TicksPerSecond, capture.Instant.Ticks);
        Assert.Equal(1, capture.LastCompletedTickIndex);
        Assert.Equal(TimeSpan.TicksPerSecond / 2, capture.PendingDuration.Ticks);
        // The remaining half second is made of whole 100 ns ticks: nothing is
        // smaller than a tick, so the retained fraction is zero.
        Assert.Equal(0m, capture.PendingFractionalTicks);
    }

    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }

    private sealed class RecordingSystem(string id) : ISimulationSystem
    {
        public SystemDescriptor Descriptor { get; } = new(
            ContentId.Parse(id), 1, SimulationPhase.ScheduledSystems,
            SystemPriority.Normal, SimulationDuration.Zero);

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public SystemExecutionResult Execute(in SimulationStepContext context)
            => SystemExecutionResult.Completed();

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());
    }
}
