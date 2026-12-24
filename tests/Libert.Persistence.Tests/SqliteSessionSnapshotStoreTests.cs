using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using static Libert.Persistence.Tests.TestDatabase;

namespace Libert.Persistence.Tests;

public sealed class SqliteSessionSnapshotStoreTests
{
    [Fact]
    public async Task SaveAndLoad_CarryTheArch001Metadata()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = CreateSnapshot(gameVersion: "0.4.2", universeContext: "paleolithic.europe");

        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);
        var loaded = (await store.LoadAsync(snapshot.Id)).Value;

        Assert.Equal(snapshot, loaded);
        Assert.Equal("0.4.2", loaded?.GameVersion);
        Assert.Equal("paleolithic.europe", loaded?.UniverseContext);
        Assert.Equal(SessionSnapshot.IntegrityStatusComplete, loaded?.IntegrityStatus);
    }

    [Fact]
    public void Snapshot_WithAnEmptyGameVersion_IsRefused()
        => Assert.Throws<ArgumentException>(() => CreateSnapshot(gameVersion: "  "));

    [Fact]
    public async Task Load_WithAnUnknownIntegrityStatus_IsRefused()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = CreateSnapshot();
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);
        database.Query("UPDATE SessionSnapshots SET IntegrityStatus = 'weird';");

        var loaded = await store.LoadAsync(snapshot.Id);

        Assert.Equal("persistence.unknown_integrity_status", loaded.Error?.Code);
    }

    [Fact]
    public async Task SaveAndLoad_RoundTripsSnapshot()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = CreateSnapshot(kind: SnapshotKind.Decisive);

        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        Assert.Equal(snapshot, (await store.LoadAsync(snapshot.Id)).Value);
        Assert.Equal(snapshot, (await store.LoadLatestAsync(snapshot.SessionId)).Value);
    }

    [Fact]
    public async Task Save_KeepsThePreviousSavesOfTheSession()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var session = SessionId.New();
        var decisive = CreateSnapshot(session, SnapshotKind.Decisive, 10, """{"before":"the hunt"}""");
        var automatic = CreateSnapshot(session, SnapshotKind.Automatic, 20);
        var manual = CreateSnapshot(session, SnapshotKind.Manual, 30);

        // The last one is older in game time, as after loading an earlier save.
        var fromThePast = CreateSnapshot(session, SnapshotKind.Automatic, 5);
        SessionSnapshot[] snapshots = [decisive, automatic, manual, fromThePast];
        foreach (var snapshot in snapshots.Append(CreateSnapshot()))
            Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        foreach (var snapshot in snapshots)
            Assert.Equal(snapshot, (await store.LoadAsync(snapshot.Id)).Value);
        Assert.Equal(fromThePast, (await store.LoadLatestAsync(session)).Value);
        Assert.Equal(
            snapshots.Reverse().Select(snapshot => snapshot.Id),
            (await store.ListAsync(session)).Value.Select(info => info.Id));
        Assert.Equal(5, (await store.ListAsync()).Value.Count);
    }

    [Fact]
    public async Task List_DescribesSavesWithoutReadingTheirContent()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = CreateSnapshot(kind: SnapshotKind.Decisive, instant: 42);
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);
        database.Query("UPDATE SessionSnapshots SET PayloadJson = '{broken';");

        var list = await store.ListAsync(snapshot.SessionId);

        Assert.Equal(
            new SnapshotInfo(snapshot.Id, snapshot.SessionId, SnapshotKind.Decisive,
                SessionSnapshot.CurrentFormatVersion, new SimulationInstant(42), snapshot.SavedAtUtc),
            Assert.Single(list.Value));
        Assert.Empty((await store.ListAsync(SessionId.New())).Value);
    }

    [Fact]
    public async Task AutomaticSaves_KeepOnlyTheLatestOnesOfTheirSession()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync(automaticSnapshotsToKeep: 2);
        var session = SessionId.New();
        var other = CreateSnapshot(kind: SnapshotKind.Automatic, instant: 1);
        Assert.True((await store.SaveAsync(other)).IsSuccess);

        SnapshotKind[] kinds =
        [
            SnapshotKind.Automatic, SnapshotKind.Decisive, SnapshotKind.Automatic, SnapshotKind.Manual,
            SnapshotKind.Automatic, SnapshotKind.Decisive, SnapshotKind.Manual, SnapshotKind.Automatic
        ];
        for (var index = 0; index < kinds.Length; index++)
            Assert.True((await store.SaveAsync(CreateSnapshot(session, kinds[index], index))).IsSuccess);

        Assert.Equal(
            [7, 6, 5, 4, 3, 1],
            (await store.ListAsync(session)).Value.Select(info => info.SimulationInstant.Ticks));
        Assert.Equal(other, (await store.LoadAsync(other.Id)).Value);
    }

    [Fact]
    public async Task Save_NeverReplacesASaveOfTheSameId()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var original = CreateSnapshot(kind: SnapshotKind.Decisive);
        Assert.True((await store.SaveAsync(original)).IsSuccess);

        var result = await store.SaveAsync(
            CreateSnapshot(original.SessionId, instant: 999, id: original.Id));

        Assert.Equal("persistence.snapshot_save_failed", result.Error?.Code);
        Assert.Equal(original, (await store.LoadAsync(original.Id)).Value);
    }

    [Fact]
    public async Task FailedSave_WritesAndDeletesNothing()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync(automaticSnapshotsToKeep: 1);
        var original = CreateSnapshot(kind: SnapshotKind.Automatic);
        Assert.True((await store.SaveAsync(original)).IsSuccess);
        database.Query(
            """
            CREATE TRIGGER RejectCleanup BEFORE DELETE ON SessionSnapshots
            BEGIN SELECT RAISE(ABORT, 'forced failure'); END;
            """);

        var result = await store.SaveAsync(
            CreateSnapshot(original.SessionId, SnapshotKind.Automatic));

        Assert.Equal("persistence.snapshot_save_failed", result.Error?.Code);
        Assert.Contains("forced failure", result.Error?.Message);
        Assert.Contains("SqliteException", result.Error?.Details);
        Assert.Equal(original.Id, Assert.Single((await store.ListAsync()).Value).Id);
    }

    [Fact]
    public async Task Load_ReturnsSuccessWithNullWhenTheSaveDoesNotExist()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();

        var byId = await store.LoadAsync(SnapshotId.New());
        var latest = await store.LoadLatestAsync(SessionId.New());

        Assert.True(byId.IsSuccess);
        Assert.Null(byId.Value);
        Assert.True(latest.IsSuccess);
        Assert.Null(latest.Value);
    }

    [Fact]
    public async Task Load_RejectsEmptyIds()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();

        Assert.Equal("persistence.invalid_snapshot_id", (await store.LoadAsync(default)).Error?.Code);
        Assert.Equal("persistence.invalid_session_id", (await store.LoadLatestAsync(default)).Error?.Code);
    }

    [Theory]
    [InlineData("FormatVersion = 999", "persistence.unsupported_snapshot_version")]
    [InlineData("PayloadJson = '{broken'", "persistence.snapshot_load_failed")]
    [InlineData("PayloadJson = '[]'", "persistence.snapshot_load_failed")]
    [InlineData("SavedAtUtc = 'yesterday'", "persistence.snapshot_load_failed")]
    [InlineData("Kind = 'Unknown'", "persistence.snapshot_load_failed")]
    [InlineData("Kind = '7'", "persistence.snapshot_load_failed")]
    public async Task Load_ReportsAnUnreadableSave(string change, string expectedCode)
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = CreateSnapshot();
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);
        database.Query($"UPDATE SessionSnapshots SET {change};");

        Assert.Equal(expectedCode, (await store.LoadAsync(snapshot.Id)).Error?.Code);
        Assert.Equal(expectedCode, (await store.LoadLatestAsync(snapshot.SessionId)).Error?.Code);
    }

    [Theory]
    [InlineData("SavedAtUtc = 'yesterday'")]
    [InlineData("Kind = 'Unknown'")]
    [InlineData("Kind = '7'")]
    [InlineData("SnapshotId = 'none'")]
    public async Task List_ReportsAnUnreadableSave(string change)
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        Assert.True((await store.SaveAsync(CreateSnapshot())).IsSuccess);
        database.Query($"UPDATE SessionSnapshots SET {change};");

        Assert.Equal("persistence.snapshot_list_failed", (await store.ListAsync()).Error?.Code);
    }

    [Theory]
    [InlineData("{malformed")]
    [InlineData("""{"a":1""")]
    [InlineData("""{"a":1} {"b":2}""")]
    [InlineData("null")]
    [InlineData("123")]
    [InlineData("[]")]
    [InlineData("\"x\"")]
    public async Task Save_RejectsAPayloadThatIsNotAJsonObject(string payloadJson)
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();

        var result = await store.SaveAsync(CreateSnapshot(payloadJson: payloadJson));

        Assert.Equal("persistence.invalid_payload", result.Error?.Code);
        Assert.Empty((await store.ListAsync()).Value);
    }

    [Fact]
    public async Task Save_RejectsTextThatWouldBeAltered()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();

        // Half of a character pair cannot be stored: it would come back as another character.
        var result = await store.SaveAsync(CreateSnapshot(payloadJson: "{\"a\":\"" + '\uD800' + "\"}"));

        Assert.Equal("persistence.invalid_payload", result.Error?.Code);
    }

    [Fact]
    public async Task Save_RejectsUnsupportedSnapshotVersion()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();

        var result = await store.SaveAsync(CreateSnapshot(formatVersion: 999));

        Assert.Equal("persistence.unsupported_snapshot_version", result.Error?.Code);
    }

    /// <summary>
    /// Simulates a brutal stop: the first store is never disposed, and a fresh
    /// open must still load what was saved — every operation closes its own
    /// connection, so nothing may depend on a graceful shutdown.
    /// </summary>
    [Fact]
    public async Task ReopenWithoutDisposing_StillLoadsTheSavedSnapshot()
    {
        await using var database = new TestDatabase();
        var crashed = await database.OpenStoreAsync(); // never disposed: the process "dies"
        var snapshot = CreateSnapshot(kind: SnapshotKind.Automatic);
        Assert.True((await crashed.SaveAsync(snapshot)).IsSuccess);

        await using var reopened = await database.OpenStoreAsync();

        Assert.Equal(snapshot, (await reopened.LoadAsync(snapshot.Id)).Value);
        Assert.Equal(snapshot, (await reopened.LoadLatestAsync(snapshot.SessionId)).Value);
        Assert.Single((await reopened.ListAsync()).Value);
    }

    [Fact]
    public async Task Operations_FailClearlyBeforeInitialization()
    {
        await using var database = new TestDatabase();
        await using var store = new SqliteSessionSnapshotStore(database.Path);

        Assert.Equal("persistence.not_initialized", (await store.SaveAsync(CreateSnapshot())).Error?.Code);
        Assert.Equal("persistence.not_initialized", (await store.LoadAsync(SnapshotId.New())).Error?.Code);
        Assert.Equal("persistence.not_initialized", (await store.LoadLatestAsync(SessionId.New())).Error?.Code);
        Assert.Equal("persistence.not_initialized", (await store.ListAsync()).Error?.Code);
    }

    [Fact]
    public void Snapshot_RejectsInvalidMetadata()
    {
        Assert.Throws<ArgumentException>(() => CreateSnapshot(id: default(SnapshotId)));
        Assert.Throws<ArgumentException>(() => CreateSnapshot(default(SessionId)));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateSnapshot(kind: (SnapshotKind)3));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateSnapshot(formatVersion: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateSnapshot(instant: -1));
        Assert.Throws<ArgumentException>(() => CreateSnapshot(payloadJson: " "));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SqliteSessionSnapshotStore("unused.db", 0));
    }
}
