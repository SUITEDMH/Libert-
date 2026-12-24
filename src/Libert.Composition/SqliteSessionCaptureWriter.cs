using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Sessions;

namespace Libert.Composition;

/// <summary>
/// Composition adapter: writes a session capture through the SQLite snapshot
/// store. Simulation knows only <see cref="ISessionCaptureWriter" /> and
/// Persistence knows only <see cref="SessionSnapshot" />; this project is the
/// first one to know both, which keeps the two libraries independent.
/// The payload is the full capture (see <see cref="SessionCapturePayload" />),
/// so a save written this way can restore a game — that is what
/// <see cref="SqliteSessionLoader" /> reads back.
/// </summary>
public sealed class SqliteSessionCaptureWriter : ISessionCaptureWriter
{
    private readonly SqliteSessionSnapshotStore _store;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly string _gameVersion;
    private readonly string? _universeContext;

    /// <param name="gameVersion">Version of the game writing the saves, non-empty
    /// (ARCH-001 §12). Defaults to "unknown" for prototypes: a production host
    /// passes its own version.</param>
    /// <param name="universeContext">Universe and era of the saves, null until those systems exist.</param>
    public SqliteSessionCaptureWriter(
        SqliteSessionSnapshotStore store,
        Func<DateTimeOffset>? utcNow = null,
        string gameVersion = "unknown",
        string? universeContext = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        ArgumentException.ThrowIfNullOrWhiteSpace(gameVersion);
        if (universeContext is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(universeContext);

        _gameVersion = gameVersion;
        _universeContext = universeContext;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public ValueTask<Result> WriteAsync(
        SessionCapture capture,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(capture);

        if (!Enum.IsDefined(capture.Kind) || !Enum.IsDefined(capture.State)
            || capture.SessionId.IsEmpty || capture.Instant.Ticks < 0
            || capture.Step.Ticks <= 0 || capture.Speed.Factor < 0m
            || capture.PendingDuration.Ticks < 0
            || capture.PendingFractionalTicks < 0m || capture.PendingFractionalTicks >= 1m
            || capture.LastCompletedTickIndex < 0
            || capture.Systems.IsDefault)
        {
            return ValueTask.FromResult(Result.Failure(new Error(
                "composition.invalid_capture",
                "The session capture cannot be stored.", ErrorSeverity.Error)));
        }

        var seenSystems = new HashSet<ContentId>();
        foreach (var system in capture.Systems)
        {
            if (!ContentId.TryParse(system.SystemId.Value, out _)
                || !seenSystems.Add(system.SystemId)
                || system.ContractVersion <= 0
                || (system.State is not null && string.IsNullOrWhiteSpace(system.State))
                || system.NextDue is { Ticks: < 0 }
                || system.HandledUntil is { Ticks: < 0 })
            {
                return ValueTask.FromResult(Result.Failure(new Error(
                    "composition.invalid_capture",
                    "The session capture cannot be stored.", ErrorSeverity.Error)));
            }
        }

        if (capture.Randomness is { } randomness)
        {
            var seenStreams = new HashSet<ContentId>();
            foreach (var stream in randomness.Streams)
            {
                if (!ContentId.TryParse(stream.StreamId.Value, out _)
                    || !seenStreams.Add(stream.StreamId)
                    || string.IsNullOrWhiteSpace(stream.Algorithm)
                    || stream.AlgorithmVersion <= 0)
                {
                    return ValueTask.FromResult(Result.Failure(new Error(
                        "composition.invalid_capture",
                        "The session capture cannot be stored.", ErrorSeverity.Error)));
                }
            }
        }

        var snapshot = new SessionSnapshot(
            SnapshotId.New(),
            capture.SessionId,
            capture.Kind,
            SessionSnapshot.CurrentFormatVersion,
            capture.Instant,
            _utcNow(),
            SessionCapturePayload.ToJson(capture),
            _gameVersion,
            _universeContext,
            SessionSnapshot.IntegrityStatusComplete);
        return _store.SaveAsync(snapshot, cancellationToken);
    }

    /// <summary>
    /// Reads the capture a snapshot was written from, checking that the
    /// payload agrees with the snapshot metadata stored beside it.
    /// </summary>
    public static Result<SessionCapture> ReadCapture(SessionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.FormatVersion != SessionSnapshot.CurrentFormatVersion)
        {
            return Result<SessionCapture>.Failure(new Error(
                "composition.unsupported_snapshot_version",
                $"Snapshot format {snapshot.FormatVersion} is not supported.",
                ErrorSeverity.Error));
        }

        var captureResult = SessionCapturePayload.FromJson(snapshot.PayloadJson);
        if (captureResult.IsFailure)
            return captureResult;

        var capture = captureResult.Value;
        if (capture.SessionId != snapshot.SessionId || capture.Kind != snapshot.Kind
            || capture.Instant != snapshot.SimulationInstant)
        {
            return Result<SessionCapture>.Failure(new Error(
                "composition.capture_mismatch",
                "The capture payload does not match the snapshot metadata.",
                ErrorSeverity.Error));
        }

        return captureResult;
    }
}
