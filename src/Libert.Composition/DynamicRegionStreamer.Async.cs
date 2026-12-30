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

    // Diagnostic for composition tests and host diagnostics; never read by a worker.
    internal int LastPreparedApplicationThreadId { get; private set; }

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
                SchedulePreparation(focusId, focusPoint, includeFocusLocation);
            return result;
        }

        var updated = UpdateSynchronous(focusId, focusPoint, includeFocusLocation);
        if (updated.IsFailure)
            InvalidatePreparation();
        else
            SchedulePreparation(focusId, focusPoint, includeFocusLocation);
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
        if (applied.IsSuccess)
            LastPreparedApplicationThreadId = Environment.CurrentManagedThreadId;
        else
            _lastScheduledPreparation = null;
        return applied;
    }

    private void SchedulePreparation(
        EntityId? focusId, WorldPosition? focusPoint,
        bool includeFocusLocation)
    {
        if (_preparation is null)
            return;

        // Do not cancel and recreate an identical slow request on every tick.
        // A changed focus supersedes it; version changes make its eventual
        // result stale and are handled by TryApplyPrepared.
        if (_pendingPreparation is { } pending
            && !pending.Completion.IsCompleted
            && MatchesFocus(_lastScheduledPreparation,
                focusId, focusPoint, includeFocusLocation))
        {
            return;
        }

        // If the same immutable input is already prepared and applied, avoid
        // starting another identical encode/decode cycle on the next tick.
        if (_pendingPreparation is null
            && _lastScheduledPreparation is { } last
            && last.ArchiveVersion == _archiveStore.StateVersion
            && last.ActiveVersion == Store.StateVersion
            && MatchesFocus(last, focusId, focusPoint, includeFocusLocation))
        {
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
