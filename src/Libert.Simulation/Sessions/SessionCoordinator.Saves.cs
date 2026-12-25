using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Simulation.Sessions;

// Saves: the explicit ones, the one that follows a tick, and the automatic one
// the interval triggers. All go through the save queue; none holds the tick
// lock while writing.
public sealed partial class SessionCoordinator
{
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
}
