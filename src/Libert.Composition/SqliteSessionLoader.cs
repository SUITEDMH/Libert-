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

    /// <summary>Reads one snapshot by its stable identifier.</summary>
    public ValueTask<Result<SessionSnapshot>> LoadSnapshotAsync(
        SnapshotId snapshotId, CancellationToken cancellationToken = default)
        => LoadSnapshotCoreAsync(snapshotId, null, cancellationToken);

    /// <summary>Reads one snapshot only when it belongs to the given slot.</summary>
    public ValueTask<Result<SessionSnapshot>> LoadSnapshotAsync(
        SnapshotId snapshotId,
        SaveSlotId slotId,
        CancellationToken cancellationToken = default)
        => LoadSnapshotCoreAsync(snapshotId, slotId, cancellationToken);

    private async ValueTask<Result<SessionSnapshot>> LoadSnapshotCoreAsync(
        SnapshotId snapshotId,
        SaveSlotId? slotId,
        CancellationToken cancellationToken)
    {
        var snapshot = slotId is { } slot
            ? await _store.LoadAsync(snapshotId, slot, cancellationToken).ConfigureAwait(false)
            : await _store.LoadAsync(snapshotId, cancellationToken).ConfigureAwait(false);
        if (snapshot.IsFailure)
            return Result<SessionSnapshot>.Failure(snapshot.Error!);
        if (snapshot.Value is null)
            return Result<SessionSnapshot>.Failure(new Error(
                "composition.no_snapshot",
                slotId is null
                    ? "This snapshot does not exist."
                    : "This snapshot does not exist in the requested slot.",
                ErrorSeverity.Error));
        return Result<SessionSnapshot>.Success(snapshot.Value);
    }

    /// <summary>Reads the latest snapshot of the legacy default slot.</summary>
    public ValueTask<Result<SessionSnapshot>> LoadLatestSnapshotAsync(
        SessionId sessionId, CancellationToken cancellationToken = default)
        => LoadLatestSnapshotAsync(sessionId, SaveSlotId.Default, cancellationToken);

    /// <summary>Reads the latest snapshot of a session in one explicit slot.</summary>
    public async ValueTask<Result<SessionSnapshot>> LoadLatestSnapshotAsync(
        SessionId sessionId,
        SaveSlotId slotId,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await _store
            .LoadLatestAsync(sessionId, slotId, cancellationToken).ConfigureAwait(false);
        if (snapshot.IsFailure)
            return Result<SessionSnapshot>.Failure(snapshot.Error!);
        if (snapshot.Value is null)
            return Result<SessionSnapshot>.Failure(new Error(
                "composition.no_snapshot",
                "This session has never been saved in this slot.",
                ErrorSeverity.Error));
        return Result<SessionSnapshot>.Success(snapshot.Value);
    }

    /// <summary>
    /// Reads the latest capture of a session in the legacy default slot, whatever its kind.
    /// </summary>
    public ValueTask<Result<SessionCapture>> LoadLatestAsync(
        SessionId sessionId, CancellationToken cancellationToken = default)
        => LoadLatestAsync(sessionId, SaveSlotId.Default, cancellationToken);

    /// <summary>Reads the latest capture of a session in one explicit slot.</summary>
    public async ValueTask<Result<SessionCapture>> LoadLatestAsync(
        SessionId sessionId,
        SaveSlotId slotId,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await LoadLatestSnapshotAsync(sessionId, slotId, cancellationToken)
            .ConfigureAwait(false);
        if (snapshot.IsFailure)
            return Result<SessionCapture>.Failure(snapshot.Error!);
        return SqliteSessionCaptureWriter.ReadCapture(snapshot.Value);
    }

    /// <summary>
    /// Restores the latest save of the coordinator's own session in the legacy default slot.
    /// </summary>
    public ValueTask<Result> RestoreLatestAsync(
        SessionCoordinator session,
        CancellationToken cancellationToken = default)
        => RestoreLatestAsync(session, SaveSlotId.Default, cancellationToken);

    /// <summary>
    /// Restores the latest save of the coordinator's own session in one explicit slot.
    /// The coordinator must still be Created; it applies the capture itself and ends Running.
    /// </summary>
    public async ValueTask<Result> RestoreLatestAsync(
        SessionCoordinator session,
        SaveSlotId slotId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var capture = await LoadLatestAsync(session.Id, slotId, cancellationToken)
            .ConfigureAwait(false);
        if (capture.IsFailure)
            return Result.Failure(capture.Error!);
        return await session
            .InitializeRestoredAsync(capture.Value, cancellationToken)
            .ConfigureAwait(false);
    }
}
