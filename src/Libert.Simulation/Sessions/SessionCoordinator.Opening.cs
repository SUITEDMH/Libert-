using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Simulation.Sessions;

// Opening a session: from a fresh scheduler, or from a capture that came back
// from disk. Both paths end with the systems initialized and the clock set, and
// both clean up after themselves if anything fails.
public sealed partial class SessionCoordinator
{
    public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken = default)
        => InitializeCoreAsync(coordinator: null, cancellationToken);

    internal ValueTask<Result> InitializeForCoordinatorAsync(
        WorldCoordinator coordinator, CancellationToken cancellationToken = default)
        => InitializeCoreAsync(coordinator, cancellationToken);

    private async ValueTask<Result> InitializeCoreAsync(
        WorldCoordinator? coordinator, CancellationToken cancellationToken)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_sync)
            {
                if (OwnershipError(coordinator) is { } ownershipError)
                    return Result.Failure(ownershipError);
                if (_state != SessionState.Created)
                    return InvalidState("Only a newly created session can be initialized.");

                _restoredFromCapture = false;
                _restoredNpcSimulationVersion = null;
                TransitionUnsafe(SessionState.Initializing);
            }

            Result result;
            try
            {
                // Systems may draw from their streams while they initialize.
                if (_randomness is not null)
                    _randomness.StartSession();

                result = await _scheduler.InitializeAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException exception)
            {
                var error = Error.FromException("session.initialization_cancelled",
                    "Session initialization was cancelled", ErrorSeverity.Warning, exception);
                Fault(error);
                return await CleanupAfterInitializationFailureAsync(error).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                var error = Error.FromException("session.initialization_exception",
                    "Session initialization failed unexpectedly", ErrorSeverity.Critical, exception);
                Fault(error);
                return await CleanupAfterInitializationFailureAsync(error).ConfigureAwait(false);
            }

            if (result.IsFailure)
            {
                Fault(result.Error!);
                return await CleanupAfterInitializationFailureAsync(result.Error!).ConfigureAwait(false);
            }

            lock (_sync)
                TransitionUnsafe(SessionState.Running);

            return Result.Success();
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }
    /// <summary>
    /// Prepares a new session from a capture taken earlier. The systems are created
    /// and initialized first, then given their scheduling and captured state, and the
    /// clock, the pending time and the tick index move to the captured values. No time
    /// is simulated while this runs: after all checks, the session ends Running and can
    /// execute its next update without an explicit resume. The host may pause it
    /// explicitly if it needs a standby session. When any check fails, the systems are
    /// released, the session faults, and the capture is left untouched.
    /// </summary>
    public ValueTask<Result> InitializeRestoredAsync(
        SessionCapture capture,
        CancellationToken cancellationToken = default)
        => InitializeRestoredCoreAsync(capture, coordinator: null, cancellationToken);

    internal ValueTask<Result> InitializeRestoredForCoordinatorAsync(
        WorldCoordinator coordinator,
        SessionCapture capture,
        CancellationToken cancellationToken = default)
        => InitializeRestoredCoreAsync(capture, coordinator, cancellationToken);

    private async ValueTask<Result> InitializeRestoredCoreAsync(
        SessionCapture capture,
        WorldCoordinator? coordinator,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(capture);
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_sync)
            {
                if (OwnershipError(coordinator) is { } ownershipError)
                    return Result.Failure(ownershipError);
                if (_state != SessionState.Created)
                    return InvalidState("Only a newly created session can be initialized.");

                if (capture.SessionId != Id)
                    return Result.Failure(new Error("session.capture_mismatch",
                        "The capture belongs to a different session.", ErrorSeverity.Error));

                if (capture.State is not (SessionState.Running or SessionState.Paused))
                    return Result.Failure(new Error("session.invalid_capture",
                        "Only a capture taken while running or paused can be restored.",
                        ErrorSeverity.Error));

                if (capture.Step != Clock.Step)
                    return Result.Failure(new Error("session.capture_step_mismatch",
                        "The capture was taken with a different simulation step.",
                        ErrorSeverity.Error));

                if (HasMalformedCaptureCollections(capture))
                    return Result.Failure(new Error("session.invalid_capture",
                        "The captured collections are invalid.", ErrorSeverity.Error));

                if ((capture.Randomness is null) != (_randomness is null))
                    return Result.Failure(new Error("session.randomness_mismatch",
                        "The capture and the session do not agree on randomness.",
                        ErrorSeverity.Error));

                if (capture.NpcSimulationVersion is <= 0)
                    return Result.Failure(new Error("session.invalid_capture",
                        "The NPC simulation marker must be a positive integer.",
                        ErrorSeverity.Error));

                if (capture.Instant.Ticks < 0
                    || capture.LastCompletedTickIndex is < 0
                    || capture.LastCompletedTickIndex == long.MaxValue
                    || capture.PendingDuration.IsNegative
                    || capture.PendingFractionalTicks < 0m
                    || capture.PendingFractionalTicks >= 1m
                    || capture.PendingDuration.Ticks + capture.PendingFractionalTicks
                        > long.MaxValue - capture.Instant.Ticks)
                    return Result.Failure(new Error("session.invalid_capture",
                        "The captured time values are out of range.", ErrorSeverity.Error));

                _restoredFromCapture = true;
                _restoredNpcSimulationVersion = capture.NpcSimulationVersion;
                TransitionUnsafe(SessionState.Initializing);
            }

            Result result;
            try
            {
                result = await PrepareFromCaptureAsync(capture, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException exception)
            {
                var error = Error.FromException("session.initialization_cancelled",
                    "Session restoration was cancelled", ErrorSeverity.Warning, exception);
                Fault(error);
                return await CleanupAfterInitializationFailureAsync(error).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                var error = Error.FromException("session.initialization_exception",
                    "Session restoration failed unexpectedly", ErrorSeverity.Critical, exception);
                Fault(error);
                return await CleanupAfterInitializationFailureAsync(error).ConfigureAwait(false);
            }

            if (result.IsFailure)
            {
                Fault(result.Error!);
                return await CleanupAfterInitializationFailureAsync(result.Error!).ConfigureAwait(false);
            }

            lock (_sync)
            {
                // Initializing -> Running in one step, so no update can
                // observe the intermediate state: a restored session is
                // immediately runnable and continues where the capture
                // froze it, without waiting for a resume.
                TransitionUnsafe(SessionState.Running);
            }

            return Result.Success();
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private static bool HasMalformedCaptureCollections(SessionCapture capture)
    {
        if (capture.Systems.IsDefault)
            return true;
        foreach (var system in capture.Systems)
        {
            if (system is null)
                return true;
        }

        if (capture.Randomness is not { } randomness)
            return false;
        if (randomness.Streams.IsDefault)
            return true;
        foreach (var stream in randomness.Streams)
        {
            if (stream is null)
                return true;
        }
        return false;
    }

    /// <summary>Initializes the systems, then gives them everything the capture held.</summary>
    private async ValueTask<Result> PrepareFromCaptureAsync(
        SessionCapture capture,
        CancellationToken cancellationToken)
    {
        // Before the systems initialize: they may draw from their streams, which
        // must then resume the captured numbers instead of the first ones.
        if (_randomness is not null)
        {
            var randomness = _randomness.RestoreState(capture.Randomness!);
            if (randomness.IsFailure)
                return randomness;
        }

        var initialization = await _scheduler.InitializeAsync(cancellationToken)
            .ConfigureAwait(false);
        if (initialization.IsFailure)
            return initialization;

        var restoration = _scheduler.RestoreSystemStates(
            capture.Systems, capture.Instant,
            legacyCapture: capture.ContentVersions is null);
        if (restoration.IsFailure)
            return restoration;

        Clock.Restore(capture.Instant, capture.PendingDuration,
            capture.PendingFractionalTicks, capture.Speed);
        _loop.RestoreTickIndex(
            capture.LastCompletedTickIndex is { } index ? index + 1 : 0);
        return Result.Success();
    }
    private async ValueTask<Result> CleanupAfterInitializationFailureAsync(Error initializationError)
    {
        Result cleanupResult;
        try
        {
            cleanupResult = await _scheduler.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            cleanupResult = Result.Failure(Error.FromException(
                "session.initialization_cleanup_exception",
                "Cleanup threw unexpectedly", ErrorSeverity.Critical, exception));
        }

        if (cleanupResult.IsSuccess)
            return Result.Failure(initializationError);

        var cleanupError = cleanupResult.Error
            ?? new Error("session.initialization_cleanup_failed",
                "Cleanup failed without providing an error.", ErrorSeverity.Critical);
        var combinedError = Error.Combine(
            "session.initialization_cleanup_failed",
            "Initialization failed, then cleanup failed too",
            ErrorSeverity.Critical, initializationError, cleanupError);

        lock (_sync)
            _failureReason = combinedError;

        return Result.Failure(combinedError);
    }
}
