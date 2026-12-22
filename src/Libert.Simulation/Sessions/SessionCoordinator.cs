using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Sessions;

/// <summary>
/// Coordinates the lifecycle of one simulation session. Tick execution remains synchronous;
/// lifecycle operations are serialized and never recreate systems when a session is resumed.
/// </summary>
public sealed class SessionCoordinator
{
    private readonly SimulationScheduler _scheduler;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly object _sync = new();
    private SessionState _state = SessionState.Created;
    private Error? _failureReason;

    public SessionId Id { get; }

    public SessionState State
    {
        get
        {
            lock (_sync)
                return _state;
        }
    }

    public Error? FailureReason
    {
        get
        {
            lock (_sync)
                return _failureReason;
        }
    }

    public SessionCoordinator(SessionId id, SimulationScheduler scheduler)
    {
        if (id.IsEmpty)
            throw new ArgumentException("A non-empty session ID is required.", nameof(id));

        Id = id;
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
    }

    public async ValueTask<Result> InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_sync)
            {
                if (_state != SessionState.Created)
                    return InvalidState("Only a newly created session can be initialized.");

                TransitionUnsafe(SessionState.Initializing);
            }

            Result result;
            try
            {
                result = await _scheduler.InitializeAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException exception)
            {
                var error = new Error("session.initialization_cancelled",
                    $"Session initialization was cancelled: {exception.Message}",
                    ErrorSeverity.Warning);
                Fault(error);
                return await CleanupAfterInitializationFailureAsync(error).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                var error = new Error("session.initialization_exception",
                    $"Session initialization failed unexpectedly: {exception.Message}",
                    ErrorSeverity.Critical);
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

    public async ValueTask<Result> PauseAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_sync)
            {
                if (_state != SessionState.Running)
                    return InvalidState("Only a running session can be paused.");

                TransitionUnsafe(SessionState.Paused);
                return Result.Success();
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async ValueTask<Result> ResumeAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_sync)
            {
                if (_state != SessionState.Paused)
                    return InvalidState("Only a paused session can be resumed.");

                TransitionUnsafe(SessionState.Running);
                return Result.Success();
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>
    /// Executes one scheduler step only while the session is running.
    /// A critical-system failure faults the session; secondary failures remain isolated
    /// according to the scheduler's dependency policy.
    /// </summary>
    public Result<IReadOnlyList<SystemExecutionRecord>> ExecuteTick(
        in SimulationStepContext context)
    {
        lock (_sync)
        {
            if (_state != SessionState.Running)
                return Result<IReadOnlyList<SystemExecutionRecord>>.Failure(
                    new Error("session.not_running",
                        "A simulation tick can only execute while the session is running.",
                        ErrorSeverity.Warning));

            if (context.SessionId != Id)
                return Result<IReadOnlyList<SystemExecutionRecord>>.Failure(
                    new Error("session.context_mismatch",
                        "The simulation step context belongs to a different session.",
                        ErrorSeverity.Error));

            var records = _scheduler.Execute(in context);
            var criticalFailure = records.FirstOrDefault(record =>
                record.Result.Status == SystemExecutionStatus.Failed
                && _scheduler.IsCritical(record.SystemId));

            if (criticalFailure is not null)
            {
                var error = criticalFailure.Result.Error
                    ?? new Error("session.critical_system_failed",
                        $"Critical system '{criticalFailure.SystemId}' failed.",
                        ErrorSeverity.Critical);
                _failureReason = error;
                TransitionUnsafe(SessionState.Faulted);
                return Result<IReadOnlyList<SystemExecutionRecord>>.Failure(error);
            }

            return Result<IReadOnlyList<SystemExecutionRecord>>.Success(records);
        }
    }

    public async ValueTask<Result> StopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_sync)
            {
                if (_state is not (SessionState.Running or SessionState.Paused or SessionState.Faulted))
                    return InvalidState("Only a running, paused, or faulted session can be stopped.");

                TransitionUnsafe(SessionState.Stopping);
            }

            // Once shutdown starts, finish cleanup even if the caller cancels its request.
            Result result;
            try
            {
                result = await _scheduler.StopAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                result = Result.Failure(new Error("session.stop_exception",
                    $"Session shutdown failed unexpectedly: {exception.Message}",
                    ErrorSeverity.Critical));
            }

            lock (_sync)
            {
                if (result.IsSuccess)
                    TransitionUnsafe(SessionState.Stopped);
                else
                {
                    _failureReason = result.Error;
                    TransitionUnsafe(SessionState.Faulted);
                }
            }

            return result;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private void Fault(Error error)
    {
        lock (_sync)
        {
            _failureReason = error;
            if (_state != SessionState.Faulted)
                TransitionUnsafe(SessionState.Faulted);
        }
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
            cleanupResult = Result.Failure(new Error(
                "session.initialization_cleanup_exception",
                $"Cleanup threw unexpectedly: {exception.Message}",
                ErrorSeverity.Critical));
        }

        if (cleanupResult.IsSuccess)
            return Result.Failure(initializationError);

        var cleanupError = cleanupResult.Error
            ?? new Error("session.initialization_cleanup_failed",
                "Cleanup failed without providing an error.", ErrorSeverity.Critical);
        var combinedError = new Error(
            "session.initialization_cleanup_failed",
            $"Initialization failed ({initializationError.Code}): {initializationError.Message} " +
            $"Cleanup also failed ({cleanupError.Code}): {cleanupError.Message}",
            ErrorSeverity.Critical);

        lock (_sync)
            _failureReason = combinedError;

        return Result.Failure(combinedError);
    }

    private Result InvalidState(string message)
        => Result.Failure(new Error("session.invalid_state", message, ErrorSeverity.Warning));

    private void TransitionUnsafe(SessionState next)
        => _state = SessionLifecycle.Transition(_state, next);
}
