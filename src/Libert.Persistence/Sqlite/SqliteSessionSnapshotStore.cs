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
public sealed class SqliteSessionSnapshotStore : IAsyncDisposable
{
    public const int CurrentDatabaseVersion = 3;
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
        """
    ];

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly string _connectionString;
    private readonly int _automaticSnapshotsToKeep;

    // Protects the two fields below as well as the database.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _initialized;
    private bool _closed;

    /// <param name="databasePath">Database file, created if it does not exist.</param>
    /// <param name="automaticSnapshotsToKeep">
    /// Number of automatic saves kept for each session. Saving a new one deletes the
    /// oldest ones beyond it. Manual and decisive saves are not concerned.
    /// </param>
    public SqliteSessionSnapshotStore(
        string databasePath,
        int automaticSnapshotsToKeep = DefaultAutomaticSnapshotsToKeep)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(automaticSnapshotsToKeep);

        var fullPath = Path.GetFullPath(databasePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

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

    /// <summary>Opens the database and brings its schema up to date.</summary>
    public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken = default)
        => RunAsync(Initialize, Result.Failure,
            "persistence.database_initialize_failed", cancellationToken);

    /// <summary>
    /// Adds a save. When the call is cancelled or fails, nothing has been written.
    /// </summary>
    public ValueTask<Result> SaveAsync(
        SessionSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return RunAsync(() => Save(snapshot, cancellationToken), Result.Failure,
            "persistence.snapshot_save_failed", cancellationToken);
    }

    /// <summary>Reads one save. Succeeds with null when it does not exist.</summary>
    public ValueTask<Result<SessionSnapshot?>> LoadAsync(
        SnapshotId snapshotId,
        CancellationToken cancellationToken = default)
        => RunAsync(
            () => snapshotId.IsEmpty
                ? Result<SessionSnapshot?>.Failure(Failure("persistence.invalid_snapshot_id",
                    "A non-empty snapshot ID is required."))
                : Load("SnapshotId = $id", snapshotId.Value),
            Result<SessionSnapshot?>.Failure,
            "persistence.snapshot_load_failed", cancellationToken);

    /// <summary>
    /// Reads the last save of a session, whatever its kind. Succeeds with null when
    /// the session has none.
    /// </summary>
    public ValueTask<Result<SessionSnapshot?>> LoadLatestAsync(
        SessionId sessionId,
        CancellationToken cancellationToken = default)
        => RunAsync(
            () => sessionId.IsEmpty
                ? Result<SessionSnapshot?>.Failure(Failure("persistence.invalid_session_id",
                    "A non-empty session ID is required."))
                : Load("SessionId = $id", sessionId.Value),
            Result<SessionSnapshot?>.Failure,
            "persistence.snapshot_load_failed", cancellationToken);

    /// <summary>
    /// Describes the saves of one session, or of all of them, from the latest to the oldest.
    /// </summary>
    public ValueTask<Result<IReadOnlyList<SnapshotInfo>>> ListAsync(
        SessionId? sessionId = null,
        CancellationToken cancellationToken = default)
        => RunAsync(() => List(sessionId), Result<IReadOnlyList<SnapshotInfo>>.Failure,
            "persistence.snapshot_list_failed", cancellationToken);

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

    private Result Initialize()
    {
        if (_initialized)
            return Result.Success();

        using var connection = OpenConnection();
        var version = ReadDatabaseVersion(connection);
        if (version < CurrentDatabaseVersion)
            version = Migrate(connection);

        // A database that is too recent must stay exactly as it is.
        if (version > CurrentDatabaseVersion)
            return Result.Failure(Failure("persistence.database_version_newer",
                $"Database version {version} is newer than supported version {CurrentDatabaseVersion}."));

        Execute(connection, "PRAGMA journal_mode = WAL;");
        _initialized = true;
        return Result.Success();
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
                 PayloadJson, GameVersion, UniverseContext, IntegrityStatus)
            VALUES
                ($snapshotId, $sessionId, $kind, $formatVersion, $simulationTicks, $savedAtUtc,
                 $payloadJson, $gameVersion, $universeContext, $integrityStatus);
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
            ("$integrityStatus", snapshot.IntegrityStatus));

        if (snapshot.Kind == SnapshotKind.Automatic)
            Execute(connection,
                """
                DELETE FROM SessionSnapshots
                WHERE SessionId = $sessionId AND Kind = $kind AND Sequence NOT IN (
                    SELECT Sequence FROM SessionSnapshots
                    WHERE SessionId = $sessionId AND Kind = $kind
                    ORDER BY Sequence DESC
                    LIMIT $kept);
                """,
                ("$sessionId", ToText(snapshot.SessionId.Value)),
                ("$kind", nameof(SnapshotKind.Automatic)),
                ("$kept", _automaticSnapshotsToKeep));

        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return Result.Success();
    }

    private Result<SessionSnapshot?> Load(string condition, Guid id)
    {
        if (!_initialized)
            return Result<SessionSnapshot?>.Failure(NotInitialized());

        using var connection = OpenConnection();
        using var command = CreateCommand(connection,
            $"""
            SELECT SnapshotId, SessionId, Kind, FormatVersion, SimulationTicks, SavedAtUtc,
                   PayloadJson, GameVersion, UniverseContext, IntegrityStatus
            FROM SessionSnapshots
            WHERE {condition}
            ORDER BY Sequence DESC
            LIMIT 1;
            """,
            ("$id", ToText(id)));
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return Result<SessionSnapshot?>.Success(null);

        var info = ReadInfo(reader);
        if (info.FormatVersion != SessionSnapshot.CurrentFormatVersion)
            return Result<SessionSnapshot?>.Failure(UnsupportedFormat(info.FormatVersion));

        var integrityStatus = reader.GetString(9);
        if (integrityStatus is not (SessionSnapshot.IntegrityStatusComplete
            or SessionSnapshot.IntegrityStatusLegacy))
            return Result<SessionSnapshot?>.Failure(Failure(
                "persistence.unknown_integrity_status",
                $"Unknown integrity status '{integrityStatus}'."));

        var payloadJson = reader.GetString(6);
        if (FindPayloadError(payloadJson) is { } payloadError)
            return Result<SessionSnapshot?>.Failure(
                Failure("persistence.snapshot_load_failed", payloadError));

        var gameVersion = reader.GetString(7);
        if (string.IsNullOrWhiteSpace(gameVersion))
            return Result<SessionSnapshot?>.Failure(Failure(
                "persistence.invalid_game_version",
                "The snapshot has no game version."));

        string? universeContext = reader.IsDBNull(8) ? null : reader.GetString(8);

        return Result<SessionSnapshot?>.Success(new SessionSnapshot(
            info.Id, info.SessionId, info.Kind, info.FormatVersion,
            info.SimulationInstant, info.SavedAtUtc, payloadJson,
            gameVersion, universeContext, integrityStatus));
    }

    private Result<IReadOnlyList<SnapshotInfo>> List(SessionId? sessionId)
    {
        if (!_initialized)
            return Result<IReadOnlyList<SnapshotInfo>>.Failure(NotInitialized());

        using var connection = OpenConnection();
        using var command = CreateCommand(connection,
            """
            SELECT SnapshotId, SessionId, Kind, FormatVersion, SimulationTicks, SavedAtUtc
            FROM SessionSnapshots
            WHERE $sessionId IS NULL OR SessionId = $sessionId
            ORDER BY Sequence DESC;
            """,
            ("$sessionId", sessionId is { } id ? ToText(id.Value) : DBNull.Value));
        using var reader = command.ExecuteReader();

        var snapshots = new List<SnapshotInfo>();
        while (reader.Read())
            snapshots.Add(ReadInfo(reader));

        return Result<IReadOnlyList<SnapshotInfo>>.Success(snapshots.AsReadOnly());
    }

    private static SnapshotInfo ReadInfo(SqliteDataReader reader)
    {
        var kindName = reader.GetString(2);
        if (!Enum.TryParse<SnapshotKind>(kindName, out var kind) || !Enum.IsDefined(kind))
            throw new FormatException($"Unknown snapshot kind '{kindName}'.");

        return new SnapshotInfo(
            new SnapshotId(Guid.ParseExact(reader.GetString(0), "D")),
            new SessionId(Guid.ParseExact(reader.GetString(1), "D")),
            kind,
            reader.GetInt32(3),
            new SimulationInstant(reader.GetInt64(4)),
            DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.None));
    }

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

    private static void Execute(
        SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = CreateCommand(connection, sql, parameters);
        command.ExecuteNonQuery();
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
