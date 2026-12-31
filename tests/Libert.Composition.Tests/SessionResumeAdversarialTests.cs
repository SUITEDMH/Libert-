using Libert.Composition;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

/// <summary>
/// The resume decision, attacked from its refusals first: what should NOT be
/// resumed, and what the player is told instead. A resume that silently takes the
/// wrong save, or quietly falls back to an older one, is worse than a new game.
/// </summary>
public sealed class SessionResumeAdversarialTests
{
    private sealed class TestDatabase : IAsyncDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "Libert.Resume.Tests",
            Guid.NewGuid().ToString("N"), "session.db");

        public string Folder => System.IO.Path.GetDirectoryName(Path)!;

        public async Task<SqliteSessionSnapshotStore> OpenStoreAsync(
            int automaticSnapshotsToKeep = 5)
        {
            var store = new SqliteSessionSnapshotStore(Path, automaticSnapshotsToKeep);
            var result = await store.InitializeAsync();
            Assert.True(result.IsSuccess, result.Error?.Message);
            return store;
        }

        /// <summary>Writes straight into the file, as a crash or a hand would.</summary>
        public void Query(string sql)
        {
            Directory.CreateDirectory(Folder);
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                {
                    DataSource = Path,
                    Pooling = false
                }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>A capture as a session would write it, without opening a session.</summary>
    private static SessionCapture Capture(
        SessionId? sessionId = null,
        SessionState state = SessionState.Paused,
        long instantTicks = 12_000_000,
        long? lastTick = 3)
        => new(sessionId ?? SessionId.New(), SnapshotKind.Automatic, state,
            new SimulationInstant(instantTicks), lastTick,
            new SimulationDuration(1_000_000), SimulationSpeed.Normal,
            SimulationDuration.Zero, 0m);

    private static SessionSnapshot Snapshot(
        SessionCapture capture, string? payload = null, SaveSlotId? slotId = null)
        => new(SnapshotId.New(), capture.SessionId, SnapshotKind.Automatic,
            SessionSnapshot.CurrentFormatVersion, capture.Instant,
            DateTimeOffset.UtcNow, payload ?? SessionCapturePayload.ToJson(capture),
            "test", null, SessionSnapshot.IntegrityStatusComplete, slotId);

    // ---------------- les refus ----------------

    [Fact]
    public async Task WithoutAnySave_TheDecisionIsAFreshStart()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();

        var decision = await SessionResume.DecideAsync(store);

        Assert.Equal(ResumeOutcome.Fresh, decision.Outcome);
        Assert.Null(decision.Capture);
        Assert.Null(decision.Reason);
    }

    [Fact]
    public async Task Resume_IsIsolatedBySlotAndDoesNotInventAnEmptySlot()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var session = SessionId.New();
        var slot = SaveSlotId.Parse("slot-b");
        var defaultCapture = Capture(session, instantTicks: 100);
        var slotCapture = Capture(session, instantTicks: 200);
        Assert.True((await store.SaveAsync(Snapshot(defaultCapture))).IsSuccess);
        Assert.True((await store.SaveAsync(Snapshot(slotCapture, slotId: slot))).IsSuccess);

        var legacyDecision = await SessionResume.DecideAsync(store);
        var slotDecision = await SessionResume.DecideAsync(store, slot);
        var emptyDecision = await SessionResume.DecideAsync(store, SaveSlotId.Parse("empty"));

        Assert.Equal(ResumeOutcome.Resumable, legacyDecision.Outcome);
        Assert.Equal(defaultCapture.Instant, legacyDecision.Capture?.Instant);
        Assert.Equal(SaveSlotId.Default, legacyDecision.Source?.SlotId);
        Assert.Equal(ResumeOutcome.Resumable, slotDecision.Outcome);
        Assert.Equal(slotCapture.Instant, slotDecision.Capture?.Instant);
        Assert.Equal(slot, slotDecision.Source?.SlotId);
        Assert.Equal(ResumeOutcome.Fresh, emptyDecision.Outcome);
        Assert.Null(emptyDecision.Source);
    }

    [Fact]
    public void ResumeMetadataComparison_RefusesEveryChangedField()
    {
        var snapshot = Snapshot(Capture());
        var info = new SnapshotInfo(
            snapshot.Id, snapshot.SessionId, snapshot.Kind, snapshot.FormatVersion,
            snapshot.SimulationInstant, snapshot.SavedAtUtc, snapshot.SlotId);

        Assert.True(SessionResume.HasSameResumeMetadata(info, snapshot));
        Assert.False(SessionResume.HasSameResumeMetadata(info with { Id = SnapshotId.New() }, snapshot));
        Assert.False(SessionResume.HasSameResumeMetadata(info with { SessionId = SessionId.New() }, snapshot));
        Assert.False(SessionResume.HasSameResumeMetadata(info with { Kind = SnapshotKind.Decisive }, snapshot));
        Assert.False(SessionResume.HasSameResumeMetadata(info with { FormatVersion = 2 }, snapshot));
        Assert.False(SessionResume.HasSameResumeMetadata(info with
        {
            SimulationInstant = new SimulationInstant(snapshot.SimulationInstant.Ticks + 1)
        }, snapshot));
        Assert.False(SessionResume.HasSameResumeMetadata(info with
        {
            SavedAtUtc = snapshot.SavedAtUtc.AddSeconds(1)
        }, snapshot));
        Assert.False(SessionResume.HasSameResumeMetadata(info with
        {
            SlotId = SaveSlotId.Parse("another-slot")
        }, snapshot));
        Assert.False(SessionResume.HasSameResumeMetadata(info with
        {
            Name = SaveName.Parse("renamed")
        }, snapshot));
    }

    /// <summary>
    /// The newest save is broken: the decision refuses instead of quietly taking an
    /// older one, because resuming a save the player does not expect loses progress
    /// without a word.
    /// </summary>
    [Fact]
    public async Task ABrokenNewestSave_IsRefusedRatherThanFallingBack()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();

        var older = Capture();
        Assert.True((await store.SaveAsync(Snapshot(older))).IsSuccess);

        var newest = Capture();
        var newestSnapshot = Snapshot(newest);
        Assert.True((await store.SaveAsync(newestSnapshot)).IsSuccess);

        database.Query(
            $"UPDATE SessionSnapshots SET PayloadJson = '{{ broken' "
            + $"WHERE SnapshotId = '{newestSnapshot.Id.Value:D}';");

        var decision = await SessionResume.DecideAsync(store);

        Assert.Equal(ResumeOutcome.Refused, decision.Outcome);
        Assert.Null(decision.Capture);
        // The store refuses a payload that is not a JSON object when it reads the
        // row, so the refusal comes from there and the capture is never parsed.
        Assert.Equal("persistence.snapshot_load_failed", decision.Reason?.Code);
        Assert.Equal(newestSnapshot.Id, decision.Source?.Id);
    }

    [Fact]
    public async Task ASaveFromAFutureFormat_IsRefused()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = Snapshot(Capture());
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        database.Query(
            $"UPDATE SessionSnapshots SET FormatVersion = 99 "
            + $"WHERE SnapshotId = '{snapshot.Id.Value:D}';");

        var decision = await SessionResume.DecideAsync(store);

        Assert.Equal(ResumeOutcome.Refused, decision.Outcome);
        // The store refuses the version when it reads the row, before the capture
        // is even parsed: the resume decision only carries its refusal.
        Assert.Equal("persistence.unsupported_snapshot_version", decision.Reason?.Code);
    }

    /// <summary>
    /// A capture written by a session that was stopped rather than paused: nothing
    /// left to resume, and the host must not open a session that faults.
    /// </summary>
    [Fact]
    public async Task ACaptureOfAStoppedSession_IsRefused()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var capture = Capture(state: SessionState.Stopped);
        Assert.True((await store.SaveAsync(Snapshot(capture))).IsSuccess);

        var decision = await SessionResume.DecideAsync(store);

        Assert.Equal(ResumeOutcome.Refused, decision.Outcome);
        Assert.Equal("session.invalid_capture", decision.Reason?.Code);
        Assert.Contains("Stopped", decision.Reason?.Message);
    }

    /// <summary>
    /// Numbers a capture cannot carry: the payload parser refuses them first, so
    /// they never reach the session. Pinned here because the decision must carry
    /// that refusal, not crash on it.
    /// </summary>
    [Theory]
    [InlineData("\"simulationInstantTicks\":12000000", "\"simulationInstantTicks\":-1")]
    [InlineData("\"lastCompletedTickIndex\":3", "\"lastCompletedTickIndex\":-7")]
    [InlineData("\"stepTicks\":1000000", "\"stepTicks\":0")]
    public async Task ACaptureWithImpossibleNumbers_IsRefused(
        string original, string replaced)
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var payload = SessionCapturePayload.ToJson(Capture());
        Assert.Contains(original, payload);

        var snapshot = Snapshot(Capture(), payload.Replace(original, replaced));
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        var decision = await SessionResume.DecideAsync(store);

        Assert.Equal(ResumeOutcome.Refused, decision.Outcome);
        Assert.Equal("composition.invalid_capture_payload", decision.Reason?.Code);
    }

    [Fact]
    public async Task ASaveWithoutASessionIdentifier_IsRefused()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = Snapshot(Capture());
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        database.Query(
            "UPDATE SessionSnapshots SET SessionId = "
            + "'00000000-0000-0000-0000-000000000000';");

        var decision = await SessionResume.DecideAsync(store);

        Assert.Equal(ResumeOutcome.Refused, decision.Outcome);
        Assert.NotNull(decision.Reason);
    }

    [Fact]
    public async Task ASaveWithAnUnknownKind_IsRefused()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        Assert.True((await store.SaveAsync(Snapshot(Capture()))).IsSuccess);

        database.Query("UPDATE SessionSnapshots SET Kind = 'Unknown';");

        var decision = await SessionResume.DecideAsync(store);

        Assert.Equal(ResumeOutcome.Refused, decision.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(decision.Reason?.Code));
    }

    [Fact]
    public async Task ASaveWithAnUnknownIntegrityStatus_IsRefused()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        Assert.True((await store.SaveAsync(Snapshot(Capture()))).IsSuccess);

        database.Query("UPDATE SessionSnapshots SET IntegrityStatus = 'half';");

        var decision = await SessionResume.DecideAsync(store);

        Assert.Equal(ResumeOutcome.Refused, decision.Outcome);
        Assert.Equal("persistence.unknown_integrity_status", decision.Reason?.Code);
    }

    /// <summary>
    /// A refused decision carries the save it refused, so the host can name it in
    /// its message instead of saying "something went wrong". When the list itself
    /// cannot be read there is no save to name, and the decision says so instead
    /// of inventing one.
    /// </summary>
    [Fact]
    public async Task ARefusal_NamesTheSaveItRefused()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = Snapshot(Capture());
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);
        database.Query("UPDATE SessionSnapshots SET PayloadJson = '{ broken';");

        var decision = await SessionResume.DecideAsync(store);

        Assert.Equal(ResumeOutcome.Refused, decision.Outcome);
        Assert.Equal(snapshot.Id, decision.Source?.Id);
        Assert.Equal(snapshot.SessionId, decision.Source?.SessionId);
    }

    /// <summary>
    /// The list itself is unreadable: the decision refuses with the reason it was
    /// given, and names no save because it has none to name.
    /// </summary>
    [Fact]
    public async Task ARefusalOnAnUnreadableList_NamesNoSave()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        Assert.True((await store.SaveAsync(Snapshot(Capture()))).IsSuccess);
        database.Query("UPDATE SessionSnapshots SET Kind = 'Unknown';");

        var decision = await SessionResume.DecideAsync(store);

        Assert.Equal(ResumeOutcome.Refused, decision.Outcome);
        Assert.Null(decision.Source);
        Assert.False(string.IsNullOrWhiteSpace(decision.Reason?.Code));
    }

    // ---------------- le chemin qui marche ----------------

    [Fact]
    public async Task AGoodSave_IsResumableAndCarriesItsSession()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var capture = Capture(instantTicks: 42_000_000, lastTick: 400);
        var snapshot = Snapshot(capture);
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        var decision = await SessionResume.DecideAsync(store);

        Assert.Equal(ResumeOutcome.Resumable, decision.Outcome);
        Assert.Null(decision.Reason);
        Assert.Equal(capture.SessionId, decision.Capture!.SessionId);
        Assert.Equal(42_000_000, decision.Capture.Instant.Ticks);
        Assert.Equal(400, decision.Capture.LastCompletedTickIndex);
        Assert.Equal(snapshot.Id, decision.Source?.Id);
    }

    /// <summary>
    /// Two sessions in the same database: the most recently written one wins, and
    /// the other stays untouched.
    /// </summary>
    [Fact]
    public async Task TheMostRecentlyWrittenSession_IsTheOneProposed()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();

        var old = Capture();
        Assert.True((await store.SaveAsync(Snapshot(old))).IsSuccess);

        var recent = Capture(instantTicks: 99_000_000);
        Assert.True((await store.SaveAsync(Snapshot(recent))).IsSuccess);

        var decision = await SessionResume.DecideAsync(store);

        Assert.Equal(ResumeOutcome.Resumable, decision.Outcome);
        Assert.Equal(recent.SessionId, decision.Capture!.SessionId);
        Assert.Equal(99_000_000, decision.Capture.Instant.Ticks);
    }

    [Fact]
    public async Task DecidingTwice_GivesTheSameAnswerAndWritesNothing()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = Snapshot(Capture());
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);
        var before = (await store.ListAsync()).Value.Count;

        var first = await SessionResume.DecideAsync(store);
        var second = await SessionResume.DecideAsync(store);

        Assert.Equal(first.Outcome, second.Outcome);
        Assert.Equal(first.Capture?.SessionId, second.Capture?.SessionId);
        Assert.Equal(before, (await store.ListAsync()).Value.Count);
    }
}
