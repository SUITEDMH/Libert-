using System.Globalization;
using System.Text.Json;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Persistence.Snapshots;
using Microsoft.Data.Sqlite;

namespace Libert.Persistence.Sqlite;

/// <summary>
/// SQLite-backed, transactional storage for versioned session snapshots.
/// Each operation opens its own connection; one store instance serializes operations.
/// </summary>
public sealed class SqliteSessionSnapshotStore : IAsyncDisposable
{
    public const int CurrentDatabaseVersion = 1;

    private readonly string _connectionString;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _initialized;
    private bool _disposed;

    public SqliteSessionSnapshotStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var fullPath = Path.GetFullPath(databasePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true
        }.ToString();
    }

    public async ValueTask<Result> InitializeAsync(
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
                return Result.Success();

            await using var connection = await OpenConnectionAsync(cancellationToken)
                .ConfigureAwait(false);
            await ExecuteNonQueryAsync(connection, null,
                "PRAGMA journal_mode = WAL;", cancellationToken).ConfigureAwait(false);

            var version = await ReadDatabaseVersionAsync(connection, cancellationToken)
                .ConfigureAwait(false);

            if (version > CurrentDatabaseVersion)
                return Failure("persistence.database_version_newer",
                    $"Database version {version} is newer than supported version {CurrentDatabaseVersion}.");

            if (version == 0)
            {
                await using var transaction = connection.BeginTransaction();
                await ExecuteNonQueryAsync(connection, transaction,
                    """
                    CREATE TABLE SessionSnapshots (
                        SessionId TEXT NOT NULL PRIMARY KEY,
                        FormatVersion INTEGER NOT NULL CHECK (FormatVersion > 0),
                        SimulationTicks INTEGER NOT NULL CHECK (SimulationTicks >= 0),
                        SavedAtUtc TEXT NOT NULL,
                        PayloadJson TEXT NOT NULL
                    );
                    """, cancellationToken).ConfigureAwait(false);
                await ExecuteNonQueryAsync(connection, transaction,
                    $"PRAGMA user_version = {CurrentDatabaseVersion};", cancellationToken)
                    .ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            _initialized = true;
            return Result.Success();
        }
        catch (SqliteException exception)
        {
            return Failure("persistence.database_initialize_failed", exception.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask<Result> SaveAsync(
        SessionSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (snapshot.FormatVersion != SessionSnapshot.CurrentFormatVersion)
            return Failure("persistence.unsupported_snapshot_version",
                $"Snapshot format {snapshot.FormatVersion} is not supported for writing.");

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_initialized)
                return Failure("persistence.not_initialized",
                    "Initialize the snapshot store before saving.");

            await using var connection = await OpenConnectionAsync(cancellationToken)
                .ConfigureAwait(false);
            await using var transaction = connection.BeginTransaction();

            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO SessionSnapshots
                    (SessionId, FormatVersion, SimulationTicks, SavedAtUtc, PayloadJson)
                VALUES
                    ($sessionId, $formatVersion, $simulationTicks, $savedAtUtc, $payloadJson)
                ON CONFLICT(SessionId) DO UPDATE SET
                    FormatVersion = excluded.FormatVersion,
                    SimulationTicks = excluded.SimulationTicks,
                    SavedAtUtc = excluded.SavedAtUtc,
                    PayloadJson = excluded.PayloadJson;
                """;
            command.Parameters.AddWithValue("$sessionId", snapshot.SessionId.Value.ToString("D"));
            command.Parameters.AddWithValue("$formatVersion", snapshot.FormatVersion);
            command.Parameters.AddWithValue("$simulationTicks", snapshot.SimulationInstant.Ticks);
            command.Parameters.AddWithValue("$savedAtUtc",
                snapshot.SavedAtUtc.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$payloadJson", snapshot.PayloadJson);

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return Result.Success();
        }
        catch (SqliteException exception)
        {
            return Failure("persistence.snapshot_save_failed", exception.Message);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask<Result<SessionSnapshot?>> LoadAsync(
        SessionId sessionId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (sessionId.IsEmpty)
            return Result<SessionSnapshot?>.Failure(new Error(
                "persistence.invalid_session_id",
                "A non-empty session ID is required.", ErrorSeverity.Error));

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_initialized)
                return Result<SessionSnapshot?>.Failure(new Error(
                    "persistence.not_initialized",
                    "Initialize the snapshot store before loading.", ErrorSeverity.Error));

            await using var connection = await OpenConnectionAsync(cancellationToken)
                .ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                SELECT FormatVersion, SimulationTicks, SavedAtUtc, PayloadJson
                FROM SessionSnapshots
                WHERE SessionId = $sessionId;
                """;
            command.Parameters.AddWithValue("$sessionId", sessionId.Value.ToString("D"));

            await using var reader = await command.ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                return Result<SessionSnapshot?>.Success(null);

            var formatVersion = reader.GetInt32(0);
            if (formatVersion != SessionSnapshot.CurrentFormatVersion)
                return Result<SessionSnapshot?>.Failure(new Error(
                    "persistence.unsupported_snapshot_version",
                    $"Snapshot format {formatVersion} is not supported.",
                    ErrorSeverity.Error));

            var ticks = reader.GetInt64(1);
            var savedAtUtc = DateTimeOffset.Parse(
                reader.GetString(2), CultureInfo.InvariantCulture,
                DateTimeStyles.None);
            var payloadJson = reader.GetString(3);

            var snapshot = new SessionSnapshot(
                sessionId, formatVersion, new SimulationInstant(ticks),
                savedAtUtc, payloadJson);
            return Result<SessionSnapshot?>.Success(snapshot);
        }
        catch (Exception exception) when (
            exception is SqliteException or JsonException or FormatException
                or ArgumentException or OverflowException)
        {
            return Result<SessionSnapshot?>.Failure(new Error(
                "persistence.snapshot_load_failed",
                exception.Message, ErrorSeverity.Error));
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<SqliteConnection> OpenConnectionAsync(
        CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteNonQueryAsync(connection, null,
                "PRAGMA foreign_keys = ON;", cancellationToken).ConfigureAwait(false);
            await ExecuteNonQueryAsync(connection, null,
                "PRAGMA busy_timeout = 5000;", cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<int> ReadDatabaseVersionAsync(
        SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteNonQueryAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _disposed = true;
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }
}
