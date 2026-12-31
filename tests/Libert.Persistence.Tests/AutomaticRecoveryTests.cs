using Libert.Core.Snapshots;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;

namespace Libert.Persistence.Tests;

/// <summary>
/// Automatic recovery is opt-in through an explicit standalone backup. These
/// tests attack the two dangerous transitions: replacing a damaged primary and
/// replacing the last known-good secondary copy.
/// </summary>
public sealed class AutomaticRecoveryTests
{
    [Fact]
    public async Task Initialize_InvalidHeaderQuarantinesSidecarsBeforeOpeningSQLite()
    {
        await using var database = new TestDatabase();
        await using var backup = new TestDatabase();
        var snapshot = TestDatabase.CreateSnapshot();
        await using (var initialStore = new SqliteSessionSnapshotStore(
            database.Path, recoveryBackupPath: backup.Path))
        {
            Assert.True((await initialStore.InitializeAsync()).IsSuccess);
            Assert.True((await initialStore.SaveAsync(snapshot)).IsSuccess);
        }
        var backupBytes = await File.ReadAllBytesAsync(backup.Path);

        // Keep an invalid header plus sidecars. Merely opening SQLite with a
        // backup open handle could checkpoint/delete those sidecars.
        await File.WriteAllBytesAsync(database.Path, [0, 1, 2, 3, 4, 5]);
        await File.WriteAllTextAsync(database.Path + "-wal", "wal-artifact");
        await File.WriteAllTextAsync(database.Path + "-shm", "shm-artifact");
        await using var store = new SqliteSessionSnapshotStore(
            database.Path, recoveryBackupPath: backup.Path);
        var initialized = await store.InitializeAsync();
        Assert.True(initialized.IsSuccess, initialized.Error?.Message);
        Assert.True(store.RecoveredFromBackup);
        Assert.Equal(snapshot.Id, (await store.LoadAsync(snapshot.Id)).Value?.Id);

        var quarantine = Assert.Single(Directory.GetDirectories(
            database.Folder, ".session.db.corrupt-*"));
        Assert.Equal(quarantine, store.LastRecoveryQuarantinePath);
        Assert.True(Directory.Exists(store.LastRecoveryQuarantinePath));
        Assert.Equal(new byte[] { 0, 1, 2, 3, 4, 5 }, await File.ReadAllBytesAsync(
            Path.Combine(quarantine, Path.GetFileName(database.Path))));
        Assert.Equal("wal-artifact", await File.ReadAllTextAsync(
            Path.Combine(quarantine, Path.GetFileName(database.Path) + "-wal")));
        Assert.Equal("shm-artifact", await File.ReadAllTextAsync(
            Path.Combine(quarantine, Path.GetFileName(database.Path) + "-shm")));
        Assert.Equal(backupBytes, await File.ReadAllBytesAsync(backup.Path));
        Assert.False(File.Exists(database.Path + "-wal"));
        Assert.False(File.Exists(database.Path + "-shm"));
    }

    [Fact]
    public async Task Initialize_RecoversCorruptedPrimaryFromExplicitBackupAndRefreshesIt()
    {
        await using var database = new TestDatabase();
        await using var backup = new TestDatabase();
        var original = TestDatabase.CreateSnapshot();

        await using (var store = new SqliteSessionSnapshotStore(
            database.Path, recoveryBackupPath: backup.Path))
        {
            Assert.True((await store.InitializeAsync()).IsSuccess);
            Assert.True((await store.SaveAsync(original)).IsSuccess);
            Assert.True(File.Exists(backup.Path));
            Assert.Null(store.LastRecoveryBackupError);
        }

        var backupBytes = await File.ReadAllBytesAsync(backup.Path);
        var corruptedBytes = new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 };
        DeletePrimarySidecars(database.Path);
        await File.WriteAllBytesAsync(database.Path, corruptedBytes);
        var walBytes = new byte[] { 8, 9, 10 };
        var shmBytes = new byte[] { 11, 12, 13 };
        await File.WriteAllBytesAsync(database.Path + "-wal", walBytes);
        await File.WriteAllBytesAsync(database.Path + "-shm", shmBytes);

        await using var recovered = new SqliteSessionSnapshotStore(
            database.Path, recoveryBackupPath: backup.Path);
        var initialized = await recovered.InitializeAsync();

        Assert.True(initialized.IsSuccess, initialized.Error?.Message);
        Assert.True(recovered.RecoveredFromBackup);
        Assert.Equal(original.Id, (await recovered.LoadAsync(original.Id)).Value?.Id);
        Assert.Equal(backupBytes, await File.ReadAllBytesAsync(backup.Path));

        var quarantine = Assert.Single(Directory.GetDirectories(
            database.Folder, ".session.db.corrupt-*"));
        Assert.Equal(quarantine, recovered.LastRecoveryQuarantinePath);
        Assert.Equal(corruptedBytes, await File.ReadAllBytesAsync(
            Path.Combine(quarantine, Path.GetFileName(database.Path))));
        // SQLite may remove invalid sidecars while the failed open is being
        // diagnosed. Whatever remains is quarantined; no stale sidecar may be
        // applied beside the recovered standalone database.
        Assert.False(File.Exists(database.Path + "-wal"));
        Assert.False(File.Exists(database.Path + "-shm"));

        var next = TestDatabase.CreateSnapshot(
            sessionId: original.SessionId,
            kind: SnapshotKind.Manual,
            instant: original.SimulationInstant.Ticks + 1);
        Assert.True((await recovered.SaveAsync(next)).IsSuccess);
        Assert.Null(recovered.LastRecoveryBackupError);

        await using var reopenedBackup = new SqliteSessionSnapshotStore(backup.Path);
        Assert.True((await reopenedBackup.InitializeAsync()).IsSuccess);
        Assert.Equal(original.Id, (await reopenedBackup.LoadAsync(original.Id)).Value?.Id);
        Assert.Equal(next.Id, (await reopenedBackup.LoadAsync(next.Id)).Value?.Id);
    }

    [Fact]
    public async Task Initialize_MissingPrimary_IsRestoredFromExplicitBackup()
    {
        await using var database = new TestDatabase();
        await using var backup = new TestDatabase();
        var saved = TestDatabase.CreateSnapshot();

        await using (var store = new SqliteSessionSnapshotStore(
            database.Path, recoveryBackupPath: backup.Path))
        {
            Assert.True((await store.InitializeAsync()).IsSuccess);
            Assert.True((await store.SaveAsync(saved)).IsSuccess);
        }

        File.Delete(database.Path);
        DeletePrimarySidecars(database.Path);

        await using var recovered = new SqliteSessionSnapshotStore(
            database.Path, recoveryBackupPath: backup.Path);
        var initialized = await recovered.InitializeAsync();

        Assert.True(initialized.IsSuccess, initialized.Error?.Message);
        Assert.True(recovered.RecoveredFromBackup);
        Assert.Null(recovered.LastRecoveryQuarantinePath);
        Assert.Equal(saved.Id, (await recovered.LoadAsync(saved.Id)).Value?.Id);
    }

    [Fact]
    public async Task Initialize_InvalidExplicitBackup_PreservesCorruptedPrimaryWithoutFallback()
    {
        await using var database = new TestDatabase();
        var saved = TestDatabase.CreateSnapshot();
        await using (var initialStore = await database.OpenStoreAsync())
            Assert.True((await initialStore.SaveAsync(saved)).IsSuccess);

        var corruptedBytes = new byte[] { 20, 21, 22, 23 };
        DeletePrimarySidecars(database.Path);
        await File.WriteAllBytesAsync(database.Path, corruptedBytes);
        var invalidBackup = Path.Combine(database.Folder, "invalid-backup.db");
        await File.WriteAllTextAsync(invalidBackup, "not a SQLite database");

        await using var store = new SqliteSessionSnapshotStore(
            database.Path, recoveryBackupPath: invalidBackup);
        var initialized = await store.InitializeAsync();

        Assert.True(initialized.IsFailure);
        Assert.Equal("persistence.automatic_recovery_failed", initialized.Error?.Code);
        Assert.False(store.RecoveredFromBackup);
        Assert.Equal(corruptedBytes, await File.ReadAllBytesAsync(database.Path));
        Assert.Empty(Directory.GetDirectories(database.Folder, ".session.db.corrupt-*"));
    }

    [Fact]
    public async Task Initialize_InvalidNewestBackupRow_DoesNotFallBackToOlderSave()
    {
        await using var database = new TestDatabase();
        await using var backup = new TestDatabase();
        var older = TestDatabase.CreateSnapshot();
        var newer = TestDatabase.CreateSnapshot();

        await using (var initialStore = new SqliteSessionSnapshotStore(
            database.Path, recoveryBackupPath: backup.Path))
        {
            Assert.True((await initialStore.InitializeAsync()).IsSuccess);
            Assert.True((await initialStore.SaveAsync(older)).IsSuccess);
            Assert.True((await initialStore.SaveAsync(newer)).IsSuccess);
        }

        // Keep one valid row, but make the newest row unreadable through the
        // application's normal LoadAsync validation.
        backup.Query(
            "UPDATE SessionSnapshots SET PayloadJson = '{broken' WHERE SnapshotId = $id;",
            ("$id", newer.Id.Value.ToString("D")));
        var corruptedBytes = new byte[] { 30, 31, 32, 33 };
        DeletePrimarySidecars(database.Path);
        await File.WriteAllBytesAsync(database.Path, corruptedBytes);

        await using var store = new SqliteSessionSnapshotStore(
            database.Path, recoveryBackupPath: backup.Path);
        var initialized = await store.InitializeAsync();

        Assert.True(initialized.IsFailure);
        Assert.Equal("persistence.automatic_recovery_failed", initialized.Error?.Code);
        Assert.Equal(corruptedBytes, await File.ReadAllBytesAsync(database.Path));
        Assert.Empty(Directory.GetDirectories(database.Folder, ".session.db.corrupt-*"));
    }

    [Fact]
    public async Task Initialize_NewerDatabase_IsNeverReplacedByRecoveryBackup()
    {
        await using var database = new TestDatabase();
        await using var backup = new TestDatabase();
        await using (var initialStore = new SqliteSessionSnapshotStore(
            database.Path, recoveryBackupPath: backup.Path))
        {
            Assert.True((await initialStore.InitializeAsync()).IsSuccess);
            Assert.True((await initialStore.SaveAsync(TestDatabase.CreateSnapshot())).IsSuccess);
        }

        database.Query("PRAGMA user_version=999;");
        var newerBytes = await File.ReadAllBytesAsync(database.Path);
        var backupBytes = await File.ReadAllBytesAsync(backup.Path);

        await using var store = new SqliteSessionSnapshotStore(
            database.Path, recoveryBackupPath: backup.Path);
        var initialized = await store.InitializeAsync();

        Assert.True(initialized.IsFailure);
        Assert.Equal("persistence.database_version_newer", initialized.Error?.Code);
        Assert.False(store.RecoveredFromBackup);
        Assert.Equal(newerBytes, await File.ReadAllBytesAsync(database.Path));
        Assert.Equal(backupBytes, await File.ReadAllBytesAsync(backup.Path));
        Assert.Empty(Directory.GetDirectories(database.Folder, ".session.db.corrupt-*"));

        // The public recovery entry point must enforce the same version guard
        // after the automatic path has refused this database.
        var manualRecovery = await store.RecoverAsync(backup.Path);
        Assert.True(manualRecovery.IsFailure);
        Assert.Equal("persistence.database_version_newer", manualRecovery.Error?.Code);
        Assert.Equal(newerBytes, await File.ReadAllBytesAsync(database.Path));
        Assert.Equal(backupBytes, await File.ReadAllBytesAsync(backup.Path));
        Assert.Empty(Directory.GetDirectories(database.Folder, ".session.db.corrupt-*"));
    }

    [Fact]
    public async Task Save_SecondaryBackupFailure_KeepsCommittedSaveAndPreviousBackup()
    {
        await using var database = new TestDatabase();
        await using var backup = new TestDatabase();
        var first = TestDatabase.CreateSnapshot();
        var second = TestDatabase.CreateSnapshot();
        var third = TestDatabase.CreateSnapshot();

        await using var store = new SqliteSessionSnapshotStore(
            database.Path, recoveryBackupPath: backup.Path);
        Assert.True((await store.InitializeAsync()).IsSuccess);
        Assert.True((await store.SaveAsync(first)).IsSuccess);
        var previousBackup = await File.ReadAllBytesAsync(backup.Path);

        // A sidecar makes the destination unsafe to replace. The primary write
        // must still commit, and the previous standalone backup must stay intact.
        await File.WriteAllTextAsync(backup.Path + "-wal", "stale sidecar");
        var saved = await store.SaveAsync(second);

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal(second.Id, (await store.LoadAsync(second.Id)).Value?.Id);
        Assert.Equal("persistence.recovery_backup_failed",
            store.LastRecoveryBackupError?.Code);
        Assert.Equal(previousBackup, await File.ReadAllBytesAsync(backup.Path));

        File.Delete(backup.Path + "-wal");
        Assert.True((await store.SaveAsync(third)).IsSuccess);
        Assert.Null(store.LastRecoveryBackupError);

        await using var reopenedBackup = new SqliteSessionSnapshotStore(backup.Path);
        Assert.True((await reopenedBackup.InitializeAsync()).IsSuccess);
        Assert.Equal(third.Id, (await reopenedBackup.LoadAsync(third.Id)).Value?.Id);
    }

    [Fact]
    public async Task Save_InvalidRefreshedCandidate_KeepsPreviousBackupAndCommittedSave()
    {
        await using var database = new TestDatabase();
        await using var backup = new TestDatabase();
        var first = TestDatabase.CreateSnapshot();
        var second = TestDatabase.CreateSnapshot();

        await using var store = new SqliteSessionSnapshotStore(
            database.Path, recoveryBackupPath: backup.Path);
        Assert.True((await store.InitializeAsync()).IsSuccess);
        Assert.True((await store.SaveAsync(first)).IsSuccess);
        var previousBackup = await File.ReadAllBytesAsync(backup.Path);

        // The primary transaction commits, but its trigger makes another row
        // unreadable before the secondary copy is validated.
        database.Query(
            "CREATE TRIGGER CorruptFirstAfterSecond AFTER INSERT ON SessionSnapshots "
            + $"WHEN NEW.SnapshotId = '{second.Id.Value:D}' "
            + "BEGIN UPDATE SessionSnapshots SET PayloadJson = '{broken' "
            + $"WHERE SnapshotId = '{first.Id.Value:D}'; END;");
        var saved = await store.SaveAsync(second);

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal(second.Id, (await store.LoadAsync(second.Id)).Value?.Id);
        Assert.True((await store.LoadAsync(first.Id)).IsFailure);
        Assert.Equal("persistence.recovery_backup_failed",
            store.LastRecoveryBackupError?.Code);
        Assert.Equal(previousBackup, await File.ReadAllBytesAsync(backup.Path));
        Assert.Equal([backup.Path], Directory.GetFiles(backup.Folder));
    }

    [Fact]
    public async Task Rename_RefreshesTheExplicitRecoveryBackup()
    {
        await using var database = new TestDatabase();
        await using var backup = new TestDatabase();
        var saved = TestDatabase.CreateSnapshot();

        await using (var store = new SqliteSessionSnapshotStore(
            database.Path, recoveryBackupPath: backup.Path))
        {
            Assert.True((await store.InitializeAsync()).IsSuccess);
            Assert.True((await store.SaveAsync(saved)).IsSuccess);
            Assert.True((await store.RenameAsync(
                saved.Id, SaveSlotId.Default, "nom explicite")).IsSuccess);
        }

        await using var reopenedBackup = new SqliteSessionSnapshotStore(backup.Path);
        Assert.True((await reopenedBackup.InitializeAsync()).IsSuccess);
        var loaded = await reopenedBackup.LoadAsync(saved.Id);
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        Assert.Equal("nom explicite", loaded.Value?.Name?.Value);
    }

    [Fact]
    public void RecoveryBackup_CannotAliasPrimaryOrItsSidecars()
    {
        var path = Path.Combine(Path.GetTempPath(), "libert-recovery-alias.db");
        Assert.Throws<ArgumentException>(() => new SqliteSessionSnapshotStore(
            path, recoveryBackupPath: path));
        Assert.Throws<ArgumentException>(() => new SqliteSessionSnapshotStore(
            path, recoveryBackupPath: path + "-wal"));
    }

    private static void DeletePrimarySidecars(string databasePath)
    {
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            var path = databasePath + suffix;
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
