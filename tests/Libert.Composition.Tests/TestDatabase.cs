using Libert.Persistence.Sqlite;

namespace Libert.Composition.Tests;

/// <summary>Database in its own temporary folder, deleted at the end of the test.</summary>
internal sealed class TestDatabase : IAsyncDisposable
{
    public string Path { get; } = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(), "Libert.Composition.Tests",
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
                await Task.Delay(100);
            }
        }
    }
}
