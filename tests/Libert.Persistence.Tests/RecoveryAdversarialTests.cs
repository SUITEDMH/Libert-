using Libert.Core.Snapshots;
using Libert.Persistence.Sqlite;

namespace Libert.Persistence.Tests;

/// <summary>
/// Explicit recovery from a known-good physical backup. These tests deliberately
/// prove restoration; the older truncated-database tests only prove honest refusal.
/// </summary>
public sealed class RecoveryAdversarialTests
{
    [Fact]
    public async Task RecoverAsync_RestoresBackupAndPreservesCorruptedDatabase()
    {
        await using var database = new TestDatabase();
        await using var backup = new TestDatabase();
        var saved = TestDatabase.CreateSnapshot();

        await using (var store = await database.OpenStoreAsync())
        {
            Assert.True((await store.SaveAsync(saved)).IsSuccess);
            Assert.True((await store.BackupAsync(backup.Path)).IsSuccess);
        }

        var backupBytes = await File.ReadAllBytesAsync(backup.Path);
        var corruptedBytes = new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 };
        await File.WriteAllBytesAsync(database.Path, corruptedBytes);

        await using var recovered = new SqliteSessionSnapshotStore(database.Path);
        Assert.True((await recovered.InitializeAsync()).IsFailure);

        // Sidecars are preserved too; they must never be applied to the recovered DB.
        var walBytes = new byte[] { 8, 9, 10 };
        var shmBytes = new byte[] { 11, 12, 13 };
        await File.WriteAllBytesAsync(database.Path + "-wal", walBytes);
        await File.WriteAllBytesAsync(database.Path + "-shm", shmBytes);

        var recovery = await recovered.RecoverAsync(backup.Path);
        Assert.True(recovery.IsSuccess, recovery.Error?.Message);

        var loaded = await recovered.LoadAsync(saved.Id);
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        Assert.Equal(saved.PayloadJson, loaded.Value?.PayloadJson);
        Assert.Equal(backupBytes, await File.ReadAllBytesAsync(backup.Path));

        var quarantineDirectories = Directory.GetDirectories(
            database.Folder, ".session.db.corrupt-*");
        Assert.Single(quarantineDirectories);
        var quarantine = quarantineDirectories[0];
        Assert.Equal(corruptedBytes, await File.ReadAllBytesAsync(
            Path.Combine(quarantine, Path.GetFileName(database.Path))));
        Assert.Equal(walBytes, await File.ReadAllBytesAsync(
            Path.Combine(quarantine, Path.GetFileName(database.Path) + "-wal")));
        Assert.Equal(shmBytes, await File.ReadAllBytesAsync(
            Path.Combine(quarantine, Path.GetFileName(database.Path) + "-shm")));

        // The recovered store is usable, not merely a file that happens to open.
        var next = TestDatabase.CreateSnapshot(
            sessionId: saved.SessionId,
            kind: SnapshotKind.Manual,
            instant: saved.SimulationInstant.Ticks + 1);
        Assert.True((await recovered.SaveAsync(next)).IsSuccess);
        Assert.Equal(next.Id, (await recovered.LoadAsync(next.Id)).Value?.Id);
    }

    [Fact]
    public async Task RecoverAsync_InvalidBackup_LeavesOriginalDatabaseUntouched()
    {
        await using var database = new TestDatabase();
        await using (var store = await database.OpenStoreAsync())
            Assert.True((await store.SaveAsync(TestDatabase.CreateSnapshot())).IsSuccess);

        var corruptedBytes = new byte[] { 20, 21, 22, 23 };
        await File.WriteAllBytesAsync(database.Path, corruptedBytes);
        var invalidBackup = Path.Combine(database.Folder, "invalid-backup.db");
        await File.WriteAllTextAsync(invalidBackup, "not a SQLite database");

        await using var recoveryStore = new SqliteSessionSnapshotStore(database.Path);
        Assert.True((await recoveryStore.InitializeAsync()).IsFailure);
        var recovery = await recoveryStore.RecoverAsync(invalidBackup);

        Assert.True(recovery.IsFailure);
        Assert.Equal("persistence.recovery_backup_invalid", recovery.Error?.Code);
        Assert.Equal(corruptedBytes, await File.ReadAllBytesAsync(database.Path));
        Assert.Empty(Directory.GetDirectories(database.Folder, ".session.db.corrupt-*"));
    }

    [Fact]
    public async Task RecoverAsync_UnrelatedSqliteDatabase_IsRefusedWithoutChangingOriginal()
    {
        await using var database = new TestDatabase();
        await using (var store = await database.OpenStoreAsync())
            Assert.True((await store.SaveAsync(TestDatabase.CreateSnapshot())).IsSuccess);

        var corruptedBytes = new byte[] { 30, 31, 32, 33 };
        await File.WriteAllBytesAsync(database.Path, corruptedBytes);
        await using var unrelated = new TestDatabase();
        unrelated.Query("CREATE TABLE Other (Id INTEGER);");
        unrelated.Query("PRAGMA user_version=4;");

        await using var recoveryStore = new SqliteSessionSnapshotStore(database.Path);
        Assert.True((await recoveryStore.InitializeAsync()).IsFailure);
        var recovery = await recoveryStore.RecoverAsync(unrelated.Path);

        Assert.True(recovery.IsFailure);
        Assert.Equal("persistence.recovery_backup_invalid", recovery.Error?.Code);
        Assert.Equal(corruptedBytes, await File.ReadAllBytesAsync(database.Path));
        Assert.Empty(Directory.GetDirectories(database.Folder, ".session.db.corrupt-*"));
    }

    [Fact]
    public async Task RecoverAsync_InvalidPayloadInBackup_IsRefusedWithoutChangingOriginal()
    {
        await using var database = new TestDatabase();
        await using var backup = new TestDatabase();
        await using (var store = await database.OpenStoreAsync())
        {
            Assert.True((await store.SaveAsync(TestDatabase.CreateSnapshot())).IsSuccess);
            Assert.True((await store.BackupAsync(backup.Path)).IsSuccess);
        }
        backup.Query("UPDATE SessionSnapshots SET PayloadJson = '{ broken';");

        var corruptedBytes = new byte[] { 40, 41, 42, 43 };
        await File.WriteAllBytesAsync(database.Path, corruptedBytes);
        await using var recoveryStore = new SqliteSessionSnapshotStore(database.Path);
        Assert.True((await recoveryStore.InitializeAsync()).IsFailure);

        var recovery = await recoveryStore.RecoverAsync(backup.Path);

        Assert.True(recovery.IsFailure);
        Assert.Equal("persistence.recovery_backup_invalid", recovery.Error?.Code);
        Assert.Equal(corruptedBytes, await File.ReadAllBytesAsync(database.Path));
        Assert.Empty(Directory.GetDirectories(database.Folder, ".session.db.corrupt-*"));
    }

    [Fact]
    public async Task RecoverAsync_InvalidSlotStorageClassInBackup_IsRefusedWithoutThrowing()
    {
        await using var database = new TestDatabase();
        await using var backup = new TestDatabase();
        await using (var store = await database.OpenStoreAsync())
        {
            Assert.True((await store.SaveAsync(TestDatabase.CreateSnapshot())).IsSuccess);
            Assert.True((await store.BackupAsync(backup.Path)).IsSuccess);
        }
        backup.Query("UPDATE SessionSnapshots SET SlotId = CAST(SlotId AS BLOB);");

        var corruptedBytes = new byte[] { 50, 51, 52, 53 };
        await File.WriteAllBytesAsync(database.Path, corruptedBytes);
        await using var recoveryStore = new SqliteSessionSnapshotStore(database.Path);
        Assert.True((await recoveryStore.InitializeAsync()).IsFailure);

        var recovery = await recoveryStore.RecoverAsync(backup.Path);

        Assert.True(recovery.IsFailure);
        Assert.Equal("persistence.recovery_backup_invalid", recovery.Error?.Code);
        Assert.Equal(corruptedBytes, await File.ReadAllBytesAsync(database.Path));
        Assert.Empty(Directory.GetDirectories(database.Folder, ".session.db.corrupt-*"));
    }

    [Fact]
    public async Task RecoverAsync_HealthyDatabase_IsRefusedWithoutChangingIt()
    {
        await using var database = new TestDatabase();
        await using var backup = new TestDatabase();
        var saved = TestDatabase.CreateSnapshot();
        await using (var store = await database.OpenStoreAsync())
        {
            Assert.True((await store.SaveAsync(saved)).IsSuccess);
            Assert.True((await store.BackupAsync(backup.Path)).IsSuccess);
        }

        var originalBytes = await File.ReadAllBytesAsync(database.Path);
        await using var recoveryStore = new SqliteSessionSnapshotStore(database.Path);
        var recovery = await recoveryStore.RecoverAsync(backup.Path);

        Assert.True(recovery.IsFailure);
        Assert.Equal("persistence.recovery_initialization_required", recovery.Error?.Code);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(database.Path));
        Assert.True((await recoveryStore.InitializeAsync()).IsSuccess);
        var activeRecovery = await recoveryStore.RecoverAsync(backup.Path);
        Assert.True(activeRecovery.IsFailure);
        Assert.Equal("persistence.recovery_already_initialized", activeRecovery.Error?.Code);
        Assert.Equal(saved.Id, (await recoveryStore.LoadAsync(saved.Id)).Value?.Id);
    }
}
