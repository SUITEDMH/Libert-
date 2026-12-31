using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Threading;
using Libert.World;

namespace Libert.Composition;

public sealed partial class DynamicRegionStreamer
{
    private DynamicRegionPreparationService? _preparation;
    private BackgroundWork<Result<DynamicRegionPreparedUpdate>>? _pendingPreparation;
    private DynamicRegionPreparationRequest? _lastScheduledPreparation;
    private long _preparationGeneration;

    // Diagnostics for composition tests and host diagnostics; never read by a worker.
    internal int LastPreparedApplicationThreadId { get; private set; }

    internal Task? PendingPreparationCompletion => _pendingPreparation?.Completion;

    /// <summary>
    /// Applies a completed preparation when it is still current. Otherwise the
    /// ordinary synchronous update remains the correctness fallback.
    /// </summary>
    private Result<DynamicRegionUpdate> Update(
        EntityId? focusId, WorldPosition? focusPoint,
        bool includeFocusLocation = true)
    {
        if (_preparation is null)
            return UpdateSynchronous(focusId, focusPoint, includeFocusLocation);

        var applied = TryApplyPrepared(focusId, focusPoint, includeFocusLocation);
        if (applied is { } result)
        {
            if (result.IsFailure)
                InvalidatePreparation();
            else
                SchedulePreparation(focusId, focusPoint, includeFocusLocation,
                    result.Value.Deferred);
            return result;
        }

        var updated = UpdateSynchronous(focusId, focusPoint, includeFocusLocation);
        if (updated.IsFailure)
            InvalidatePreparation();
        else
            SchedulePreparation(focusId, focusPoint, includeFocusLocation,
                updated.Value.Deferred);
        return updated;
    }

    private Result<DynamicRegionUpdate>? TryApplyPrepared(
        EntityId? focusId, WorldPosition? focusPoint,
        bool includeFocusLocation)
    {
        var pending = _pendingPreparation;
        if (pending is null || !pending.Completion.IsCompleted)
            return null;

        _pendingPreparation = null;
        if (pending.Completion.IsCanceled)
        {
            _lastScheduledPreparation = null;
            return null;
        }
        if (!pending.Completion.IsCompletedSuccessfully)
        {
            // Observe a worker exception even though preparation is optional.
            _ = pending.Completion.Exception;
            _lastScheduledPreparation = null;
            return null;
        }

        var preparedResult = pending.Completion.Result;
        if (preparedResult.IsFailure)
        {
            _lastScheduledPreparation = null;
            return null;
        }
        var prepared = preparedResult.Value;
        var request = prepared.Request;
        if (request.Generation != _preparationGeneration
            || !MatchesFocus(request, focusId, focusPoint, includeFocusLocation))
        {
            _lastScheduledPreparation = null;
            return null;
        }

        var synchronized = SynchronizeArchive();
        if (synchronized.IsFailure)
        {
            _lastScheduledPreparation = null;
            return Result<DynamicRegionUpdate>.Failure(synchronized.Error!);
        }
        if (request.ArchiveVersion != _archiveStore.StateVersion
            || request.ActiveVersion != Store.StateVersion)
        {
            _lastScheduledPreparation = null;
            return null;
        }

        // Feed the detached result through the existing cache keys and the
        // ordinary synchronous commit path. This preserves its atomic restore,
        // removal, ordering and rollback behavior without duplicating it.
        _decodedArchiveStore = _archiveStore;
        _decodedArchiveVersion = _archiveStore.StateVersion;
        _decodedArchiveCapture = prepared.Capture;
        _planArchiveStore = _archiveStore;
        _planArchiveVersion = _archiveStore.StateVersion;
        _planCache = new DynamicRegionPlan(
            prepared.DesiredEntityIds.ToHashSet(),
            prepared.DesiredRegionIds.ToHashSet());
        _planFocusId = request.FocusId;
        _planFocusPoint = request.FocusPoint;
        _planIncludeFocusLocation = request.IncludeFocusLocation;
        var applied = UpdateSynchronous(focusId, focusPoint, includeFocusLocation);
        if (applied.IsSuccess && applied.Value.Deferred)
        {
            // The completed preparation is still the exact proposed transition.
            // Keep it so the next update can retry the same atomic commit instead
            // of silently dropping the pending work or starting a duplicate job.
            _pendingPreparation = pending;
            return applied;
        }
        if (applied.IsSuccess)
            LastPreparedApplicationThreadId = Environment.CurrentManagedThreadId;
        else
            _lastScheduledPreparation = null;
        return applied;
    }

    private void SchedulePreparation(
        EntityId? focusId, WorldPosition? focusPoint,
        bool includeFocusLocation, bool deferred)
    {
        if (_preparation is null)
            return;

        var archiveVersion = _archiveStore.StateVersion;
        var activeVersion = Store.StateVersion;
        var lastIsCurrent = _lastScheduledPreparation is { } last
            && last.ArchiveVersion == archiveVersion
            && last.ActiveVersion == activeVersion
            && MatchesFocus(last, focusId, focusPoint, includeFocusLocation);

        // Keep one preparation for the exact immutable input. This includes a
        // completed preparation retained after a budget deferral: retrying it is
        // not a reason to enqueue a duplicate. A changed focus or store version
        // supersedes the old request and is replaced below.
        if (_pendingPreparation is not null)
        {
            if (lastIsCurrent)
                return;
        }
        else if (!deferred && lastIsCurrent)
        {
            // The same immutable input was already prepared and applied as a
            // no-op. Avoid starting another identical encode/decode cycle.
            return;
        }

        _pendingPreparation?.Cancel();
        _pendingPreparation = null;
        _lastScheduledPreparation = null;

        object? raw;
        try
        {
            raw = CaptureRawState();
        }
        catch
        {
            // Preparation is optional; the synchronous update has already
            // succeeded and remains available if a raw capture cannot be made.
            return;
        }

        var request = new DynamicRegionPreparationRequest(
            ++_preparationGeneration, raw, _archiveStore.StateVersion,
            Store.StateVersion, focusId, focusPoint, _radiusCells,
            includeFocusLocation, _archiveStore.Count);
        var enqueued = _preparation.Enqueue(request);
        if (enqueued.IsSuccess)
        {
            _pendingPreparation = enqueued.Value;
            _lastScheduledPreparation = request;
        }
    }

    private static bool MatchesFocus(
        DynamicRegionPreparationRequest? request,
        EntityId? focusId, WorldPosition? focusPoint,
        bool includeFocusLocation)
        => request is not null
            && Equals(request.FocusId, focusId)
            && Equals(request.FocusPoint, focusPoint)
            && request.IncludeFocusLocation == includeFocusLocation;

    private void InvalidatePreparation()
    {
        _preparationGeneration++;
        _pendingPreparation?.Cancel();
        _pendingPreparation = null;
        _lastScheduledPreparation = null;
    }

    private async ValueTask<Result> StopAsyncCore(CancellationToken cancellationToken)
    {
        InvalidatePreparation();
        if (_preparation is null)
            return Result.Success();

        try
        {
            await _preparation.StopAsync().WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            return Result.Success();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Result.Failure(new Error(
                "world.dynamic_preparation_stop_cancelled",
                "The dynamic region preparation stop was cancelled.",
                ErrorSeverity.Warning));
        }
        catch (Exception exception)
        {
            return Result.Failure(Error.FromException(
                "world.dynamic_preparation_stop_failed",
                "The dynamic region preparation pool could not stop",
                ErrorSeverity.Error, exception));
        }
    }
}
