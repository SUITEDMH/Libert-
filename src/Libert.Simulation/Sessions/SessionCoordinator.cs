using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Simulation.Sessions;

/// <summary>
/// Coordinates the lifecycle and time progression of one simulation session.
/// Tick execution remains synchronous; lifecycle operations are serialized and
/// never recreate systems when a session is resumed.
/// </summary>
public sealed class SessionCoordinator
{
    private readonly SimulationScheduler _scheduler;
    private readonly SimulationLoop _loop;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly object _sync = new();

    // Written under _sync, which is held for a whole tick. Volatile lets other
    // threads read them without waiting for that tick to end.
    private volatile SessionState _state = SessionState.Created;
    private volatile Error? _failureReason;

    public SessionId Id { get; }

    /// <summary>Clock of the session, to be read between two updates.</summary>
    public SimulationClock Clock { get; }

    /// <summary>Current state. Reading it never waits, even during a tick.</summary>
    public SessionState State => _state;

    /// <summary>First cause of the Faulted state, kept if the stop fails afterwards.</summary>
    public Error? FailureReason => _failureReason;

    /// <summary>
    /// First failure of each system that no longer runs. The failure of a secondary
    /// system leaves the session running, so it is only visible here.
    /// </summary>
    public IReadOnlyDictionary<ContentId, Error> SystemFailures => _scheduler.Failures;

    public SessionCoordinator(
        SessionId id,
        SimulationScheduler scheduler,
        SimulationClock? clock = null,
        SimulationLoopOptions? loopOptions = null,
        IMonotonicTimeSource? timeSource = null)
    {
        if (id.IsEmpty)
            throw new ArgumentException("A non-empty session ID is required.", nameof(id));

        Id = id;
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        Clock = clock ?? new SimulationClock();
        _loop = new SimulationLoop(id, Clock, loopOptions, timeSource);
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
    /// Pauses the session once the update in progress has ended. A system may also
    /// call it during a tick: that tick still completes, and no other one starts.
    /// </summary>
    public ValueTask<Result> PauseAsync(CancellationToken cancellationToken = default)
        => ChangeStateAsync(SessionState.Running, SessionState.Paused,
            "Only a running session can be paused.", cancellationToken);

    public ValueTask<Result> ResumeAsync(CancellationToken cancellationToken = default)
        => ChangeStateAsync(SessionState.Paused, SessionState.Running,
            "Only a paused session can be resumed.", cancellationToken);

    /// <summary>
    /// Changes the speed applied to the elapsed time received from now on.
    /// Time already accumulated is not recalculated.
    /// </summary>
    public void SetSpeed(SimulationSpeed speed)
    {
        lock (_sync)
            Clock.SetSpeed(speed);
    }

    private async ValueTask<Result> ChangeStateAsync(
        SessionState expected,
        SessionState next,
        string refusal,
        CancellationToken cancellationToken)
    {
        // The gate may be held by a request that waits for the current tick,
        // so a system of that tick must not wait for the gate.
        if (IsCalledDuringTick)
            return ChangeState();

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return ChangeState();
        }
        finally
        {
            _lifecycleGate.Release();
        }

        Result ChangeState()
        {
            lock (_sync)
            {
                if (_state != expected)
                    return InvalidState(refusal);

                TransitionUnsafe(next);
                return Result.Success();
            }
        }
    }

    /// <summary>
    /// Feeds monotonic elapsed time to the session loop. The host must reset
    /// its elapsed-time baseline across pause/resume so paused wall time is excluded.
    /// Lifecycle changes asked by other threads wait until this update has ended.
    /// An unexpected failure faults the session instead of reaching the host.
    /// </summary>
    public Result<SimulationLoopUpdateResult> Update(TimeSpan elapsed)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        if (IsCalledDuringTick)
            return Result<SimulationLoopUpdateResult>.Failure(TickInProgress());

        lock (_sync)
        {
            if (_state != SessionState.Running)
                return Result<SimulationLoopUpdateResult>.Failure(
                    new Error("session.not_running",
                        "A simulation loop update requires a running session.",
                        ErrorSeverity.Warning));

            Result<SimulationLoopUpdateResult> updateResult;
            try
            {
                updateResult = _loop.Update(elapsed, context =>
                {
                    var tickResult = ExecuteTickUnsafe(in context);
                    return tickResult.IsSuccess
                        ? Result.Success()
                        : Result.Failure(tickResult.Error
                            ?? new Error("session.tick_failed",
                                "The session tick did not complete successfully.",
                                ErrorSeverity.Critical));
                }, canContinue: () => _state == SessionState.Running);
            }
            catch (Exception exception)
            {
                updateResult = Result<SimulationLoopUpdateResult>.Failure(
                    Error.FromException("session.loop_exception",
                        "The simulation loop failed unexpectedly", ErrorSeverity.Critical, exception));
            }

            // A failed tick has already faulted the session with its own reason.
            if (!updateResult.IsSuccess && _state != SessionState.Faulted)
                Fault(updateResult.Error
                    ?? new Error("session.loop_failed",
                        "The simulation loop did not complete successfully.",
                        ErrorSeverity.Critical));

            return updateResult;
        }
    }

    /// <summary>
    /// Executes one scheduler step without moving the clock, for tests only.
    /// Hosts use Update, so that time and systems always progress together.
    /// </summary>
    internal Result<IReadOnlyList<SystemExecutionRecord>> ExecuteTick(
        in SimulationStepContext context)
    {
        if (IsCalledDuringTick)
            return Result<IReadOnlyList<SystemExecutionRecord>>.Failure(TickInProgress());

        lock (_sync)
            return ExecuteTickUnsafe(in context);
    }

    private Result<IReadOnlyList<SystemExecutionRecord>> ExecuteTickUnsafe(
        in SimulationStepContext context)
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

        IReadOnlyList<SystemExecutionRecord> records;
        try
        {
            records = _scheduler.Execute(in context);
        }
        catch (Exception exception)
        {
            var error = Error.FromException("session.tick_exception",
                "The simulation tick failed unexpectedly", ErrorSeverity.Critical, exception);
            Fault(error);
            return Result<IReadOnlyList<SystemExecutionRecord>>.Failure(error);
        }

        var criticalFailure = records.FirstOrDefault(record =>
            record.Result.Status == SystemExecutionStatus.Failed
            && _scheduler.IsCritical(record.SystemId));

        if (criticalFailure is not null)
        {
            var error = criticalFailure.Result.Error
                ?? new Error("session.critical_system_failed",
                    $"Critical system '{criticalFailure.SystemId}' failed.",
                    ErrorSeverity.Critical);
            Fault(error);
            return Result<IReadOnlyList<SystemExecutionRecord>>.Failure(error);
        }

        return Result<IReadOnlyList<SystemExecutionRecord>>.Success(records);
    }

    /// <summary>
    /// Stops the systems and ends the session for good. The host asks for it between
    /// two updates; a system cannot, because the rest of its tick would be lost.
    /// </summary>
    public async ValueTask<Result> StopAsync(CancellationToken cancellationToken = default)
    {
        if (IsCalledDuringTick)
            return Result.Failure(TickInProgress());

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
                result = Result.Failure(Error.FromException("session.stop_exception",
                    "Session shutdown failed unexpectedly", ErrorSeverity.Critical, exception));
            }

            lock (_sync)
            {
                if (result.IsSuccess)
                    TransitionUnsafe(SessionState.Stopped);
                else
                {
                    _failureReason ??= result.Error;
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

    /// <summary>
    /// True when the caller is a system of the tick in progress: only the thread
    /// that runs a tick can call this class while owning _sync.
    /// </summary>
    private bool IsCalledDuringTick => Monitor.IsEntered(_sync);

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

    private static Error TickInProgress()
        => new("session.tick_in_progress",
            "A system cannot stop the session or run another tick during a tick.",
            ErrorSeverity.Error);

    private Result InvalidState(string message)
        => Result.Failure(new Error("session.invalid_state", message, ErrorSeverity.Warning));

    private void TransitionUnsafe(SessionState next)
        => _state = SessionLifecycle.Transition(_state, next);
}
