using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Microsoft.Data.Sqlite;

namespace Libert.Persistence.Tests;

/// <summary>Database in its own temporary folder, deleted at the end of the test.</summary>
internal sealed class TestDatabase : IAsyncDisposable
{
    public string Path { get; } = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(), "Libert.Persistence.Tests",
        Guid.NewGuid().ToString("N"), "session.db");

    public string Folder => System.IO.Path.GetDirectoryName(Path)!;

    public async Task<SqliteSessionSnapshotStore> OpenStoreAsync(int automaticSnapshotsToKeep = 5)
    {
        var store = new SqliteSessionSnapshotStore(Path, automaticSnapshotsToKeep);
        var result = await store.InitializeAsync();
        Assert.True(result.IsSuccess, result.Error?.Message);
        return store;
    }

    /// <summary>Opens the file directly, as another program would.</summary>
    public SqliteConnection Connect()
    {
        Directory.CreateDirectory(Folder);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            Pooling = false
        }.ToString());
        connection.Open();
        return connection;
    }

    public object? Query(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = Connect();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);

        return command.ExecuteScalar();
    }

    public static SessionSnapshot CreateSnapshot(
        SessionId? sessionId = null,
        SnapshotKind kind = SnapshotKind.Manual,
        long instant = 123456,
        string payloadJson = """{"world":{"seed":42},"entities":[]}""",
        SnapshotId? id = null,
        int formatVersion = SessionSnapshot.CurrentFormatVersion,
        string gameVersion = "test",
        string? universeContext = null,
        string integrityStatus = SessionSnapshot.IntegrityStatusComplete,
        SaveSlotId? slotId = null,
        SaveName? name = null)
        => new(id ?? SnapshotId.New(), sessionId ?? SessionId.New(), kind, formatVersion,
            new SimulationInstant(instant), DateTimeOffset.UtcNow, payloadJson,
            gameVersion, universeContext, integrityStatus, slotId, name);

    public async ValueTask DisposeAsync()
    {
        for (var attempt = 1; Directory.Exists(Folder); attempt++)
        {
            try
            {
                Directory.Delete(Folder, recursive: true);
            }
            catch (Exception exception) when (
                attempt < 20 && exception is IOException or UnauthorizedAccessException)
            {
                // On Windows, an antivirus can keep a new file open for a moment.
                await Task.Delay(100);
            }
        }
    }
}
