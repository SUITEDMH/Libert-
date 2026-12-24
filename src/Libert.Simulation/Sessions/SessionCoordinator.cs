using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Simulation.Sessions;

/// <summary>
/// Coordinates the lifecycle, time progression and saves of one simulation session.
/// Tick execution remains synchronous; lifecycle operations are serialized and
/// never recreate systems when a session is resumed.
/// </summary>
public sealed class SessionCoordinator
{
    private readonly SimulationScheduler _scheduler;
    private readonly SimulationLoop _loop;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly object _sync = new();
    private readonly SessionSaveQueue? _saveQueue;
    private readonly TimeSpan? _automaticSaveInterval;
    private readonly SimulationRandomness? _randomness;

    // Saves asked by the systems of the current tick, to start once it has ended.
    private readonly List<Action> _savesAfterTick = [];

    private Task _automaticSave = Task.CompletedTask;
    private TimeSpan _untilAutomaticSave;
    private long? _automaticSaveTickIndex;

    // Written under _sync, which is held for a whole tick. Volatile lets other
    // threads read them without waiting for that tick to end.
    private volatile SessionState _state = SessionState.Created;
    private volatile Error? _failureReason;

    public SessionId Id { get; }

    /// <summary>Clock of the session, to be read between two updates.</summary>
    public SimulationClock Clock { get; }

    /// <summary>
    /// Index of the last completed tick, or null before the first one. To be read
    /// between two updates.
    /// </summary>
    public long? LastCompletedTickIndex => _loop.LastCompletedTickIndex;

    /// <summary>Current state. Reading it never waits, even during a tick.</summary>
    public SessionState State => _state;

    /// <summary>First cause of the Faulted state, kept if the stop fails afterwards.</summary>
    public Error? FailureReason => _failureReason;

    /// <summary>
    /// First failure of each system that no longer runs. The failure of a secondary
    /// system leaves the session running, so it is only visible here.
    /// </summary>
    public IReadOnlyDictionary<ContentId, Error> SystemFailures => _scheduler.Failures;

    /// <summary>
    /// Outcome of the last finished save, of any kind. The failure of an automatic save
    /// is only visible here. Reading it never waits.
    /// </summary>
    public SessionSaveReport? LastSave => _saveQueue?.LastReport;

    /// <param name="saveOptions">Null if the session cannot be saved.</param>
    /// <param name="randomness">
    /// Null if the session needs no random stream. The host creates it and shares
    /// it with the systems that draw numbers from it.
    /// </param>
    public SessionCoordinator(
        SessionId id,
        SimulationScheduler scheduler,
        SimulationClock? clock = null,
        SimulationLoopOptions? loopOptions = null,
        IMonotonicTimeSource? timeSource = null,
        SessionSaveOptions? saveOptions = null,
        SimulationRandomness? randomness = null)
    {
        if (id.IsEmpty)
            throw new ArgumentException("A non-empty session ID is required.", nameof(id));

        Id = id;
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        Clock = clock ?? new SimulationClock();
        timeSource ??= new StopwatchTimeSource();
        _loop = new SimulationLoop(id, Clock, loopOptions, timeSource);
        _randomness = randomness;

        if (saveOptions is null)
            return;

        _saveQueue = new SessionSaveQueue(saveOptions.Writer, timeSource);
        _automaticSaveInterval = saveOptions.AutomaticInterval;
        _untilAutomaticSave = saveOptions.AutomaticInterval ?? TimeSpan.Zero;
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
    /// is simulated while this runs: the session ends paused, and resuming it is an
    /// explicit decision of the host. When any check fails, the systems are released,
    /// the session faults, and the capture is left untouched.
    /// </summary>
    public async ValueTask<Result> InitializeRestoredAsync(
        SessionCapture capture,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(capture);
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_sync)
            {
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

                if ((capture.Randomness is null) != (_randomness is null))
                    return Result.Failure(new Error("session.randomness_mismatch",
                        "The capture and the session do not agree on randomness.",
                        ErrorSeverity.Error));

                if (capture.Instant.Ticks < 0
                    || capture.LastCompletedTickIndex is < 0
                    || capture.PendingDuration.IsNegative
                    || capture.PendingFractionalTicks < 0m
                    || capture.PendingFractionalTicks >= 1m)
                    return Result.Failure(new Error("session.invalid_capture",
                        "The captured time values are out of range.", ErrorSeverity.Error));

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

        var restoration = _scheduler.RestoreSystemStates(capture.Systems, capture.Instant);
        if (restoration.IsFailure)
            return restoration;

        Clock.Restore(capture.Instant, capture.PendingDuration,
            capture.PendingFractionalTicks, capture.Speed);
        _loop.RestoreTickIndex(
            capture.LastCompletedTickIndex is { } index ? index + 1 : 0);
        return Result.Success();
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
    /// Lifecycle changes and saves asked by other threads wait until this update has ended.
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
                }, canContinue: () => _state == SessionState.Running,
                    onTickCompleted: StartSavesAfterTick);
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

            // Only a failed tick leaves some: they are refused, as the session is faulted.
            StartSavesAfterTick();

            if (updateResult.IsSuccess)
                StartAutomaticSaveIfDue(elapsed);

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

        // ARCH-005 §6: a system may ask for a pause during a tick, for example
        // on a grave event. The request is honoured here — once the tick has
        // ended and only on its success path — so no later tick starts and the
        // pending time stays. A system that already paused through PauseAsync
        // leaves the state alone: the transition would be refused.
        if (_state == SessionState.Running
            && records.Any(record => record.Result.PauseRequested))
        {
            TransitionUnsafe(SessionState.Paused);
        }

        return Result<IReadOnlyList<SystemExecutionRecord>>.Success(records);
    }

    /// <summary>
    /// Saves the session. Its state is captured between two ticks, then written in the
    /// background while the game goes on. The result is a success only once the save is
    /// written for good; a refused or failed save changes nothing for the session.
    /// A system may ask for a save during a tick, without waiting for its result: the
    /// state is captured at the end of that tick, or the save is refused if the tick fails.
    /// </summary>
    public ValueTask<Result> SaveAsync(
        SnapshotKind kind = SnapshotKind.Manual,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));

        if (!IsCalledDuringTick)
            lock (_sync)
                return new(StartSaveUnsafe(kind, cancellationToken));

        // What waits for the save must not run inside the tick.
        var started = new TaskCompletionSource<Task<Result>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _savesAfterTick.Add(() => started.SetResult(StartSaveUnsafe(kind, cancellationToken)));
        return new(started.Task.Unwrap());
    }

    /// <summary>
    /// Saves the session, then stops it. It is paused first, so that no progress is lost
    /// in between. If the save fails or is cancelled, the session is not stopped but
    /// stays paused: the host can try again, resume, or call StopAsync to give up saving.
    /// </summary>
    public async ValueTask<Result> SaveAndStopAsync(CancellationToken cancellationToken = default)
    {
        if (IsCalledDuringTick)
            return Result.Failure(TickInProgress());

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Task<Result> save;
            lock (_sync)
            {
                if (_state == SessionState.Running && _saveQueue is not null)
                    TransitionUnsafe(SessionState.Paused);

                save = StartSaveUnsafe(SnapshotKind.Automatic, cancellationToken);
            }

            var result = await save.ConfigureAwait(false);
            return result.IsSuccess ? await StopOwningGateAsync().ConfigureAwait(false) : result;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>
    /// Stops the systems and ends the session for good, without saving it. The saves
    /// already asked are finished first. The host asks for a stop between two updates;
    /// a system cannot, because the rest of its tick would be lost.
    /// </summary>
    public async ValueTask<Result> StopAsync(CancellationToken cancellationToken = default)
    {
        if (IsCalledDuringTick)
            return Result.Failure(TickInProgress());

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await StopOwningGateAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async ValueTask<Result> StopOwningGateAsync()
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

        // The host may close the save database as soon as the session is stopped.
        if (_saveQueue is not null)
            await _saveQueue.LastWrite.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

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

    /// <summary>Captures the state, which must be the one between two ticks.</summary>
    private Task<Result> StartSaveUnsafe(SnapshotKind kind, CancellationToken cancellationToken)
    {
        if (_saveQueue is null)
            return Task.FromResult(Result.Failure(new Error("session.saves_not_configured",
                "The session was created without save options.", ErrorSeverity.Error)));

        if (_state is not (SessionState.Running or SessionState.Paused))
            return Task.FromResult(InvalidState("Only a running or paused session can be saved."));

        // Under the lock: only a fast copy of raw material (SES-022). The
        // encoding runs later, on the save queue's background chain.
        var systems = _scheduler.CaptureSystemStatesDeferred();
        if (systems.IsFailure)
            return Task.FromResult(Result.Failure(systems.Error!));

        RandomnessCapture? randomness = null;
        if (_randomness is not null)
        {
            var captured = _randomness.CaptureState();
            if (captured.IsFailure)
                return Task.FromResult(Result.Failure(captured.Error!));
            randomness = captured.Value;
        }

        var sessionId = Id;
        var state = _state;
        var instant = Clock.CurrentInstant;
        var lastCompletedTickIndex = LastCompletedTickIndex;
        var step = Clock.Step;
        var speed = Clock.Speed;
        var pendingDuration = Clock.PendingDuration;
        var pendingFractionalTicks = Clock.PendingFractionalTicks;
        var pendingStates = systems.Value;

        return _saveQueue.Add(
            () =>
            {
                var materialized = PendingSystemStateCapture.MaterializeAll(pendingStates);
                if (materialized.IsFailure)
                    return Result<SessionCapture>.Failure(materialized.Error!);

                return Result<SessionCapture>.Success(
                    new SessionCapture(sessionId, kind, state, instant, lastCompletedTickIndex,
                        step, speed, pendingDuration, pendingFractionalTicks)
                    {
                        Systems = materialized.Value,
                        Randomness = randomness
                    });
            },
            kind,
            instant,
            cancellationToken);
    }

    private void StartSavesAfterTick()
    {
        foreach (var start in _savesAfterTick)
            start();

        _savesAfterTick.Clear();
    }

    /// <summary>
    /// Automatic saves replace the oldest ones, so the same state is not saved twice, and
    /// a slow disk does not make them pile up.
    /// </summary>
    private void StartAutomaticSaveIfDue(TimeSpan elapsed)
    {
        if (_automaticSaveInterval is not { } interval)
            return;

        // Not lowered further once the save is due, so that it cannot overflow.
        if (_untilAutomaticSave > TimeSpan.Zero)
            _untilAutomaticSave -= elapsed;

        if (_untilAutomaticSave > TimeSpan.Zero
            || !_automaticSave.IsCompleted
            || _automaticSaveTickIndex == LastCompletedTickIndex)
            return;

        _untilAutomaticSave = interval;
        _automaticSaveTickIndex = LastCompletedTickIndex;
        _automaticSave = StartSaveUnsafe(SnapshotKind.Automatic, CancellationToken.None);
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
