using Libert.Composition;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;
using Microsoft.Data.Sqlite;

namespace Libert.Robustness.Tests;

/// <summary>
/// Second robustness wave, persistence angle: a save is not only read back
/// as written, it is tampered with directly in the database - a flipped
/// instant, a flipped kind, a duplicated id, a payload that is not an
/// object. The loader must refuse, never guess.
/// </summary>
public sealed class TamperedSaveTests : IAsyncDisposable
{
    private readonly string _path = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(), "Libert.Robustness.Tests",
        Guid.NewGuid().ToString("N"), "session.db");

    public async ValueTask DisposeAsync()
    {
        var folder = System.IO.Path.GetDirectoryName(_path)!;
        for (var attempt = 1; Directory.Exists(folder); attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception exception) when (
                attempt < 20 && exception is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(100);
            }
        }
    }

    private async Task<SqliteSessionSnapshotStore> OpenStoreAsync()
    {
        var store = new SqliteSessionSnapshotStore(_path);
        Assert.True((await store.InitializeAsync()).IsSuccess);
        return store;
    }

    private static SessionCapture Capture(
        SessionId? sessionId = null,
        SnapshotKind kind = SnapshotKind.Manual,
        long instantTicks = 2 * TimeSpan.TicksPerSecond)
        => new(
            sessionId ?? SessionId.New(),
            kind,
            SessionState.Running,
            new SimulationInstant(instantTicks),
            LastCompletedTickIndex: 1,
            new SimulationDuration(TimeSpan.TicksPerSecond),
            new SimulationSpeed(1m),
            new SimulationDuration(TimeSpan.TicksPerSecond / 2),
            PendingFractionalTicks: 0.5m);


    private static SessionSnapshot MakeSnapshot(
        SessionId? sessionId = null,
        string payloadJson = """{"a":1}""",
        int formatVersion = SessionSnapshot.CurrentFormatVersion,
        SnapshotId? id = null)
        => new(
            id ?? SnapshotId.New(), sessionId ?? SessionId.New(), SnapshotKind.Manual,
            formatVersion, new SimulationInstant(10), DateTimeOffset.UtcNow, payloadJson,
            "test", null, SessionSnapshot.IntegrityStatusComplete);

    private void Tamper(string sql)
    {
        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = _path, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Fact]
    public async Task TamperedInstantInTheDatabase_RefusesTheRestore()
    {
        await using var store = await OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        var capture = Capture();
        Assert.True((await writer.WriteAsync(capture)).IsSuccess);

        Tamper("UPDATE SessionSnapshots SET SimulationTicks = SimulationTicks + 1");

        var loaded = await new SqliteSessionLoader(store).LoadLatestAsync(capture.SessionId);
        Assert.True(loaded.IsFailure);
        Assert.Equal("composition.capture_mismatch", loaded.Error?.Code);
    }

    [Fact]
    public async Task TamperedKindInTheDatabase_RefusesTheRestore()
    {
        await using var store = await OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        var capture = Capture(kind: SnapshotKind.Manual);
        Assert.True((await writer.WriteAsync(capture)).IsSuccess);

        Tamper("UPDATE SessionSnapshots SET Kind = 'Automatic'");

        var loaded = await new SqliteSessionLoader(store).LoadLatestAsync(capture.SessionId);
        Assert.True(loaded.IsFailure);
        Assert.Equal("composition.capture_mismatch", loaded.Error?.Code);
    }

    [Fact]
    public async Task DuplicateSnapshotId_IsRefusedAndKeepsTheFirstSave()
    {
        await using var store = await OpenStoreAsync();
        var snapshot = MakeSnapshot();

        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);
        var duplicate = await store.SaveAsync(snapshot);

        Assert.True(duplicate.IsFailure);
        var listed = (await store.ListAsync(snapshot.SessionId)).Value;
        Assert.Single(listed);
        Assert.Equal(snapshot.Id, listed[0].Id);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("""{"a":1} garbage""")]
    [InlineData("{broken")]
    public async Task NonObjectOrBrokenPayload_IsRefusedAtWrite(string payloadJson)
    {
        await using var store = await OpenStoreAsync();
        var snapshot = MakeSnapshot(payloadJson: payloadJson);

        var result = await store.SaveAsync(snapshot);

        Assert.True(result.IsFailure);
        Assert.Empty((await store.ListAsync()).Value);
    }

    [Fact]
    public async Task UnsupportedFormatVersion_IsRefusedAtWrite()
    {
        await using var store = await OpenStoreAsync();
        var snapshot = MakeSnapshot(formatVersion: 999);

        var result = await store.SaveAsync(snapshot);

        Assert.True(result.IsFailure);
        Assert.Equal("persistence.unsupported_snapshot_version", result.Error?.Code);
        Assert.Empty((await store.ListAsync()).Value);
    }

    [Fact]
    public async Task SaveAfterDispose_IsRefusedInsteadOfThrowing()
    {
        var store = await OpenStoreAsync();
        await store.DisposeAsync();

        var result = await store.SaveAsync(MakeSnapshot());

        Assert.True(result.IsFailure);
        Assert.Equal("persistence.store_closed", result.Error?.Code);
    }
}
