using System.Globalization;
using System.Text;
using System.Text.Json;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Persistence.Snapshots;
using Microsoft.Data.Sqlite;

namespace Libert.Persistence.Sqlite;

/// <summary>
/// SQLite-backed, transactional storage for versioned session snapshots.
/// A save is always added and never replaces another one. Operations run one at a
/// time in the background, each with its own connection.
/// Between two operations, the database file contains every save and is not locked.
/// </summary>
public sealed partial class SqliteSessionSnapshotStore : IAsyncDisposable
{
    public const int CurrentDatabaseVersion = 5;
    public const int DefaultAutomaticSnapshotsToKeep = 5;

    private const int LockTimeoutSeconds = 5;

    // The migration at index n turns a database of version n into version n + 1.
    // A published migration must never change.
    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE SessionSnapshots (
            SessionId TEXT NOT NULL PRIMARY KEY,
            FormatVersion INTEGER NOT NULL CHECK (FormatVersion > 0),
            SimulationTicks INTEGER NOT NULL CHECK (SimulationTicks >= 0),
            SavedAtUtc TEXT NOT NULL,
            PayloadJson TEXT NOT NULL
        );
        """,

        // Version 1 kept one save per session, so the session ID can identify it.
        // As its origin is unknown, it becomes a manual save, which is never deleted.
        """
        ALTER TABLE SessionSnapshots RENAME TO SessionSnapshotsV1;
        CREATE TABLE SessionSnapshots (
            Sequence INTEGER PRIMARY KEY,
            SnapshotId TEXT NOT NULL UNIQUE,
            SessionId TEXT NOT NULL,
            Kind TEXT NOT NULL,
            FormatVersion INTEGER NOT NULL CHECK (FormatVersion > 0),
            SimulationTicks INTEGER NOT NULL CHECK (SimulationTicks >= 0),
            SavedAtUtc TEXT NOT NULL,
            PayloadJson TEXT NOT NULL
        );
        INSERT INTO SessionSnapshots
            (SnapshotId, SessionId, Kind, FormatVersion, SimulationTicks, SavedAtUtc, PayloadJson)
        SELECT SessionId, SessionId, 'Manual', FormatVersion, SimulationTicks, SavedAtUtc, PayloadJson
        FROM SessionSnapshotsV1
        ORDER BY SavedAtUtc;
        DROP TABLE SessionSnapshotsV1;
        """,

        // Version 3 adds the ARCH-001 §12 metadata. Existing rows get the
        // documented defaults: an unknown game version and the legacy status.
        """
        ALTER TABLE SessionSnapshots ADD COLUMN GameVersion TEXT NOT NULL DEFAULT 'unknown';
        ALTER TABLE SessionSnapshots ADD COLUMN UniverseContext TEXT;
        ALTER TABLE SessionSnapshots ADD COLUMN IntegrityStatus TEXT NOT NULL DEFAULT 'legacy';
        """,

        // Version 4 adds the player slot. Existing rows belong to the default
        // slot, so opening an older database never changes its resume target.
        """
        ALTER TABLE SessionSnapshots ADD COLUMN SlotId TEXT NOT NULL DEFAULT 'default';
        """,

        // Version 5 adds the optional player-facing label. Existing rows keep
        // a null name; the capture payload and resume identity are untouched.
        """
        ALTER TABLE SessionSnapshots ADD COLUMN SaveName TEXT;
        """
    ];

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly string _databasePath;
    private readonly string _connectionString;
    private readonly int _automaticSnapshotsToKeep;
    private readonly string? _recoveryBackupPath;
    private volatile Error? _lastRecoveryBackupError;

    /// <summary>The explicit standalone backup used for automatic recovery, when configured.</summary>
    public string? RecoveryBackupPath => _recoveryBackupPath;

    /// <summary>
    /// Last automatic recovery or backup-refresh failure. A successful primary
    /// save is not rolled back when this secondary copy cannot be updated.
    /// </summary>
    public Error? LastRecoveryBackupError => _lastRecoveryBackupError;

    /// <summary>True when this store was restored from the explicit backup.</summary>
    public bool RecoveredFromBackup { get; private set; }

    /// <summary>
    /// Quarantine containing the previous database and its sidecars after a successful
    /// recovery, or null when the primary database was absent.
    /// </summary>
    public string? LastRecoveryQuarantinePath { get; private set; }

    // Protects the fields below as well as the database.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _initialized;
    private bool _initializationFailed;
    private bool _initializationRefusedNewerVersion;
    private bool _initializationRecoveryAllowed;
    private bool _closed;

    /// <param name="databasePath">Database file, created if it does not exist.</param>
    /// <param name="automaticSnapshotsToKeep">
    /// Number of automatic saves kept for each session and slot. Saving a new one deletes the
    /// oldest ones beyond it in that slot. Manual, decisive and checkpoint saves are not concerned.
    /// </param>
    /// <param name="recoveryBackupPath">
    /// Optional explicit standalone backup. When supplied, initialization can recover a failed
    /// database from it and every successful save or rename refreshes it.
    /// </param>
    public SqliteSessionSnapshotStore(
        string databasePath,
        int automaticSnapshotsToKeep = DefaultAutomaticSnapshotsToKeep,
        string? recoveryBackupPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(automaticSnapshotsToKeep);

        var fullPath = Path.GetFullPath(databasePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        _databasePath = fullPath;
        if (recoveryBackupPath is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(recoveryBackupPath);
            var recoveryFullPath = Path.GetFullPath(recoveryBackupPath);
            if (SamePath(recoveryFullPath, fullPath)
                || SamePath(recoveryFullPath, fullPath + "-wal")
                || SamePath(recoveryFullPath, fullPath + "-shm")
                || SamePath(recoveryFullPath, fullPath + "-journal"))
            {
                throw new ArgumentException(
                    "The recovery backup must be a different standalone file.",
                    nameof(recoveryBackupPath));
            }
            if (Directory.Exists(recoveryFullPath))
                throw new ArgumentException(
                    "The recovery backup path must not be a directory.",
                    nameof(recoveryBackupPath));
            _recoveryBackupPath = recoveryFullPath;
        }

        _automaticSnapshotsToKeep = automaticSnapshotsToKeep;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,

            // SQLite moves the saves from the -wal file to the database when its last
            // connection is really closed, which pooling would prevent.
            Pooling = false,
            DefaultTimeout = LockTimeoutSeconds
        }.ToString();
    }

    /// <summary>
    /// Opens the database and brings its schema up to date. When an explicit
    /// recovery backup is configured, corruption can be restored from a validated
    /// copy; a newer database or a locked database is never replaced.
    /// </summary>
    public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken = default)
        => RunAsyncOperation(
            () => InitializeWithRecoveryAsync(cancellationToken),
            Result.Failure,
            "persistence.database_initialize_failed",
            cancellationToken);

    /// <summary>
    /// Adds a save. When the call is cancelled or fails, nothing has been written.
    /// With a recovery backup configured, a committed save is followed by a
    /// validated backup refresh; a secondary failure is exposed by
    /// <see cref="LastRecoveryBackupError"/> without changing the primary result.
    /// </summary>
    public ValueTask<Result> SaveAsync(
        SessionSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return RunAsyncOperation(async () =>
        {
            var saved = await Task.Run(
                () => Save(snapshot, cancellationToken), cancellationToken).ConfigureAwait(false);
            if (saved.IsSuccess && _recoveryBackupPath is not null)
                await RefreshRecoveryBackupAsync(CancellationToken.None).ConfigureAwait(false);
            return saved;
        }, Result.Failure, "persistence.snapshot_save_failed", cancellationToken);
    }

    /// <summary>
    /// Changes only the player-facing label of one exact snapshot in one slot.
    /// A missing row or a different slot is refused; no other snapshot is touched.
    /// </summary>
    public ValueTask<Result> RenameAsync(
        SnapshotId snapshotId,
        SaveSlotId slotId,
        string name,
        CancellationToken cancellationToken = default)
        => RunAsyncOperation(async () =>
        {
            var renamed = await Task.Run(
                () => Rename(snapshotId, slotId, name, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            if (renamed.IsSuccess && _recoveryBackupPath is not null)
                await RefreshRecoveryBackupAsync(CancellationToken.None).ConfigureAwait(false);
            return renamed;
        }, Result.Failure, "persistence.snapshot_rename_failed", cancellationToken);

    /// <summary>
    /// Writes a consistent online backup to a new database file. An existing
    /// destination is never replaced, and a failed backup leaves no partial file.
    /// </summary>
    public ValueTask<Result> BackupAsync(
        string destinationPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        return RunAsync(() => Backup(destinationPath, cancellationToken), Result.Failure,
            "persistence.snapshot_backup_failed", cancellationToken);
    }

    /// <summary>Reads one save. Succeeds with null when it does not exist.</summary>
    public ValueTask<Result<SessionSnapshot?>> LoadAsync(
        SnapshotId snapshotId,
        CancellationToken cancellationToken = default)
        => RunAsync(
            () => snapshotId.IsEmpty
                ? Result<SessionSnapshot?>.Failure(Failure("persistence.invalid_snapshot_id",
                    "A non-empty snapshot ID is required."))
                : Load("SnapshotId = $id", ("$id", ToText(snapshotId.Value))),
            Result<SessionSnapshot?>.Failure,
            "persistence.snapshot_load_failed", cancellationToken);

    /// <summary>Reads one save only when it belongs to the given slot.</summary>
    public ValueTask<Result<SessionSnapshot?>> LoadAsync(
        SnapshotId snapshotId,
        SaveSlotId slotId,
        CancellationToken cancellationToken = default)
        => RunAsync(
            () => snapshotId.IsEmpty || slotId.IsEmpty
                ? Result<SessionSnapshot?>.Failure(Failure(
                    snapshotId.IsEmpty ? "persistence.invalid_snapshot_id" : "persistence.invalid_slot_id",
                    snapshotId.IsEmpty
                        ? "A non-empty snapshot ID is required."
                        : "A non-empty save slot ID is required."))
                : Load("SnapshotId = $id AND SlotId = $slotId",
                    ("$id", ToText(snapshotId.Value)),
                    ("$slotId", slotId.Value)),
            Result<SessionSnapshot?>.Failure,
            "persistence.snapshot_load_failed", cancellationToken);

    /// <summary>
    /// Reads the last save of a session in the legacy default slot, whatever its kind.
    /// Succeeds with null when the session has none in that slot.
    /// </summary>
    public ValueTask<Result<SessionSnapshot?>> LoadLatestAsync(
        SessionId sessionId,
        CancellationToken cancellationToken = default)
        => LoadLatestAsync(sessionId, SaveSlotId.Default, cancellationToken);

    /// <summary>Reads the last save of a session in one explicit slot.</summary>
    public ValueTask<Result<SessionSnapshot?>> LoadLatestAsync(
        SessionId sessionId,
        SaveSlotId slotId,
        CancellationToken cancellationToken = default)
        => RunAsync(
            () => sessionId.IsEmpty || slotId.IsEmpty
                ? Result<SessionSnapshot?>.Failure(Failure(
                    sessionId.IsEmpty ? "persistence.invalid_session_id" : "persistence.invalid_slot_id",
                    sessionId.IsEmpty
                        ? "A non-empty session ID is required."
                        : "A non-empty save slot ID is required."))
                : Load("SessionId = $sessionId AND SlotId = $slotId",
                    ("$sessionId", ToText(sessionId.Value)),
                    ("$slotId", slotId.Value)),
            Result<SessionSnapshot?>.Failure,
            "persistence.snapshot_load_failed", cancellationToken);

    /// <summary>
    /// Describes the saves of one session in the legacy default slot, or of all
    /// sessions in that slot, from the latest to the oldest.
    /// </summary>
    public ValueTask<Result<IReadOnlyList<SnapshotInfo>>> ListAsync(
        SessionId? sessionId = null,
        CancellationToken cancellationToken = default)
        => ListAsync(sessionId, SaveSlotId.Default, cancellationToken);

    /// <summary>Describes the saves of one session, or of all sessions, in one slot.</summary>
    public ValueTask<Result<IReadOnlyList<SnapshotInfo>>> ListAsync(
        SessionId? sessionId,
        SaveSlotId slotId,
        CancellationToken cancellationToken = default)
        => RunAsync(() => List(sessionId, slotId), Result<IReadOnlyList<SnapshotInfo>>.Failure,
            "persistence.snapshot_list_failed", cancellationToken);

    /// <summary>Describes all sessions in one explicit slot.</summary>
    public ValueTask<Result<IReadOnlyList<SnapshotInfo>>> ListAsync(
        SaveSlotId slotId,
        CancellationToken cancellationToken = default)
        => ListAsync(null, slotId, cancellationToken);

    /// <summary>
    /// Waits for the operations already requested. Later ones return a
    /// persistence.store_closed failure.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        _closed = true;
        _gate.Release();
    }

    /// <summary>
    /// SQLite has no asynchronous access: its async methods block the calling thread.
    /// A background thread is needed to keep the game responsive.
    /// </summary>
    private async ValueTask<TResult> RunAsync<TResult>(
        Func<TResult> operation,
        Func<Error, TResult> fail,
        string failureCode,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_closed)
                return fail(Failure("persistence.store_closed", "The snapshot store is closed."));

            return await Task.Run(operation, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is SqliteException or JsonException or FormatException
                or ArgumentException or OverflowException)
        {
            return fail(Error.FromException(failureCode,
                "The snapshot database operation failed", ErrorSeverity.Error, exception));
        }
        finally
        {
            _gate.Release();
        }
    }

    private async ValueTask<TResult> RunAsyncOperation<TResult>(
        Func<ValueTask<TResult>> operation,
        Func<Error, TResult> fail,
        string failureCode,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_closed)
                return fail(Failure("persistence.store_closed", "The snapshot store is closed."));

            return await operation().ConfigureAwait(false);
        }
        catch (Exception exception) when (IsStorageException(exception))
        {
            return fail(Error.FromException(failureCode,
                "The snapshot database operation failed", ErrorSeverity.Error, exception));
        }
        finally
        {
            _gate.Release();
        }
    }

    private async ValueTask<Result> InitializeWithRecoveryAsync(
        CancellationToken cancellationToken)
    {
        _initializationRefusedNewerVersion = false;
        _initializationRecoveryAllowed = false;
        Result initialized;
        Exception? initializationException = null;

        // A missing primary must not be mistaken for a fresh game when the caller
        // explicitly supplied a recovery source. If that source is absent too, a
        // completely absent database keeps the normal fresh-database behavior.
        var recoverMissingPrimary = _recoveryBackupPath is not null
            && !File.Exists(_databasePath)
            && (File.Exists(_recoveryBackupPath) || HasPrimaryDatabaseArtifacts());
        var recoverInvalidHeader = _recoveryBackupPath is not null
            && File.Exists(_databasePath)
            && HasInvalidSQLiteHeader(_databasePath);
        if (recoverMissingPrimary || recoverInvalidHeader)
        {
            _initializationFailed = true;
            initialized = Result.Failure(Failure(
                "persistence.database_initialize_failed",
                recoverInvalidHeader
                    ? "The primary snapshot database has an invalid SQLite header and must be restored from the explicit backup."
                    : "The primary snapshot database is missing and must be restored from the explicit backup."));
        }
        else
        {
            try
            {
                initialized = await Task.Run(Initialize, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (IsStorageException(exception))
            {
                initializationException = exception;
                initialized = Result.Failure(Error.FromException(
                    "persistence.database_initialize_failed",
                    "The snapshot database could not be initialized",
                    ErrorSeverity.Error,
                    exception));
            }
        }

        var attemptRecovery = !initialized.IsSuccess
            && ShouldAttemptAutomaticRecovery(initialized, initializationException);
        _initializationRecoveryAllowed = attemptRecovery;
        if (initialized.IsSuccess || _recoveryBackupPath is null || !attemptRecovery)
        {
            return initialized;
        }

        var recovered = await RecoverCoreAsync(_recoveryBackupPath, cancellationToken)
            .ConfigureAwait(false);
        if (recovered.IsSuccess)
            return Result.Success();

        var recoveryError = recovered.Error ?? new Error(
            "persistence.recovery_failed",
            "The explicit backup could not be restored.",
            ErrorSeverity.Error);
        _lastRecoveryBackupError = recoveryError;
        return Result.Failure(Error.Combine(
            "persistence.automatic_recovery_failed",
            "The database could not be opened and automatic recovery from the explicit backup failed.",
            ErrorSeverity.Error,
            new[]
            {
                initialized.Error ?? Failure(
                    "persistence.database_initialize_failed",
                    "The primary snapshot database could not be initialized."),
                recoveryError
            }));
    }

    private static bool ShouldAttemptAutomaticRecovery(
        Result initialized,
        Exception? initializationException)
    {
        // A newer schema is a version refusal, not corruption. Never replace it.
        if (initialized.Error?.Code == "persistence.database_version_newer")
            return false;
        if (initializationException is { } exception)
            return IsAutomaticRecoveryCandidate(exception);

        // Initialize currently returns this code only for an exceptional storage
        // failure. Keep the check explicit so a future refusal cannot silently
        // trigger a destructive fallback.
        return initialized.Error?.Code == "persistence.database_initialize_failed";
    }

    private bool HasPrimaryDatabaseArtifacts()
        => File.Exists(_databasePath)
            || File.Exists(_databasePath + "-wal")
            || File.Exists(_databasePath + "-shm")
            || File.Exists(_databasePath + "-journal");

    /// <summary>
    /// Detects a definitively invalid header without opening SQLite. A zero-length
    /// file is left to the normal new-database path. Read failures are left to the
    /// normal initialization error path so permissions are never bypassed.
    /// </summary>
    private static bool HasInvalidSQLiteHeader(string databasePath)
    {
        try
        {
            using var stream = new FileStream(
                databasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length == 0)
                return false;

            Span<byte> header = stackalloc byte[16];
            try
            {
                stream.ReadExactly(header);
            }
            catch (EndOfStreamException)
            {
                return true;
            }

            return !header.SequenceEqual("SQLite format 3\0"u8);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private Result Initialize()
    {
        if (_initialized)
        {
            _initializationFailed = false;
            _initializationRefusedNewerVersion = false;
            return Result.Success();
        }

        _initializationFailed = true;
        _initializationRefusedNewerVersion = false;
        using var connection = OpenConnection();
        var version = ReadDatabaseVersion(connection);

        // A database that is too recent must stay exactly as it is.
        if (version > CurrentDatabaseVersion)
        {
            _initializationRefusedNewerVersion = true;
            return Result.Failure(Failure("persistence.database_version_newer",
                $"Database version {version} is newer than supported version {CurrentDatabaseVersion}."));
        }

        VerifyIntegrity(connection);
        if (version > 0)
            ValidateSessionSnapshotSchema(connection, version);
        if (version < CurrentDatabaseVersion)
        {
            version = Migrate(connection);
            ValidateSessionSnapshotSchema(connection, CurrentDatabaseVersion);
        }

        Execute(connection, "PRAGMA journal_mode = WAL;");
        _initialized = true;
        _initializationFailed = false;
        return Result.Success();
    }

    private static void VerifyIntegrity(SqliteConnection connection)
    {
        // A readable schema and version do not prove that the data pages are intact.
        // Check the whole database before a migration or WAL conversion changes it.
        using var command = CreateCommand(connection, "PRAGMA integrity_check;");
        using var reader = command.ExecuteReader();
        var issues = new List<string>();
        while (reader.Read())
        {
            var message = reader.GetString(0);
            if (!string.Equals(message, "ok", StringComparison.Ordinal))
                issues.Add(message);
        }

        if (issues.Count > 0)
        {
            throw new SqliteException(
                $"SQLite integrity check failed: {string.Join("; ", issues)}",
                11,
                11);
        }
    }

    // A readable version and a clean integrity check do not prove that the
    // snapshot table has the columns used by the current read/write contract.
    // Validate before migration or WAL conversion, and again after a migration.
    private static void ValidateSessionSnapshotSchema(
        SqliteConnection connection, int version)
    {
        using var command = CreateCommand(connection, "PRAGMA table_info('SessionSnapshots');");
        using var reader = command.ExecuteReader();
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
            columns.Add(reader.GetString(1));

        string[] required = version switch
        {
            1 => new[] { "SessionId", "FormatVersion", "SimulationTicks", "SavedAtUtc", "PayloadJson" },
            2 => new[]
            {
                "Sequence", "SnapshotId", "SessionId", "Kind", "FormatVersion",
                "SimulationTicks", "SavedAtUtc", "PayloadJson"
            },
            3 => new[]
            {
                "Sequence", "SnapshotId", "SessionId", "Kind", "FormatVersion",
                "SimulationTicks", "SavedAtUtc", "PayloadJson", "GameVersion",
                "UniverseContext", "IntegrityStatus"
            },
            4 => new[]
            {
                "Sequence", "SnapshotId", "SessionId", "Kind", "FormatVersion",
                "SimulationTicks", "SavedAtUtc", "PayloadJson", "GameVersion",
                "UniverseContext", "IntegrityStatus", "SlotId"
            },
            5 => new[]
            {
                "Sequence", "SnapshotId", "SessionId", "Kind", "FormatVersion",
                "SimulationTicks", "SavedAtUtc", "PayloadJson", "GameVersion",
                "UniverseContext", "IntegrityStatus", "SlotId", "SaveName"
            },
            _ => Array.Empty<string>()
        };
        if (required.Length == 0 || required.Any(column => !columns.Contains(column)))
            throw new FormatException(
                $"SQLite schema version {version} is not a recognized session snapshot database.");
    }

    /// <returns>The version of the database after the migration.</returns>
    private static int Migrate(SqliteConnection connection)
    {
        // The transaction locks the database. The version is read again under that lock,
        // because another process may have migrated it in the meantime.
        using var transaction = connection.BeginTransaction();
        var version = ReadDatabaseVersion(connection);
        for (; version < CurrentDatabaseVersion; version++)
        {
            Execute(connection, Migrations[version]);
            Execute(connection, $"PRAGMA user_version = {version + 1};");
        }

        transaction.Commit();
        return version;
    }

    private Result Save(SessionSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (!_initialized)
            return Result.Failure(NotInitialized());
        if (snapshot.FormatVersion != SessionSnapshot.CurrentFormatVersion)
            return Result.Failure(UnsupportedFormat(snapshot.FormatVersion));
        if (FindPayloadError(snapshot.PayloadJson) is { } payloadError)
            return Result.Failure(Failure("persistence.invalid_payload", payloadError));

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        Execute(connection,
            """
            INSERT INTO SessionSnapshots
                (SnapshotId, SessionId, Kind, FormatVersion, SimulationTicks, SavedAtUtc,
                 PayloadJson, GameVersion, UniverseContext, IntegrityStatus, SlotId, SaveName)
            VALUES
                ($snapshotId, $sessionId, $kind, $formatVersion, $simulationTicks, $savedAtUtc,
                 $payloadJson, $gameVersion, $universeContext, $integrityStatus, $slotId, $saveName);
            """,
            ("$snapshotId", ToText(snapshot.Id.Value)),
            ("$sessionId", ToText(snapshot.SessionId.Value)),
            ("$kind", snapshot.Kind.ToString()),
            ("$formatVersion", snapshot.FormatVersion),
            ("$simulationTicks", snapshot.SimulationInstant.Ticks),
            ("$savedAtUtc", snapshot.SavedAtUtc.ToString("O", CultureInfo.InvariantCulture)),
            ("$payloadJson", snapshot.PayloadJson),
            ("$gameVersion", snapshot.GameVersion),
            ("$universeContext", snapshot.UniverseContext ?? (object)DBNull.Value),
            ("$integrityStatus", snapshot.IntegrityStatus),
            ("$slotId", snapshot.SlotId.Value),
            ("$saveName", snapshot.Name is { } name ? name.Value : (object)DBNull.Value));

        if (snapshot.Kind == SnapshotKind.Automatic)
            Execute(connection,
                """
                DELETE FROM SessionSnapshots
                WHERE SessionId = $sessionId AND SlotId = $slotId
                  AND Kind = $kind AND Sequence NOT IN (
                    SELECT Sequence FROM SessionSnapshots
                    WHERE SessionId = $sessionId AND SlotId = $slotId AND Kind = $kind
                    ORDER BY Sequence DESC
                    LIMIT $kept);
                """,
                ("$sessionId", ToText(snapshot.SessionId.Value)),
                ("$slotId", snapshot.SlotId.Value),
                ("$kind", nameof(SnapshotKind.Automatic)),
                ("$kept", _automaticSnapshotsToKeep));

        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return Result.Success();
    }

    private Result Rename(
        SnapshotId snapshotId,
        SaveSlotId slotId,
        string name,
        CancellationToken cancellationToken)
    {
        if (!_initialized)
            return Result.Failure(NotInitialized());
        if (snapshotId.IsEmpty)
            return Result.Failure(Failure("persistence.invalid_snapshot_id",
                "A non-empty snapshot ID is required."));
        if (slotId.IsEmpty)
            return Result.Failure(Failure("persistence.invalid_slot_id",
                "A non-empty save slot ID is required."));
        if (!SaveName.TryParse(name, out var parsedName))
        {
            return Result.Failure(Failure("persistence.invalid_save_name",
                "The save name must be non-empty, at most 64 characters, and contain no control characters."));
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();
        var affected = Execute(connection,
            """
            UPDATE SessionSnapshots
            SET SaveName = $saveName
            WHERE SnapshotId = $snapshotId AND SlotId = $slotId;
            """,
            ("$saveName", parsedName.Value),
            ("$snapshotId", ToText(snapshotId.Value)),
            ("$slotId", slotId.Value));
        if (affected == 0)
        {
            transaction.Rollback();
            return Result.Failure(Failure("persistence.snapshot_not_found",
                "The exact snapshot and slot pair was not found."));
        }

        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return Result.Success();
    }

    private Result Backup(string destinationPath, CancellationToken cancellationToken)
    {
        if (!_initialized)
            return Result.Failure(NotInitialized());

        string? temporaryPath = null;
        try
        {
            var fullDestination = Path.GetFullPath(destinationPath);
            var pathComparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            if (string.Equals(fullDestination, _databasePath, pathComparison)
                || File.Exists(fullDestination)
                || Directory.Exists(fullDestination))
            {
                return Result.Failure(Failure("persistence.snapshot_backup_failed",
                    "The backup destination must be a new file and cannot be the source database."));
            }

            var directory = Path.GetDirectoryName(fullDestination);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            temporaryPath = Path.Combine(
                directory ?? Directory.GetCurrentDirectory(),
                $".{Path.GetFileName(fullDestination)}.{Guid.NewGuid():N}.tmp");

            cancellationToken.ThrowIfCancellationRequested();
            using (var source = OpenConnection())
            using (var destination = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = temporaryPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                ForeignKeys = true,
                Pooling = false
            }.ToString()))
            {
                destination.Open();
                Execute(destination, "PRAGMA journal_mode=DELETE;");
                source.BackupDatabase(destination);
                // Close the destination in rollback mode so the temporary file is
                // a standalone database, not a main file depending on a WAL sidecar.
                Execute(destination, "PRAGMA journal_mode=DELETE;");
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, fullDestination);
            return Result.Success();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (
            exception is SqliteException or IOException or UnauthorizedAccessException
                or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return Result.Failure(Error.FromException(
                "persistence.snapshot_backup_failed",
                "The snapshot backup failed", ErrorSeverity.Error, exception));
        }
        finally
        {
            if (temporaryPath is not null)
                TryDeleteBackupFiles(temporaryPath);
        }
    }

    private Result<SessionSnapshot?> Load(
        string condition,
        params (string Name, object Value)[] parameters)
    {
        if (!_initialized)
            return Result<SessionSnapshot?>.Failure(NotInitialized());

        using var connection = OpenConnection();
        using var command = CreateCommand(connection,
            $"""
            SELECT SnapshotId, SessionId, Kind, FormatVersion, SimulationTicks, SavedAtUtc,
                   SlotId, PayloadJson, GameVersion, UniverseContext, IntegrityStatus,
                   typeof(SnapshotId), typeof(SessionId), typeof(Kind), typeof(FormatVersion),
                   typeof(SimulationTicks), typeof(SavedAtUtc), typeof(SlotId), typeof(PayloadJson),
                   typeof(GameVersion), typeof(UniverseContext), typeof(IntegrityStatus),
                   SaveName, typeof(SaveName)
            FROM SessionSnapshots
            WHERE {condition}
            ORDER BY Sequence DESC
            LIMIT 1;
            """,
            parameters);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return Result<SessionSnapshot?>.Success(null);

        EnsureSqliteStorageClasses(reader, typeOffset: 11);
        EnsureSaveNameStorageClass(reader, valueOrdinal: 22, typeOrdinal: 23);

        var info = ReadInfo(reader, saveNameOrdinal: 22);
        if (info.FormatVersion != SessionSnapshot.CurrentFormatVersion)
            return Result<SessionSnapshot?>.Failure(UnsupportedFormat(info.FormatVersion));

        var integrityStatus = ReadText(reader, 10);
        if (integrityStatus is not (SessionSnapshot.IntegrityStatusComplete
            or SessionSnapshot.IntegrityStatusLegacy))
            return Result<SessionSnapshot?>.Failure(Failure(
                "persistence.unknown_integrity_status",
                $"Unknown integrity status '{integrityStatus}'."));

        var payloadJson = ReadText(reader, 7);
        if (FindPayloadError(payloadJson) is { } payloadError)
            return Result<SessionSnapshot?>.Failure(
                Failure("persistence.snapshot_load_failed", payloadError));

        var gameVersion = ReadText(reader, 8);
        if (string.IsNullOrWhiteSpace(gameVersion))
            return Result<SessionSnapshot?>.Failure(Failure(
                "persistence.invalid_game_version",
                "The snapshot has no game version."));

        string? universeContext = reader.IsDBNull(9) ? null : ReadText(reader, 9);

        return Result<SessionSnapshot?>.Success(new SessionSnapshot(
            info.Id, info.SessionId, info.Kind, info.FormatVersion,
            info.SimulationInstant, info.SavedAtUtc, payloadJson,
            gameVersion, universeContext, integrityStatus, info.SlotId, info.Name));
    }

    private Result<IReadOnlyList<SnapshotInfo>> List(SessionId? sessionId, SaveSlotId slotId)
    {
        if (!_initialized)
            return Result<IReadOnlyList<SnapshotInfo>>.Failure(NotInitialized());
        if (sessionId is { } requested && requested.IsEmpty)
            return Result<IReadOnlyList<SnapshotInfo>>.Failure(Failure(
                "persistence.invalid_session_id",
                "A non-empty session ID is required when a session is specified."));
        if (slotId.IsEmpty)
            return Result<IReadOnlyList<SnapshotInfo>>.Failure(Failure(
                "persistence.invalid_slot_id", "A non-empty save slot ID is required."));

        using var connection = OpenConnection();
        using var command = CreateCommand(connection,
            """
            SELECT SnapshotId, SessionId, Kind, FormatVersion, SimulationTicks, SavedAtUtc, SlotId,
                   typeof(SnapshotId), typeof(SessionId), typeof(Kind), typeof(FormatVersion),
                   typeof(SimulationTicks), typeof(SavedAtUtc), typeof(SlotId),
                   SaveName, typeof(SaveName)
            FROM SessionSnapshots
            WHERE SlotId = $slotId AND ($sessionId IS NULL OR SessionId = $sessionId)
            ORDER BY Sequence DESC;
            """,
            ("$slotId", slotId.Value),
            ("$sessionId", sessionId is { } id ? ToText(id.Value) : DBNull.Value));
        using var reader = command.ExecuteReader();

        var snapshots = new List<SnapshotInfo>();
        while (reader.Read())
        {
            EnsureSqliteStorageClasses(reader, typeOffset: 7, hasTextColumns: false);
            EnsureSaveNameStorageClass(reader, valueOrdinal: 14, typeOrdinal: 15);
            snapshots.Add(ReadInfo(reader, saveNameOrdinal: 14));
        }

        return Result<IReadOnlyList<SnapshotInfo>>.Success(snapshots.AsReadOnly());
    }

    private static SnapshotInfo ReadInfo(SqliteDataReader reader, int saveNameOrdinal)
    {
        var kindName = ReadText(reader, 2);
        if (!Enum.TryParse<SnapshotKind>(kindName, out var kind) || !Enum.IsDefined(kind))
            throw new FormatException($"Unknown snapshot kind '{kindName}'.");

        var slotName = ReadText(reader, 6);
        if (!SaveSlotId.TryParse(slotName, out var slotId))
            throw new FormatException($"Unknown save slot '{slotName}'.");

        return new SnapshotInfo(
            new SnapshotId(Guid.ParseExact(ReadText(reader, 0), "D")),
            new SessionId(Guid.ParseExact(ReadText(reader, 1), "D")),
            kind,
            ReadInt32(reader, 3),
            new SimulationInstant(ReadInt64(reader, 4)),
            DateTimeOffset.Parse(ReadText(reader, 5), CultureInfo.InvariantCulture, DateTimeStyles.None),
            slotId,
            ReadSaveName(reader, saveNameOrdinal));
    }

    private static SaveName? ReadSaveName(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
            return null;
        var value = ReadText(reader, ordinal);
        if (!SaveName.TryParse(value, out var name))
            throw new FormatException($"Invalid save name at column {ordinal}.");
        return name;
    }

    private static void EnsureSaveNameStorageClass(
        SqliteDataReader reader,
        int valueOrdinal,
        int typeOrdinal)
    {
        var expected = reader.IsDBNull(valueOrdinal) ? "null" : "text";
        var actual = reader.GetString(typeOrdinal);
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new FormatException(
                $"Column SaveName has SQLite storage class '{actual}', expected '{expected}'.");
        }
    }

    // SQLite affinity can coerce a wrong storage class (for example an integer into
    // TEXT or a non-numeric string into INTEGER). Ask SQLite itself for typeof(),
    // so the persisted contract is enforced without relying on provider coercions.
    private static void EnsureSqliteStorageClasses(
        SqliteDataReader reader, int typeOffset, bool hasTextColumns = true)
    {
        var columnCount = hasTextColumns ? 11 : 7;
        for (var column = 0; column < columnCount; column++)
        {
            var expected = column is 3 or 4
                ? "integer"
                : hasTextColumns && column == 9 && reader.IsDBNull(9) ? "null" : "text";
            var actual = reader.GetString(typeOffset + column);
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
                throw new FormatException(
                    $"Column {reader.GetName(column)} has SQLite storage class '{actual}', expected '{expected}'.");
        }
    }

    private static string ReadText(SqliteDataReader reader, int ordinal)
        => reader.GetString(ordinal);

    private static int ReadInt32(SqliteDataReader reader, int ordinal)
        => reader.GetInt32(ordinal);

    private static long ReadInt64(SqliteDataReader reader, int ordinal)
        => reader.GetInt64(ordinal);

    /// <summary>
    /// Reads the whole payload without building the document, which would need several
    /// times its size in memory.
    /// </summary>
    /// <returns>Null for a valid JSON object, otherwise what is wrong.</returns>
    private static string? FindPayloadError(string payloadJson)
    {
        try
        {
            var reader = new Utf8JsonReader(StrictUtf8.GetBytes(payloadJson));
            reader.Read();
            if (reader.TokenType != JsonTokenType.StartObject)
                return "The snapshot payload must be a JSON object.";

            while (reader.Read())
            {
            }

            return null;
        }
        catch (Exception exception) when (exception is JsonException or EncoderFallbackException)
        {
            return $"The snapshot payload is not valid JSON: {exception.Message}";
        }
    }

    private static void TryDeleteBackupFiles(string path)
    {
        foreach (var candidate in new[] { path, path + "-wal", path + "-shm", path + "-journal" })
        {
            try
            {
                if (File.Exists(candidate))
                    File.Delete(candidate);
            }
            catch (IOException)
            {
                // Preserve the original backup result; a later cleanup can remove
                // a temporary file that the operating system still has open.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static int ReadDatabaseVersion(SqliteConnection connection)
    {
        using var command = CreateCommand(connection, "PRAGMA user_version;");
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static int Execute(
        SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = CreateCommand(connection, sql, parameters);
        return command.ExecuteNonQuery();
    }

    // The command joins the transaction in progress on the connection, if any.
    private static SqliteCommand CreateCommand(
        SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);

        return command;
    }

    private static string ToText(Guid id) => id.ToString("D");

    private static Error NotInitialized()
        => Failure("persistence.not_initialized", "Initialize the snapshot store before using it.");

    private static Error UnsupportedFormat(int formatVersion)
        => Failure("persistence.unsupported_snapshot_version",
            $"Snapshot format {formatVersion} is not supported.");

    private static Error Failure(string code, string message)
        => new(code, message, ErrorSeverity.Error);
}
