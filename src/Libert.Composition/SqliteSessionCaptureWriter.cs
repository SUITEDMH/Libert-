using System.Collections.Immutable;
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
public sealed class SqliteSessionCaptureWriter : INamedSessionCaptureWriter
{
    /// <summary>Metadata used by prototype saves that have no production version.</summary>
    public const string PrototypeGameVersion = "unknown";

    /// <summary>Game version written by the production save configuration.</summary>
    public const string ProductionGameVersion = "0.1.0";

    private readonly SqliteSessionSnapshotStore _store;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly string _gameVersion;
    private readonly string? _universeContext;
    private readonly ImmutableDictionary<ContentId, int>? _contentVersions;
    private readonly SaveSlotId _saveSlotId;

    /// <param name="gameVersion">Version of the game writing the saves, non-empty
    /// (ARCH-001 §12). Defaults to <see cref="PrototypeGameVersion"/> for prototypes;
    /// a production host passes <see cref="ProductionGameVersion"/>.</param>
    /// <param name="universeContext">Universe and era of the saves, or null for an unlabelled snapshot.</param>
    /// <param name="saveSlotId">Player slot receiving the snapshots; defaults to the legacy default slot.</param>
    public SqliteSessionCaptureWriter(
        SqliteSessionSnapshotStore store,
        Func<DateTimeOffset>? utcNow = null,
        string gameVersion = PrototypeGameVersion,
        string? universeContext = null,
        IReadOnlyDictionary<ContentId, int>? contentVersions = null,
        SaveSlotId? saveSlotId = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        ArgumentException.ThrowIfNullOrWhiteSpace(gameVersion);
        if (universeContext is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(universeContext);

        _gameVersion = gameVersion;
        _universeContext = universeContext;
        _contentVersions = contentVersions is null
            ? null
            : contentVersions.ToImmutableDictionary(pair => pair.Key, pair => pair.Value);
        _saveSlotId = saveSlotId ?? SaveSlotId.Default;
        if (_saveSlotId.IsEmpty)
            throw new ArgumentException("A non-empty save slot ID is required.", nameof(saveSlotId));
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public ValueTask<Result> WriteAsync(
        SessionCapture capture,
        CancellationToken cancellationToken = default)
        => WriteCoreAsync(capture, saveName: null, cancellationToken);

    public ValueTask<Result> WriteAsync(
        SessionCapture capture,
        string saveName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(saveName);
        return WriteCoreAsync(capture, saveName, cancellationToken);
    }

    private ValueTask<Result> WriteCoreAsync(
        SessionCapture capture,
        string? saveName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(capture);

        SaveName? name = null;
        if (saveName is not null)
        {
            if (!SaveName.TryParse(saveName, out var parsedName))
            {
                return ValueTask.FromResult(Result.Failure(new Error(
                    "persistence.invalid_save_name",
                    "The save name must be non-empty, at most 64 characters, and contain no control characters.",
                    ErrorSeverity.Error)));
            }
            name = parsedName;
        }

        if (!Enum.IsDefined(capture.Kind) || !Enum.IsDefined(capture.State)
            || capture.SessionId.IsEmpty || capture.Instant.Ticks < 0
            || capture.Step.Ticks <= 0 || capture.Speed.Factor < 0m
            || capture.PendingDuration.Ticks < 0
            || capture.PendingFractionalTicks < 0m || capture.PendingFractionalTicks >= 1m
            || capture.PendingDuration.Ticks + capture.PendingFractionalTicks
                > long.MaxValue - capture.Instant.Ticks
            || capture.LastCompletedTickIndex < 0
            || capture.LastCompletedTickIndex == long.MaxValue
            || capture.Systems.IsDefault
            || (capture.Randomness is not null && capture.Randomness.Streams.IsDefault))
        {
            return ValueTask.FromResult(Result.Failure(new Error(
                "composition.invalid_capture",
                "The session capture cannot be stored.", ErrorSeverity.Error)));
        }

        var seenSystems = new HashSet<ContentId>();
        foreach (var system in capture.Systems)
        {
            if (system is null
                || !ContentId.TryParse(system.SystemId.Value, out _)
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
                if (stream is null
                    || !ContentId.TryParse(stream.StreamId.Value, out _)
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

        var captureToWrite = capture;
        if (_contentVersions is not null)
        {
            if (capture.ContentVersions is { } existing
                && !SameContentVersions(existing, _contentVersions))
            {
                return ValueTask.FromResult(Result.Failure(new Error(
                    "composition.capture_mismatch",
                    "The capture and writer declare different content versions.",
                    ErrorSeverity.Error)));
            }
            captureToWrite = capture with { ContentVersions = _contentVersions };
        }

        if (captureToWrite.ContentVersions is { } versions
            && !AreValidContentVersions(versions))
        {
            return ValueTask.FromResult(Result.Failure(new Error(
                "composition.invalid_capture",
                "The session capture contains invalid content versions.",
                ErrorSeverity.Error)));
        }

        var snapshot = new SessionSnapshot(
            SnapshotId.New(),
            capture.SessionId,
            capture.Kind,
            SessionSnapshot.CurrentFormatVersion,
            capture.Instant,
            _utcNow(),
            SessionCapturePayload.ToJson(captureToWrite),
            _gameVersion,
            _universeContext,
            SessionSnapshot.IntegrityStatusComplete,
            _saveSlotId,
            name);
        return _store.SaveAsync(snapshot, cancellationToken);
    }

    private static bool SameContentVersions(
        ImmutableDictionary<ContentId, int> left,
        ImmutableDictionary<ContentId, int> right)
        => left.Count == right.Count && left.All(pair =>
            right.TryGetValue(pair.Key, out var version) && version == pair.Value);

    private static bool AreValidContentVersions(
        ImmutableDictionary<ContentId, int> versions)
        => versions.All(pair =>
            ContentId.TryParse(pair.Key.Value, out _) && pair.Value > 0);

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
