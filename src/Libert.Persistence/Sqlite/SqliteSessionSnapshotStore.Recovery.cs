using System.Text.Json;
using Libert.Core.Results;
using Libert.Persistence.Snapshots;
using Microsoft.Data.Sqlite;

namespace Libert.Persistence.Sqlite;

public sealed partial class SqliteSessionSnapshotStore
{
    /// <summary>
    /// Restores an explicit, known-good backup after initialization has failed.
    /// The current database and its SQLite sidecars are preserved in a quarantine
    /// directory instead of being deleted. A healthy or active database is refused.
    /// </summary>
    /// <param name="backupPath">A standalone SQLite backup or a closed SQLite database.</param>
    /// <param name="cancellationToken">Cancellation of the recovery operation.</param>
    public async ValueTask<Result> RecoverAsync(
        string backupPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_closed)
                return Result.Failure(Failure("persistence.store_closed", "The snapshot store is closed."));

            return await RecoverCoreAsync(backupPath, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is SqliteException or IOException or UnauthorizedAccessException
                or ArgumentException or InvalidOperationException or NotSupportedException
                or FormatException or OverflowException)
        {
            return Result.Failure(Error.FromException(
                "persistence.recovery_failed",
                "The snapshot recovery failed",
                ErrorSeverity.Error,
                exception));
        }
        finally
        {
            _gate.Release();
        }
    }

    private async ValueTask<Result> RecoverCoreAsync(
        string backupPath,
        CancellationToken cancellationToken)
    {
        if (_initialized)
            return RecoveryFailure(
                "persistence.recovery_already_initialized",
                "Recover a new store after initialization fails; an active store cannot be replaced.");
        if (_initializationRefusedNewerVersion)
            return RecoveryFailure(
                "persistence.database_version_newer",
                "A database newer than this store cannot be replaced by recovery.");
        if (File.Exists(_databasePath)
            && _initializationFailed
            && !_initializationRecoveryAllowed)
        {
            return RecoveryFailure(
                "persistence.recovery_initialization_required",
                "Recovery is only allowed after a corruption-related initialization failure or for a missing database.");
        }

        var fullBackup = Path.GetFullPath(backupPath);
        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (string.Equals(fullBackup, _databasePath, pathComparison)
            || string.Equals(fullBackup, _databasePath + "-wal", pathComparison)
            || string.Equals(fullBackup, _databasePath + "-shm", pathComparison)
            || string.Equals(fullBackup, _databasePath + "-journal", pathComparison)
            || Directory.Exists(fullBackup)
            || Directory.Exists(_databasePath))
        {
            return RecoveryFailure(
                "persistence.recovery_destination_invalid",
                "The backup and the recovered database must be different files.");
        }
        if (!File.Exists(fullBackup))
            return RecoveryFailure(
                "persistence.recovery_backup_invalid",
                "The recovery backup does not exist or is not a file.");
        if (File.Exists(_databasePath) && !_initializationFailed)
        {
            return RecoveryFailure(
                "persistence.recovery_initialization_required",
                "Initialize the store first; recovery is only allowed after a failed initialization or for a missing database.");
        }

        var directory = Path.GetDirectoryName(_databasePath) ?? Directory.GetCurrentDirectory();
        var fileName = Path.GetFileName(_databasePath);
        var stagingPath = Path.Combine(
            directory, $".{fileName}.restore-{Guid.NewGuid():N}.tmp");
        var recoveredPath = Path.Combine(
            directory, $".{fileName}.recovered-{Guid.NewGuid():N}.tmp");
        string? quarantineDirectory = null;
        var movedFiles = new List<(string Source, string Destination)>();
        var recoveredMoved = false;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await Task.Run(
                        () =>
                        {
                            CopyDatabaseForRecovery(fullBackup, stagingPath);
                            ValidateRecoverySchema(stagingPath);
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (
                exception is SqliteException or IOException or UnauthorizedAccessException
                    or ArgumentException or InvalidOperationException or NotSupportedException
                    or FormatException or OverflowException)
            {
                return RecoveryBackupInvalid(Error.FromException(
                    "persistence.recovery_backup_invalid",
                    "The recovery backup could not be read",
                    ErrorSeverity.Error,
                    exception));
            }

            // Validate and migrate only a copy. The supplied backup remains untouched.
            await using (var candidate = new SqliteSessionSnapshotStore(stagingPath))
            {
                var initialized = await candidate.InitializeAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (initialized.IsFailure)
                    return RecoveryBackupInvalid(initialized.Error);

                var validation = await ValidateRecoverySnapshotsAsync(
                    candidate, stagingPath, cancellationToken).ConfigureAwait(false);
                if (validation.IsFailure)
                    return validation;

                // BackupAsync produces a standalone database, so no WAL sidecar is
                // needed when the recovered file is moved into place.
                var copied = await candidate.BackupAsync(recoveredPath, cancellationToken)
                    .ConfigureAwait(false);
                if (copied.IsFailure)
                    return RecoveryBackupInvalid(copied.Error);
            }

            cancellationToken.ThrowIfCancellationRequested();
            quarantineDirectory = Path.Combine(
                directory, $".{fileName}.corrupt-{Guid.NewGuid():N}");
            Directory.CreateDirectory(quarantineDirectory);

            // Move every SQLite sidecar as well as the main file. Leaving an old
            // WAL beside a recovered database could apply stale pages to it.
            foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
            {
                var source = _databasePath + suffix;
                if (!File.Exists(source))
                    continue;
                var destination = Path.Combine(quarantineDirectory, Path.GetFileName(source));
                File.Move(source, destination);
                movedFiles.Add((source, destination));
            }

            File.Move(recoveredPath, _databasePath);
            recoveredMoved = true;
            _initialized = true;
            _initializationFailed = false;
            RecoveredFromBackup = true;
            LastRecoveryQuarantinePath = movedFiles.Count > 0
                && Directory.Exists(quarantineDirectory)
                ? quarantineDirectory
                : null;
            _lastRecoveryBackupError = null;
            return Result.Success();
        }
        catch (OperationCanceledException)
        {
            RollbackRecovery(
                _databasePath, recoveredPath, quarantineDirectory, movedFiles, recoveredMoved);
            throw;
        }
        catch (Exception exception) when (
            exception is SqliteException or IOException or UnauthorizedAccessException
                or ArgumentException or InvalidOperationException or NotSupportedException
                or FormatException or OverflowException)
        {
            RollbackRecovery(
                _databasePath, recoveredPath, quarantineDirectory, movedFiles, recoveredMoved);
            return Result.Failure(Error.FromException(
                "persistence.recovery_failed",
                "The snapshot recovery failed",
                ErrorSeverity.Error,
                exception));
        }
        finally
        {
            TryDeleteBackupFiles(stagingPath);
            TryDeleteBackupFiles(recoveredPath);
            TryDeleteEmptyDirectory(quarantineDirectory);
        }
    }

    private async ValueTask RefreshRecoveryBackupAsync(CancellationToken cancellationToken)
    {
        if (_recoveryBackupPath is null)
            return;

        try
        {
            await ReplaceRecoveryBackupAsync(_recoveryBackupPath, cancellationToken)
                .ConfigureAwait(false);
            _lastRecoveryBackupError = null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // This is a secondary copy. Once the primary transaction has committed,
            // no backup error may turn that committed save into a failed save.
            _lastRecoveryBackupError = Error.FromException(
                "persistence.recovery_backup_failed",
                "The primary write succeeded but the recovery backup could not be updated",
                ErrorSeverity.Warning,
                exception);
        }
    }

    private async ValueTask ReplaceRecoveryBackupAsync(
        string backupPath,
        CancellationToken cancellationToken)
    {
        var fullBackup = Path.GetFullPath(backupPath);
        EnsureRecoveryBackupDestination(fullBackup);
        var directory = Path.GetDirectoryName(fullBackup) ?? Directory.GetCurrentDirectory();
        Directory.CreateDirectory(directory);
        var fileName = Path.GetFileName(fullBackup);
        var stagingPath = Path.Combine(
            directory, $".{fileName}.restore-{Guid.NewGuid():N}.tmp");
        var standalonePath = Path.Combine(
            directory, $".{fileName}.backup-{Guid.NewGuid():N}.tmp");

        try
        {
            await Task.Run(
                    () => CopyDatabaseForRecovery(_databasePath, stagingPath),
                    cancellationToken)
                .ConfigureAwait(false);

            await using (var candidate = new SqliteSessionSnapshotStore(stagingPath))
            {
                var initialized = await candidate.InitializeAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (initialized.IsFailure)
                    throw new InvalidOperationException(
                        $"The recovery backup candidate is not readable: {initialized.Error?.Message}");

                var validation = await ValidateRecoverySnapshotsAsync(
                    candidate, stagingPath, cancellationToken).ConfigureAwait(false);
                if (validation.IsFailure)
                    throw new InvalidOperationException(
                        $"The recovery backup candidate is not valid: {validation.Error?.Message}");

                var copied = await candidate.BackupAsync(standalonePath, cancellationToken)
                    .ConfigureAwait(false);
                if (copied.IsFailure)
                    throw new InvalidOperationException(
                        $"The standalone recovery backup could not be produced: {copied.Error?.Message}");
            }

            cancellationToken.ThrowIfCancellationRequested();
            // The destination must still be a standalone file. In particular, a
            // stale WAL must never be allowed to modify the replacement.
            EnsureRecoveryBackupDestination(fullBackup);
            if (File.Exists(fullBackup))
                File.Replace(standalonePath, fullBackup, null);
            else
                File.Move(standalonePath, fullBackup);
        }
        finally
        {
            TryDeleteBackupFiles(stagingPath);
            TryDeleteBackupFiles(standalonePath);
        }
    }

    private void EnsureRecoveryBackupDestination(string fullBackup)
    {
        if (SamePath(fullBackup, _databasePath)
            || SamePath(fullBackup, _databasePath + "-wal")
            || SamePath(fullBackup, _databasePath + "-shm")
            || SamePath(fullBackup, _databasePath + "-journal"))
        {
            throw new InvalidOperationException(
                "The recovery backup must be different from the primary database and its sidecars.");
        }
        if (Directory.Exists(fullBackup))
            throw new IOException("The recovery backup path is a directory.");

        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            if (File.Exists(fullBackup + suffix))
            {
                throw new IOException(
                    "The recovery backup must be standalone; its SQLite sidecar files must be removed first.");
            }
        }
    }

    private static async ValueTask<Result> ValidateRecoverySnapshotsAsync(
        SqliteSessionSnapshotStore candidate,
        string databasePath,
        CancellationToken cancellationToken)
    {
        try
        {
            var slots = await Task.Run(
                    () => ReadRecoverySlotIds(databasePath),
                    cancellationToken)
                .ConfigureAwait(false);
            foreach (var slot in slots)
            {
                var listed = await candidate.ListAsync(slot, cancellationToken)
                    .ConfigureAwait(false);
                if (listed.IsFailure)
                    return RecoveryBackupInvalid(listed.Error);

                foreach (var info in listed.Value)
                {
                    var loaded = await candidate.LoadAsync(info.Id, slot, cancellationToken)
                        .ConfigureAwait(false);
                    if (loaded.IsFailure)
                        return RecoveryBackupInvalid(loaded.Error);
                    if (loaded.Value is null)
                    {
                        return RecoveryBackupInvalid(new Error(
                            "persistence.recovery_backup_invalid",
                            "A snapshot disappeared during recovery validation.",
                            ErrorSeverity.Error));
                    }
                }
            }
            return Result.Success();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (
            exception is SqliteException or IOException or UnauthorizedAccessException
                or ArgumentException or InvalidOperationException or NotSupportedException
                or FormatException or OverflowException)
        {
            return RecoveryBackupInvalid(Error.FromException(
                "persistence.recovery_backup_invalid",
                "The recovery snapshots could not be validated",
                ErrorSeverity.Error,
                exception));
        }
    }

    private static IReadOnlyList<SaveSlotId> ReadRecoverySlotIds(string databasePath)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        connection.Open();
        using var command = CreateCommand(
            connection, "SELECT DISTINCT SlotId, typeof(SlotId) FROM SessionSnapshots;");
        using var reader = command.ExecuteReader();
        var slots = new List<SaveSlotId>();
        while (reader.Read())
        {
            if (!string.Equals(reader.GetString(1), "text", StringComparison.Ordinal))
                throw new FormatException(
                    "The backup contains a save slot with an invalid SQLite storage class.");
            if (!SaveSlotId.TryParse(reader.GetString(0), out var slot))
                throw new FormatException("The backup contains an invalid save slot.");
            slots.Add(slot);
        }
        return slots;
    }

    private static void CopyDatabaseForRecovery(string sourcePath, string destinationPath)
    {
        if (File.Exists(destinationPath))
            throw new IOException("The recovery staging file already exists.");

        using var source = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = sourcePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
            ForeignKeys = true
        }.ToString());
        using var destination = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = destinationPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            ForeignKeys = true
        }.ToString());
        source.Open();
        destination.Open();
        Execute(destination, "PRAGMA journal_mode=DELETE;");
        source.BackupDatabase(destination);
        Execute(destination, "PRAGMA journal_mode=DELETE;");
    }

    private static void ValidateRecoverySchema(string databasePath)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        connection.Open();

        ValidateSessionSnapshotSchema(connection, ReadDatabaseVersion(connection));
    }

    private static Result RecoveryBackupInvalid(Error? error)
        => Result.Failure(new Error(
            "persistence.recovery_backup_invalid",
            $"The recovery backup is not usable: {error?.Message ?? "unknown SQLite error"}",
            ErrorSeverity.Error)
        {
            Details = error?.Details
        });

    private static Result RecoveryFailure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    private static void RollbackRecovery(
        string databasePath,
        string? recoveredPath,
        string? quarantineDirectory,
        List<(string Source, string Destination)> movedFiles,
        bool recoveredMoved)
    {
        if (recoveredMoved && recoveredPath is not null && File.Exists(databasePath))
            TryMove(databasePath, recoveredPath);

        for (var index = movedFiles.Count - 1; index >= 0; index--)
        {
            var (source, destination) = movedFiles[index];
            if (File.Exists(destination) && !File.Exists(source))
                TryMove(destination, source);
        }
        TryDeleteEmptyDirectory(quarantineDirectory);
    }

    private static void TryMove(string source, string destination)
    {
        try
        {
            if (File.Exists(source) && !File.Exists(destination))
                File.Move(source, destination);
        }
        catch (IOException)
        {
            // The original remains in quarantine if the filesystem refuses the move.
        }
        catch (UnauthorizedAccessException)
        {
            // The original remains in quarantine if the filesystem refuses the move.
        }
    }

    private static bool IsStorageException(Exception exception)
        => exception is SqliteException or JsonException or IOException
            or UnauthorizedAccessException or ArgumentException or InvalidOperationException
            or NotSupportedException or FormatException or OverflowException;

    private static bool IsAutomaticRecoveryCandidate(Exception exception)
        => exception is FormatException
            || exception is SqliteException sqlite
                && (sqlite.SqliteErrorCode == 11 || sqlite.SqliteErrorCode == 26);

    private static bool SamePath(string left, string right)
        => string.Equals(left, right,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static void TryDeleteEmptyDirectory(string? path)
    {
        if (path is null || !Directory.Exists(path))
            return;
        try
        {
            if (!Directory.EnumerateFileSystemEntries(path).Any())
                Directory.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
