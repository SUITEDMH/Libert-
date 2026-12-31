using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Simulation.Sessions;

// Pausing, resuming, changing speed and stopping. Every transition takes the
// lifecycle gate; none of them runs inside a tick.
public sealed partial class SessionCoordinator
{
    /// <summary>
    /// Pauses the session once the update in progress has ended. A system may also
    /// call it during a tick: that tick still completes, and no other one starts.
    /// </summary>
    public ValueTask<Result> PauseAsync(CancellationToken cancellationToken = default)
        => ChangeStateAsync(SessionState.Running, SessionState.Paused,
            "Only a running session can be paused.", cancellationToken, coordinator: null);

    internal ValueTask<Result> PauseForCoordinatorAsync(
        WorldCoordinator coordinator, CancellationToken cancellationToken = default)
        => ChangeStateAsync(SessionState.Running, SessionState.Paused,
            "Only a running session can be paused.", cancellationToken, coordinator);

    public ValueTask<Result> ResumeAsync(CancellationToken cancellationToken = default)
        => ChangeStateAsync(SessionState.Paused, SessionState.Running,
            "Only a paused session can be resumed.", cancellationToken, coordinator: null);

    internal ValueTask<Result> ResumeForCoordinatorAsync(
        WorldCoordinator coordinator, CancellationToken cancellationToken = default)
        => ChangeStateAsync(SessionState.Paused, SessionState.Running,
            "Only a paused session can be resumed.", cancellationToken, coordinator);
    /// <summary>
    /// Changes the speed applied to the elapsed time received from now on.
    /// Time already accumulated is not recalculated. A registered world must
    /// be changed through its <see cref="WorldCoordinator"/>.
    /// </summary>
    public Result SetSpeed(SimulationSpeed speed)
        => SetSpeedCore(speed, coordinator: null);

    internal Result SetSpeedForCoordinator(
        WorldCoordinator coordinator, SimulationSpeed speed)
        => SetSpeedCore(speed, coordinator);

    private Result SetSpeedCore(SimulationSpeed speed, WorldCoordinator? coordinator)
    {
        lock (_sync)
        {
            if (OwnershipError(coordinator) is { } ownershipError)
                return Result.Failure(ownershipError);

            var previous = Clock.Speed;
            if (previous == speed)
                return Result.Success();

            Clock.SetSpeed(speed);
            _speedChangeTrace.Add(new SessionSpeedChange(
                Id, _state, Clock.CurrentInstant, LastCompletedTickIndex, previous, speed));
            if (_speedChangeTrace.Count > MaxSpeedChangeTraceEntries)
            {
                _speedChangeTrace.RemoveRange(0,
                    _speedChangeTrace.Count - MaxSpeedChangeTraceEntries);
            }
            return Result.Success();
        }
    }
    private async ValueTask<Result> ChangeStateAsync(
        SessionState expected,
        SessionState next,
        string refusal,
        CancellationToken cancellationToken,
        WorldCoordinator? coordinator)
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
                // Pausing never creates a second running world. Keep the
                // standalone/system pause contract even for a registered world;
                // resume and every other lifecycle operation remain mediated.
                if ((coordinator is not null || next != SessionState.Paused)
                    && OwnershipError(coordinator) is { } ownershipError)
                    return Result.Failure(ownershipError);
                if (_state != expected)
                    return InvalidState(refusal);

                TransitionUnsafe(next);
                return Result.Success();
            }
        }
    }
    /// <summary>
    /// Stops the systems and ends the session for good, without saving it. The saves
    /// already asked are finished first. The host asks for a stop between two updates;
    /// a system cannot, because the rest of its tick would be lost.
    /// </summary>
    public ValueTask<Result> StopAsync(CancellationToken cancellationToken = default)
        => StopCoreAsync(coordinator: null, cancellationToken);

    internal ValueTask<Result> StopForCoordinatorAsync(
        WorldCoordinator coordinator, CancellationToken cancellationToken = default)
        => StopCoreAsync(coordinator, cancellationToken);

    private async ValueTask<Result> StopCoreAsync(
        WorldCoordinator? coordinator, CancellationToken cancellationToken)
    {
        if (IsCalledDuringTick)
            return Result.Failure(TickInProgress());

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await StopOwningGateAsync(coordinator).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async ValueTask<Result> StopOwningGateAsync(WorldCoordinator? coordinator)
    {
        lock (_sync)
        {
            if (OwnershipError(coordinator) is { } ownershipError)
                return Result.Failure(ownershipError);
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
}
