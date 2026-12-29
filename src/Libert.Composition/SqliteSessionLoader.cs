using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Sessions;

namespace Libert.Composition;

/// <summary>
/// Composition service: reads the latest save of a session back from disk and
/// hands it to a session coordinator. It is the counterpart of
/// <see cref="SqliteSessionCaptureWriter" /> — the writer puts a capture
/// away, the loader brings it home. Simulation never sees the store and
/// Persistence never sees the coordinator; this project joins the two, which
/// is exactly what it is for.
/// </summary>
public sealed class SqliteSessionLoader
{
    private readonly SqliteSessionSnapshotStore _store;

    public SqliteSessionLoader(SqliteSessionSnapshotStore store)
        => _store = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>Reads the latest snapshot once, including its universe metadata.</summary>
    public async ValueTask<Result<SessionSnapshot>> LoadLatestSnapshotAsync(
        SessionId sessionId, CancellationToken cancellationToken = default)
    {
        var snapshot = await _store
            .LoadLatestAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (snapshot.IsFailure)
            return Result<SessionSnapshot>.Failure(snapshot.Error!);
        if (snapshot.Value is null)
            return Result<SessionSnapshot>.Failure(new Error(
                "composition.no_snapshot",
                "This session has never been saved.",
                ErrorSeverity.Error));
        return Result<SessionSnapshot>.Success(snapshot.Value);
    }

    /// <summary>
    /// Reads the latest capture of a session, whatever its kind. Fails with
    /// composition.no_snapshot when the session was never saved, and with the
    /// payload, version or mismatch codes when the snapshot on disk is not a
    /// capture this build can restore.
    /// </summary>
    public async ValueTask<Result<SessionCapture>> LoadLatestAsync(
        SessionId sessionId, CancellationToken cancellationToken = default)
    {
        var snapshot = await LoadLatestSnapshotAsync(sessionId, cancellationToken)
            .ConfigureAwait(false);
        if (snapshot.IsFailure)
            return Result<SessionCapture>.Failure(snapshot.Error!);
        return SqliteSessionCaptureWriter.ReadCapture(snapshot.Value);
    }

    /// <summary>
    /// Restores the latest save of the coordinator's own session into it. The
    /// coordinator must still be Created; it applies the capture itself —
    /// state, schedules, randomness — and ends Paused. The capture is loaded
    /// under <see cref="SessionCoordinator.Id" />, so a payload saved under
    /// another session id can never reach it.
    /// </summary>
    public async ValueTask<Result> RestoreLatestAsync(
        SessionCoordinator session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var capture = await LoadLatestAsync(session.Id, cancellationToken)
            .ConfigureAwait(false);
        if (capture.IsFailure)
            return Result.Failure(capture.Error!);
        return await session
            .InitializeRestoredAsync(capture.Value, cancellationToken)
            .ConfigureAwait(false);
    }
}
