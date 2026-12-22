using System.Text.Json;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Libert.Persistence.Tests;

public sealed class SqliteSessionSnapshotStoreTests
{
    [Fact]
    public async Task Initialize_CreatesSchemaAndIsIdempotent()
    {
        await using var database = new TemporaryDatabase();
        await using var store = new SqliteSessionSnapshotStore(database.Path);

        Assert.True((await store.InitializeAsync()).IsSuccess);
        Assert.True((await store.InitializeAsync()).IsSuccess);

        await using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = database.Path }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        Assert.Equal(1L, (long)(await command.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task SaveAndLoad_RoundTripsSnapshot()
    {
        await using var database = new TemporaryDatabase();
        await using var store = new SqliteSessionSnapshotStore(database.Path);
        Assert.True((await store.InitializeAsync()).IsSuccess);
        var snapshot = CreateSnapshot();

        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        var result = await store.LoadAsync(snapshot.SessionId);
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(snapshot.SessionId, result.Value!.SessionId);
        Assert.Equal(snapshot.FormatVersion, result.Value.FormatVersion);
        Assert.Equal(snapshot.SimulationInstant, result.Value.SimulationInstant);
        Assert.Equal(snapshot.SavedAtUtc, result.Value.SavedAtUtc);
        Assert.Equal(snapshot.PayloadJson, result.Value.PayloadJson);
    }

    [Fact]
    public async Task Save_AtomicallyReplacesExistingSessionSnapshot()
    {
        await using var database = new TemporaryDatabase();
        await using var store = new SqliteSessionSnapshotStore(database.Path);
        Assert.True((await store.InitializeAsync()).IsSuccess);
        var first = CreateSnapshot();
        var second = new SessionSnapshot(first.SessionId, 1,
            new SimulationInstant(900), DateTimeOffset.UtcNow, """{"revision":2}""");

        Assert.True((await store.SaveAsync(first)).IsSuccess);
        Assert.True((await store.SaveAsync(second)).IsSuccess);

        var loaded = await store.LoadAsync(first.SessionId);
        Assert.True(loaded.IsSuccess);
        Assert.Equal(second.PayloadJson, loaded.Value!.PayloadJson);
        Assert.Equal(second.SimulationInstant, loaded.Value.SimulationInstant);
    }


    [Fact]
    public async Task FailedReplacement_PreservesPreviousSnapshot()
    {
        await using var database = new TemporaryDatabase();
        await using var store = new SqliteSessionSnapshotStore(database.Path);
        Assert.True((await store.InitializeAsync()).IsSuccess);
        var original = CreateSnapshot();
        var replacement = new SessionSnapshot(original.SessionId, 1,
            new SimulationInstant(999), DateTimeOffset.UtcNow, """{"revision":2}""");
        Assert.True((await store.SaveAsync(original)).IsSuccess);

        await using (var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = database.Path }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                CREATE TRIGGER RejectSnapshotUpdate
                BEFORE UPDATE ON SessionSnapshots
                BEGIN
                    SELECT RAISE(ABORT, 'forced update failure');
                END;
                """;
            await command.ExecuteNonQueryAsync();
        }

        var saveResult = await store.SaveAsync(replacement);
        var loaded = await store.LoadAsync(original.SessionId);

        Assert.True(saveResult.IsFailure);
        Assert.True(loaded.IsSuccess);
        Assert.Equal(original.PayloadJson, loaded.Value!.PayloadJson);
        Assert.Equal(original.SimulationInstant, loaded.Value.SimulationInstant);
    }

    [Fact]
    public async Task Load_ReturnsSuccessWithNullWhenSessionDoesNotExist()
    {
        await using var database = new TemporaryDatabase();
        await using var store = new SqliteSessionSnapshotStore(database.Path);
        Assert.True((await store.InitializeAsync()).IsSuccess);

        var result = await store.LoadAsync(SessionId.New());

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task Initialize_RejectsDatabaseFromNewerApplicationVersion()
    {
        await using var database = new TemporaryDatabase();
        await using var store = new SqliteSessionSnapshotStore(database.Path);
        await using (var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = database.Path }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 999;";
            await command.ExecuteNonQueryAsync();
        }

        var result = await store.InitializeAsync();

        Assert.True(result.IsFailure);
        Assert.Equal("persistence.database_version_newer", result.Error!.Code);
    }

    [Fact]
    public async Task Load_ReportsUnsupportedSnapshotFormat()
    {
        await using var database = new TemporaryDatabase();
        await using var store = new SqliteSessionSnapshotStore(database.Path);
        Assert.True((await store.InitializeAsync()).IsSuccess);
        var snapshot = CreateSnapshot();
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        await using (var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = database.Path }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "UPDATE SessionSnapshots SET FormatVersion = 999 WHERE SessionId = $id;";
            command.Parameters.AddWithValue("$id", snapshot.SessionId.Value.ToString("D"));
            await command.ExecuteNonQueryAsync();
        }

        var result = await store.LoadAsync(snapshot.SessionId);

        Assert.True(result.IsFailure);
        Assert.Equal("persistence.unsupported_snapshot_version", result.Error!.Code);
    }

    [Fact]
    public async Task Load_ReportsCorruptedJsonPayload()
    {
        await using var database = new TemporaryDatabase();
        await using var store = new SqliteSessionSnapshotStore(database.Path);
        Assert.True((await store.InitializeAsync()).IsSuccess);
        var snapshot = CreateSnapshot();
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        await using (var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = database.Path }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "UPDATE SessionSnapshots SET PayloadJson = '{broken' WHERE SessionId = $id;";
            command.Parameters.AddWithValue("$id", snapshot.SessionId.Value.ToString("D"));
            await command.ExecuteNonQueryAsync();
        }

        var result = await store.LoadAsync(snapshot.SessionId);

        Assert.True(result.IsFailure);
        Assert.Equal("persistence.snapshot_load_failed", result.Error!.Code);
    }

    [Fact]
    public async Task Save_RejectsUnsupportedSnapshotVersion()
    {
        await using var database = new TemporaryDatabase();
        await using var store = new SqliteSessionSnapshotStore(database.Path);
        Assert.True((await store.InitializeAsync()).IsSuccess);
        var snapshot = new SessionSnapshot(SessionId.New(), 999,
            SimulationInstant.Zero, DateTimeOffset.UtcNow, """{"ok":true}""");

        var result = await store.SaveAsync(snapshot);

        Assert.True(result.IsFailure);
        Assert.Equal("persistence.unsupported_snapshot_version", result.Error!.Code);
    }


    [Fact]
    public async Task Save_FailsClearlyBeforeInitialization()
    {
        await using var database = new TemporaryDatabase();
        await using var store = new SqliteSessionSnapshotStore(database.Path);

        var result = await store.SaveAsync(CreateSnapshot());

        Assert.True(result.IsFailure);
        Assert.Equal("persistence.not_initialized", result.Error!.Code);
    }

    [Fact]
    public async Task Load_FailsClearlyBeforeInitialization()
    {
        await using var database = new TemporaryDatabase();
        await using var store = new SqliteSessionSnapshotStore(database.Path);

        var result = await store.LoadAsync(SessionId.New());

        Assert.True(result.IsFailure);
        Assert.Equal("persistence.not_initialized", result.Error!.Code);
    }

    [Fact]
    public void Snapshot_RejectsMalformedJsonAtConstruction()
    {
        Assert.Throws<System.Text.Json.JsonReaderException>(() =>
            new SessionSnapshot(SessionId.New(), 1, SimulationInstant.Zero,
                DateTimeOffset.UtcNow, "{malformed"));
    }

    [Fact]
    public async Task ConcurrentSaves_LeaveOneCompleteSnapshot()
    {
        await using var database = new TemporaryDatabase();
        await using var store = new SqliteSessionSnapshotStore(database.Path);
        Assert.True((await store.InitializeAsync()).IsSuccess);
        var sessionId = SessionId.New();

        var saves = Enumerable.Range(0, 8).Select(index =>
            store.SaveAsync(new SessionSnapshot(sessionId, 1,
                new SimulationInstant(index + 1), DateTimeOffset.UtcNow,
                JsonSerializer.Serialize(new { revision = index }))).AsTask());

        var results = await Task.WhenAll(saves);

        Assert.All(results, result => Assert.True(result.IsSuccess));
        var loaded = await store.LoadAsync(sessionId);
        Assert.True(loaded.IsSuccess);
        Assert.NotNull(loaded.Value);
        Assert.Contains(loaded.Value!.PayloadJson,
            Enumerable.Range(0, 8).Select(index => JsonSerializer.Serialize(new { revision = index })));
    }

    private static SessionSnapshot CreateSnapshot()
        => new(SessionId.New(), SessionSnapshot.CurrentFormatVersion,
            new SimulationInstant(123456), DateTimeOffset.UtcNow,
            """{"world":{"seed":42},"entities":[]}""");

    private sealed class TemporaryDatabase : IAsyncDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "Libert.Persistence.Tests",
            Guid.NewGuid().ToString("N"), "session.db");

        public ValueTask DisposeAsync()
        {
            SqliteConnection.ClearAllPools();
            var directory = System.IO.Path.GetDirectoryName(Path);
            if (directory is not null && Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
            return ValueTask.CompletedTask;
        }
    }
}
